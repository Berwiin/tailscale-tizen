// Usage: smoke <tailscaled binary>
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using QRCoder;
using Tailscale;

static class Smoke
{
    static int _failed;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
        if (!ok) _failed++;
    }

    static async Task<int> Main(string[] args)
    {
        Json();
        Qr();

        string dir = Path.Combine(Path.GetTempPath(), "ts-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var engine = new Engine(dir, new[] { "/nonexistent", args[0] }, Console.WriteLine);
        _ = Task.Run(engine.Run);
        Check(await Until(() => Engine.SocketAccepts(dir), 60), "engine brings tailscaled up");

        await Api(Engine.SocketPath(dir));
        await Forwards(dir);

        foreach (var p in Tailscaled(dir)) p.Kill();
        await Task.Delay(500);
        Check(await Until(() => Engine.SocketAccepts(dir), 60), "engine restarts a killed tailscaled");
        foreach (var p in Tailscaled(dir)) p.Kill();
        Environment.Exit(_failed == 0 ? 0 : 1);
        return _failed == 0 ? 0 : 1;
    }

    static void Json()
    {
        const string text = "{\"a\":[1,-2.5e3,\"x\\n\\\"\",true,null,{}],\"big\":9007199254740993,\"e\":[]}";
        var n = JsonNode.Parse(text);
        Check(n.ToJsonString() == text, "JSON round trip");
        Check(n["big"].GetValue<long>() == 9007199254740993L, "int64 keeps precision");
        Check(JsonNode.Parse("\"\\u00e9\"").GetValue<string>() == "\u00e9", "unicode escape");

        int rejected = 0;
        var bad = new[] { "{", "[1,]", "{\"a\"}", "tru", "\"x", "1 2", "", "{\"a\":1,}" };
        foreach (string s in bad)
            try { JsonNode.Parse(s); } catch (FormatException) { rejected++; }
        Check(rejected == bad.Length, "malformed JSON rejected");
    }

    static async Task<bool> Until(Func<Task<bool>> ok, int seconds)
    {
        for (int i = 0; i < seconds * 2; i++)
        {
            if (await ok()) return true;
            await Task.Delay(500);
        }
        return false;
    }

    static Process[] Tailscaled(string dir) => Process.GetProcesses().Where(p =>
    {
        try { return File.ReadAllText("/proc/" + p.Id + "/cmdline").Contains("--statedir=" + dir); }
        catch { return false; }
    }).ToArray();

    // Finds a stand-in Jellyfin through tailscaled's SOCKS5 server, then reaches
    // it the way a TV app would, over a forward added while the listeners run.
    static async Task Forwards(string dir)
    {
        var web = new HttpListener();
        web.Prefixes.Add("http://127.0.0.1:30013/");
        web.Start();
        _ = Task.Run(() =>
        {
            while (true)
            {
                var c = web.GetContext();
                byte[] b = System.Text.Encoding.UTF8.GetBytes(c.Request.Url.AbsolutePath == "/System/Info/Public"
                    ? "{\"ServerName\":\"nas\",\"ProductName\":\"Jellyfin Server\"}" : new string('x', 300000));
                c.Response.OutputStream.Write(b, 0, b.Length);
                c.Response.Close();
            }
        });

        var status = JsonNode.Parse("{\"Peer\":{\"k1\":{\"Online\":true,\"TailscaleIPs\":[\"127.0.0.1\",\"::1\"]},\"k2\":{\"Online\":false,\"TailscaleIPs\":[\"127.0.0.1\"]}}}");
        var found = await JellyfinFinder.Find(status, Engine.SocksPort);
        Check(found.Count == 1 && found[0].TargetHost == "127.0.0.1" && found[0].TargetPort == 30013, "Jellyfin found: " + string.Join(",", found));

        string config = Path.Combine(dir, "test-forwards.json");
        var f = new Forwarder(Engine.SocksPort, config, null);
        f.Start();
        Forwarder.WriteConfig(config, new System.Collections.Generic.List<ForwardEntry>
            { new ForwardEntry { LocalPort = 18096, TargetHost = "127.0.0.1", TargetPort = 30013 } });
        f.ReloadIfChanged();
        Check(await Forwarder.IsListening(18096), "forward added at runtime listens");
        using (var http = new HttpClient())
            Check((await http.GetStringAsync("http://127.0.0.1:18096/big")).Length == 300000, "HTTP through the forward");
        Forwarder.WriteConfig(config, new System.Collections.Generic.List<ForwardEntry>());
        f.ReloadIfChanged();
        Check(!await Forwarder.IsListening(18096), "removed forward stops listening");
        Check(Forwarder.ReadConfig(config).Count == 0, "config is empty again");
    }

    static void Qr()
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode("https://login.tailscale.com/a/0123456789abcdef", QRCodeGenerator.ECCLevel.M);
        using var qr = new PngByteQRCode(data);
        byte[] png = qr.GetGraphic(20, new byte[] { 0x14, 0x14, 0x14 }, new byte[] { 0xFF, 0xFF, 0xFF }, true);
        Check(png.Length > 100 && png[1] == 'P' && png[2] == 'N' && png[3] == 'G', "login QR code: " + png.Length + " bytes");
    }

    static async Task Api(string socket)
    {
        var api = new LocalApi(socket);
        var status = await api.Status();
        Check(status["Version"] != null, "status: tailscaled " + status["Version"]?.GetValue<string>());

        var states = new ConcurrentQueue<int>();
        JsonNode prefs = null;
        _ = api.WatchIPNBus(7, n =>
        {
            if (n["State"] != null) states.Enqueue(n["State"].GetValue<int>());
            if (n["Prefs"] != null) prefs = n["Prefs"];
        });
        await api.Start();
        await api.EditPrefs(new JsonObject
        {
            ["Hostname"] = "tizen-tv",
            ["HostnameSet"] = true,
            ["AdvertiseRoutes"] = new JsonArray("0.0.0.0/0", "::/0"),
            ["AdvertiseRoutesSet"] = true,
        });
        for (int i = 0; i < 40 && (states.IsEmpty || prefs?["Hostname"]?.GetValue<string>() != "tizen-tv"); i++)
            await Task.Delay(250);

        Check(!states.IsEmpty, "bus delivers state: " + string.Join(",", states));
        Check(prefs?["Hostname"]?.GetValue<string>() == "tizen-tv", "bus delivers edited hostname");
        Check(prefs?["AdvertiseRoutes"] is JsonArray r && r.Count == 2, "bus delivers advertised routes");
    }
}
