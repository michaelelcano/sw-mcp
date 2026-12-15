// sw-mcp: a small MCP server (stdio, or HTTP with serve-http: src/Http.cs) that drives a running SOLIDWORKS session and reports
// measured results.
// Built with the in-box .NET Framework compiler (C# 5): no interpolated strings, no ?. operators.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using SW = SolidWorks.Interop.sldworks;

namespace SwMcp
{
    public class ToolResult
    {
        public List<object> Content = new List<object>();
        public bool IsError;
        public ToolResult Text(string s)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(); d["type"] = "text"; d["text"] = s; Content.Add(d); return this;
        }
        public ToolResult Image(byte[] bytes, string mime)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(); d["type"] = "image"; d["data"] = Convert.ToBase64String(bytes); d["mimeType"] = mime; Content.Add(d); return this;
        }
        public static ToolResult Error(string s) { ToolResult r = new ToolResult(); r.IsError = true; return r.Text(s); }
    }

    public class Tool
    {
        public string Name, Description, SchemaJson;
        public Func<Dictionary<string, object>, ToolResult> Run;
    }

    public static class A // argument helpers
    {
        public static string S(Dictionary<string, object> d, string k, string def) { object o; return d != null && d.TryGetValue(k, out o) && o != null ? Convert.ToString(o) : def; }
        public static int I(Dictionary<string, object> d, string k, int def) { object o; try { return d != null && d.TryGetValue(k, out o) && o != null ? Convert.ToInt32(o) : def; } catch { return def; } }
        public static double D(Dictionary<string, object> d, string k, double def) { object o; try { return d != null && d.TryGetValue(k, out o) && o != null ? Convert.ToDouble(o) : def; } catch { return def; } }
        public static bool B(Dictionary<string, object> d, string k, bool def)
        {
            object o; if (d == null || !d.TryGetValue(k, out o) || o == null) return def;
            if (o is bool) return (bool)o; string s = Convert.ToString(o).ToLowerInvariant(); return s == "true" || s == "1" || s == "yes";
        }
        public static List<string> L(Dictionary<string, object> d, string k)
        {
            List<string> r = new List<string>(); object o; if (d == null || !d.TryGetValue(k, out o) || o == null) return r;
            System.Collections.IEnumerable e = o as System.Collections.IEnumerable;
            if (o is string) { foreach (string p in ((string)o).Split(',')) if (p.Trim().Length > 0) r.Add(p.Trim()); }
            else if (e != null) foreach (object x in e) r.Add(Convert.ToString(x));
            return r;
        }
        public static double[] Doubles(Dictionary<string, object> d, string k)
        {
            object o; if (d == null || !d.TryGetValue(k, out o) || o == null) return null;
            System.Collections.IEnumerable e = o as System.Collections.IEnumerable; if (e == null || o is string) return null;
            List<double> r = new List<double>(); foreach (object x in e) r.Add(Convert.ToDouble(x)); return r.ToArray();
        }
    }

    static class Program
    {
        public const string Version = "0.2.1";
        static JavaScriptSerializer J = NewJ();
        public static JavaScriptSerializer NewJ() { JavaScriptSerializer j = new JavaScriptSerializer(); j.MaxJsonLength = int.MaxValue; j.RecursionLimit = 200; return j; }
        static Stream stdout;
        static readonly string LogDir = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp");

        // Every line carries this process's pid: two servers (P24, t17, T2, T5) write the same file.
        static readonly string LogPid = System.Diagnostics.Process.GetCurrentProcess().Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public static void Log(string s)
        {
            try { Directory.CreateDirectory(LogDir); File.AppendAllText(Path.Combine(LogDir, "server.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + LogPid + "] " + s + "\r\n"); } catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        static int Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            // Host facts first (docs/DESIGN.md 4.14, V1): an unknown key or an unreadable sw-mcp.json stops the server here, naming the
            // file, and Tools.All() builds deliver's description from HostConfig.
            string hostLine;
            try { hostLine = HostConfig.Line(); }
            catch (Exception e) { string why = (e.InnerException ?? e).Message; Console.Error.WriteLine("sw-mcp did not start: " + why); Log("did not start: " + why); return 2; }
            // sw-mcp.exe config: the host, project folder and work folder this server uses, and where they came from (no SOLIDWORKS call).
            if (args.Length >= 1 && args[0] == "config") { Console.WriteLine(hostLine); return 0; }
            List<Tool> tools = Tools.All();
            if (args.Length >= 2 && args[0] == "call") { int rc = Cli(tools, args); Sw.Shutdown(5000); return rc; }
            // sw-mcp.exe crashinfo [SolidWorksPerformance.log]: the crash block this server would report (offline check of the parser).
            if (args.Length >= 1 && args[0] == "crashinfo") { Console.WriteLine(Sw.CrashLines(args.Length >= 2 ? args[1] : null)); return 0; }
            if (args.Length >= 1 && args[0] == "tools") { foreach (Tool t in tools) Console.WriteLine(t.Name + ": " + t.Description + "\n"); return 0; }
            // sw-mcp.exe serve-http [--port 8766] [--bind 127.0.0.1]: the same tools over MCP's streamable HTTP; --bind 0.0.0.0 (or
            // SWMCP_HTTP_BIND) for clients on other machines (src/Http.cs; started at logon by start-http.ps1).
            if (args.Length >= 1 && args[0] == "serve-http") return HttpServer.Run(tools, args, hostLine);
            // sw-mcp.exe compile <code-file> [members-file]: compile a script with sw_exec's wrapper and print the DLL path (offline checks).
            if (args.Length >= 2 && args[0] == "compile")
            {
                System.CodeDom.Compiler.CompilerResults cr;
                string code = File.ReadAllText(args[1]), members = args.Length >= 3 ? File.ReadAllText(args[2]) : "";
                string err = Tools.CompileScript(code, members, out cr);
                if (err != null) { Console.WriteLine(err); return 1; }
                Console.WriteLine(Tools.ScriptPath(cr));
                string sk = Tools.SketchCall(code, members); if (sk != null) Console.WriteLine("sketch call (refused out of process without the host): " + sk);
                string un = Tools.HostUnsafeCall(code, members); if (un != null) Console.WriteLine("thread/exit/UI call (refused inside SOLIDWORKS): " + un);
                return 0;
            }
            // sw-mcp.exe hostinfo: what the registry says about the in-process host (read only).
            if (args.Length >= 1 && args[0] == "hostinfo") { bool reg; Console.WriteLine("SwMcpHost " + Host.Registration(out reg) + "; expected DLL " + Host.DllPath + (File.Exists(Host.DllPath) ? "" : " (missing)")); return reg ? 0 : 1; }
            // sw-mcp.exe hostcall <pid> ping: call a host found in the ROT (diagnostics). run/rollback only with --unsafe and never on a
            // SOLIDWORKS process (offline harness only; see Host.Cli).
            if (args.Length >= 1 && args[0] == "hostcall") { string r; try { r = (string)Sw.Run("hostcall", 120000, delegate { return Host.Cli(args); }); } catch (Exception e) { r = "FAILED " + Sw.Describe(e); } Console.WriteLine(r); Sw.Shutdown(1000); return r.StartsWith("{", StringComparison.Ordinal) ? 0 : 1; }

            stdout = Console.OpenStandardOutput();
            StreamReader reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            Log("server start v" + Version);
            Log(hostLine);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Trim().Length == 0) continue;
                Dictionary<string, object> msg;
                try { msg = J.Deserialize<Dictionary<string, object>>(line); }
                catch (Exception e) { Send(Err(null, -32700, "parse error: " + e.Message)); continue; }
                object reply = Respond(tools, msg, "stdio");
                if (reply != null) Send(reply);
            }
            Log("stdin closed, exit");
            Sw.Shutdown(5000); // let a running call finish so it switches CommandInProgress off
            return 0;
        }

        // The reply to one JSON-RPC message, or null for a notification. Used by the stdio loop and by serve-http; client names the
        // caller in the driver lock's holder text ("stdio", "http <client address>").
        public static object Respond(List<Tool> tools, Dictionary<string, object> msg, string client)
        {
            object id = null;
            try
            {
                msg.TryGetValue("id", out id);
                string method = A.S(msg, "method", "");
                object po; msg.TryGetValue("params", out po); Dictionary<string, object> p = po as Dictionary<string, object>;
                if (method == "initialize")
                {
                    Dictionary<string, object> r = new Dictionary<string, object>();
                    r["protocolVersion"] = A.S(p, "protocolVersion", "2025-06-18");
                    Dictionary<string, object> caps = new Dictionary<string, object>(); caps["tools"] = new Dictionary<string, object>(); r["capabilities"] = caps;
                    Dictionary<string, object> si = new Dictionary<string, object>(); si["name"] = "sw-mcp"; si["version"] = Version; r["serverInfo"] = si;
                    r["instructions"] = Tools.Instructions;
                    return Ok(id, r);
                }
                if (method == "ping") return Ok(id, new Dictionary<string, object>());
                if (method == "tools/list")
                {
                    List<object> list = new List<object>();
                    foreach (Tool t in tools)
                    {
                        Dictionary<string, object> d = new Dictionary<string, object>();
                        d["name"] = t.Name; d["description"] = t.Description; d["inputSchema"] = NewJ().Deserialize<Dictionary<string, object>>(t.SchemaJson); list.Add(d);
                    }
                    Dictionary<string, object> r = new Dictionary<string, object>(); r["tools"] = list; return Ok(id, r);
                }
                if (method == "tools/call")
                {
                    string name = A.S(p, "name", ""); object ao = null; if (p != null) p.TryGetValue("arguments", out ao);
                    ToolResult res = CallTool(tools, name, ao as Dictionary<string, object> ?? new Dictionary<string, object>(), client);
                    Dictionary<string, object> r = new Dictionary<string, object>(); r["content"] = res.Content; r["isError"] = res.IsError; return Ok(id, r);
                }
                return id != null ? Err(id, -32601, "method not found: " + method) : null;
            }
            catch (Exception e) { Log("handler exception " + e); return id != null ? Err(id, -32603, e.ToString()) : null; }
        }

        public static ToolResult CallTool(List<Tool> tools, string name, Dictionary<string, object> args) { return CallTool(tools, name, args, "cli"); }

        public static ToolResult CallTool(List<Tool> tools, string name, Dictionary<string, object> args, string client)
        {
            Tool tool = tools.Find(delegate(Tool t) { return t.Name == name; });
            if (tool == null) return ToolResult.Error("unknown tool " + name);
            string unknown = UnknownArgs(tool, args); if (unknown != null) return ToolResult.Error(unknown);
            string locked = LockedFlag(tool, args); if (locked != null) { Log(name + " refused: locked flag"); return ToolResult.Error(locked); }
            // One driver at a time across every sw-mcp process on this machine (src/Driver.cs).
            string busy = Driver.Enter(name, client); if (busy != null) { Log(name + " BUSY"); return ToolResult.Error(busy); }
            DateTime t0 = DateTime.Now; ToolResult res;
            try
            {
                string theirs = UserEdit.Refusal(name, args); // DESIGN 4.11: a sketch or PropertyManager page open in SOLIDWORKS is the user's
                res = theirs != null ? ToolResult.Error(theirs) : tool.Run(args);
            }
            catch (BlockedException e) { res = ToolResult.Error(e.Message); }
            catch (CrashException e) { res = ToolResult.Error(e.Message); }
            catch (Exception e) { res = ToolResult.Error(name + " failed: " + Sw.Describe(e)); }
            finally { Driver.Leave(name); }
            Log(name + " " + (int)(DateTime.Now - t0).TotalMilliseconds + " ms" + (res.IsError ? " ERROR" : ""));
            return res;
        }

        // An argument the tool does not have is refused before anything runs: ignored, a misspelt key such as sw_session close
        // with "title" instead of "name" fell back to the active document and closed the wrong one (2026-12-11).
        static string UnknownArgs(Tool tool, Dictionary<string, object> args)
        {
            Dictionary<string, object> schema = NewJ().Deserialize<Dictionary<string, object>>(tool.SchemaJson); // own instance: serve-http calls run in parallel
            object po; Dictionary<string, object> props = schema.TryGetValue("properties", out po) ? po as Dictionary<string, object> : null;
            if (props == null) return null;
            List<string> bad = new List<string>();
            foreach (string k in args.Keys) if (!props.ContainsKey(k) && k != "timeout_s") bad.Add(k);
            if (bad.Count == 0) return null;
            return tool.Name + " has no argument " + string.Join(", ", bad.ToArray()) + ", so nothing was done. Its arguments are: " +
                (props.Count == 0 ? "none" : string.Join(", ", new List<string>(props.Keys).ToArray())) + ".";
        }

        // sw-mcp.json locked_flags (HostConfig.LockedFlags, empty by default): a call that sets a locked flag true is refused before
        // anything runs, whether or not the call would have needed it.
        static string LockedFlag(Tool tool, Dictionary<string, object> args)
        {
            foreach (string f in HostConfig.LockedFlags)
                if (A.B(args, f, false))
                    return "REFUSED: " + f + " is locked on this host (locked_flags in " + HostConfig.ConfigPath + "), so " + tool.Name + " does not take it. Nothing was run. " +
                        "Do the work without it (on a copy, with the in-process host loaded, or without the restore), or tell the user: only the user changes that file.";
            return null;
        }

        static Dictionary<string, object> Ok(object id, object result)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(); d["jsonrpc"] = "2.0"; d["id"] = id; d["result"] = result; return d;
        }
        public static Dictionary<string, object> Err(object id, int code, string message)
        {
            Dictionary<string, object> e = new Dictionary<string, object>(); e["code"] = code; e["message"] = message;
            Dictionary<string, object> d = new Dictionary<string, object>(); d["jsonrpc"] = "2.0"; d["id"] = id; d["error"] = e; return d;
        }
        static void Send(object o)
        {
            byte[] b = new UTF8Encoding(false).GetBytes(J.Serialize(o) + "\n");
            lock (J) { stdout.Write(b, 0, b.Length); stdout.Flush(); }
        }

        // sw-mcp.exe call <tool> [args.json]  : one-shot use from a shell, for testing. Images are written next to the log.
        static int Cli(List<Tool> tools, string[] args)
        {
            Dictionary<string, object> a = new Dictionary<string, object>();
            if (args.Length >= 3) a = J.Deserialize<Dictionary<string, object>>(File.Exists(args[2]) ? File.ReadAllText(args[2]) : args[2]);
            ToolResult r = CallTool(tools, args[1], a);
            int n = 0;
            foreach (object o in r.Content)
            {
                Dictionary<string, object> d = (Dictionary<string, object>)o;
                if ((string)d["type"] == "text") Console.WriteLine(d["text"]);
                else
                {
                    Directory.CreateDirectory(LogDir);
                    string f = Path.Combine(LogDir, "cli-" + args[1] + "-" + (n++) + ((string)d["mimeType"] == "image/png" ? ".png" : ".jpg"));
                    File.WriteAllBytes(f, Convert.FromBase64String((string)d["data"])); Console.WriteLine("[image " + f + "]");
                }
            }
            if (r.IsError) Console.WriteLine("[isError]");
            return r.IsError ? 1 : 0;
        }
    }

    // DESIGN 4.11: a sketch the user has open for editing in SOLIDWORKS, or a PropertyManager page the user has open, is the user's. CallTool asks
    // here before every tool runs (MCP and the CLI alike). While either is open, every tool except those in Allowed refuses, and the
    // refusal comes before anything touches the model: no script is compiled, CommandInProgress and the preferences are left alone
    // (no Sw.GuardEnter), and nothing opens, closes or rebuilds a sketch. Why: with the user's sketch active, InsertSketch (Sk.Begin) would
    // close it, sketch creators would draw into it, a feature creator would take it for its profile and EditRebuild3 would rebuild
    // it; with a PropertyManager page open, edits such as SetSuppression2 are refused and selections go to the page.
    // The check reads a few properties out of process, in one job on the COM thread: ActiveDoc, GetDocuments, each visible document's
    // SketchManager.ActiveSketch (OpenSketch.Of, which ignores a drawing sheet's own sketch) and GetRunningCommandInfo. The sketch's
    // IFeature.GetEditStatus is only logged. P36 (the user at the SOLIDWORKS machine) records what these read for a sketch opened in the UI and whether
    // sw_inspect and sw_render are safe while it is open; if they are, they join Allowed.
    // A sketch left open by this server's own out-of-process script (allow_out_of_process_sketch) is refused the same way: it cannot be
    // told from the user's, so the user exits it in SOLIDWORKS.
    public static class UserEdit
    {
        // sw_status and sw_dialog (DESIGN 4.11); sw_guide and sw_api_docs never call SOLIDWORKS. sw_inspect and sw_render since P36
        // (2026-12-11, the user at the SOLIDWORKS machine): with a sketch 'Base profile' open in the UI, three sw_inspect and two sw_render calls ran,
        // the sketch read the same before and after, and SOLIDWORKS stayed up.
        static readonly HashSet<string> Allowed = MakeAllowed();
        // The same tools as Allowed, for the texts that name them (Tools.Instructions, the refusal, sw_status).
        public const string AllowedText = "sw_status, sw_dialog, sw_inspect, sw_render, sw_guide and sw_api_docs";
        static HashSet<string> MakeAllowed()
        {
            HashSet<string> s = new HashSet<string>(new string[] { "sw_status", "sw_dialog", "sw_guide", "sw_api_docs", "sw_inspect", "sw_render" });
            // For P36 only: SWMCP_ALLOW_WHILE_SKETCH_OPEN=sw_inspect,sw_render (read when the server starts) lets those two read tools run
            // while a sketch is open, so the probe can see whether they are safe. No other tool can be added this way.
            string extra = System.Environment.GetEnvironmentVariable("SWMCP_ALLOW_WHILE_SKETCH_OPEN") ?? "";
            foreach (string p in extra.Split(',')) { string n = p.Trim(); if (n == "sw_inspect" || n == "sw_render") s.Add(n); }
            return s;
        }

        const string Tail = "A sketch or PropertyManager page open in SOLIDWORKS is the user's: no tool closes or changes it. " + AllowedText + " still work.";

        class Hit { public string Text, Log; public override string ToString() { return Text; } }

        // The refusal text, or null when the tool may run. A check that blocks (a modal dialog) or finds SOLIDWORKS gone or restarted
        // throws as the tool's own call would (BlockedException, CrashException: CallTool reports them, and nothing was run); any other
        // failure of the check is logged and the tool runs.
        public static string Refusal(string tool, Dictionary<string, object> args)
        {
            if (Allowed.Contains(tool)) return null;
            if (Sw.RunningPids().Length == 0) return null; // nothing to protect; the tool itself says SOLIDWORKS is not running
            int sec = A.I(args, "timeout_s", 0), ms = sec > 0 ? Math.Min(600, sec) * 1000 : 30000;
            object found;
            try { found = Sw.Run(tool + " (open sketch check)", ms, delegate { return Look(Sw.App); }); }
            catch (BlockedException) { throw; }
            catch (CrashException) { throw; }
            catch (Exception e) { Program.Log("4.11 check before " + tool + " failed, the tool runs: " + Sw.Describe(e)); return null; }
            Hit h = found as Hit; if (h == null) return null;
            Program.Log("4.11 refused " + tool + ": " + h.Log);
            return h.Text;
        }

        // A Hit for the first open sketch (active document first) or PropertyManager page, else a plain note (shown only if the check
        // outlived its time limit and sw_status reports its late result).
        static object Look(SW.ISldWorks app)
        {
            SW.IModelDoc2 active = app.ActiveDoc as SW.IModelDoc2;
            List<SW.IModelDoc2> docs = new List<SW.IModelDoc2>(); string activeTitle = null;
            if (active != null) { docs.Add(active); activeTitle = active.GetTitle(); }
            object[] all = app.GetDocuments() as object[];
            if (all != null) foreach (object o in all)
            {
                SW.IModelDoc2 other = o as SW.IModelDoc2; if (other == null) continue;
                bool visible = false; string otherTitle = null;
                try { visible = other.Visible; otherTitle = other.GetTitle(); } catch (Exception e) { if (Sw.LooksDead(e)) throw; continue; }
                if (visible && otherTitle != activeTitle) docs.Add(other);
            }
            int cmd = 0; string pm = null; bool ui = false, cmdRead = false;
            try { app.GetRunningCommandInfo(out cmd, out pm, out ui); cmdRead = true; } catch (Exception e) { if (Sw.LooksDead(e)) throw; }
            string command = cmdRead ? "GetRunningCommandInfo: id " + cmd + ", PropertyManager '" + (pm ?? "") + "', UI active " + ui : "GetRunningCommandInfo failed";
            foreach (SW.IModelDoc2 d in docs)
            {
                SW.ISketch sk = null;
                try { sk = Shared.OpenSketch.Of(d); } catch (Exception e) { if (Sw.LooksDead(e)) throw; }
                if (sk == null) continue;
                string name = "?", title = "?";
                try { name = ((SW.IFeature)sk).Name; } catch { }
                try { title = d.GetTitle(); } catch { }
                Hit h = new Hit();
                h.Text = "REFUSED: sketch '" + name + "' is open for editing in SOLIDWORKS. Exit the sketch, then retry. Nothing was run.\nIt is open in " + title + ". " + Tail;
                h.Log = "sketch '" + name + "' open in " + title + " (SketchManager.ActiveSketch), IFeature.GetEditStatus " + EditStatus(sk) + "; " + command;
                return h;
            }
            if (cmdRead && !string.IsNullOrEmpty(pm))
            {
                Hit p = new Hit();
                p.Text = "REFUSED: a PropertyManager page is open in SOLIDWORKS ('" + pm + "'). Close it (OK or Cancel), then retry. Nothing was run.\n" + Tail;
                p.Log = command;
                return p;
            }
            return "no sketch open for editing and no PropertyManager page (" + command + ")";
        }

        // IFeature.GetEditStatus (0 editable, 1 not editable, 2 under editing; PROBES P36), called through reflection so the build does
        // not depend on the interop having it: -2 when it does not, -1 when the call failed.
        static int EditStatus(object feature)
        {
            try
            {
                System.Reflection.MethodInfo m = typeof(SW.IFeature).GetMethod("GetEditStatus", Type.EmptyTypes);
                if (m == null) return -2;
                return Convert.ToInt32(m.Invoke(feature, null));
            }
            catch { return -1; }
        }

        // sw_status: "SKETCH OPEN FOR EDITING: 'Sketch5' (UNDER DEFINED) in bracket.SLDPRT. ..." for each visible document with a
        // sketch open, or "". Reads only; runs inside sw_status's own job.
        public static string StatusLines(SW.ISldWorks app)
        {
            StringBuilder sb = new StringBuilder();
            object[] all = app.GetDocuments() as object[]; if (all == null) return "";
            foreach (object o in all)
            {
                SW.IModelDoc2 d = o as SW.IModelDoc2; if (d == null) continue;
                SW.ISketch sk = null;
                try { if (!d.Visible) continue; sk = Shared.OpenSketch.Of(d); } catch (Exception e) { if (Sw.LooksDead(e)) throw; }
                if (sk == null) continue;
                string name = "?", status = "status unknown", title = "?";
                try { name = ((SW.IFeature)sk).Name; } catch { }
                try { status = Measure.ConstraintName(sk.GetConstrainedStatus()).Replace('-', ' ').ToUpperInvariant(); } catch { }
                try { title = d.GetTitle(); } catch { }
                sb.Append("SKETCH OPEN FOR EDITING: '" + name + "' (" + status + ") in " + title + ". Until it is closed only " + AllowedText + " run; every other tool refuses: the sketch is the user's.\n");
            }
            return sb.ToString();
        }
    }
}
