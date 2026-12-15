// sw-mcp.exe serve-http: the same tools as the stdio server, for MCP clients on other machines, over MCP's
// streamable HTTP transport (2026-12-12).
// - Listens on 0.0.0.0:8766 (--port, --bind), path /mcp. The firewall rule "sw-mcp 8766" (install-http.ps1 prints it) lets in only
//   the client addresses named at install; a VM host can forward a port of its own to the VM for clients beyond it.
// - Every request needs "Authorization: Bearer <key>". The key is SWMCP_HTTP_KEY, or the first line of
//   %LOCALAPPDATA%\sw-mcp\http.key; with no key of at least 32 characters the server does not start (exit 4).
// - A request that carries an Origin header is refused (403): MCP clients do not send one, browsers do (DNS rebinding).
// - POST carries one JSON-RPC message or a batch. Notifications get 202. A batch with a tools/call is answered as an event stream
//   when the client accepts one, with a comment line every 15 s: a SOLIDWORKS script can run for minutes, and clients give up on
//   a response whose headers or body go quiet for 5 minutes. GET (a server-to-client stream) is 405: this server sends nothing
//   unasked. No session id is issued: the server keeps no state between requests, so a restart (a new build) strands no client.
// - Program.CallTool takes the driver lock for every call that reaches SOLIDWORKS, so this server and any stdio server on the
//   same VM never drive SOLIDWORKS at the same time (Driver.cs); a second client gets BUSY with the holder's name.
// - When build.ps1 puts a new sw-mcp.exe in place (it renames the running copy aside), the server exits with code 3 as soon as no
//   call is running, and start-http.ps1 starts the new build.
// Built with the in-box .NET Framework compiler (C# 5).
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace SwMcp
{
    static class HttpServer
    {
        public const int DefaultPort = 8766;
        const string McpPath = "/mcp";
        const int MaxHeader = 64 * 1024, MaxBody = 32 * 1024 * 1024, HeartbeatMs = 15000;
        public const int ExitNewBuild = 3, ExitNoKey = 4, ExitNoPort = 5;
        public static readonly string KeyPath = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp", "http.key");

        static string key;
        static int running; // requests being answered now
        static volatile bool stopping;
        static int exitCode;
        static TcpListener listener;

        class Request
        {
            public string Method, Path;
            public Dictionary<string, string> H = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public byte[] Body;
        }

        // The key, or null with the reason.
        public static string ReadKey(out string why)
        {
            why = null;
            string k = System.Environment.GetEnvironmentVariable("SWMCP_HTTP_KEY");
            string from = "SWMCP_HTTP_KEY";
            if (string.IsNullOrEmpty(k))
            {
                from = KeyPath;
                try { if (File.Exists(KeyPath)) { string[] lines = File.ReadAllLines(KeyPath); k = lines.Length > 0 ? lines[0].Trim() : ""; } }
                catch (Exception e) { why = "serve-http: cannot read " + KeyPath + ": " + e.Message; return null; }
            }
            if (string.IsNullOrEmpty(k)) { why = "serve-http needs a key: put one line of at least 32 characters in " + KeyPath + " (or set SWMCP_HTTP_KEY). Nothing was started."; return null; }
            if (k.Length < 32) { why = "serve-http: the key in " + from + " is " + k.Length + " characters; it needs at least 32. Nothing was started."; return null; }
            return k;
        }

        public static int Run(List<Tool> tools, string[] args, string hostLine)
        {
            int port = DefaultPort; IPAddress bind = IPAddress.Any;
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--port" && i + 1 < args.Length)
                {
                    if (!int.TryParse(args[++i], out port) || port < 1 || port > 65535) { Console.Error.WriteLine("serve-http: --port takes a number from 1 to 65535"); return 2; }
                }
                else if (args[i] == "--bind" && i + 1 < args.Length)
                {
                    if (!IPAddress.TryParse(args[++i], out bind)) { Console.Error.WriteLine("serve-http: --bind takes an IP address"); return 2; }
                }
                else { Console.Error.WriteLine("serve-http takes --port <n> and --bind <address>; not: " + args[i]); return 2; }
            }
            string why; key = ReadKey(out why);
            if (key == null) { Console.Error.WriteLine(why); Program.Log(why); return ExitNoKey; }
            listener = new TcpListener(bind, port);
            try { listener.Start(); }
            catch (SocketException e) { string m = "serve-http: cannot listen on " + bind + ":" + port + ": " + e.Message; Console.Error.WriteLine(m); Program.Log(m); return ExitNoPort; }
            string start = "serve-http v" + Program.Version + " on " + bind + ":" + port + McpPath;
            Console.WriteLine(start); Program.Log(start); Program.Log(hostLine);

            string exe = System.Reflection.Assembly.GetEntryAssembly().Location;
            DateTime stamp = SafeStamp(exe);
            Thread watch = new Thread(delegate() { WatchBuild(exe, stamp); });
            watch.IsBackground = true; watch.Name = "new-build watch"; watch.Start();

            while (!stopping)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (SocketException) { if (stopping) break; continue; }
                catch (ObjectDisposedException) { break; }
                catch (InvalidOperationException) { break; }
                TcpClient cc = c;
                Thread t = new Thread(delegate() { Serve(tools, cc); });
                t.IsBackground = true; t.Name = "http"; t.Start();
            }
            Program.Log("serve-http stopped" + (exitCode == ExitNewBuild ? ": a new sw-mcp.exe is in place, start-http.ps1 starts it" : ""));
            Sw.Shutdown(5000);
            return exitCode;
        }

        static DateTime SafeStamp(string f) { try { return File.Exists(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue; } catch { return DateTime.MinValue; } }

        // Exit (code 3) once a different sw-mcp.exe sits at our path and nothing is running: no request, no driver lock held by a late
        // SOLIDWORKS call of ours.
        static void WatchBuild(string exe, DateTime stamp)
        {
            while (!stopping)
            {
                Thread.Sleep(10000);
                DateTime now = SafeStamp(exe);
                if (now == DateTime.MinValue || now == stamp) continue;
                if (Thread.VolatileRead(ref running) > 0 || Driver.Held) continue;
                exitCode = ExitNewBuild; stopping = true;
                try { listener.Stop(); } catch { }
                return;
            }
        }

        static void Serve(List<Tool> tools, TcpClient c)
        {
            string peer = "?";
            Interlocked.Increment(ref running);
            try
            {
                try { peer = ((IPEndPoint)c.Client.RemoteEndPoint).Address.ToString(); } catch { }
                c.NoDelay = true; c.ReceiveTimeout = 30000; c.SendTimeout = 30000;
                NetworkStream ns = c.GetStream();
                Request q = ReadRequest(ns);
                if (q == null) return;
                Answer(tools, q, ns, peer);
            }
            catch (Exception e) { Program.Log("http " + peer + ": " + e.GetType().Name + ": " + e.Message); }
            finally
            {
                try { c.Close(); } catch { }
                Interlocked.Decrement(ref running);
            }
        }

        static void Answer(List<Tool> tools, Request q, Stream s, string peer)
        {
            if (q.Path != McpPath) { Text(s, 404, "Not Found", "sw-mcp answers MCP at " + McpPath + "\n", null); return; }
            if (q.H.ContainsKey("Origin")) { Text(s, 403, "Forbidden", "requests from a browser page (an Origin header) are refused\n", null); Program.Log("http " + peer + ": refused, Origin " + q.H["Origin"]); return; }
            if (!Authorized(q)) { Text(s, 401, "Unauthorized", "a bearer key is required\n", "WWW-Authenticate: Bearer realm=\"sw-mcp\"\r\n"); Program.Log("http " + peer + ": 401 " + q.Method); return; }
            if (q.Method == "GET") { Text(s, 405, "Method Not Allowed", "this server sends nothing unasked; POST to " + McpPath + "\n", "Allow: POST, DELETE\r\n"); return; }
            if (q.Method == "DELETE") { Text(s, 200, "OK", "", null); return; } // no sessions to end
            if (q.Method != "POST") { Text(s, 405, "Method Not Allowed", "", "Allow: POST, DELETE\r\n"); return; }

            object parsed;
            try { parsed = Program.NewJ().DeserializeObject(new UTF8Encoding(false).GetString(q.Body)); }
            catch (Exception e) { Json(s, 400, "Bad Request", Program.Err(null, -32700, "parse error: " + e.Message), null); return; }
            bool batch = parsed is object[];
            List<Dictionary<string, object>> msgs = new List<Dictionary<string, object>>();
            if (batch) { foreach (object o in (object[])parsed) { Dictionary<string, object> m = o as Dictionary<string, object>; if (m != null) msgs.Add(m); } }
            else { Dictionary<string, object> m = parsed as Dictionary<string, object>; if (m != null) msgs.Add(m); }
            if (msgs.Count == 0) { Json(s, 400, "Bad Request", Program.Err(null, -32600, "expected a JSON-RPC message or a batch of them"), null); return; }

            bool call = false, request = false;
            foreach (Dictionary<string, object> m in msgs)
            {
                string method = A.S(m, "method", ""); object id; m.TryGetValue("id", out id);
                if (method == "tools/call") call = true;
                if (method.Length > 0 && id != null) request = true;
            }
            string extra = null;
            if (!request) { Text(s, 202, "Accepted", "", null); return; } // notifications and responses only

            string client = "http " + peer;
            string accept; q.H.TryGetValue("Accept", out accept);
            bool stream = call && accept != null && accept.IndexOf("text/event-stream", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!stream)
            {
                List<object> outs = Replies(tools, msgs, client);
                Json(s, 200, "OK", batch ? (object)outs : (outs.Count > 0 ? outs[0] : null), extra);
                return;
            }

            // Event stream: headers now, a comment every 15 s, the replies when the call ends. Connection: close ends the body.
            byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\nConnection: close\r\n" + (extra ?? "") + "\r\n");
            object wlock = new object(); bool gone = false;
            lock (wlock) { s.Write(head, 0, head.Length); s.Flush(); }
            ManualResetEvent done = new ManualResetEvent(false);
            Thread beat = new Thread(delegate()
            {
                byte[] ping = Encoding.ASCII.GetBytes(": sw-mcp is still working\n\n");
                while (!done.WaitOne(HeartbeatMs))
                {
                    lock (wlock)
                    {
                        if (gone) return;
                        try { s.Write(ping, 0, ping.Length); s.Flush(); }
                        catch (Exception e) { gone = true; Program.Log(client + ": the client left during the call (" + e.Message + "); the call runs on"); return; }
                    }
                }
            });
            beat.IsBackground = true; beat.Name = "http heartbeat"; beat.Start();
            List<object> replies;
            try { replies = Replies(tools, msgs, client); }
            finally { done.Set(); }
            lock (wlock)
            {
                if (gone) return;
                foreach (object r in replies)
                {
                    byte[] ev = new UTF8Encoding(false).GetBytes("event: message\ndata: " + Program.NewJ().Serialize(r) + "\n\n");
                    s.Write(ev, 0, ev.Length);
                }
                s.Flush();
            }
        }

        static List<object> Replies(List<Tool> tools, List<Dictionary<string, object>> msgs, string client)
        {
            List<object> outs = new List<object>();
            foreach (Dictionary<string, object> m in msgs)
            {
                object r = Program.Respond(tools, m, client);
                if (r != null) outs.Add(r);
            }
            return outs;
        }

        static bool Authorized(Request q)
        {
            string h; if (!q.H.TryGetValue("Authorization", out h)) return false;
            const string pre = "Bearer ";
            if (!h.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) return false;
            string given = h.Substring(pre.Length).Trim();
            // Constant-time compare over the longer length.
            int n = Math.Max(given.Length, key.Length), diff = given.Length ^ key.Length;
            for (int i = 0; i < n; i++) diff |= (i < given.Length ? given[i] : 0) ^ (i < key.Length ? key[i] : 0);
            return diff == 0;
        }

        // ---- HTTP/1.1, one request per connection
        static Request ReadRequest(Stream s)
        {
            MemoryStream head = new MemoryStream(); byte[] buf = new byte[8192]; int end = -1, scanned = 0;
            while (end < 0)
            {
                int n = s.Read(buf, 0, buf.Length);
                if (n <= 0) return null;
                head.Write(buf, 0, n);
                byte[] h = head.GetBuffer(); int len = (int)head.Length;
                for (int i = Math.Max(0, scanned - 3); i + 3 < len; i++)
                    if (h[i] == 13 && h[i + 1] == 10 && h[i + 2] == 13 && h[i + 3] == 10) { end = i; break; }
                scanned = len;
                if (end < 0 && len > MaxHeader) throw new InvalidDataException("request header over " + MaxHeader + " bytes");
            }
            byte[] all = head.ToArray();
            string text = Encoding.ASCII.GetString(all, 0, end);
            byte[] rest = new byte[all.Length - end - 4]; Array.Copy(all, end + 4, rest, 0, rest.Length);
            string[] lines = text.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            string[] first = lines[0].Split(' ');
            if (first.Length < 3) throw new InvalidDataException("bad request line");
            Request q = new Request(); q.Method = first[0].ToUpperInvariant(); q.Path = first[1];
            int qm = q.Path.IndexOf('?'); if (qm >= 0) q.Path = q.Path.Substring(0, qm);
            for (int i = 1; i < lines.Length; i++) { int c = lines[i].IndexOf(':'); if (c > 0) q.H[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim(); }
            string expect;
            if (q.H.TryGetValue("Expect", out expect) && expect.Equals("100-continue", StringComparison.OrdinalIgnoreCase))
            {
                byte[] cont = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); s.Write(cont, 0, cont.Length); s.Flush();
            }
            Prefixed r = new Prefixed(rest, s);
            string te, cl;
            if (q.H.TryGetValue("Transfer-Encoding", out te) && te.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0) q.Body = Chunked(r);
            else if (q.H.TryGetValue("Content-Length", out cl))
            {
                long n;
                if (!long.TryParse(cl, out n) || n < 0) throw new InvalidDataException("bad Content-Length");
                if (n > MaxBody) throw new InvalidDataException("body over " + MaxBody + " bytes");
                q.Body = r.Exactly((int)n);
            }
            else q.Body = new byte[0];
            return q;
        }

        static byte[] Chunked(Prefixed r)
        {
            MemoryStream body = new MemoryStream();
            while (true)
            {
                string line = r.Line(); int semi = line.IndexOf(';'); if (semi >= 0) line = line.Substring(0, semi);
                int size;
                if (!int.TryParse(line.Trim(), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out size) || size < 0)
                    throw new InvalidDataException("bad chunk size");
                if (size == 0) { while (r.Line().Length > 0) { } break; }
                if (body.Length + size > MaxBody) throw new InvalidDataException("body over " + MaxBody + " bytes");
                byte[] part = r.Exactly(size); body.Write(part, 0, part.Length);
                r.Line(); // the CRLF after the chunk
            }
            return body.ToArray();
        }

        // Bytes already read past the header first, then the socket.
        class Prefixed
        {
            byte[] pre; int pos; Stream s;
            public Prefixed(byte[] p, Stream st) { pre = p; s = st; }
            public int Byte()
            {
                if (pos < pre.Length) return pre[pos++];
                return s.ReadByte();
            }
            public byte[] Exactly(int n)
            {
                byte[] b = new byte[n]; int got = 0;
                while (got < n && pos < pre.Length) b[got++] = pre[pos++];
                while (got < n) { int k = s.Read(b, got, n - got); if (k <= 0) throw new EndOfStreamException("the client closed the request body early"); got += k; }
                return b;
            }
            public string Line()
            {
                StringBuilder sb = new StringBuilder();
                while (true)
                {
                    int b = Byte(); if (b < 0) throw new EndOfStreamException("the client closed the connection");
                    if (b == 10) break;
                    if (b != 13) sb.Append((char)b);
                    if (sb.Length > 8192) throw new InvalidDataException("line too long");
                }
                return sb.ToString();
            }
        }

        static void Text(Stream s, int code, string reason, string body, string extra)
        {
            Write(s, code, reason, body.Length > 0 ? "text/plain; charset=utf-8" : null, new UTF8Encoding(false).GetBytes(body), extra);
        }
        static void Json(Stream s, int code, string reason, object o, string extra)
        {
            Write(s, code, reason, "application/json", new UTF8Encoding(false).GetBytes(Program.NewJ().Serialize(o)), extra);
        }
        static void Write(Stream s, int code, string reason, string type, byte[] body, string extra)
        {
            StringBuilder h = new StringBuilder();
            h.Append("HTTP/1.1 ").Append(code).Append(' ').Append(reason).Append("\r\n");
            if (type != null) h.Append("Content-Type: ").Append(type).Append("\r\n");
            h.Append("Content-Length: ").Append(body.Length).Append("\r\nConnection: close\r\n");
            if (extra != null) h.Append(extra);
            h.Append("\r\n");
            byte[] hb = Encoding.ASCII.GetBytes(h.ToString());
            s.Write(hb, 0, hb.Length);
            if (body.Length > 0) s.Write(body, 0, body.Length);
            s.Flush();
        }
    }
}
