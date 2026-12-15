// D5b (docs/DESIGN.md): change tracking across calls and sessions, and the tool sw_changes. At the end of every call that touched a
// part, the part's D5a snapshot (lib/Track.cs) is written as JSON to %LOCALAPPDATA%\sw-mcp\snapshots\<hash of its path>.json (an unsaved
// part: of "#<SOLIDWORKS pid>|title"). The next call that reads the part, in this server process or another one, first compares the
// part with that snapshot inside its own Sw.Run job, and what changed in SOLIDWORKS meanwhile (by the user, or another client) heads its
// result: CHANGED IN SOLIDWORKS SINCE <time>: ... (12 items at most; sw_changes shows them all).
//   SWMCP_TRACK=read: compare and report, never write (the "as user" server of the tests, which plays the user); deep: no stamp gate,
//   every compare reads the part in full; off: no tracking at all.
// The comparison is skipped while a sketch is open or a PropertyManager page is active (reading then is not safe: 4.11, P36), and for
// the rest of a SOLIDWORKS session after an internal SOLIDWORKS error (RPC_E_SERVERFAULT, an access violation in the host). C# 5.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace SwMcp
{
    public static partial class Tools
    {
        static partial void Register_Changes(List<Tool> l)
        {
            l.Add(T("sw_changes", Changes.Description, Changes.Schema, 180000, Changes.Run));
        }

        // sw_inspect outline marks a feature (new) when it is not among the ids of the part's last snapshot.
        static partial void Outline_KnownIds(IModelDoc2 doc, ref HashSet<int> ids) { ids = Changes.KnownIds(doc); }
    }

    public static class Changes
    {
        public const string Description =
            "What changed in SOLIDWORKS outside this server's calls (the user's own edits, or another client's) in the active part since this server last looked at it: " +
            "features added, deleted, renamed (same id), moved in the tree, suppressed or redefined; dimensions and parameters old -> new with their links; sketches edited (entities added and deleted, points moved, relations added and deleted), " +
            "new sketches with their plane, status, open and closed contours and whether a feature uses them; sketch status; rebuild errors. " +
            "Every sw_inspect, sw_exec, sw_set_dimensions, sw_parameters, sw_check, sw_render and sw_export call (and sw_session open, activate, save and the like) starts with the same comparison and heads its result with CHANGED IN SOLIDWORKS SINCE <time>: ... when something changed (12 items at most). " +
            "action show (default): everything changed since the last snapshot (or since the baseline named in name), then the last list of changes found, in full. baseline: name the current state (name required) to compare with later. list: the snapshots kept, newest first. " +
            "Reads only, also on the user's own files: snapshots live in %LOCALAPPDATA%\\sw-mcp\\snapshots, never in the part. timing true adds how long the stamp, the deep snapshot, the diff and the JSON took.";
        public const string Schema = "{'type':'object','properties':{'action':{'type':'string','enum':['show','baseline','list']},'name':{'type':'string','description':'baseline: the name to keep the current state under; show: compare with that baseline instead of the last snapshot'},'timing':{'type':'boolean','description':'show: also time the stamp, the deep snapshot, the diff and the JSON'}}}";

        static readonly string Dir = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp", "snapshots");
        static readonly string Mode = (System.Environment.GetEnvironmentVariable("SWMCP_TRACK") ?? "").Trim().ToLowerInvariant();
        static readonly int MyPid = Process.GetCurrentProcess().Id;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const int MaxHead = 12;

        // Snapshots are written (not with SWMCP_TRACK=read or off).
        public static bool Writes { get { return Mode != "read" && Mode != "off"; } }
        static bool Off { get { return Mode == "off"; } }
        static bool Gate { get { return Mode != "deep"; } }

        static int faultedPid;                       // the SOLIDWORKS pid after an internal error: no more reading in that session
        static SwLib.TrackSnap taken; static string takenKey; static DateTime jobStartUtc = DateTime.MinValue;
        static readonly Dictionary<string, string> lastRecorded = new Dictionary<string, string>();
        static readonly HashSet<string> noted = new HashSet<string>();   // parts the first-look note was given for, in this process

        // Delivered files (Session.Delivered, review 2026-12-12) whose file in the project folder matched the stamp recorded for it when this job
        // first looked at the document (the active one at the start, one made active by the call, or the part restore is about to
        // replace): a save of it in this job is this server's own, and Save records the new stamp, so a later deliver with overwrite does
        // not take it for the user's edit. One that no longer matched keeps its old stamp: the user's edit in the project folder stands.
        static readonly HashSet<string> deliveredInStep = new HashSet<string>();
        static void NoteDelivered(IModelDoc2 doc)
        {
            try
            {
                string p = doc == null ? "" : doc.GetPathName() ?? ""; if (p == "") return;
                string k = Session.CreatedSet.Key(p);
                if (Session.Delivered.InStep(p)) deliveredInStep.Add(k); else deliveredInStep.Remove(k);
            }
            catch (CrashException) { throw; }
            catch { }
        }
        static void KeepDelivered(IModelDoc2 doc)
        {
            try { string p = doc.GetPathName() ?? ""; if (p != "" && deliveredInStep.Contains(Session.CreatedSet.Key(p))) Session.Delivered.Keep(p); }
            catch (CrashException) { throw; }
            catch { }
        }

        // The calls whose job starts with the comparison and ends with the snapshot (Sw.Run's names). sw_changes does both itself;
        // sw_session restore is left to src/Checkpoint.cs, which calls Head and Save; sw_session checkpoint reads under its own guard and
        // leaves the snapshot alone (P37); sw_status, sw_dialog, sw_api_docs and sw_guide never compare.
        static readonly string[] Tracked = { "sw_inspect", "sw_exec", "sw_set_dimensions", "sw_parameters", "sw_check", "sw_render", "sw_export",
            "sw_session open", "sw_session activate", "sw_session new", "sw_session save", "sw_session save_as", "sw_session rebuild", "sw_session undo",
            "sw_session deliver", "sw_session close" };
        public static bool Tracks(string name) { return !Off && Array.IndexOf(Tracked, name) >= 0; }

        // ------------------------------------------------------------ around a tracked call (Sw.Run puts every tracked job through this)
        public static object Around(string name, Func<object> f)
        {
            if (Off) return f();   // never reached in practice (Tracks is false when Off); with SWMCP_TRACK=off no delivered stamp is kept
            jobStartUtc = DateTime.UtcNow; taken = null; takenKey = null; deliveredInStep.Clear();
            List<string> heads = new List<string>(); string beforeKey = null; Dictionary<string, OpenState> openBefore = null;
            Read(delegate
            {
                ISldWorks app = Sw.App; IModelDoc2 doc = app.ActiveDoc as IModelDoc2;
                if (name == "sw_session close") openBefore = OpenKeys(app);
                // sw_session new neither compares nor later writes the part that was active: what changed in it waits for a call that reads it
                if (doc == null || name == "sw_session new") return;
                beforeKey = KeyOf(doc); NoteDelivered(doc);
                string h = HeadFor(doc, name); if (h != "") heads.Add(h);
            }, "before " + name, true);

            object r;
            try { r = f(); }
            catch (Exception e) { if (Sw.ServerFault(e)) faultedPid = Sw.Pid; throw; }

            ToolResult tr = r as ToolResult;
            if (tr != null && Faulted(tr)) faultedPid = Sw.Pid;
            else Read(delegate
            {
                ISldWorks app = Sw.App; IModelDoc2 now = app.ActiveDoc as IModelDoc2;
                string nowKey = now == null ? null : KeyOf(now);
                // a part that became active in this call (open, activate, or the one left active by a close) is compared too
                if (now != null && nowKey != beforeKey && name != "sw_session new" && name != "sw_session save_as" && name != "sw_session deliver")
                { NoteDelivered(now); string h = HeadFor(now, name); if (h != "") heads.Add(h); }
                if (openBefore != null) ForgetClosed(app, openBefore);
                // save_as of a part never saved: its snapshot moves to the new path (written below), the #pid|title one is dropped
                if (Writes && beforeKey != null && beforeKey != nowKey && beforeKey.StartsWith("#", StringComparison.Ordinal) && FindOpen(app, beforeKey) == null) Forget(beforeKey);
                if (beforeKey != null && beforeKey != nowKey) { IModelDoc2 b = FindOpen(app, beforeKey); if (b != null) Save(b); }
                if (now != null) Save(now);
            }, "after " + name, false);

            if (tr != null && heads.Count > 0)
            {
                Dictionary<string, object> t = new Dictionary<string, object>(); t["type"] = "text"; t["text"] = string.Join("\n", heads.ToArray()) + "\n";
                tr.Content.Insert(0, t);
            }
            return r;
        }

        // Under CommandInProgress (reads out of process are much faster with it). A crash before the call is passed on (nothing is run);
        // after the call it is left for the next call to report, so the call's own result stands.
        static void Read(Action a, string where, bool passCrash)
        {
            bool entered = false;
            try { Sw.GuardEnter("change tracking"); entered = true; a(); }
            catch (Exception e)
            {
                if (e is CrashException || Sw.LooksDead(e)) { if (passCrash) throw; Program.Log("change tracking (" + where + "): SOLIDWORKS is gone: " + Sw.Describe(e)); return; }
                if (Sw.ServerFault(e)) faultedPid = Sw.Pid;
                Program.Log("change tracking (" + where + ") failed: " + Sw.Describe(e));
            }
            finally { if (entered) Sw.GuardExit(); }
        }

        static bool Faulted(ToolResult tr)
        {
            if (tr == null || !tr.IsError) return false;
            foreach (object o in tr.Content)
            {
                Dictionary<string, object> c = o as Dictionary<string, object>; object ty, tx; if (c == null || !c.TryGetValue("type", out ty) || !"text".Equals(ty) || !c.TryGetValue("text", out tx)) continue;
                string t = tx as string ?? "";
                if (t.IndexOf("RPC_E_SERVERFAULT", StringComparison.Ordinal) >= 0 || t.IndexOf("ACCESS VIOLATION OR NATIVE EXCEPTION", StringComparison.Ordinal) >= 0 || t.IndexOf("SOLIDWORKS CRASHED", StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        // ------------------------------------------------------------ keys and files
        // Saved: the path as CreatedSet keys it (full, long, lower case, the project folder by its canonical root). Unsaved: #<pid>|<title>.
        public static string KeyOf(IModelDoc2 doc)
        {
            string p = ""; try { p = doc.GetPathName() ?? ""; } catch { }
            if (p != "") return Session.CreatedSet.Key(p);
            string t = ""; try { t = doc.GetTitle() ?? ""; } catch { }
            return "#" + Sw.Pid.ToString(Inv) + "|" + t.ToLowerInvariant();
        }

        static string Hash(string key)
        {
            using (SHA1 h = SHA1.Create())
            {
                byte[] b = h.ComputeHash(Encoding.UTF8.GetBytes(key ?? "")); StringBuilder s = new StringBuilder();
                for (int i = 0; i < 10; i++) s.Append(b[i].ToString("x2", Inv));
                return s.ToString();
            }
        }
        static string FileFor(string key) { return Path.Combine(Dir, Hash(key) + ".json"); }
        static string LogFor(string key) { return Path.Combine(Dir, Hash(key) + ".changes.txt"); }
        static string BaselineFile(string key, string name) { return Path.Combine(Dir, Hash(key) + ".baseline-" + SafeName(name) + ".json"); }
        static string SafeName(string n)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in (n ?? "").Trim()) b.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ' ' || c == '.' ? c : '_');
            string s = b.ToString(); return s.Length > 60 ? s.Substring(0, 60) : s;
        }

        class Cached { public SwLib.TrackSnap Snap; public DateTime Stamp; }
        static readonly Dictionary<string, Cached> cache = new Dictionary<string, Cached>(StringComparer.OrdinalIgnoreCase);

        static SwLib.TrackSnap Load(string key) { return LoadFile(FileFor(key)); }
        // Read again when another server process wrote the file since (its write time changed).
        static SwLib.TrackSnap LoadFile(string file)
        {
            DateTime st;
            try { if (!File.Exists(file)) return null; st = File.GetLastWriteTimeUtc(file); } catch { return null; }
            Cached c; if (cache.TryGetValue(file, out c) && c.Stamp == st) return c.Snap;
            SwLib.TrackSnap s = null;
            try { s = SwLib.TrackSnap.FromJson(File.ReadAllText(file, Encoding.UTF8)); } catch (Exception e) { Program.Log("snapshot " + file + " not read: " + e.Message); }
            c = new Cached(); c.Snap = s; c.Stamp = st; cache[file] = c;
            return s;
        }

        static void Write(string file, SwLib.TrackSnap s)
        {
            Directory.CreateDirectory(Dir);
            string tmp = file + "." + MyPid.ToString(Inv) + ".tmp";
            File.WriteAllText(tmp, s.ToJson(), new UTF8Encoding(false));
            try { if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file); }
            catch { File.Copy(tmp, file, true); try { File.Delete(tmp); } catch { } }
            Cached c = new Cached(); c.Snap = s; c.Stamp = File.GetLastWriteTimeUtc(file); cache[file] = c;
        }

        static void Forget(string key)
        {
            string f = FileFor(key);
            try { if (File.Exists(f)) File.Delete(f); } catch { }
            cache.Remove(f);
        }

        // ------------------------------------------------------------ comparing
        // A part may be read: a part (assemblies and drawings are not tracked yet), no sketch open, no PropertyManager page active.
        static bool Readable(IModelDoc2 doc)
        {
            int t = 0; try { t = doc.GetType(); } catch { return false; }
            if (t != 1) return false;
            if (SwMcp.Shared.OpenSketch.Of(doc) != null) return false;
            try { int cmd; string pm; bool ui; Sw.App.GetRunningCommandInfo(out cmd, out pm, out ui); if (!string.IsNullOrEmpty(pm)) return false; }
            catch (CrashException) { throw; }
            catch { }
            return true;
        }
        static bool Faulted() { return faultedPid != 0 && faultedPid == Sw.Pid; }

        // The CHANGED IN SOLIDWORKS SINCE block for the part (no trailing newline), "" when nothing changed, when there is no earlier
        // snapshot (the first look), or when the part cannot be read now. What it finds is recorded for sw_changes. Writes no snapshot.
        public static string Head(IModelDoc2 doc) { if (!Off) NoteDelivered(doc); return HeadFor(doc, "a check before restore", false); }
        static string HeadFor(IModelDoc2 doc, string by) { return HeadFor(doc, by, true); }

        // firstLook: a saved part with no snapshot on this host gets the NO SNAPSHOT note (once per process) instead of "".
        static string HeadFor(IModelDoc2 doc, string by, bool firstLook)
        {
            if (Off || doc == null || Faulted() || !Readable(doc)) return "";
            string key = KeyOf(doc);
            SwLib.TrackSnap old = Load(key);
            if (old == null || !old.Deep)
            {
                // A saved file this host has never recorded (delivered from the other host, or made before tracking): say so once,
                // never a change list built from nothing.
                string path = ""; try { path = doc.GetPathName() ?? ""; } catch { }
                // (a part this server made or delivered and later closed without saving has simply lost its snapshot: no note)
                if (!firstLook || path == "" || noted.Contains(key) || Session.Created.Contains(path)) return "";
                noted.Add(key);
                return "NO SNAPSHOT of " + doc.GetTitle() + " on this host (" + HostConfig.HostName + ") yet: this is the first look, so changes made in SOLIDWORKS before now cannot be listed." +
                    (Writes ? " From now on they head the results." : " This server writes no snapshots (SWMCP_TRACK=" + Mode + ").");
            }
            SwLib.TrackSnap now = Current(doc, key, old);
            if (object.ReferenceEquals(now, old)) return "";
            SwLib.TrackDiff d = SwLib.Track.Diff(old, now);
            if (d.Empty) return "";
            Record(key, old, now, d, by);
            return HeadText(old, now, d);
        }

        // The part's state now: the stored snapshot itself when the stamp gate says nothing moved (same SOLIDWORKS session), the one this
        // job already read when its stamp still holds, else a deep read. Remembered for this job (Taken, and Save at the end).
        static SwLib.TrackSnap Current(IModelDoc2 doc, string key, SwLib.TrackSnap old)
        {
            if (Gate)
            {
                string stamp = SwLib.Track.Stamp(doc);
                if (old != null && old.Deep && old.SwPid == Sw.Pid && old.Stamp != "" && old.Stamp == stamp) { Remember(key, old); return old; }
                if (taken != null && takenKey == key && taken.Deep && taken.SwPid == Sw.Pid && taken.Stamp == stamp) return taken;
            }
            return DeepOf(doc, key);
        }
        static SwLib.TrackSnap DeepOf(IModelDoc2 doc, string key)
        {
            SwLib.TrackSnap s = SwLib.Track.Deep(doc);
            s.Key = key; s.SwPid = Sw.Pid; s.ServerPid = MyPid;
            Remember(key, s); return s;
        }
        static void Remember(string key, SwLib.TrackSnap s) { taken = s; takenKey = key; }

        // The feature ids of the part's last snapshot ("who made it": what this server saw after its last call); null when there is none.
        public static HashSet<int> KnownIds(IModelDoc2 doc)
        {
            if (Off || doc == null) return null;
            SwLib.TrackSnap s; try { s = Load(KeyOf(doc)); } catch { return null; }
            if (s == null || !s.Deep) return null;
            HashSet<int> r = new HashSet<int>(); foreach (SwLib.TrackFeature f in s.Features) if (f.Id != 0) r.Add(f.Id);
            return r;
        }

        // The snapshot this call took of the part before it ran (K2 and K1 may use it instead of reading again); null when none.
        public static SwLib.TrackSnap Taken(IModelDoc2 doc)
        {
            if (taken == null || doc == null) return null;
            try { return KeyOf(doc) == takenKey ? taken : null; } catch { return null; }
        }

        static string HeadText(SwLib.TrackSnap old, SwLib.TrackSnap now, SwLib.TrackDiff d)
        {
            List<string> items = d.Lines(MaxHead);
            string s = "CHANGED IN SOLIDWORKS SINCE " + When(old.TakenUtc) + Who(old) + ", in " + now.Title + ": " + string.Join("; ", items.ToArray()) + ".";
            if (old.Dirty && old.SwPid != Sw.Pid) s += " (The state recorded then had unsaved changes and SOLIDWORKS has been restarted since, so a difference can also be an edit of this server's that was never saved.)";
            return s;
        }
        static string When(DateTime utc)
        {
            DateTime l = utc.ToLocalTime();
            return l.Date == DateTime.Now.Date ? l.ToString("HH:mm:ss", Inv) : l.ToString("yyyy-MM-dd HH:mm:ss", Inv);
        }
        static string Who(SwLib.TrackSnap old)
        {
            if (old.SwPid != Sw.Pid) return " (earlier SOLIDWORKS session)";
            if (old.ServerPid == MyPid) return "";
            return WriterRunning(old) ? " (another sw-mcp process, pid " + old.ServerPid.ToString(Inv) + ")" : " (earlier session)";
        }
        // P24: a second server on the same SOLIDWORKS wrote the snapshot and still runs. Checked by pid, process name and start time,
        // so a pid Windows gave to a process started after the snapshot was written does not count as its writer.
        static readonly string MyName = Process.GetCurrentProcess().ProcessName;
        static bool WriterRunning(SwLib.TrackSnap old)
        {
            if (old.ServerPid <= 0 || old.ServerPid == MyPid) return false;
            try
            {
                using (Process p = Process.GetProcessById(old.ServerPid))
                    return !p.HasExited && string.Equals(p.ProcessName, MyName, StringComparison.OrdinalIgnoreCase) && p.StartTime.ToUniversalTime() <= old.TakenUtc;
            }
            catch { return false; }
        }

        // The changes found, for sw_changes: appended to <hash>.changes.txt, newest last, the file kept under about 200 KB.
        static void Record(string key, SwLib.TrackSnap old, SwLib.TrackSnap now, SwLib.TrackDiff d, string by)
        {
            if (!Writes) return;
            List<string> lines = d.Lines(0);
            string sig = old.TakenUtc.Ticks.ToString(Inv) + "|" + string.Join("\n", lines.ToArray());
            string had; if (lastRecorded.TryGetValue(key, out had) && had == sig) return;
            lastRecorded[key] = sig;
            try
            {
                Directory.CreateDirectory(Dir); string f = LogFor(key);
                StringBuilder b = new StringBuilder();
                b.Append("== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv) + ", found by " + by + ": " + now.Title + " changed in SOLIDWORKS since " + When(old.TakenUtc) + Who(old) + ", " + lines.Count + (lines.Count == 1 ? " item" : " items") + "\r\n");
                foreach (string l in lines) b.Append("  " + l + "\r\n");
                File.AppendAllText(f, b.ToString(), new UTF8Encoding(false));
                if (new FileInfo(f).Length > 200000)
                {
                    string all = File.ReadAllText(f, Encoding.UTF8); int cut = all.IndexOf("\r\n== ", all.Length / 2, StringComparison.Ordinal);
                    if (cut > 0) File.WriteAllText(f, all.Substring(cut + 2), new UTF8Encoding(false));
                }
            }
            catch (Exception e) { Program.Log("change log not written: " + e.Message); }
        }
        static string LastBlock(string key)
        {
            try
            {
                string f = LogFor(key); if (!File.Exists(f)) return null;
                string all = File.ReadAllText(f, Encoding.UTF8); int at = all.LastIndexOf("\n== ", StringComparison.Ordinal);
                at = at >= 0 ? at + 1 : all.StartsWith("== ", StringComparison.Ordinal) ? 0 : -1;
                // the file's \r\n line ends inside a \n result printed blank lines between items (P32)
                return at < 0 ? null : all.Substring(at).Replace("\r\n", "\n").TrimEnd();
            }
            catch { return null; }
        }

        // ------------------------------------------------------------ writing
        // Writes the part's snapshot (not with SWMCP_TRACK=read or off, after an internal error, or while the part cannot be read).
        // Reuses a snapshot of this call whose stamp still holds instead of reading the part again.
        public static void Save(IModelDoc2 doc)
        {
            if (doc == null || !Writes) return;   // SWMCP_TRACK=read (the tests' "as user" server) keeps no delivered stamp: its saves are the user's
            // The delivered stamp before the internal-error gate: it is a path and a stamp, and without it this server's own save of a
            // delivered file would read as the user's edit at the next deliver, for good (review 2026-12-12). Also before the part-only
            // gate: a delivered assembly this server saved counts too.
            KeepDelivered(doc);
            if (Faulted() || !Readable(doc)) return;
            string key = KeyOf(doc);
            SwLib.TrackSnap s = Reusable(doc, key) ?? SwLib.Track.Deep(doc);
            s.Key = key; s.SwPid = Sw.Pid; s.ServerPid = MyPid; s.TakenUtc = DateTime.UtcNow;
            try { s.Dirty = doc.GetSaveFlag(); s.Title = doc.GetTitle() ?? ""; s.Path = doc.GetPathName() ?? ""; } catch { }
            Write(FileFor(key), s);
        }

        // G3 (Phase 3): the snapshot written under another path, the delivered copy's, so the user's first edits after delivery are
        // reported. Deliver calls it once the copy is in place.
        public static void SaveAs(IModelDoc2 doc, string path)
        {
            if (!Writes || doc == null || string.IsNullOrEmpty(path) || Faulted() || !Readable(doc)) return;
            string key = Session.CreatedSet.Key(path);
            SwLib.TrackSnap s = SwLib.Track.Deep(doc);
            s.Key = key; s.Path = path; s.Title = Path.GetFileName(path); s.SwPid = Sw.Pid; s.ServerPid = MyPid; s.TakenUtc = DateTime.UtcNow; s.Dirty = false;
            Write(FileFor(key), s);
        }

        static SwLib.TrackSnap Reusable(IModelDoc2 doc, string key)
        {
            if (!Gate) return null;
            string stamp = SwLib.Track.Stamp(doc), title = "", path = "";
            try { title = doc.GetTitle() ?? ""; path = doc.GetPathName() ?? ""; } catch { }
            SwLib.TrackSnap l = SwLib.Track.Last;
            if (l != null && l.Deep && l.TakenUtc >= jobStartUtc && l.Stamp == stamp && l.Title == title && l.Path == path) return l;
            if (taken != null && takenKey == key && taken.Deep && taken.SwPid == Sw.Pid && taken.Stamp == stamp) return taken;
            SwLib.TrackSnap old = Load(key);
            if (old != null && old.Deep && old.SwPid == Sw.Pid && old.Stamp == stamp) return old;
            return null;
        }

        // Open documents by key: whether each had unsaved changes, and its file's write time.
        sealed class OpenState { public bool Dirty; public string Path = ""; public long Ticks; }
        static Dictionary<string, OpenState> OpenKeys(ISldWorks app)
        {
            Dictionary<string, OpenState> r = new Dictionary<string, OpenState>();
            object[] docs = app.GetDocuments() as object[];
            if (docs != null) foreach (object o in docs)
            {
                IModelDoc2 d = o as IModelDoc2; if (d == null) continue;
                OpenState st = new OpenState(); try { st.Dirty = d.GetSaveFlag(); st.Path = d.GetPathName() ?? ""; } catch { }
                st.Ticks = FileTicks(st.Path); r[KeyOf(d)] = st;
            }
            return r;
        }
        static long FileTicks(string p) { try { return p == "" || !File.Exists(p) ? 0 : File.GetLastWriteTimeUtc(p).Ticks; } catch { return 0; } }
        static IModelDoc2 FindOpen(ISldWorks app, string key)
        {
            object[] docs = app.GetDocuments() as object[];
            if (docs != null) foreach (object o in docs) { IModelDoc2 d = o as IModelDoc2; if (d != null && KeyOf(d) == key) return d; }
            return null;
        }
        // A part closed with its changes thrown away no longer matches its snapshot, and an unsaved part is gone: their snapshots are
        // dropped, so reopening the file starts from what is in it instead of reporting the discarded edits as the user's.
        // (A part saved as it closed keeps its snapshot: what is in the file then is the state the snapshot was compared with.)
        static void ForgetClosed(ISldWorks app, Dictionary<string, OpenState> before)
        {
            if (!Writes) return;
            Dictionary<string, OpenState> now = OpenKeys(app);
            foreach (KeyValuePair<string, OpenState> kv in before)
            {
                if (now.ContainsKey(kv.Key)) continue;
                bool unsaved = kv.Key.StartsWith("#", StringComparison.Ordinal), savedOnClose = kv.Value.Path != "" && FileTicks(kv.Value.Path) != kv.Value.Ticks;
                if (unsaved || (kv.Value.Dirty && !savedOnClose)) Forget(kv.Key);
            }
        }

        // ------------------------------------------------------------ sw_changes
        public static ToolResult Run(Dictionary<string, object> a)
        {
            string action = A.S(a, "action", "show").Trim().ToLowerInvariant();
            if (action == "list") return ListSnapshots();
            if (action != "show" && action != "baseline") return ToolResult.Error("sw_changes needs action show, baseline or list, not '" + action + "'. Nothing was done.");
            if (Off) return ToolResult.Error("Change tracking is off in this server (SWMCP_TRACK=off). Nothing was read.");
            IModelDoc2 doc = Sw.RequireDoc(); string title = doc.GetTitle();
            if (doc.GetType() != 1) return ToolResult.Error("sw_changes reads parts; " + title + " is " + (doc.GetType() == 2 ? "an assembly" : doc.GetType() == 3 ? "a drawing" : "not a part") + ". Nothing was read.");
            if (SwMcp.Shared.OpenSketch.Of(doc) != null) return ToolResult.Error("A sketch is open for editing in " + title + ", and the part is not read while a sketch is open. Close the sketch (in SOLIDWORKS, or ask the user to), then call sw_changes again. Nothing was read.");
            try { int cmd; string pm; bool ui; Sw.App.GetRunningCommandInfo(out cmd, out pm, out ui); if (!string.IsNullOrEmpty(pm)) return ToolResult.Error("A PropertyManager page is open in SOLIDWORKS ('" + pm + "'), and the part is not read while it is open. Close it (OK or Cancel), then call sw_changes again. Nothing was read."); }
            catch (CrashException) { throw; }
            catch { }
            if (Faulted()) return ToolResult.Error("SOLIDWORKS raised an internal error earlier in this session, so this server reads no more snapshots until SOLIDWORKS is restarted (the user restarts it). Nothing was read.");
            string key = KeyOf(doc), name = A.S(a, "name", "").Trim();
            if (action == "baseline") return Baseline(doc, key, title, name);
            return Show(doc, key, title, name, A.B(a, "timing", false));
        }

        static string Counts(SwLib.TrackSnap s)
        {
            int ents = 0; foreach (SwLib.SketchPrint p in s.Sketches) ents += p.Entities.Count;
            return s.Features.Count + " features, " + s.Sketches.Count + " sketches (" + ents + " entities), " + s.Dims.Count + " dimensions, " + s.Params.Count + " parameters";
        }

        static ToolResult Show(IModelDoc2 doc, string key, string title, string name, bool timing)
        {
            StringBuilder sb = new StringBuilder();
            SwLib.TrackSnap old = name == "" ? Load(key) : LoadFile(BaselineFile(key, name));
            if (name != "" && old == null) return ToolResult.Error("No baseline '" + name + "' of " + title + ". " + BaselineNames(key) + " Nothing was compared.");
            Stopwatch clock = Stopwatch.StartNew();
            string stamp = SwLib.Track.Stamp(doc); long tStamp = clock.ElapsedMilliseconds;
            clock.Restart(); SwLib.TrackSnap now = DeepOf(doc, key); long tDeep = clock.ElapsedMilliseconds;
            long tDiff = 0; string source = name == "" ? "the last snapshot" : "baseline '" + name + "'";
            if (old == null) sb.Append("No earlier snapshot of " + title + ": this is the first look, so there is nothing to compare. " + (Writes ? "Snapshot taken now (" + Counts(now) + "); changes made in SOLIDWORKS from now on show here and at the head of every call that reads the part.\n" : "This server writes no snapshots (SWMCP_TRACK=" + Mode + ").\n"));
            else
            {
                clock.Restart(); SwLib.TrackDiff d = SwLib.Track.Diff(old, now); tDiff = clock.ElapsedMilliseconds;
                if (d.Empty) sb.Append("Nothing changed in " + title + " since " + When(old.TakenUtc) + Who(old) + " (" + source + ").\n");
                else
                {
                    List<string> lines = d.Lines(0);
                    sb.Append("Changed in " + title + " since " + When(old.TakenUtc) + Who(old) + " (" + source + "), " + lines.Count + (lines.Count == 1 ? " item" : " items") + ":\n");
                    foreach (string l in lines) sb.Append("  " + l + "\n");
                    if (name == "") Record(key, old, now, d, "sw_changes");
                }
                if (old.Dirty && old.SwPid != Sw.Pid) sb.Append("(The state recorded then had unsaved changes and SOLIDWORKS has been restarted since, so a difference can also be an edit of this server's that was never saved.)\n");
            }
            if (name == "")
            {
                string last = LastBlock(key);
                sb.Append(last == null ? "No changes recorded for " + title + " so far.\n" : "Last changes recorded:\n" + last + "\n");
                if (Writes) { now.TakenUtc = DateTime.UtcNow; try { now.Dirty = doc.GetSaveFlag(); } catch { } Write(FileFor(key), now); }
                else sb.Append("(SWMCP_TRACK=" + Mode + ": this server writes no snapshots, so this comparison is not kept.)\n");
            }
            if (timing)
            {
                clock.Restart(); string json = now.ToJson(); long tJson = clock.ElapsedMilliseconds;
                clock.Restart(); SwLib.TrackSnap back = SwLib.TrackSnap.FromJson(json); long tParse = clock.ElapsedMilliseconds;
                SwLib.TrackDiff self = back == null ? null : SwLib.Track.Diff(now, back);
                sb.Append("timing: stamp " + tStamp + " ms, deep snapshot " + tDeep + " ms (" + Counts(now) + ", " + now.SolidBodies + " solid bodies), diff " + tDiff + " ms, JSON " + tJson + " ms (" + json.Length + " characters), parse " + tParse + " ms; " +
                    (self == null ? "JSON ROUND TRIP FAILED (not read back)" : self.Empty ? "JSON round trip: same" : "JSON ROUND TRIP DIFFERS: " + string.Join("; ", self.Lines(6).ToArray())) +
                    "; stamp " + (stamp == now.Stamp ? "matches the snapshot's" : "DIFFERS from the snapshot's (" + stamp + " / " + now.Stamp + ")") + ".\n");
            }
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }

        static ToolResult Baseline(IModelDoc2 doc, string key, string title, string name)
        {
            if (!Writes) return ToolResult.Error("This server runs with SWMCP_TRACK=" + Mode + " and writes no snapshots, so no baseline was kept.");
            if (name == "" || SafeName(name).Trim('_', ' ', '.') == "") return ToolResult.Error("baseline needs name: a short label for the current state of " + title + " (letters, digits, - and _), such as before-rib. Nothing was kept.");
            string head = HeadFor(doc, "sw_changes baseline");
            SwLib.TrackSnap now = Current(doc, key, Load(key));
            now.Key = key; now.SwPid = Sw.Pid; now.ServerPid = MyPid; now.TakenUtc = DateTime.UtcNow;
            try { now.Dirty = doc.GetSaveFlag(); now.Title = doc.GetTitle() ?? ""; now.Path = doc.GetPathName() ?? ""; } catch { }
            string file = BaselineFile(key, name); bool replaced = File.Exists(file);
            Write(file, now); Write(FileFor(key), now);
            return new ToolResult().Text((head != "" ? head + "\n" : "") + "Baseline '" + SafeName(name) + "' of " + title + (replaced ? " replaced" : " kept") + ": " + Counts(now) + ". sw_changes show with name '" + SafeName(name) + "' compares the part with it.");
        }

        static string BaselineNames(string key)
        {
            List<string> n = new List<string>();
            try { if (Directory.Exists(Dir)) foreach (string f in Directory.GetFiles(Dir, Hash(key) + ".baseline-*.json")) { string b = Path.GetFileNameWithoutExtension(f); n.Add("'" + b.Substring(b.IndexOf(".baseline-", StringComparison.Ordinal) + 10) + "'"); } } catch { }
            return n.Count == 0 ? "It has no baselines." : "Its baselines: " + string.Join(", ", n.ToArray()) + ".";
        }

        static ToolResult ListSnapshots()
        {
            List<SwLib.TrackSnap> all = new List<SwLib.TrackSnap>();
            try { if (Directory.Exists(Dir)) foreach (string f in Directory.GetFiles(Dir, "*.json")) { if (Path.GetFileName(f).IndexOf(".baseline-", StringComparison.Ordinal) >= 0) continue; SwLib.TrackSnap s = LoadFile(f); if (s != null) all.Add(s); } }
            catch (Exception e) { return ToolResult.Error("The snapshots in " + Dir + " could not be listed: " + e.Message); }
            if (all.Count == 0) return new ToolResult().Text("No snapshots yet in " + Dir + ". The first call that reads a part takes one.");
            StringBuilder sb = new StringBuilder();
            sb.Append("Snapshots in " + Dir + ": " + all.Count + (all.Count > 30 ? " (the newest 30)" : "") + (Writes ? "" : "; this server writes none (SWMCP_TRACK=" + Mode + ")") + ".\n");
            foreach (SwLib.TrackSnap s in all.OrderByDescending(x => x.TakenUtc).Take(30))
            {
                string where = s.Path != "" ? s.Path : "(never saved, SOLIDWORKS pid " + s.SwPid + ")";
                string by = s.ServerPid == MyPid ? "this server" : "server process " + s.ServerPid;
                string bl = BaselineNames(s.Key); bl = bl.StartsWith("It has no", StringComparison.Ordinal) ? "" : "; " + bl.Replace("Its baselines: ", "baselines ").TrimEnd('.');
                sb.Append("  " + s.Title + ": " + where + ", taken " + When(s.TakenUtc) + " by " + by + ", " + s.Features.Count + " features, " + s.Sketches.Count + " sketches" + (s.Dirty ? ", with unsaved changes" : "") + bl + "\n");
            }
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }
    }
}
