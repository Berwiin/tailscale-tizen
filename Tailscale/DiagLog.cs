using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Tailscale
{
    // Log shared by the UI and the service, kept in the app data dir so the reason
    // for a crash or a kill is still there on the next launch. Served on :8081.
    sealed class DiagLog
    {
        private const long MaxBytes = 512 * 1024;
        // Anyone on the LAN can read the page, so never show a usable login link.
        private static readonly Regex LoginUrl = new Regex(@"(https://login\.tailscale\.com/a/)\w+");

        private readonly string _path;
        private readonly string _tag;
        private readonly object _gate = new object();

        public DiagLog(string dataDir, string tag)
        {
            _path = Path.Combine(dataDir, "diag.log");
            _tag = tag;
        }

        public void Write(string s)
        {
            s = LoginUrl.Replace(s, "$1[hidden]");
            try { Tizen.Log.Info("Tailscale", s); } catch { }
            byte[] line = Encoding.UTF8.GetBytes(DateTime.UtcNow.ToString("MM-dd HH:mm:ss") + " " + _tag + " " + s + "\n");
            lock (_gate)
            {
                try
                {
                    var info = new FileInfo(_path);
                    if (info.Exists && info.Length > MaxBytes)
                    {
                        File.Delete(_path + ".old");
                        File.Move(_path, _path + ".old");
                    }
                    using (var f = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                        f.Write(line, 0, line.Length);
                }
                catch { }
            }
        }

        public Task Serve() => Task.Run(() =>
        {
            try
            {
                var l = new HttpListener();
                l.Prefixes.Add("http://+:8081/");
                l.Start();
                while (true)
                {
                    var ctx = l.GetContext();
                    try
                    {
                        ctx.Response.ContentType = "text/plain; charset=utf-8";
                        foreach (string p in new[] { _path + ".old", _path })
                            if (File.Exists(p))
                                using (var f = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                                    f.CopyTo(ctx.Response.OutputStream);
                        ctx.Response.Close();
                    }
                    catch { } // the browser went away
                }
            }
            catch (Exception ex) { Write("diag listener: " + ex.Message); }
        });
    }
}
