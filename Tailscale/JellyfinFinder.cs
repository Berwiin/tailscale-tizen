using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Tailscale
{
    // Looks for Jellyfin servers on the tailnet, so nobody has to type an address
    // with a TV remote.
    static class JellyfinFinder
    {
        // Jellyfin's own default, and the port TrueNAS gives its Jellyfin app.
        private static readonly int[] Ports = { 8096, 30013 };

        public static async Task<List<ForwardEntry>> Find(JsonNode status, int socksPort)
        {
            var hosts = new List<string>();
            if (status["Peer"] is JsonObject peers)
                foreach (var kv in peers)
                {
                    if (kv.Value?["Online"]?.GetValue<bool>() != true) continue;
                    if (!(kv.Value["TailscaleIPs"] is JsonArray ips)) continue;
                    foreach (var ip in ips)
                    {
                        string s = ip?.GetValue<string>();
                        if (s != null && !s.Contains(":")) { hosts.Add(s); break; }
                    }
                }
            // A tailnet service or DNS entry may answer to this name without being a peer.
            hosts.Add("jellyfin");

            var probes = new List<Task<ForwardEntry>>();
            foreach (string h in hosts)
                foreach (int p in Ports)
                    probes.Add(Probe(h, p, socksPort));

            var found = new List<ForwardEntry>();
            foreach (var e in await Task.WhenAll(probes))
                if (e != null && !(e.TargetHost == "jellyfin" && found.Count > 0)) found.Add(e);
            return found;
        }

        // The server at host:port as a forward target, or null if it isn't Jellyfin.
        public static async Task<ForwardEntry> Probe(string host, int port, int socksPort)
        {
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            {
                try
                {
                    using (var c = await Socks5.ConnectAsync(socksPort, host, port, cts.Token))
                    using (cts.Token.Register(c.Dispose))
                    {
                        var s = c.GetStream();
                        byte[] req = Encoding.ASCII.GetBytes("GET /System/Info/Public HTTP/1.0\r\nHost: " + host + ":" + port + "\r\nConnection: close\r\n\r\n");
                        await s.WriteAsync(req, 0, req.Length, cts.Token);
                        var body = new MemoryStream();
                        var buf = new byte[4096];
                        int n;
                        while (body.Length < 65536 && (n = await s.ReadAsync(buf, 0, buf.Length, cts.Token)) > 0)
                            body.Write(buf, 0, n);
                        string text = Encoding.UTF8.GetString(body.ToArray());
                        return text.Contains("\"ProductName\":\"Jellyfin")
                            ? new ForwardEntry { TargetHost = host, TargetPort = port }
                            : null;
                    }
                }
                catch { return null; } // closed port, timeout, not HTTP
            }
        }
    }
}
