// Usage: smoke <tailscaled LocalAPI socket>
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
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
        Forwards();
        Qr();
        await Api(args[0]);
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

    static void Forwards()
    {
        string config = Path.GetTempFileName();
        File.Delete(config);
        new Forwarder(1055, config, null).Add(new ForwardEntry { LocalPort = 8096, TargetHost = "jellyfin", TargetPort = 80 });
        var e = new Forwarder(1055, config, null).Entries;
        Check(e.Count == 1 && e[0].LocalPort == 8096 && e[0].TargetHost == "jellyfin" && e[0].TargetPort == 80,
            "forwards survive a restart");
        File.Delete(config);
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

        using (var c = new TcpClient())
        {
            await c.ConnectAsync(IPAddress.Loopback, 1055);
            Check(c.Connected, "SOCKS5 port is open");
        }
    }
}
