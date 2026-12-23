using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
#if TIZEN65
using System.Text.Json.Nodes;
#else
using System.Text.Json;
#endif
using System.Threading;
using System.Threading.Tasks;

namespace Tailscale
{
    // Per-app Tailscale routing without a TUN.
    //
    // tailscaled runs with --socks5-server=localhost:<socksPort>. For each
    // configured entry this forwarder puts a plain TCP listener on
    // 127.0.0.1:<localPort> and splices every connection to a SOCKS5 CONNECT
    // into tailscaled, so a Tizen wgt that can only point at
    // http://127.0.0.1:<port> reaches a service on the tailnet. tailscaled's
    // SOCKS5 dialer resolves MagicDNS, so a target can be a hostname.
    //
    // Listeners bind loopback only (never 0.0.0.0), start when IPN state is
    // Running, and stop otherwise so apps get connection-refused fast before
    // the tailnet is up. Config persists as JSON in the app data dir.
    sealed class ForwardEntry
    {
        public int LocalPort { get; set; }
        public string TargetHost { get; set; }
        public int TargetPort { get; set; }
        public override string ToString() => $"127.0.0.1:{LocalPort} -> {TargetHost}:{TargetPort}";
    }

    sealed class Forwarder
    {
        private readonly int _socksPort;
        private readonly string _configPath;
        private readonly Action<string> _log;
        private readonly object _gate = new object();
        private readonly List<ForwardEntry> _entries = new List<ForwardEntry>();
        private readonly Dictionary<int, Listener> _listeners = new Dictionary<int, Listener>();
        private bool _running;
        private string _loaded = "";   // config text the entries came from

        public Forwarder(int socksPort, string configPath, Action<string> log)
        {
            _socksPort = socksPort;
            _configPath = configPath;
            _log = log ?? (_ => { });
            ReloadIfChanged();
        }

        // ---- config ---------------------------------------------------------

        // The UI edits the file, possibly from another process than the one
        // running the listeners; pick changes up by polling.
        public void ReloadIfChanged()
        {
            string json;
            List<ForwardEntry> list;
            try
            {
                json = File.Exists(_configPath) ? File.ReadAllText(_configPath) : "";
                if (json == _loaded) return;
                list = json.Length == 0 ? new List<ForwardEntry>() : Decode(json);
            }
            catch (Exception ex) { _log("forwarder: load failed: " + ex.Message); return; } // retried on the next poll
            lock (_gate)
            {
                _loaded = json;
                _entries.Clear();
                _entries.AddRange(list);
            }
            _log($"forwarder: loaded {list.Count} forward(s)");
            RestartListeners();
        }

        public static List<ForwardEntry> ReadConfig(string path)
        {
            try { return File.Exists(path) ? Decode(File.ReadAllText(path)) : new List<ForwardEntry>(); }
            catch { return new List<ForwardEntry>(); }
        }

        public static void WriteConfig(string path, List<ForwardEntry> entries) => File.WriteAllText(path, Encode(entries));

        // Whether something accepts connections on the local port.
        public static async Task<bool> IsListening(int localPort)
        {
            using (var c = new TcpClient())
                try { await c.ConnectAsync(IPAddress.Loopback, localPort); return true; }
                catch { return false; }
        }

#if TIZEN65
        private static List<ForwardEntry> Decode(string json)
        {
            var list = new List<ForwardEntry>();
            if (JsonNode.Parse(json) is JsonArray items)
                foreach (var n in items)
                    list.Add(new ForwardEntry
                    {
                        LocalPort = n["LocalPort"].GetValue<int>(),
                        TargetHost = n["TargetHost"]?.GetValue<string>(),
                        TargetPort = n["TargetPort"].GetValue<int>(),
                    });
            return list;
        }

        private static string Encode(List<ForwardEntry> entries)
        {
            var items = new JsonArray();
            foreach (var e in entries)
                items.Add(new JsonObject
                {
                    ["LocalPort"] = e.LocalPort,
                    ["TargetHost"] = e.TargetHost,
                    ["TargetPort"] = e.TargetPort,
                });
            return items.ToJsonString();
        }
#else
        private static List<ForwardEntry> Decode(string json) => JsonSerializer.Deserialize<List<ForwardEntry>>(json);
        private static string Encode(List<ForwardEntry> entries) => JsonSerializer.Serialize(entries);
#endif

        // ---- lifecycle ------------------------------------------------------

        public void Start()
        {
            lock (_gate) { if (_running) return; _running = true; }
            _log("forwarder: tailnet up, starting listeners");
            RestartListeners();
        }

        public void Stop()
        {
            lock (_gate) { if (!_running) return; _running = false; }
            _log("forwarder: tailnet down, stopping listeners");
            StopListeners();
        }

        private void RestartListeners()
        {
            StopListeners();
            List<ForwardEntry> snapshot;
            lock (_gate) { if (!_running) return; snapshot = new List<ForwardEntry>(_entries); }
            foreach (var e in snapshot)
            {
                try
                {
                    var l = new Listener(e, _socksPort, _log);
                    l.Start();
                    lock (_gate) _listeners[e.LocalPort] = l;
                }
                catch (Exception ex) { _log($"forwarder: listen {e.LocalPort} failed: {ex.Message}"); }
            }
        }

        private void StopListeners()
        {
            List<Listener> ls;
            lock (_gate) { ls = new List<Listener>(_listeners.Values); _listeners.Clear(); }
            foreach (var l in ls) l.Dispose();
        }

        // ---- one listener ---------------------------------------------------

        private sealed class Listener : IDisposable
        {
            private readonly ForwardEntry _e;
            private readonly int _socksPort;
            private readonly Action<string> _log;
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private TcpListener _tcp;

            public string Status { get; private set; } = "starting";

            public Listener(ForwardEntry e, int socksPort, Action<string> log)
            {
                _e = e; _socksPort = socksPort; _log = log;
            }

            public void Start()
            {
                _tcp = new TcpListener(IPAddress.Loopback, _e.LocalPort);
                _tcp.Start();
                Status = "listening";
                _log($"forwarder: listening 127.0.0.1:{_e.LocalPort} -> {_e.TargetHost}:{_e.TargetPort}");
                _ = AcceptLoop();
            }

            private async Task AcceptLoop()
            {
                var ct = _cts.Token;
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        var client = await _tcp.AcceptTcpClientAsync();
                        _ = HandleAsync(client, ct);
                    }
                }
                catch (ObjectDisposedException) { }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested)
                    {
                        Status = "error: " + ex.Message;
                        _log($"forwarder: accept {_e.LocalPort}: {ex.Message}");
                    }
                }
            }

            private async Task HandleAsync(TcpClient client, CancellationToken ct)
            {
                using (client)
                {
                    try
                    {
                        using (var upstream = await Socks5.ConnectAsync(_socksPort, _e.TargetHost, _e.TargetPort, ct))
                        {
                            var s = upstream.GetStream();
                            var local = client.GetStream();
                            var up = local.CopyToAsync(s, ct);
                            var down = s.CopyToAsync(local, ct);
                            await Task.WhenAny(up, down);
                        }
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException))
                    {
                        _log($"forwarder: {_e.LocalPort} conn: {ex.Message}");
                    }
                }
            }

            public void Dispose()
            {
                try { _cts.Cancel(); } catch { }
                try { _tcp?.Stop(); } catch { }
                try { _cts.Dispose(); } catch { }
            }
        }
    }
}
