using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Tailscale
{
    static class Socks5
    {
        // Opens a connection to host:port through the SOCKS5 server on loopback.
        // Hostnames are passed on, so MagicDNS names resolve inside tailscaled.
        public static async Task<TcpClient> ConnectAsync(int socksPort, string host, int port, CancellationToken ct)
        {
            var client = new TcpClient();
            try
            {
                using (ct.Register(client.Dispose))
                {
                    await client.ConnectAsync(IPAddress.Loopback, socksPort);
                    var s = client.GetStream();

                    // Greeting: version 5, 1 method, no-auth.
                    await s.WriteAsync(new byte[] { 5, 1, 0 }, 0, 3, ct);
                    byte[] greet = await ReadAsync(s, 2, ct);
                    if (greet[1] != 0) throw new IOException("socks auth rejected");

                    byte type;
                    byte[] addr;
                    if (IPAddress.TryParse(host, out var ip))
                    {
                        type = (byte)(ip.AddressFamily == AddressFamily.InterNetwork ? 1 : 4);
                        addr = ip.GetAddressBytes();
                    }
                    else
                    {
                        byte[] name = Encoding.ASCII.GetBytes(host ?? "");
                        if (name.Length == 0 || name.Length > 255) throw new IOException("bad target host");
                        type = 3;
                        addr = new byte[name.Length + 1];
                        addr[0] = (byte)name.Length;
                        name.CopyTo(addr, 1);
                    }
                    var req = new byte[4 + addr.Length + 2];
                    req[0] = 5; req[1] = 1; req[3] = type;
                    addr.CopyTo(req, 4);
                    req[req.Length - 2] = (byte)(port >> 8);
                    req[req.Length - 1] = (byte)(port & 0xff);
                    await s.WriteAsync(req, 0, req.Length, ct);

                    // Reply: VER REP RSV ATYP BND.ADDR BND.PORT.
                    byte[] head = await ReadAsync(s, 4, ct);
                    if (head[1] != 0) throw new IOException("socks connect failed, code " + head[1]);
                    int len = head[3] == 1 ? 4 : head[3] == 4 ? 16 : (await ReadAsync(s, 1, ct))[0];
                    await ReadAsync(s, len + 2, ct); // bound address, unused
                }
                return client;
            }
            catch { client.Dispose(); throw; }
        }

        private static async Task<byte[]> ReadAsync(NetworkStream s, int count, CancellationToken ct)
        {
            var buf = new byte[count];
            for (int off = 0; off < count;)
            {
                int n = await s.ReadAsync(buf, off, count - off, ct);
                if (n == 0) throw new IOException("unexpected EOF from socks");
                off += n;
            }
            return buf;
        }
    }
}
