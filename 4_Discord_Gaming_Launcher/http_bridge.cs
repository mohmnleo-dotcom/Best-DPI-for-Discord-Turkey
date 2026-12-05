using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HttpBridge
{
    class Program
    {
        const string SOCKS_HOST = "127.0.0.1";
        const int SOCKS_PORT = 1080;
        const int LISTEN_PORT = 8080;

        static readonly byte[] HEADER_END = Encoding.ASCII.GetBytes("\r\n\r\n");

        static readonly string[] BYPASSED_SUFFIXES = new string[]
        {
            "discord.com",
            "discordapp.com",
            "discordapp.net",
            "discord.gg",
            "discord.media",
            "discord.co",
            "discord.new",
            "discord.gift",
            "discordstatus.com",
            "discordcdn.com",
            "dis.gd",
            "pythonanywhere.com"
        };

        static readonly byte[] PAC_BODY = Encoding.ASCII.GetBytes(
            "function FindProxyForURL(url, host) {\n" +
            "    host = (host || '').toLowerCase();\n" +
            "    if (dnsDomainIs(host, 'discord.com') ||\n" +
            "        dnsDomainIs(host, 'discordapp.com') ||\n" +
            "        dnsDomainIs(host, 'discordapp.net') ||\n" +
            "        dnsDomainIs(host, 'discord.gg') ||\n" +
            "        dnsDomainIs(host, 'discord.media') ||\n" +
            "        dnsDomainIs(host, 'discord.co') ||\n" +
            "        dnsDomainIs(host, 'discord.new') ||\n" +
            "        dnsDomainIs(host, 'discord.gift') ||\n" +
            "        dnsDomainIs(host, 'discordstatus.com') ||\n" +
            "        dnsDomainIs(host, 'discordcdn.com') ||\n" +
            "        dnsDomainIs(host, 'pythonanywhere.com') ||\n" +
            "        host === 'dis.gd' || dnsDomainIs(host, '.dis.gd')) {\n" +
            "        return 'PROXY 127.0.0.1:8080; DIRECT';\n" +
            "    }\n" +
            "    return 'DIRECT';\n" +
            "}\n"
        );

        static void Main(string[] args)
        {
            TcpListener listener = null;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, LISTEN_PORT);
                listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                listener.Start(128);
                Console.WriteLine("HTTP Bridge running on 127.0.0.1:" + LISTEN_PORT);

                while (true)
                {
                    try
                    {
                        TcpClient client = listener.AcceptTcpClient();
                        ThreadPool.QueueUserWorkItem(HandleClient, client);
                    }
                    catch
                    {
                        Thread.Sleep(50);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Listener error: " + ex.Message);
            }
            finally
            {
                if (listener != null)
                {
                    try { listener.Stop(); } catch { }
                }
            }
        }

        static bool IsBypassedHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            string h = host.Trim().ToLowerInvariant();
            if (h.StartsWith("["))
            {
                int endBracket = h.IndexOf(']');
                if (endBracket > 0) h = h.Substring(1, endBracket - 1);
            }
            else
            {
                int colon = h.IndexOf(':');
                if (colon > 0) h = h.Substring(0, colon);
            }
            h = h.TrimEnd('.');

            for (int i = 0; i < BYPASSED_SUFFIXES.Length; i++)
            {
                string suffix = BYPASSED_SUFFIXES[i];
                if (h == suffix || h.EndsWith("." + suffix, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        static void ParseHostPort(string raw, int defaultPort, out string host, out int port)
        {
            host = raw.Trim();
            port = defaultPort;

            if (host.StartsWith("["))
            {
                int closeIdx = host.IndexOf(']');
                if (closeIdx > 0)
                {
                    string h = host.Substring(1, closeIdx - 1);
                    if (closeIdx + 1 < host.Length && host[closeIdx + 1] == ':')
                    {
                        int parsed;
                        if (int.TryParse(host.Substring(closeIdx + 2), out parsed) && parsed > 0 && parsed <= 65535)
                            port = parsed;
                    }
                    host = h;
                    return;
                }
            }

            int colon = host.LastIndexOf(':');
            if (colon > 0)
            {
                int parsed;
                if (int.TryParse(host.Substring(colon + 1), out parsed) && parsed > 0 && parsed <= 65535)
                {
                    port = parsed;
                    host = host.Substring(0, colon);
                }
            }
        }

        static void HandleClient(object state)
        {
            TcpClient client = (TcpClient)state;
            TcpClient remote = null;
            try
            {
                client.NoDelay = true;
                client.ReceiveTimeout = 10000;
                client.SendTimeout = 10000;

                NetworkStream clientStream = client.GetStream();
                byte[] buffer = new byte[16384];
                int totalRead = 0;

                while (totalRead < buffer.Length)
                {
                    int toRead = Math.Min(1024, buffer.Length - totalRead);
                    int r = clientStream.Read(buffer, totalRead, toRead);
                    if (r <= 0) break;
                    totalRead += r;
                    if (IndexOfBytes(buffer, totalRead, HEADER_END) >= 0)
                        break;
                }

                if (totalRead == 0)
                {
                    return;
                }

                client.ReceiveTimeout = 0;
                client.SendTimeout = 0;

                string headerText = Encoding.GetEncoding("iso-8859-1").GetString(buffer, 0, totalRead);
                string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                if (lines.Length == 0)
                {
                    return;
                }

                string[] firstParts = lines[0].Split(' ');
                if (firstParts.Length < 2)
                {
                    return;
                }

                string method = firstParts[0].ToUpperInvariant();
                string target = firstParts[1];

                if (method == "GET" && (target.EndsWith("/health", StringComparison.OrdinalIgnoreCase) || target == "/health"))
                {
                    byte[] body = Encoding.ASCII.GetBytes("OK");
                    string hdr = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 2\r\nConnection: close\r\n\r\n";
                    byte[] hdrBytes = Encoding.ASCII.GetBytes(hdr);
                    clientStream.Write(hdrBytes, 0, hdrBytes.Length);
                    clientStream.Write(body, 0, body.Length);
                    clientStream.Flush();
                    return;
                }

                if (method == "GET" && (target.Contains("proxy.pac") || target.EndsWith("/pac") || target == "/"))
                {
                    string pacHeader = "HTTP/1.1 200 OK\r\n" +
                                       "Content-Type: application/x-ns-proxy-autoconfig\r\n" +
                                       "Content-Length: " + PAC_BODY.Length + "\r\n" +
                                       "Connection: close\r\n\r\n";
                    byte[] hdrBytes = Encoding.ASCII.GetBytes(pacHeader);
                    clientStream.Write(hdrBytes, 0, hdrBytes.Length);
                    clientStream.Write(PAC_BODY, 0, PAC_BODY.Length);
                    clientStream.Flush();
                    return;
                }

                if (method == "CONNECT")
                {
                    string host;
                    int port;
                    ParseHostPort(target, 443, out host, out port);

                    // Route Discord & PythonAnywhere via ciadpi SOCKS5; pass CRL/game/other traffic directly
                    remote = IsBypassedHost(host) ? Socks5Connect(host, port) : DirectConnect(host, port);
                    if (remote != null)
                    {
                        byte[] ok = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                        clientStream.Write(ok, 0, ok.Length);
                        clientStream.Flush();

                        NetworkStream remoteStream = remote.GetStream();
                        Relay(client, remote, clientStream, remoteStream);
                    }
                    else
                    {
                        byte[] err = Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\n\r\n");
                        clientStream.Write(err, 0, err.Length);
                        clientStream.Flush();
                    }
                }
                else
                {
                    string host = "";
                    int port = 80;
                    byte[] newReq = null;

                    Match m = Regex.Match(target, @"^http://([^/:]+)(?::(\d+))?(.*)$", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        host = m.Groups[1].Value;
                        int p;
                        if (m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out p) && p > 0 && p <= 65535) port = p;
                        string path = string.IsNullOrEmpty(m.Groups[3].Value) ? "/" : m.Groups[3].Value;
                        string newFirstLine = method + " " + path + " HTTP/1.1\r\n";
                        byte[] newFirstBytes = Encoding.ASCII.GetBytes(newFirstLine);

                        int origFirstLineLen = Encoding.GetEncoding("iso-8859-1").GetByteCount(lines[0] + "\r\n");
                        int restLen = totalRead - origFirstLineLen;
                        if (restLen < 0) restLen = 0;
                        newReq = new byte[newFirstBytes.Length + restLen];
                        Buffer.BlockCopy(newFirstBytes, 0, newReq, 0, newFirstBytes.Length);
                        if (restLen > 0)
                        {
                            Buffer.BlockCopy(buffer, origFirstLineLen, newReq, newFirstBytes.Length, restLen);
                        }
                    }
                    else
                    {
                        for (int i = 1; i < lines.Length; i++)
                        {
                            if (lines[i].StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
                            {
                                string val = lines[i].Substring(5).Trim();
                                ParseHostPort(val, 80, out host, out port);
                                break;
                            }
                        }
                        newReq = new byte[totalRead];
                        Buffer.BlockCopy(buffer, 0, newReq, 0, totalRead);
                    }

                    if (string.IsNullOrEmpty(host))
                    {
                        byte[] bad = Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nConnection: close\r\n\r\n");
                        clientStream.Write(bad, 0, bad.Length);
                        return;
                    }

                    // Prevent loopback proxy recursion
                    if ((host == "127.0.0.1" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) && port == LISTEN_PORT)
                    {
                        byte[] bad = Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nConnection: close\r\n\r\n");
                        clientStream.Write(bad, 0, bad.Length);
                        return;
                    }

                    remote = IsBypassedHost(host) ? Socks5Connect(host, port) : DirectConnect(host, port);
                    if (remote != null)
                    {
                        NetworkStream remoteStream = remote.GetStream();
                        remoteStream.Write(newReq, 0, newReq.Length);
                        remoteStream.Flush();
                        Relay(client, remote, clientStream, remoteStream);
                    }
                    else
                    {
                        byte[] err = Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\n\r\n");
                        clientStream.Write(err, 0, err.Length);
                        clientStream.Flush();
                    }
                }
            }
            catch
            {
            }
            finally
            {
                try { if (remote != null) remote.Close(); } catch { }
                try { if (client != null) client.Close(); } catch { }
            }
        }

        static int IndexOfBytes(byte[] source, int length, byte[] pattern)
        {
            for (int i = 0; i <= length - pattern.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < pattern.Length; j++)
                {
                    if (source[i + j] != pattern[j])
                    {
                        match = false;
                        break;
                    }
                }
                if (match) return i;
            }
            return -1;
        }

        static TcpClient DirectConnect(string destHost, int destPort)
        {
            TcpClient direct = null;
            try
            {
                direct = new TcpClient();
                direct.NoDelay = true;
                direct.ReceiveTimeout = 10000;
                direct.SendTimeout = 10000;
                direct.Connect(destHost, destPort);
                direct.ReceiveTimeout = 0;
                direct.SendTimeout = 0;
                return direct;
            }
            catch
            {
                if (direct != null) try { direct.Close(); } catch { }
                return null;
            }
        }

        static TcpClient Socks5Connect(string destHost, int destPort)
        {
            TcpClient socks = null;
            try
            {
                byte[] hostBytes = Encoding.ASCII.GetBytes(destHost);
                if (hostBytes.Length == 0 || hostBytes.Length > 255)
                {
                    return null;
                }

                socks = new TcpClient();
                socks.NoDelay = true;
                socks.ReceiveTimeout = 10000;
                socks.SendTimeout = 10000;
                socks.Connect(SOCKS_HOST, SOCKS_PORT);
                NetworkStream stream = socks.GetStream();

                byte[] greet = new byte[] { 0x05, 0x01, 0x00 };
                stream.Write(greet, 0, greet.Length);

                byte[] resp = new byte[2];
                int read = ReadExact(stream, resp, 2);
                if (read != 2 || resp[0] != 0x05 || resp[1] != 0x00)
                {
                    socks.Close();
                    return null;
                }

                byte[] req = new byte[4 + 1 + hostBytes.Length + 2];
                req[0] = 0x05;
                req[1] = 0x01;
                req[2] = 0x00;
                req[3] = 0x03;
                req[4] = (byte)hostBytes.Length;
                Buffer.BlockCopy(hostBytes, 0, req, 5, hostBytes.Length);
                req[5 + hostBytes.Length] = (byte)((destPort >> 8) & 0xFF);
                req[6 + hostBytes.Length] = (byte)(destPort & 0xFF);

                stream.Write(req, 0, req.Length);

                byte[] replyHdr = new byte[4];
                read = ReadExact(stream, replyHdr, 4);
                if (read != 4 || replyHdr[0] != 0x05 || replyHdr[1] != 0x00)
                {
                    socks.Close();
                    return null;
                }

                byte atyp = replyHdr[3];
                if (atyp == 0x01)
                {
                    byte[] addr = new byte[6];
                    if (ReadExact(stream, addr, 6) != 6) { socks.Close(); return null; }
                }
                else if (atyp == 0x03)
                {
                    int len = stream.ReadByte();
                    if (len < 0) { socks.Close(); return null; }
                    byte[] addr = new byte[len + 2];
                    if (ReadExact(stream, addr, len + 2) != len + 2) { socks.Close(); return null; }
                }
                else if (atyp == 0x04)
                {
                    byte[] addr = new byte[18];
                    if (ReadExact(stream, addr, 18) != 18) { socks.Close(); return null; }
                }
                else
                {
                    socks.Close();
                    return null;
                }

                socks.ReceiveTimeout = 0;
                socks.SendTimeout = 0;
                return socks;
            }
            catch
            {
                if (socks != null) try { socks.Close(); } catch { }
                return null;
            }
        }

        static int ReadExact(NetworkStream s, byte[] buf, int count)
        {
            int total = 0;
            while (total < count)
            {
                int r = s.Read(buf, total, count - total);
                if (r <= 0) break;
                total += r;
            }
            return total;
        }

        static void Relay(TcpClient client, TcpClient remote, NetworkStream clientStream, NetworkStream remoteStream)
        {
            using (ManualResetEvent done = new ManualResetEvent(false))
            {
                int completed = 0;

                Action<TcpClient, NetworkStream, TcpClient, NetworkStream> pipe = (srcClient, src, dstClient, dst) =>
                {
                    byte[] buf = new byte[16384];
                    try
                    {
                        while (true)
                        {
                            int r = src.Read(buf, 0, buf.Length);
                            if (r <= 0) break;
                            dst.Write(buf, 0, r);
                        }
                        try { dstClient.Client.Shutdown(SocketShutdown.Send); } catch { }
                    }
                    catch
                    {
                        try { srcClient.Close(); } catch { }
                        try { dstClient.Close(); } catch { }
                    }
                    finally
                    {
                        if (Interlocked.Increment(ref completed) >= 2)
                        {
                            try { done.Set(); } catch { }
                        }
                    }
                };

                ThreadPool.QueueUserWorkItem(o => pipe(client, clientStream, remote, remoteStream));
                ThreadPool.QueueUserWorkItem(o => pipe(remote, remoteStream, client, clientStream));

                done.WaitOne();
            }
        }
    }
}
