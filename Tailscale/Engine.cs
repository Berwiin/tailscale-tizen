using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Tailscale
{
    // Runs tailscaled and the localhost forwards, and keeps both going.
    //
    // On Tizen 6.5 this lives in a service application, because the TV suspends
    // or ends a UI app soon after another app opens. On Tizen 8 the UI process
    // hosts it. Either way the UI only talks to tailscaled's LocalAPI socket and
    // edits forwards.json, so it doesn't care which process this is in.
    sealed class Engine
    {
        // tailscaled's loopback SOCKS5 server; the forwarder splices into it.
        public const int SocksPort = 1055;

        private readonly string _dataDir;
        private readonly string[] _packagedBinaries;
        private readonly Action<string> _log;
        private readonly Forwarder _forwarder;
        private volatile string _lastOutput;
        private Process _proc;

        // Why tailscaled isn't running, or null while things look fine.
        public string LastError { get; private set; }

        public Engine(string dataDir, string[] packagedBinaries, Action<string> log)
        {
            _dataDir = dataDir;
            _packagedBinaries = packagedBinaries;
            _log = log;
            _forwarder = new Forwarder(SocksPort, ForwardsPath(dataDir), log);
        }

        public static string SocketPath(string dataDir) => Path.Combine(dataDir, "tailscaled.sock");
        public static string ForwardsPath(string dataDir) => Path.Combine(dataDir, "forwards.json");

        public static async Task<bool> SocketAccepts(string dataDir)
        {
            string socket = SocketPath(dataDir);
            if (!File.Exists(socket)) return false;
            try
            {
                using (var api = new LocalApi(socket)) await api.Status();
                return true;
            }
            catch { return false; }
        }

        // Never returns. Restarts tailscaled whenever it is gone.
        public async Task Run()
        {
            _ = WatchForwards();
            _ = LogSuspensions();
            int delayMs = 1000;
            while (true)
            {
                try
                {
                    // Another process of this package may already run tailscaled.
                    if (!await SocketAccepts(_dataDir))
                    {
                        var started = DateTime.UtcNow;
                        StartTailscaled();
                        if (await WaitForSocket())
                        {
                            LastError = null;
                            await StartBackend();
                        }
                        while (!_proc.HasExited)
                        {
                            try { await FollowState(); } catch (Exception ex) { _log("engine: bus: " + ex.Message); }
                            await Task.Delay(500);
                        }
                        LastError = "tailscaled exited with code " + _proc.ExitCode + ". Last output: " + (_lastOutput ?? "(none)");
                        _log("engine: " + LastError);
                        delayMs = DateTime.UtcNow - started > TimeSpan.FromMinutes(1) ? 1000 : Math.Min(delayMs * 2, 30000);
                    }
                    else
                    {
                        LastError = null;
                        await FollowState();
                    }
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    _log("engine: " + ex);
                    delayMs = Math.Min(delayMs * 2, 30000);
                }
                _forwarder.Stop();
                await Task.Delay(delayMs);
            }
        }

        [DllImport("libc", SetLastError = true)]
        private static extern int chmod(string path, uint mode);

        private void StartTailscaled()
        {
            string packaged = Array.Find(_packagedBinaries, File.Exists)
                ?? throw new FileNotFoundException("tailscaled is missing from the package");
            string stateDir = Path.Combine(_dataDir, "state");
            string exe = Path.Combine(_dataDir, "tailscaled");
            Directory.CreateDirectory(stateDir);
            // Unlink first: overwriting fails with ETXTBSY while a tailscaled from
            // an earlier launch is still running.
            File.Delete(exe);
            File.Copy(packaged, exe);
            chmod(exe, 0x1ED); // 0755

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                // A single string because ArgumentList is not available when
                // building for Tizen 6.5; the app data dir contains no spaces.
                Arguments = string.Join(" ",
                    "--tun=userspace-networking",
                    "--socks5-server=localhost:" + SocksPort,
                    "--statedir=" + stateDir,
                    "--socket=" + SocketPath(_dataDir),
                    "--state=" + Path.Combine(stateDir, "tailscaled.state"),
                    "--verbose=1"),
            };
            _proc = Process.Start(psi);
            DataReceivedEventHandler onLine = (s, e) =>
            {
                if (e.Data == null) return;
                _lastOutput = e.Data;
                _log("tailscaled> " + e.Data);
            };
            _proc.OutputDataReceived += onLine;
            _proc.ErrorDataReceived += onLine;
            _proc.BeginOutputReadLine();
            _proc.BeginErrorReadLine();
            _log("engine: tailscaled started pid=" + _proc.Id);
        }

        // False when tailscaled exited before opening its socket.
        private async Task<bool> WaitForSocket()
        {
            while (!await SocketAccepts(_dataDir))
            {
                if (_proc.HasExited) return false;
                await Task.Delay(250);
            }
            return true;
        }

        // Apply the saved prefs. With a fresh state this leads to NeedsLogin.
        private async Task StartBackend()
        {
            using (var api = new LocalApi(SocketPath(_dataDir)))
                try { await api.Start(); } catch (Exception ex) { _log("engine: start: " + ex.Message); }
        }

        // Forwards listen only while the tailnet is up. Returns when the bus closes.
        private async Task FollowState()
        {
            using (var api = new LocalApi(SocketPath(_dataDir)))
            {
#if TIZEN65
                await api.WatchIPNBus(7, OnNotify);
#else
                await foreach (var n in api.WatchIPNBus(7)) OnNotify(n);
#endif
            }
        }

        private void OnNotify(JsonNode n)
        {
            if (!(n["State"] is JsonNode state)) return;
            int s = state.GetValue<int>();
            _log("engine: ipn state " + s);
            if (s == 6) _forwarder.Start(); else _forwarder.Stop(); // 6 = Running
        }

        private async Task WatchForwards()
        {
            while (true)
            {
                await Task.Delay(2000);
                _forwarder.ReloadIfChanged();
            }
        }

        // If the TV freezes this process, the log should say so.
        private async Task LogSuspensions()
        {
            var last = DateTime.UtcNow;
            while (true)
            {
                await Task.Delay(5000);
                var now = DateTime.UtcNow;
                if (now - last > TimeSpan.FromSeconds(20))
                    _log("engine: process was suspended for about " + (int)(now - last).TotalSeconds + " s");
                last = now;
            }
        }
    }
}
