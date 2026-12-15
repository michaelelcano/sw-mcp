// sw_session: start SOLIDWORKS, open / create / close / save documents.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwMcp
{
    public static partial class Session
    {
        // Full paths of files made by this server (kept on disk, so a later server process still knows them) and titles of
        // unsaved documents it made. Titles only mean something in one SOLIDWORKS session (a new session starts again at Part1),
        // so they are kept per SOLIDWORKS process id, in memory only, and dropped when the server attaches to another process.
        public static CreatedSet Created = new CreatedSet();
        public class CreatedSet
        {
            readonly string file = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp", "created.txt");
            HashSet<string> set;
            // Saved files are recorded by path. A document never saved is recorded as #<SOLIDWORKS pid>|<title>, so that a server
            // started again (each MCP client run starts its own) still knows the scratch parts it made; the pid makes the entry
            // lapse when SOLIDWORKS restarts, and SOLIDWORKS does not reuse a PartN title within one process.
            // The file is read again when another server process wrote it since (its write time changed), so a part one server
            // delivered or saved counts as server-created in every other server running at the same time.
            int loadedPid = -1; DateTime loadedStamp = DateTime.MinValue;
            internal static DateTime Stamp(string f) { try { return File.Exists(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue; } catch { return DateTime.MinValue; } }
            void Load() { DateTime st = Stamp(file); if (set != null && loadedPid == Sw.Pid && st == loadedStamp) return; loadedPid = Sw.Pid; loadedStamp = st; set = new HashSet<string>(); try { if (File.Exists(file)) foreach (string l in File.ReadAllLines(file)) { if (IsPath(l)) set.Add(Key(l)); else if (l.StartsWith("#" + Sw.Pid + "|")) set.Add(l.Trim()); } } catch { } }
            static bool IsPath(string s) { return s.IndexOf('\\') >= 0 || s.IndexOf('/') >= 0; }

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetLongPathName(string shortPath, StringBuilder longPath, uint size);
            // Expands 8.3 names (C:\Users\<USER>~1\...) so short and long spellings of one file compare equal. The file itself need not
            // exist: the longest existing folder above it is expanded and the rest kept.
            static string LongPath(string full)
            {
                try
                {
                    string head = full, tail = "";
                    for (int i = 0; i < 64 && !string.IsNullOrEmpty(head); i++)
                    {
                        if (File.Exists(head) || Directory.Exists(head))
                        {
                            StringBuilder sb = new StringBuilder(1024); uint n = GetLongPathName(head, sb, (uint)sb.Capacity);
                            if (n >= sb.Capacity) { sb = new StringBuilder((int)n + 1); n = GetLongPathName(head, sb, (uint)sb.Capacity); }
                            if (n == 0 || n >= sb.Capacity) return full;
                            return tail == "" ? sb.ToString() : Path.Combine(sb.ToString(), tail);
                        }
                        string parent = Path.GetDirectoryName(head); if (string.IsNullOrEmpty(parent) || parent == head) break;
                        string name = Path.GetFileName(head); tail = tail == "" ? name : Path.Combine(name, tail); head = parent;
                    }
                }
                catch { }
                return full;
            }
            // Paths are compared as full, long, lower-case paths; titles as lower-case text.
            public static string Key(string s)
            {
                s = (s ?? "").Trim();
                if (IsPath(s)) { try { s = Path.GetFullPath(s); } catch { } if (s.IndexOf('~') >= 0) s = LongPath(s); } // one key for every spelling of the project root (4.14)
                return s.ToLowerInvariant();
            }
            static string Entry(string s) { string k = Key(s); return IsPath(k) ? k : "#" + Sw.Pid + "|" + k; }
            public bool Contains(string s) { Load(); return set.Contains(Entry(s)); }
            public void Add(string s) { Load(); string k = Entry(s); if (set.Add(k)) { try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.AppendAllText(file, k + "\r\n"); } catch { } } }
            // On attaching to a new SOLIDWORKS: titles recorded under another pid belong to a session that is gone (and a new session
            // reuses Part1...), so they are dropped from memory and from the file; this session's own titles stay.
            public void ForgetTitles()
            {
                Load(); string mine = "#" + Sw.Pid + "|";
                set.RemoveWhere(delegate(string k) { return !IsPath(k) && !k.StartsWith(mine); });
                try
                {
                    if (!File.Exists(file)) return;
                    List<string> keep = new List<string>(); bool dropped = false;
                    foreach (string l in File.ReadAllLines(file)) { if (l.Trim() == "") continue; if (IsPath(l) || l.StartsWith(mine)) keep.Add(l); else dropped = true; }
                    if (dropped) File.WriteAllLines(file, keep.ToArray());
                }
                catch { }
            }
        }

        // Review 2026-12-12 (finding 3): the stamp (FileStamp: write time and length) of each file deliver wrote, by CreatedSet key, kept in
        // delivered.txt beside created.txt so every server process sees it. A delivered file whose stamp no longer matches was changed on
        // the project folder after this server delivered it, so it is the user's edit now: deliver and save_as do not write over it. This server's
        // own later saves of the file keep the stamp in step (Changes.Save, for a file that matched when the call began; save_as here).
        // A server that writes no snapshots (SWMCP_TRACK=read, the "as user" server of the tests) records none, so its saves count as
        // the user's; with SWMCP_TRACK=off nothing keeps the stamp in step. Lines are appended and the last one for a file wins; the file
        // is read again when another server process wrote it since, as created.txt is.
        public static DeliveredSet Delivered = new DeliveredSet();
        public class DeliveredSet
        {
            readonly string file = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp", "delivered.txt");
            Dictionary<string, string> map; DateTime loadedStamp = DateTime.MinValue;
            void Load()
            {
                DateTime st = CreatedSet.Stamp(file); if (map != null && st == loadedStamp) return;
                loadedStamp = st; map = new Dictionary<string, string>();
                try { if (File.Exists(file)) foreach (string l in File.ReadAllLines(file)) { int bar = l.LastIndexOf('|'); if (bar > 0) map[l.Substring(0, bar)] = l.Substring(bar + 1).Trim(); } } catch { }
            }
            // The stamp recorded for path; null when deliver never wrote it (or wrote it before stamps were kept, 2026-12-12).
            public string Of(string path) { Load(); string s; return map.TryGetValue(CreatedSet.Key(path), out s) ? s : null; }
            // Records the stamp the file has now: after deliver wrote it, or this server saved it. Nothing when the file is not there.
            public void Keep(string path)
            {
                string st = FileStamp(path); if (st == null) return;
                Load(); string k = CreatedSet.Key(path), old;
                if (map.TryGetValue(k, out old) && old == st) return;
                map[k] = st;
                try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.AppendAllText(file, k + "|" + st + "\r\n"); } catch { }
            }
            // A file deliver wrote that is there with the stamp recorded for it.
            public bool InStep(string path) { string was = Of(path); return was != null && was == FileStamp(path); }
            // A file deliver wrote that changed since (or is gone); false for a file with no stamp recorded.
            public bool Changed(string path) { string was = Of(path); return was != null && was != FileStamp(path); }
        }

        // A document the server made: by its path once saved, by its title before that.
        public static bool IsCreated(IModelDoc2 d)
        {
            if (d == null) return false; string p = ""; try { p = d.GetPathName(); } catch { }
            return !string.IsNullOrEmpty(p) ? Created.Contains(p) : Created.Contains(d.GetTitle());
        }
        public static string WorkDir { get { return HostConfig.WorkDir; } } // %USERPROFILE%\sw-mcp-work unless sw-mcp.json or SWMCP_WORK_DIR say otherwise (4.14)
        // Z1 (review 2026-12-14): sets the document's unit system to MMGS when its length unit is not mm, and says so. The geometry does
        // not move: units are how values are shown and how the equation manager reports them. "" when it was mm already.
        static string UnitsToMm(IModelDoc2 doc, string what)
        {
            try
            {
                int lin = doc.Extension.GetUserPreferenceInteger((int)swUserPreferenceIntegerValue_e.swUnitsLinear, 0);
                if (lin == (int)swLengthUnit_e.swMM) return "";
                bool ok = doc.Extension.SetUserPreferenceInteger((int)swUserPreferenceIntegerValue_e.swUnitSystem, 0, (int)swUnitSystem_e.swUnitSystem_MMGS);
                int now = doc.Extension.GetUserPreferenceInteger((int)swUserPreferenceIntegerValue_e.swUnitsLinear, 0);
                if (now == (int)swLengthUnit_e.swMM) return "\nUnits: " + what + " was in " + Measure.UnitName(lin) + "; the document is now MMGS (mm, g, s), which the library's parameters need. Nothing moved.";
                return "\nWARNING: " + what + " is in " + Measure.UnitName(lin) + " and setting MMGS did not take (returned " + ok + "; the length unit reads " + Measure.UnitName(now) + "). The library's parameters assume mm: set Document Properties > Units to MMGS before building.";
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; return "\nWARNING: the document's units could not be read (" + Sw.Describe(e) + "); the library's parameters assume mm."; }
        }

        // The same open document: the same object, or the same title and file (two open documents may share a title, 2026-12-12).
        internal static bool SameDoc(IModelDoc2 a, IModelDoc2 b)
        {
            if (a == null || b == null) return false;
            if (object.ReferenceEquals(a, b)) return true;
            return a.GetTitle() == b.GetTitle() && a.GetPathName() == b.GetPathName();
        }

        public static bool InWorkDir(string path) { return CreatedSet.Key(path).StartsWith(CreatedSet.Key(WorkDir).TrimEnd('\\') + "\\", StringComparison.Ordinal); }

        // Tools that change the active document refuse a document the server did not create, unless the user said so.
        public static string UserFileRefusal(IModelDoc2 d, Dictionary<string, object> a, string tool)
        {
            if (d == null || IsCreated(d) || A.B(a, "user_file_ok", false)) return null;
            string p = d.GetPathName();
            return "REFUSED: " + tool + " would change the active document " + d.GetTitle() + (p != "" ? " (" + p + ")" : " (never saved)") + ", which this server did not create, so it counts as the user's own file. Nothing was run. " +
                "Work on a copy: sw_session save_as with copy true into " + WorkDir + ", then sw_session open the copy. Pass user_file_ok true only if the user asked for this document itself to be changed.";
        }

        // Stamps of the files on disk behind open documents the server did not create, to notice a script that wrote one.
        public static Dictionary<string, string> DiskStamps(ISldWorks app)
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            object[] docs = app.GetDocuments() as object[]; if (docs == null) return r;
            foreach (object o in docs)
            {
                try { string p = ((IModelDoc2)o).GetPathName(); if (p == "" || Created.Contains(p) || !File.Exists(p)) continue; FileInfo fi = new FileInfo(p); r[p] = fi.LastWriteTimeUtc.Ticks + ":" + fi.Length; } catch { }
            }
            return r;
        }
        public static string DiskChanges(Dictionary<string, string> before)
        {
            if (before == null) return null; List<string> ch = new List<string>();
            foreach (KeyValuePair<string, string> kv in before)
            {
                try { FileInfo fi = new FileInfo(kv.Key); string now = fi.Exists ? fi.LastWriteTimeUtc.Ticks + ":" + fi.Length : "gone"; if (now != kv.Value) ch.Add(kv.Key + (fi.Exists ? "" : " (deleted)")); } catch { }
            }
            return ch.Count == 0 ? null : "USER FILE ON DISK CHANGED during this call: " + string.Join("; ", ch.ToArray()) + ". The code wrote to a file this server did not create; tell the user.";
        }

        // Saving an assembly or drawing may also write the documents it references (unverified). Lists the open
        // documents it references that this server did not create and that have unsaved changes; null when there are none.
        // If the references cannot be read, every such open document counts.
        internal static string DirtyUserReferences(ISldWorks app, IModelDoc2 doc)   // also sw_exec save true (src/Exec.cs)
        {
            int t = doc.GetType(); if (t != 2 && t != 3) return null;
            HashSet<string> refs = null;
            try
            {
                Array deps = doc.GetDependencies2(true, false, false) as Array;
                if (deps != null)
                {
                    refs = new HashSet<string>();
                    foreach (object o in deps)
                    {
                        string s = Convert.ToString(o); if (string.IsNullOrEmpty(s)) continue;
                        if (s.IndexOf('\\') >= 0) { refs.Add(CreatedSet.Key(s)); refs.Add("name:" + BaseName(Path.GetFileName(s).ToLowerInvariant())); }
                        else refs.Add("name:" + BaseName(s.ToLowerInvariant()));
                    }
                }
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; refs = null; }
            string self = doc.GetTitle(); List<string> hits = new List<string>();
            foreach (IModelDoc2 d in OpenDocs(app))
            {
                string title = d.GetTitle(); if (object.ReferenceEquals(d, doc) || title == self) continue;
                bool dirty = false; try { dirty = d.GetSaveFlag(); } catch { } if (!dirty || IsCreated(d)) continue;
                string p = ""; try { p = d.GetPathName(); } catch { }
                if (refs != null && !((p != "" && refs.Contains(CreatedSet.Key(p))) || refs.Contains("name:" + BaseName(title.ToLowerInvariant())))) continue;
                hits.Add(title + (p != "" ? " (" + p + ")" : ""));
            }
            return hits.Count == 0 ? null : "REFUSED: " + self + " is " + (t == 2 ? "an assembly" : "a drawing") + (refs == null ? ", its references could not be read, and" : " that references") +
                " open documents this server did not create have unsaved changes: " + string.Join("; ", hits.ToArray()) + ". Saving it may also write them, so nothing was saved. " +
                "Ask the user to save or discard those changes in SOLIDWORKS first, or pass user_file_ok true only if the user asked for them to be saved.";
        }

        // PROBES P93: a part whose equations changed while an assembly that uses it is open is refused by Save3 (swGenericSaveError)
        // until the assembly is closed. Each refused part gets a window (Visible, ActivateDoc3: it then stays open when the assembly
        // closes), the components' purpose names go into ComponentReference (they do not survive a reopen otherwise, P94), the assembly
        // is saved and closed, the parts are saved (and the windows opened for them closed again), and the assembly is opened again,
        // made active, its purpose names put back on the tree nodes and saved. Returns the assembly as open now, or null with fail.
        // saved: full paths of the parts saved; still: parts that failed again (left open in their windows, changes kept).
        internal static IModelDoc2 SaveWithAssemblyClosed(ISldWorks app, IModelDoc2 asmDoc, List<IModelDoc2> refused, List<string> saved, List<string> still, out string fail, out string names)
        {
            fail = null; names = "";
            string asmPath = asmDoc.GetPathName(), asmTitle = asmDoc.GetTitle(); int e0 = 0, w0 = 0, err = 0;
            string mnote; string mwhy = MotionCloseGuard(app, asmDoc, out mnote);
            if (mwhy != null)
            {
                fail = "SOLIDWORKS refused to save " + refused.Count + " changed part(s) of " + asmTitle + " while it is open, and the assembly was not closed to save them: " + mwhy + " Nothing else was done.";
                return null;
            }
            int kept = KeepPurposeNames(asmDoc);
            if (!asmDoc.Save3(1, ref e0, ref w0))
            {
                fail = "SOLIDWORKS refused to save " + refused.Count + " changed part(s) of " + asmTitle + " while it is open, and saving the assembly itself failed too (error " +
                    (Enum.GetName(typeof(swFileSaveError_e), e0) ?? e0.ToString()) + "), so it was not closed. Nothing else was done.";
                return null;
            }
            List<KeyValuePair<IModelDoc2, bool>> shown = new List<KeyValuePair<IModelDoc2, bool>>();
            foreach (IModelDoc2 pd in refused)
            {
                bool was = true; try { was = pd.Visible; } catch { }
                try { if (!was) pd.Visible = true; app.ActivateDoc3(pd.GetPathName(), false, DontRebuildOnActivation, ref err); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                shown.Add(new KeyValuePair<IModelDoc2, bool>(pd, was));
            }
            // by path: another open document may share the title, and CloseDoc closes that file only (2026-12-12, sw_session close)
            try { app.CloseDoc(asmPath != "" ? asmPath : asmTitle); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            if (app.GetOpenDocumentByName(asmPath) != null)
            {
                fail = "SOLIDWORKS refused to save " + refused.Count + " changed part(s) of " + asmTitle + " while it is open, and the assembly did not close (CloseDoc), so they could not be saved. The assembly itself was saved.";
                return null;
            }
            foreach (KeyValuePair<IModelDoc2, bool> kv in shown)
            {
                string pp = ""; try { pp = kv.Key.GetPathName(); } catch { }
                int e1 = 0, w1 = 0; bool ok = false;
                try { ok = kv.Key.Save3(1, ref e1, ref w1); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                if (ok) { saved.Add(pp); if (!kv.Value) { try { app.CloseDoc(pp != "" ? pp : kv.Key.GetTitle()); } catch { } } }
                else still.Add(Path.GetFileName(pp) + " (" + (Enum.GetName(typeof(swFileSaveError_e), e1) ?? e1.ToString()) + ")");
            }
            int oe = 0, ow = 0; IModelDoc2 again = null;
            try { again = app.OpenDoc6(asmPath, (int)swDocumentTypes_e.swDocASSEMBLY, (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref oe, ref ow) as IModelDoc2; }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            if (again == null)
            {
                fail = "The changed parts were saved with " + asmTitle + " closed, but opening it again failed (OpenDoc6 error " + oe + "): open " + asmPath + " with sw_session open.";
                return null;
            }
            try { app.ActivateDoc3(asmPath, false, DontRebuildOnActivation, ref err); } catch { }
            Settle(again, 0, true);
            int back = PutPurposeNamesBack(again);
            if (back > 0) { int e2 = 0, w2 = 0; try { again.Save3(1, ref e2, ref w2); } catch { } }
            if (kept > 0 || back > 0) names = ", with its components' purpose names kept (" + back + " put back from ComponentReference)";
            return again;
        }

        // A top-level component whose name is not its file's (a purpose name, set by Asm.Insert or in SOLIDWORKS) and has no component
        // reference gets the name as its reference, which survives closing the assembly (P94). Returns how many were set.
        internal static int KeepPurposeNames(IModelDoc2 asmDoc)
        {
            int n = 0; IAssemblyDoc asm = asmDoc as IAssemblyDoc; if (asm == null) return 0;
            object[] cs = null; try { cs = asm.GetComponents(true) as object[]; } catch { }
            if (cs == null) return 0;
            foreach (object o in cs)
            {
                IComponent2 c = o as IComponent2; if (c == null) continue;
                string nm = "", cp = "", cr = ""; try { nm = c.Name2 ?? ""; cp = c.GetPathName() ?? ""; cr = c.ComponentReference ?? ""; } catch { continue; }
                if (nm == "" || cr != "" || FileBasedName(nm, cp)) continue;
                try { c.ComponentReference = nm; if ((c.ComponentReference ?? "") == nm) n++; } catch { }
            }
            return n;
        }

        // Puts each top-level component's purpose name (its ComponentReference) back on its tree node, where SOLIDWORKS reset it to
        // the file's name (P94), with option 633 held off so a rename can never rename the file (lib/Asm.cs does the same). Returns
        // how many were renamed.
        internal static int PutPurposeNamesBack(IModelDoc2 asmDoc)
        {
            int n = 0; IAssemblyDoc asm = asmDoc as IAssemblyDoc; if (asm == null) return 0;
            object[] cs = null; try { cs = asm.GetComponents(true) as object[]; } catch { }
            if (cs == null) return 0;
            ISldWorks app = Sw.App; bool held = false;
            try
            {
                try { if (app != null && app.GetUserPreferenceToggle(633)) { app.SetUserPreferenceToggle(633, false); held = true; } } catch { }
                foreach (object o in cs)
                {
                    IComponent2 c = o as IComponent2; if (c == null) continue;
                    string nm = "", cp = "", cr = ""; try { nm = c.Name2 ?? ""; cp = c.GetPathName() ?? ""; cr = c.ComponentReference ?? ""; } catch { continue; }
                    if (cr == "" || nm == cr || !FileBasedName(nm, cp)) continue;
                    try
                    {
                        IFeature f = asm.FeatureByName(nm) as IFeature; if (f == null) continue;
                        f.Name = cr; if (c.Name2 == cr && string.Equals(c.GetPathName() ?? "", cp, StringComparison.OrdinalIgnoreCase)) n++;
                    }
                    catch { }
                }
            }
            finally { if (held) { try { app.SetUserPreferenceToggle(633, true); } catch { } } }
            return n;
        }

        // True when name is the file-based component name SOLIDWORKS gives: the file name without extension, a dash and the instance.
        static bool FileBasedName(string name, string path)
        {
            string stem = Path.GetFileNameWithoutExtension(path ?? ""); if (stem == "") return false;
            if (!name.StartsWith(stem + "-", StringComparison.OrdinalIgnoreCase)) return false;
            string rest = name.Substring(stem.Length + 1); int k; return rest.Length > 0 && int.TryParse(rest, out k);
        }

        // The open documents an assembly references that this server created and that have unsaved changes: sw_session save writes
        // them with the assembly. Empty when the references cannot be read.
        static List<IModelDoc2> ServerDirtyReferences(ISldWorks app, IModelDoc2 doc)
        {
            List<IModelDoc2> r = new List<IModelDoc2>(); HashSet<string> refs = new HashSet<string>();
            try
            {
                Array deps = doc.GetDependencies2(true, false, false) as Array;
                if (deps != null) foreach (object o in deps) { string s = Convert.ToString(o); if (!string.IsNullOrEmpty(s) && s.IndexOf('\\') >= 0) refs.Add(CreatedSet.Key(s)); }
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; return r; }
            foreach (IModelDoc2 d in OpenDocs(app))
            {
                if (object.ReferenceEquals(d, doc)) continue; string p = ""; bool dirty = false;
                try { p = d.GetPathName(); dirty = d.GetSaveFlag(); } catch { }
                if (p == "" || !dirty || !refs.Contains(CreatedSet.Key(p)) || !IsCreated(d)) continue;
                r.Add(d);
            }
            return r;
        }

        // After a document switch: clear the selection, redraw and pause with CommandInProgress off, so SOLIDWORKS finishes
        // rebuilding its CommandManager and other UI work now, while no sketch is open (the crash of 2026-12-10, docs/PROBES.md).
        public static void Settle(IModelDoc2 d, int ms, bool clearSelection)
        {
            if (d == null) return;
            if (clearSelection) { try { d.ClearSelection2(true); } catch { } }
            try { d.GraphicsRedraw2(); } catch { }
            Sw.EnsureGuardOff();
            if (ms > 0) Thread.Sleep(ms);
        }
        const int DontRebuildOnActivation = 1; // swRebuildOnActivation_e.swDontRebuildActiveDoc (0 would let SOLIDWORKS ask the user)

        // ---------------------------------------------------------------- motion studies and closing a document (2026-12-15, PROBES P100)
        // SOLIDWORKS 2027 SP0 crashed (access violation in sldanimateu on a pointer overwritten with text: a study used after it was
        // freed) when its prompt "Update Initial Animation State" was answered after the document it belongs to had closed. SOLIDWORKS
        // raises that prompt when a motion study is shown whose start keys no longer match the model (the model was changed on the
        // Model tab since), and again at later events while the study shows, leaving it included. The prompt is posted: it opens 0.2
        // to 1 s after the call that caused it, and the API closes a document under it or before it opens. So no document is closed
        // while one of its motion studies is showing or while that prompt is open. MotionCloseGuard brings the Model tab forward first
        // (IMotionStudyManager.ActivateMotionStudy("Model"); IMotionStudy has no Deactivate) and waits for the prompt while the
        // document is still open; there No ("leave the animation unchanged") is safe and changes nothing in the document, so the guard
        // answers it and the close goes on. A document always opens on its Model tab, so one this server opened and closes in the
        // same call needs no guard. English UI only: the tab is named "Model" and the prompt is known by its English title; on
        // another language the study stays showing and the close is refused. The members are called through IDispatch: this build
        // does not reference SolidWorks.Interop.swmotionstudy.
        public static DateTime MotionScriptEndUtc = DateTime.MinValue;   // when the last sw_exec script that names a motion study returned
        public const string AnimationPromptTitle = "Update Initial Animation State";
        public const string AnimationCrash = "answered after its document has closed, that prompt crashes SOLIDWORKS 2027 SP0 (seen 2026-12-15)";
        const System.Reflection.BindingFlags LateMethod = System.Reflection.BindingFlags.InvokeMethod;
        const System.Reflection.BindingFlags LateProperty = System.Reflection.BindingFlags.GetProperty | System.Reflection.BindingFlags.InvokeMethod;

        static object Late(object o, string member, System.Reflection.BindingFlags how, params object[] args)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(member, how, null, o, args.Length == 0 ? null : args); }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; return null; }
        }

        // The open prompts "Update Initial Animation State" (read from the windows, no API call).
        public static List<DialogInfo> AnimationPrompts()
        {
            List<DialogInfo> r = new List<DialogInfo>();
            foreach (int pid in Sw.RunningPids()) foreach (DialogInfo d in Win.Dialogs(pid))
                if (d.Title.IndexOf(AnimationPromptTitle, StringComparison.OrdinalIgnoreCase) >= 0) r.Add(d);
            return r;
        }
        static DialogInfo WaitAnimationPrompt(int ms)
        {
            DateTime t0 = DateTime.UtcNow;
            while (true)
            {
                List<DialogInfo> p = AnimationPrompts(); if (p.Count > 0) return p[0];
                if ((DateTime.UtcNow - t0).TotalMilliseconds >= ms) return null;
                Thread.Sleep(100);
            }
        }

        // Names of the motion studies of d whose tab is in front; empty for a drawing and when the Model tab is in front.
        internal static List<string> MotionStudiesShowing(IModelDoc2 d)
        {
            List<string> on = new List<string>();
            object msm = null; try { msm = d.Extension.GetMotionStudyManager(); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            object[] names = Late(msm, "GetMotionStudyNames", LateMethod) as object[];
            if (names == null) return on;
            foreach (object n in names)
            {
                string name = n as string; if (string.IsNullOrEmpty(name)) continue;
                object act = Late(Late(msm, "GetMotionStudy", LateMethod, name), "IsActive", LateProperty);
                if (act is bool && (bool)act) on.Add(name);
            }
            return on;
        }

        // Before d is closed (CloseDoc, or a call that ends in one): null when the close may go on, else why not (nothing was closed).
        // note: what was done on the way, for the caller's result ("" when no motion study was showing).
        internal static string MotionCloseGuard(ISldWorks app, IModelDoc2 d, out string note)
        {
            note = "";
            if (d == null) return null;
            int type; string title;
            try { type = d.GetType(); title = d.GetTitle(); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; return null; }
            // A script that touched a motion study a moment ago may have left the prompt on its way (it opens up to 1 s later).
            double since = (DateTime.UtcNow - MotionScriptEndUtc).TotalMilliseconds;
            if (since < 1500) WaitAnimationPrompt((int)(1500 - Math.Max(0, since)));
            if (type != 1 && type != 2)   // a drawing has no motion studies
                return AnimationPrompts().Count > 0 ? AnimationOpenRefusal : null;
            List<string> on = MotionStudiesShowing(d);
            // A prompt that is open while this document shows no study may belong to any document: nothing is closed under it, and the
            // caller answers it. With a study showing, the reads before this point raise it, so it is answered here (else every close
            // would be refused: after No the study still shows, and the next call's reads raise the prompt again).
            if (on.Count == 0) return AnimationPrompts().Count > 0 ? AnimationOpenRefusal : null;
            string studies = "motion " + (on.Count == 1 ? "study" : "studies") + " '" + string.Join("', '", on.ToArray()) + "'";
            string ask = title + " had its " + studies + " showing, and SOLIDWORKS is asking \"" + AnimationPromptTitle + "\" (the study's start keys no longer match the model). ";
            string todo = " Answer it with sw_dialog while the document is open (No leaves the animation as it is), then try again: " + AnimationCrash + ".";
            // CommandInProgress off while SOLIDWORKS is given time to raise its prompt (it does its own UI work with the flag off).
            bool cip = false; try { cip = app.CommandInProgress; if (cip) app.CommandInProgress = false; } catch { }
            try
            {
                object went = null; bool switched = false; int answered = 0, after = -1;
                for (int round = 0; round < 6; round++)
                {
                    List<DialogInfo> open = AnimationPrompts();
                    if (open.Count > 0)
                    {
                        if (answered >= 3) return ask + "The server pressed No " + answered + " times and SOLIDWORKS asked again." + todo;
                        if (!Win.Press(open[0], "No")) return ask + "The server found no button 'No' on it." + todo;
                        DateTime t1 = DateTime.UtcNow; bool gone = false;
                        while (!gone && (DateTime.UtcNow - t1).TotalMilliseconds < 5000) { Thread.Sleep(150); gone = AnimationPrompts().Count == 0; }
                        if (!gone) return ask + "The server pressed No and the prompt is still open." + todo;
                        answered++; continue;
                    }
                    if (!switched)
                    {
                        object msm = null; try { msm = d.Extension.GetMotionStudyManager(); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                        went = Late(msm, "ActivateMotionStudy", LateMethod, "Model"); switched = true;
                        // Seen 2026-12-15: the prompt opens 0.2 to 1 s after the study is shown or left (not at once: it is posted).
                        DateTime t0 = DateTime.UtcNow;
                        if (WaitAnimationPrompt(3000) == null) break;
                        after = (int)(DateTime.UtcNow - t0).TotalMilliseconds; continue;
                    }
                    if (WaitAnimationPrompt(700) == null) break;   // answered on the Model tab, it does not come back
                }
                if (AnimationPrompts().Count > 0) return ask + "The server pressed No " + answered + " times and SOLIDWORKS asked again." + todo;
                List<string> still = MotionStudiesShowing(d);
                if (still.Count > 0)
                    return title + " has its " + studies + " showing, and the Model tab could not be brought forward (IMotionStudyManager.ActivateMotionStudy(\"Model\") gave " +
                        (went == null ? "nothing" : Convert.ToString(went)) + "; the tab has that name on an English SOLIDWORKS). A document closed with a motion study showing can leave SOLIDWORKS asking \"" +
                        AnimationPromptTitle + "\" after the close, and " + AnimationCrash + ". Make it the active document (sw_session activate) or click its Model tab in SOLIDWORKS, then try again.";
                note = "\nThe " + studies + " of " + title + " " + (on.Count == 1 ? "was" : "were") + " showing, so the Model tab was brought forward before the close" +
                    (answered > 0 ? ", and SOLIDWORKS' prompt \"" + AnimationPromptTitle + "\" was answered No" + (answered > 1 ? " (" + answered + " times)" : "") + ", which leaves the animation as it is" +
                        (after >= 0 ? " (it opened " + after + " ms after the tab change)" : "") : "") +
                    ". Closing with a motion study showing can crash SOLIDWORKS 2027 SP0.";
                return null;
            }
            finally { if (cip) { try { app.CommandInProgress = true; } catch { } } }
        }
        const string AnimationOpenRefusal = "SOLIDWORKS is asking \"" + AnimationPromptTitle + "\" (the start keys of a motion study no longer match its model), and no document is closed while that prompt is open: " +
            AnimationCrash + ". Answer it first with sw_dialog (No leaves the animation as it is), then try again.";
        static ToolResult WithNote(ToolResult r, string note)
        {
            if (r == null || string.IsNullOrEmpty(note)) return r;
            foreach (object o in r.Content) { Dictionary<string, object> c = o as Dictionary<string, object>; if (c != null && (string)c["type"] == "text") { c["text"] = (string)c["text"] + note; return r; } }
            return r.Text(note.Trim());
        }

        // Another open document titled like doc (a different file, or a never-saved one), as its path; null when there is none.
        // SOLIDWORKS cannot open a file while another document has its title, so a close-and-reopen would leave doc closed.
        internal static string OtherWithTitle(ISldWorks app, IModelDoc2 doc)
        {
            string title = doc.GetTitle(), own = ""; try { own = doc.GetPathName(); } catch { }
            string ownKey = own != "" ? CreatedSet.Key(own) : null;
            foreach (IModelDoc2 d in OpenDocs(app))
            {
                if (object.ReferenceEquals(d, doc) || !string.Equals(d.GetTitle(), title, StringComparison.OrdinalIgnoreCase)) continue;
                string dp = ""; try { dp = d.GetPathName(); } catch { }
                if (dp != "" && ownKey != null && CreatedSet.Key(dp) == ownKey) continue;
                return dp != "" ? dp : d.GetTitle() + " (never saved)";
            }
            return null;
        }
        public static int Activate(ISldWorks app, string title)
        {
            int err = 0; app.ActivateDoc3(title, false, DontRebuildOnActivation, ref err); return err;
        }
        public static string ActivateNote(int err)
        {
            return err == 0 ? "" : " (ActivateDoc3 reported " + (Enum.GetName(typeof(swActivateDocError_e), err) ?? "error " + err) + ")";
        }

        static readonly string ExeNote = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp", "sldworks-path.txt");

        static string FindExe()
        {
            try { if (File.Exists(ExeNote)) { string p = File.ReadAllText(ExeNote).Trim(); if (File.Exists(p)) return p; } } catch { }
            // Every SLDWORKS.exe under Program Files; when an upgrade left two install trees, the highest FileVersion wins (V1).
            string pf = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles), best = null; System.Version bestV = null;
            foreach (string root in new string[] { pf + "\\Dassault Systemes", pf + "\\SOLIDWORKS Corp" })
            {
                try
                {
                    if (Directory.Exists(root)) foreach (string d in Directory.GetDirectories(root)) foreach (string c in new string[] { d + "\\SOLIDWORKS\\SLDWORKS.exe", d + "\\SLDWORKS.exe" })
                        if (File.Exists(c)) { System.Version v = ExeVersion(c); if (best == null || (v != null && (bestV == null || v > bestV))) { best = c; bestV = v; } }
                }
                catch { }
            }
            return best;
        }
        static System.Version ExeVersion(string f) { try { FileVersionInfo i = FileVersionInfo.GetVersionInfo(f); return new System.Version(i.FileMajorPart, i.FileMinorPart, i.FileBuildPart, i.FilePrivatePart); } catch { return null; } }

        public static ToolResult Run(Dictionary<string, object> a)
        {
            string action = A.S(a, "action", "list");
            if (action == "start") return Start();
            int ms = action == "open" || action == "rebuild" || action == "save_as" || action == "save" || action == "deliver" || action == "restore" || action == "checkpoint" ? 240000 : 60000;
            // deliver (Pack and Go of a large assembly, then the read-back) takes timeout_s as the other long calls do (review 2026-12-12)
            if (action == "deliver") ms = Tools.CallTimeoutMs(a, ms);
            return (ToolResult)Sw.Run("sw_session " + action, ms, delegate { return Do(action, a); });
        }

        static ToolResult Start()
        {
            if (Sw.RunningPids().Length == 0)
            {
                // A SOLIDWORKS in another Windows session cannot be attached to (the Running Object Table is per session), and a second
                // one would need the seat the first one holds.
                int[] other = Sw.OtherSessionPids();
                if (other.Length > 0) return ToolResult.Error("SOLIDWORKS runs in another Windows session (pid " + other[0] + "): this server cannot drive it and does not start a second one (one seat, one machine at a time). Nothing was started.");
                string exe = FindExe(); if (exe == null) return ToolResult.Error("SLDWORKS.exe was not found; start SOLIDWORKS by hand once so its path is remembered.");
                Sw.Forget(); Process.Start(exe); Program.Log("started " + exe);
            }
            DateTime t0 = DateTime.Now; List<string> seen = new List<string>();
            while ((DateTime.Now - t0).TotalSeconds < 240)
            {
                if (Sw.RunningPids().Length > 0 && Sw.LaunchComplete()) break;
                foreach (int pid in Sw.RunningPids()) foreach (DialogInfo d in Win.Dialogs(pid)) { string s = d.ToString(); if (!seen.Contains(s)) seen.Add(s); }
                Thread.Sleep(1500);
            }
            if (!Sw.LaunchComplete())
                return ToolResult.Error("SOLIDWORKS did not finish starting within " + (int)(DateTime.Now - t0).TotalSeconds + " s. " + (Sw.RunningPids().Length == 0 ? "No SLDWORKS process is running (the launcher may be waiting for a sign-in)." : Sw.BlockingText()) + " Use sw_dialog screenshot to look.");
            string body = (string)Sw.Run("attach", 60000, delegate { ISldWorks app = Sw.App; try { Directory.CreateDirectory(Path.GetDirectoryName(ExeNote)); File.WriteAllText(ExeNote, app.GetExecutablePath() + "\\SLDWORKS.exe"); } catch { } return "SOLIDWORKS is ready (revision " + app.RevisionNumber() + ", pid " + Sw.Pid + ") after " + (int)(DateTime.Now - t0).TotalSeconds + " s."; });
            return new ToolResult().Text(body + (seen.Count > 0 ? " Dialogs seen while starting: " + string.Join(" | ", seen.ToArray()) : ""));
        }

        public static List<IModelDoc2> OpenDocs(ISldWorks app)
        {
            List<IModelDoc2> all = new List<IModelDoc2>(); object[] docs = app.GetDocuments() as object[];
            if (docs != null) foreach (object o in docs) all.Add((IModelDoc2)o);
            return all;
        }
        static string BaseName(string t) { foreach (string e in new string[] { ".sldprt", ".sldasm", ".slddrw" }) if (t.EndsWith(e, StringComparison.Ordinal)) return t.Substring(0, t.Length - e.Length); return t; }

        // Exact title first, then exact path; a name without extension only when exactly one document has it.
        static IModelDoc2 Find(ISldWorks app, string name, out string err)
        {
            err = null;
            if (string.IsNullOrEmpty(name)) { IModelDoc2 act = app.ActiveDoc as IModelDoc2; if (act == null) err = "No document is active."; return act; }
            List<IModelDoc2> all = OpenDocs(app); string low = name.Trim().ToLowerInvariant();
            List<IModelDoc2> exact = new List<IModelDoc2>(); foreach (IModelDoc2 d in all) if (d.GetTitle().ToLowerInvariant() == low) exact.Add(d);
            if (exact.Count == 1) return exact[0];
            if (exact.Count > 1)
            {
                List<string> ps = new List<string>(); foreach (IModelDoc2 d in exact) ps.Add(d.GetPathName() != "" ? d.GetPathName() : "(never saved)");
                err = exact.Count + " open documents are titled '" + name.Trim() + "': " + string.Join("; ", ps.ToArray()) + ". Give the full path of the one you mean.";
                return null;
            }
            // A full path names that file only: no fall-back to the file name, which could be another folder's document of the same name
            // (T1's leftover close by title could catch a delivered tb_cover of the same name; 2026-12-12).
            if (Path.IsPathRooted(name.Trim()))
            {
                string key = CreatedSet.Key(name); foreach (IModelDoc2 d in all) { string p = d.GetPathName(); if (p != "" && CreatedSet.Key(p) == key) return d; }
                List<string> open = new List<string>(); foreach (IModelDoc2 d in all) open.Add(d.GetTitle() + (d.GetPathName() != "" ? " (" + d.GetPathName() + ")" : ""));
                err = "No open document at " + name.Trim() + ". Open: " + (open.Count == 0 ? "none" : string.Join("; ", open.ToArray())) + ".";
                return null;
            }
            string b = BaseName(low); List<IModelDoc2> hits = new List<IModelDoc2>();
            foreach (IModelDoc2 d in all) { string p = d.GetPathName(); if (BaseName(d.GetTitle().ToLowerInvariant()) == b || (p != "" && Path.GetFileNameWithoutExtension(p).ToLowerInvariant() == b)) hits.Add(d); }
            if (hits.Count == 1) return hits[0];
            List<string> c = new List<string>(); foreach (IModelDoc2 d in (hits.Count > 0 ? hits : all)) c.Add(d.GetTitle() + (d.GetPathName() != "" ? " (" + d.GetPathName() + ")" : ""));
            err = hits.Count == 0 ? "No open document named '" + name + "'. Open: " + (c.Count == 0 ? "none" : string.Join("; ", c.ToArray())) + "."
                : "'" + name + "' matches " + hits.Count + " open documents: " + string.Join("; ", c.ToArray()) + ". Give the full title with its extension, or the full path.";
            return null;
        }
        public static int DocType(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant(); return e == ".sldprt" || e == ".prtdot" ? 1 : e == ".sldasm" || e == ".asmdot" ? 2 : e == ".slddrw" || e == ".drwdot" ? 3 : 0;
        }

        // load_host / unload_host: ISldWorks.LoadAddIn / UnloadAddIn on SwMcpHost.dll next to sw-mcp.exe, then a check in the Running
        // Object Table that the host is (or is no longer) there. The path argument is ignored: these never load or unload any other
        // DLL (the user's own add-ins included). Refuses to load a DLL that is not registered, or registered for another path, so
        // SOLIDWORKS is never asked to load something it would complain about. unload_host unloads the file the running host reports.
        static ToolResult HostAction(ISldWorks app, string action, Dictionary<string, object> a)
        {
            string path = Host.DllPath;
            string ignored = A.S(a, "path", "") != "" ? " (The path argument is ignored for " + action + ": only " + path + " is used.)" : "";
            string note; bool busy; object h = Host.Find(Sw.Pid, out note, out busy);
            // I2: a busy SOLIDWORKS does not answer Ping, which is not the same as no host: say so instead of loading a second time or
            // reporting nothing to unload.
            if (h == null && busy) return ToolResult.Error("Nothing was " + (action == "load_host" ? "loaded" : "unloaded") + ": " + (note ?? "SOLIDWORKS is busy").TrimEnd('.', ' ') + ", so whether the host is loaded cannot be told. " + Sw.BlockingText() + ignored);
            bool registered; string regPath; string reg = Host.Registration(out registered, out regPath);
            if (action == "load_host")
            {
                if (h != null) return new ToolResult().Text("The host is already loaded. " + Host.StatusLine() + ignored);
                if (!File.Exists(path)) return ToolResult.Error(path + " does not exist; build it with build.ps1. Nothing was loaded." + ignored);
                if (!registered) return ToolResult.Error("Not loaded: SwMcpHost " + reg + ". " + Host.RegisterHint + " Nothing was asked of SOLIDWORKS." + ignored);
                if (!Host.SamePath(regPath, path))
                    return ToolResult.Error("Not loaded: SwMcpHost is registered for " + regPath + ", not for this server's " + path + ". The user runs register-host.ps1 again (elevated) with -Dll \"" + path + "\" to register this one. Nothing was asked of SOLIDWORKS." + ignored);
                int rc = app.LoadAddIn(path);
                h = Host.Find(out note);
                string rcText = "LoadAddIn(" + path + ") returned " + rc + " (" + (Enum.GetName(typeof(swLoadAddinError_e), rc) ?? "unknown code") + ")";
                if (h != null) return new ToolResult().Text(rcText + ". The host is loaded: " + Host.StatusLine() + ignored);
                return ToolResult.Error(rcText + ", but " + (note ?? "").TrimEnd('.', ' ') + ". The host writes %LOCALAPPDATA%\\sw-mcp\\host.log; " + Sw.BlockingText() + ignored);
            }
            if (h == null) return new ToolResult().Text("The host is not loaded (" + (note ?? "").TrimEnd('.', ' ') + "); nothing to unload." + ignored);
            // The file the running host was loaded from (it answered Ping as SwMcpHost, so this is never another add-in).
            string loaded = SwMcp.Shared.HostJson.S(Host.Info, "dll");
            string target = !string.IsNullOrEmpty(loaded) && Path.IsPathRooted(loaded) && string.Equals(Path.GetFileName(loaded), SwMcp.Shared.HostIds.DllName, StringComparison.OrdinalIgnoreCase) && !Host.SamePath(loaded, path) ? loaded : path;
            int urc = app.UnloadAddIn(target);
            h = Host.Find(out note);
            string urcText = "UnloadAddIn(" + target + ") returned " + urc + " (" + (Enum.GetName(typeof(swLoadAddinError_e), urc) ?? "unknown code") + ")";
            if (h == null) return new ToolResult().Text(urcText + ". The host is unloaded: sw_exec now runs scripts out of process and refuses sketching scripts. (SwMcpHost.dll itself stays in SOLIDWORKS' memory, and locked on disk, until SOLIDWORKS exits.)" + ignored);
            return ToolResult.Error(urcText + ", but the host still answers in the Running Object Table." + ignored);
        }

        // I3: scratch parts this server made in this SOLIDWORKS session and never saved (titles PartN). Without names it only lists
        // them; with names it closes exactly those, so the user's own unsaved parts are never closed by a sweep (only when the user
        // asks). A part with changes also needs discard true. A document this server did not create is refused, whatever its title.
        static readonly System.Text.RegularExpressions.Regex ScratchTitle = new System.Text.RegularExpressions.Regex(@"^Part\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static ToolResult CloseScratch(ISldWorks app, Dictionary<string, object> a)
        {
            List<string> names = A.L(a, "names"); string one = A.S(a, "name", "").Trim(); if (one != "") names.Add(one);
            // One read of every open document before anything closes: a closed document's COM object is never touched again, and a
            // name is matched to exactly one document (its title with or without the file extension).
            List<IModelDoc2> docs = OpenDocs(app); List<string> titles = new List<string>(); List<bool> isScratch = new List<bool>(), dirty = new List<bool>(), made = new List<bool>();
            List<string> lines = new List<string>();
            foreach (IModelDoc2 d in docs)
            {
                string t = d.GetTitle(), p = ""; try { p = d.GetPathName(); } catch { }
                bool c = IsCreated(d), sc = p == "" && ScratchTitle.IsMatch(StripExt(t)) && c, dt = d.GetSaveFlag();
                titles.Add(t); isScratch.Add(sc); dirty.Add(dt); made.Add(c);
                if (!sc) continue;
                int nf = 0; try { nf = d.GetFeatureCount(); } catch { }
                lines.Add("  " + t + (dt ? ": has changes" : ": no changes") + ", " + nf + " tree items");
            }
            if (names.Count == 0)
                return new ToolResult().Text(lines.Count == 0 ? "No never-saved scratch part made by this server is open. Nothing was closed."
                    : "Never-saved scratch parts this server made in this SOLIDWORKS session (" + lines.Count + "):\n" + string.Join("\n", lines.ToArray()) +
                      "\nNothing was closed: close_scratch closes only the parts named in names, when the user asked to close them (discard true for one with changes).");
            List<string> closed = new List<string>(), refused = new List<string>(); bool discard = A.B(a, "discard", false); string motionNotes = "";
            HashSet<int> gone = new HashSet<int>(); HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string n0 in names)
            {
                string n = StripExt(n0.Trim()); if (n == "" || !seen.Add(n)) continue;
                List<int> hit = new List<int>();
                for (int i = 0; i < docs.Count; i++) if (!gone.Contains(i) && string.Equals(StripExt(titles[i]), n, StringComparison.OrdinalIgnoreCase)) hit.Add(i);
                if (hit.Count == 0) { refused.Add(n0.Trim() + ": not open"); continue; }
                if (hit.Count > 1) { refused.Add(n0.Trim() + ": " + hit.Count + " open documents have that title, so it is not clear which is meant"); continue; }
                int k = hit[0]; string t = titles[k];
                if (!isScratch[k]) { refused.Add(t + ": not a never-saved scratch part this server made (" + (made[k] ? "it has a file" : "the user's document") + ")"); continue; }
                if (dirty[k] && !discard) { refused.Add(t + ": has changes; pass discard true when the user asked to throw them away"); continue; }
                string mn; string mw = MotionCloseGuard(app, docs[k], out mn);
                if (mw != null) { refused.Add(t + ": " + mw); continue; }
                motionNotes += mn;
                app.CloseDoc(t); gone.Add(k); closed.Add(t);
            }
            IModelDoc2 act = app.ActiveDoc as IModelDoc2;
            string text = (closed.Count > 0 ? "Closed " + string.Join(", ", closed.ToArray()) + " without saving." : "Nothing was closed.") +
                (refused.Count > 0 ? "\nNot closed: " + string.Join("; ", refused.ToArray()) + "." : "") + " Active document now: " + (act == null ? "none" : act.GetTitle()) + "." + motionNotes;
            ToolResult r = new ToolResult().Text(text); r.IsError = refused.Count > 0; return r;
        }
        static string StripExt(string t)
        {
            t = (t ?? "").Trim(); string l = t.ToLowerInvariant();
            foreach (string x in new string[] { ".sldprt", ".sldasm", ".slddrw" }) if (l.EndsWith(x, StringComparison.Ordinal)) return t.Substring(0, t.Length - x.Length);
            return t;
        }

        // The project folder as this host sees it (project_root; default Documents\sw-mcp-projects): docs/DESIGN.md 4.14, Z14.
        static string ProjectRoot { get { return HostConfig.ProjectRoot; } }

        // Issue 16: the folders of dir that do not exist yet, outermost first, added to missing (nothing is created here). Each must be
        // inside the project folder, below its root (the root itself is made only when it is the default one, by ProjectRootReady),
        // or (workOk) inside the work folder; else the refusal.
        public static string MissingFolders(string dir, bool workOk, List<string> missing)
        {
            for (string f = dir; !string.IsNullOrEmpty(f) && !Directory.Exists(f); f = Path.GetDirectoryName(f))
            {
                string rel = HostConfig.ProjectRelative(f);
                if (rel == "") { string why = HostConfig.ProjectRootReady(); if (why != null) return why + "."; break; }
                // The work folder itself counts as inside it: on a fresh VM nothing else makes it before the first render (review 2026-12-12).
                if (rel == null && !(workOk && (InWorkDir(f) || CreatedSet.Key(f).TrimEnd('\\') == CreatedSet.Key(WorkDir).TrimEnd('\\'))))
                    return "Folder does not exist: " + f + ". This server creates folders only inside the project folder " + HostConfig.ProjectRoot + (workOk ? " or the work folder " + WorkDir : "") + ".";
                missing.Insert(0, f);
            }
            return null;
        }

        // Creates the folders MissingFolders listed, outermost first, and records each one made in made (for the result).
        public static void MakeFolders(List<string> missing, List<string> made)
        {
            foreach (string f in missing) { if (Directory.Exists(f)) continue; Directory.CreateDirectory(f); made.Add(f); }
        }

        public static string FoldersMadeText(List<string> made)
        {
            if (made == null || made.Count == 0) return "";
            return made.Count == 1 ? " The folder " + made[0] + " was created." : " The folders " + string.Join(", ", made.ToArray()) + " were created.";
        }

        // Review 2026-12-12 (finding 1): deliver writes into a project's own folder below the project root, never at the root itself.
        static string ProjectRootRefusal { get { return "deliver writes into a project's own folder inside the project folder, such as " + ProjectRoot + "<project>\\, never at its root " + ProjectRoot + " itself. Nothing was copied."; } }
        // The refusal for a file this server delivered that changed in the project folder since (Delivered); then what to do instead.
        static string ChangedRefusal(string path, string instead) { return "REFUSED: " + path + " was changed after this server delivered it, so it is the user's edit now; " + instead; }

        // deliver (G3): saves a part this server built, copies it into the project folder, records the copy as the server's (so
        // open, save and edits treat it as server-made), and opens the copy in place of the work copy: from then on the delivered
        // file is the master (4.10) and the copy in sw-mcp-work is not edited again.
        //   path: a full path under the project root, a folder (ending in \, or existing) or the file to write; name: the document (default active);
        //   overwrite: replace a file this server delivered before; reopen (default true): close the work copy, open the delivered file.
        static ToolResult Deliver(ISldWorks app, Dictionary<string, object> a)
        {
            string ferr; IModelDoc2 doc = Find(app, A.S(a, "name", ""), out ferr); if (doc == null) return ToolResult.Error(ferr);
            string title = doc.GetTitle(), src = doc.GetPathName(); int type = doc.GetType();
            if (type == 2) return DeliverAssembly(app, a, doc);
            if (type != 1) return ToolResult.Error(title + " is " + (type == 3 ? "a drawing" : "not a part") + ": deliver copies parts and assemblies only for now (a drawing also needs the files it references). Nothing was copied.");
            if (src == "") return ToolResult.Error(title + " has never been saved: save_as it into " + WorkDir + " first, then deliver. Nothing was copied.");
            if (SwLib.Vendor.IsVendorDoc(doc)) return ToolResult.Error("REFUSED: " + title + " is a vendor part (by its folder or its PartNo and Vendor properties); vendor files are never delivered or copied. Whoever needs it gets it from its vendor by part number. Nothing was copied.");
            if (!IsCreated(doc)) return ToolResult.Error("REFUSED: " + src + " was not created by this server; deliver copies parts this server built. Nothing was copied.");
            string arg = A.S(a, "path", "").Trim();
            if (arg == "" || !Path.IsPathRooted(arg)) return ToolResult.Error("deliver needs path: a full path in the project folder " + ProjectRoot + ", a folder ending in \\ or the file to write, such as " + ProjectRoot + "bracket\\bracket.SLDPRT. Nothing was copied.");
            string dest = arg.EndsWith("\\") || arg.EndsWith("/") || Directory.Exists(arg) ? Path.Combine(arg, Path.GetFileName(src)) : arg;
            try { dest = Path.GetFullPath(dest); } catch (Exception e) { return ToolResult.Error("path " + arg + " is not a usable path (" + e.Message + "). Nothing was copied."); }
            if (HostConfig.ProjectRelative(dest) == null) return ToolResult.Error("deliver writes only into the project folder " + HostConfig.ProjectRoot + ", not " + dest + ". Nothing was copied.");
            if (HostConfig.ProjectRelative(Path.GetDirectoryName(dest)) == "") return ToolResult.Error(ProjectRootRefusal);   // review 2026-12-12
            string notReady = HostConfig.ProjectRootReady();
            if (notReady != null) return ToolResult.Error(notReady + ". Nothing was copied.");
            if (!string.Equals(Path.GetExtension(dest), ".sldprt", StringComparison.OrdinalIgnoreCase)) return ToolResult.Error("the delivered file must be a .SLDPRT, not " + Path.GetFileName(dest) + ". Nothing was copied.");
            string key = CreatedSet.Key(dest);
            if (key == CreatedSet.Key(src)) return ToolResult.Error(title + " is already " + dest + ". Nothing was copied.");
            bool reopen = A.B(a, "reopen", true);
            string destBase = BaseName(Path.GetFileName(dest).ToLowerInvariant());
            foreach (IModelDoc2 d in OpenDocs(app))
            {
                string dp = ""; try { dp = d.GetPathName(); } catch { }
                if (dp != "" && CreatedSet.Key(dp) == key) return ToolResult.Error(dest + " is open in SOLIDWORKS as " + d.GetTitle() + "; deliver never writes over an open document's file. Close it first. Nothing was copied.");
                // SOLIDWORKS cannot open two parts with the same file name: the work copy is closed first, any other one blocks.
                if (reopen && !object.ReferenceEquals(d, doc) && !(dp != "" && CreatedSet.Key(dp) == CreatedSet.Key(src)) && d.GetType() == 1 && BaseName((dp != "" ? Path.GetFileName(dp) : d.GetTitle()).ToLowerInvariant()) == destBase)
                    return ToolResult.Error("another open part is named " + d.GetTitle() + (dp != "" ? " (" + dp + ")" : "") + ", and SOLIDWORKS cannot open two parts with the same file name, so the delivered file could not be opened. Close that part first, or pass reopen false. Nothing was copied.");
            }
            bool existed = File.Exists(dest);
            if (existed && !A.B(a, "overwrite", false)) return ToolResult.Error("File exists: " + dest + ". Pass overwrite true to replace a file this server delivered, or choose another name. Nothing was copied.");
            if (existed && !Created.Contains(dest)) return ToolResult.Error("REFUSED: " + dest + " exists and was not delivered by this server, so it counts as the user's own file. Choose another name. Nothing was copied.");
            if (existed && Delivered.Changed(dest)) return ToolResult.Error(ChangedRefusal(dest, "deliver into another folder or under another name. Nothing was copied."));
            string dir = Path.GetDirectoryName(dest);
            List<string> toMake = new List<string>();
            string folderBad = MissingFolders(dir, false, toMake);
            if (folderBad != null) return ToolResult.Error(folderBad + " Nothing was copied.");

            // Save first, with save's guards (a part references no other open document, so DirtyUserReferences has nothing to say).
            List<string> notes = new List<string>();
            if (doc.GetSaveFlag())
            {
                Dictionary<string, string> disk = DiskStamps(app); disk.Remove(src);
                bool inStep = Changes.Writes && Delivered.InStep(src);   // a delivered master this server saves stays its own (review 2026-12-12)
                int err = 0, warn = 0; bool saved = doc.Save3(1, ref err, ref warn);
                if (saved && inStep) Delivered.Keep(src);
                string dc = DiskChanges(disk);
                if (!saved) return ToolResult.Error("Save failed, so nothing was delivered: error " + (Enum.GetName(typeof(swFileSaveError_e), err) ?? err.ToString()) + ", warning " + warn + ". " + Sw.BlockingText() + (dc != null ? "\n" + dc : ""));
                notes.Add("saved " + src + " first"); if (dc != null) notes.Add(dc);
            }

            // Copy: read the saved file with sharing, write beside the destination, then move into place. If SOLIDWORKS holds the file
            // without read sharing, SOLIDWORKS writes a copy to a local folder (save_as copy) and that is copied instead.
            List<string> madeDirs = new List<string>(); string tmp = dest + ".sw-mcp-tmp", how = "copied from " + src; long size;
            try
            {
                MakeFolders(toMake, madeDirs);
                if (File.Exists(tmp)) File.Delete(tmp);
                try
                {
                    using (FileStream inp = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (FileStream outp = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        inp.CopyTo(outp);
                    if (new FileInfo(tmp).Length != new FileInfo(src).Length) throw new IOException("the copy is " + new FileInfo(tmp).Length + " bytes, the file " + new FileInfo(src).Length);
                }
                catch (IOException e)
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    string stage = Path.Combine(Path.GetTempPath(), "sw-mcp-deliver"); Directory.CreateDirectory(stage);
                    string local = Path.Combine(stage, Path.GetFileName(dest)); if (File.Exists(local)) File.Delete(local);
                    int err = 0, warn = 0; bool ok = doc.Extension.SaveAs3(local, 0, 3, null, null, ref err, ref warn);
                    if (!ok || !File.Exists(local)) return ToolResult.Error("Could not read " + src + " (" + e.Message + "), and SOLIDWORKS could not write a copy either (error " + (Enum.GetName(typeof(swFileSaveError_e), err) ?? err.ToString()) + "). Nothing was delivered." + FoldersMadeText(madeDirs));
                    File.Copy(local, tmp, true); try { File.Delete(local); } catch { }
                    how = "written as a copy by SOLIDWORKS (" + src + " could not be read: " + e.Message + ")";
                }
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(tmp, dest);
                size = new FileInfo(dest).Length;
            }
            catch (Exception e)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                return ToolResult.Error("Delivery to " + dest + " failed: " + e.Message + (existed && !File.Exists(dest) ? " The earlier delivered file was already removed." : "") + FoldersMadeText(madeDirs) +
                    (notes.Count > 0 ? " (" + string.Join("; ", notes.ToArray()) + ")" : ""));
            }
            Created.Add(dest); Delivered.Keep(dest);
            // D5b (G3, Phase 3): the snapshot under the delivered path, so the user's first edits to the delivered file are reported
            // (also when reopen is false and the work copy stays the active document). A failure is logged; the delivery stands.
            try { Changes.SaveAs(doc, dest); } catch (Exception cx) { if (Sw.LooksDead(cx) || Sw.ServerFault(cx)) throw; Program.Log("Changes.SaveAs after deliver failed: " + Sw.Describe(cx)); }

            StringBuilder sb = new StringBuilder();
            sb.Append("Delivered " + title + " to " + dest + " (" + size + " bytes, " + how + (existed ? ", replacing the earlier delivery" : "") + (madeDirs.Count > 0 ? "; " + (madeDirs.Count == 1 ? "folder" : "folders") + " created: " + string.Join(", ", madeDirs.ToArray()) : "") +
                (notes.Count > 0 ? "; " + string.Join("; ", notes.ToArray()) : "") + ").\n");
            sb.Append("File to open: " + dest + ".\n");
            if (!reopen) { sb.Append("The work copy " + src + " stays open (reopen false): edits to it from now on are not in the delivered file."); return new ToolResult().Text(sb.ToString()); }

            app.CloseDoc(src);   // by path: another open document may share the title (a delivered copy, 2026-12-12)
            string srcKey = CreatedSet.Key(src); bool still = false;
            foreach (IModelDoc2 d in OpenDocs(app)) { string dp = ""; try { dp = d.GetPathName(); } catch { } if (dp != "" && CreatedSet.Key(dp) == srcKey) still = true; }
            if (still)
            {
                sb.Append("The work copy is still loaded (an open assembly or drawing uses it), so the delivered file was not opened: close those, then sw_session open " + dest + ".");
                ToolResult part = new ToolResult().Text(sb.ToString()); part.IsError = true; return part;
            }
            int oerr = 0, owarn = 0; IModelDoc2 nd = app.OpenDoc6(dest, 1, 1, "", ref oerr, ref owarn);
            if (nd == null)
            {
                int rerr = 0, rwarn = 0; IModelDoc2 back = app.OpenDoc6(src, 1, 1, "", ref rerr, ref rwarn);
                if (back != null) { Activate(app, back.GetTitle()); Settle(back, 750, true); }
                sb.Append("Opening the delivered file failed (error " + (Enum.GetName(typeof(swFileLoadError_e), oerr) ?? oerr.ToString()) + ", warning " + owarn + "); " + (back != null ? "the work copy was opened again." : "the work copy could not be opened again either. ") + Sw.BlockingText());
                ToolResult failed = new ToolResult().Text(sb.ToString()); failed.IsError = true; return failed;
            }
            int e2 = Activate(app, nd.GetTitle()); Settle(nd, 750, true);
            bool ro = false; try { ro = nd.IsOpenedReadOnly(); } catch { }
            Snap s = Measure.Take(nd);
            sb.Append("The work copy " + src + " was closed; the delivered file is open as " + nd.GetTitle() + (ro ? " READ-ONLY (unexpected: check the project folder's permissions)" : "") + ActivateNote(e2) +
                " and is the master now: edit it, not the work copy. Rebuild problems: " + (s.Problems.Count == 0 ? "none" : string.Join("; ", s.Problems.ToArray())) + ".");
            ToolResult res = new ToolResult().Text(sb.ToString()); res.IsError = ro; return res;
        }

        // X6 (P74): deliver of an assembly this server built. Pack and Go (IModelDocExtension.GetPackAndGo, the class type PackAndGo,
        // SavePackAndGo) writes the assembly and every document it lists into one folder in the project folder (FlattenToSingleFolder, SetSaveToName),
        // the copies referencing each other there; the work files are not touched (P74). Pack and Go writes every document it lists and
        // this server does not make it leave one out, so an assembly that uses a file this server did not create is refused with the list:
        // a user's file is never copied, and nothing is written over a file this server did not deliver or one changed in the project folder since
        // it delivered it (Delivered). Every file written is recorded as this server's, stamped, and listed; a file Pack
        // and Go writes beyond its list is found by the folder's listing before and after. Then the read-back: SOLIDWORKS opens one
        // document per file name and the delivered files keep the work files' names, so the work assembly is closed (its components
        // unload with it), the delivered one is opened read-only and silently, its components counted against the work assembly's and
        // each one's file checked to be in the delivery folder and not suppressed (a reference SOLIDWORKS cannot find opens suppressed),
        // its linked equation file checked to be in the project folder, it is closed again, and the work assembly is opened again: unlike a
        // delivered part, it stays the copy this server edits. reopen false skips the read-back.
        static ToolResult DeliverAssembly(ISldWorks app, Dictionary<string, object> a, IModelDoc2 doc)
        {
            DateTime t0 = DateTime.UtcNow; int limitMs = Tools.CallTimeoutMs(a, 240000);   // Session.Run's limit for deliver
            string title = doc.GetTitle(), src = doc.GetPathName();
            if (src == "") return ToolResult.Error(title + " has never been saved: save_as it into " + WorkDir + " first, then deliver. Nothing was copied.");
            if (!IsCreated(doc)) return ToolResult.Error("REFUSED: " + src + " was not created by this server; deliver copies assemblies this server built. Nothing was copied.");
            string arg = A.S(a, "path", "").Trim().Trim('"').Trim();
            if (arg == "" || !Path.IsPathRooted(arg))
                return ToolResult.Error("deliver of an assembly needs path: a folder in the project folder " + ProjectRoot + ", ending in \\, such as " + ProjectRoot + "camera\\; Pack and Go writes the assembly and its parts into it. Nothing was copied.");
            string dir;
            try
            {
                if (arg.EndsWith("\\") || arg.EndsWith("/") || Directory.Exists(arg)) dir = arg;
                else
                {
                    if (!string.Equals(Path.GetExtension(arg), ".sldasm", StringComparison.OrdinalIgnoreCase))
                        return ToolResult.Error("path must be a folder ending in \\ (or the .SLDASM to write) for an assembly, not " + arg + ". Nothing was copied.");
                    if (!string.Equals(Path.GetFileName(arg), Path.GetFileName(src), StringComparison.OrdinalIgnoreCase))
                        return ToolResult.Error("Pack and Go writes every file under its own name, so the delivered assembly is " + Path.GetFileName(src) + ", not " + Path.GetFileName(arg) +
                            ". Give the folder (ending in \\), or save_as the work assembly under the name wanted first. Nothing was copied.");
                    dir = Path.GetDirectoryName(arg);
                }
                dir = Path.GetFullPath(dir);
                while (dir.Length > 3 && (dir.EndsWith("\\") || dir.EndsWith("/"))) dir = dir.Substring(0, dir.Length - 1);
            }
            catch (Exception e) { return ToolResult.Error("path " + arg + " is not a usable path (" + e.Message + "). Nothing was copied."); }
            if (HostConfig.ProjectRelative(Path.Combine(dir, "x")) == null) return ToolResult.Error("deliver writes only into the project folder " + HostConfig.ProjectRoot + ", not " + dir + ". Nothing was copied.");
            if (HostConfig.ProjectRelative(dir) == "") return ToolResult.Error(ProjectRootRefusal);   // dir is the drive root when the trim above stops at three characters
            string notReadyA = HostConfig.ProjectRootReady();
            if (notReadyA != null) return ToolResult.Error(notReadyA + ". Nothing was copied.");
            List<string> toMake = new List<string>();
            string folderBad = MissingFolders(dir, false, toMake);
            if (folderBad != null) return ToolResult.Error(folderBad + " Nothing was copied.");
            bool overwrite = A.B(a, "overwrite", false);

            // What Pack and Go would write (P74: GetDocumentNames), checked before anything is saved or written.
            PackAndGo pg = null;
            try { pg = doc.Extension.GetPackAndGo(); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            if (pg == null) return ToolResult.Error("SOLIDWORKS gave no Pack and Go for " + title + " (IModelDocExtension.GetPackAndGo returned null). Nothing was copied.");
            pg.IncludeDrawings = false; pg.IncludeSimulationResults = false; pg.IncludeToolboxComponents = false; pg.FlattenToSingleFolder = true;
            List<string> sources = PackSources(pg);
            if (sources.Count == 0) return ToolResult.Error("Pack and Go listed no documents for " + title + ", so nothing was delivered. Nothing was copied.");
            // Vendor part files (DESIGN Y1) are read and inserted, never copied to anyone, so an assembly that holds them is not delivered.
            List<string> vend = sources.Where(sv => SwLib.Vendor.IsVendorFile(sv)).Select(sv => Path.GetFileName(sv)).ToList();
            if (vend.Count > 0)
                return ToolResult.Error("REFUSED: " + title + " holds vendor part files, which are never delivered or copied: " + string.Join(", ", vend.ToArray()) +
                    ". Deliver the parts this server made one by one (sw_session deliver on each part), or deliver a copy of the assembly without its vendor components " +
                    "(save_as copy true into the work folder, delete them there, deliver that); whoever opens the assembly gets each vendor part from its vendor by part number " +
                    "(sw_inspect components lists them). Nothing was copied.");
            string foreignBad = PackForeign(title, sources); if (foreignBad != null) return ToolResult.Error(foreignBad);
            Dictionary<string, string> byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); List<string> dests = new List<string>();
            foreach (string sn in sources)
            {
                string fn = Path.GetFileName(sn), seen;
                if (byName.TryGetValue(fn, out seen))
                    return ToolResult.Error("Two files the assembly uses have the same name, " + seen + " and " + sn + ", and Pack and Go writes every file into one folder. Save one under another name, use it in the assembly, then deliver again. Nothing was copied.");
                byName[fn] = sn; dests.Add(Path.Combine(dir, fn));
            }
            List<IModelDoc2> open = OpenDocs(app);
            foreach (string d in dests)
            {
                string key = CreatedSet.Key(d);
                foreach (IModelDoc2 od in open)
                {
                    string dp = ""; try { dp = od.GetPathName(); } catch { }
                    if (dp != "" && CreatedSet.Key(dp) == key) return ToolResult.Error(d + " is open in SOLIDWORKS as " + od.GetTitle() + "; deliver never writes over an open document's file. Close it first, or choose another folder. Nothing was copied.");
                }
                if (!File.Exists(d)) continue;
                if (!Created.Contains(d)) return ToolResult.Error("REFUSED: " + d + " exists and was not delivered by this server, so it counts as the user's own file. Choose another folder. Nothing was copied.");
                if (!overwrite) return ToolResult.Error("File exists: " + d + ". Pass overwrite true to replace the files this server delivered there before, or choose another folder. Nothing was copied.");
                if (Delivered.Changed(d)) return ToolResult.Error(ChangedRefusal(d, "deliver into another folder. Nothing was copied."));
            }

            // Save first: the server-made documents Pack and Go lists that have unsaved changes, then the assembly (every one is this
            // server's, checked above; the user's files on disk are watched as save does).
            List<string> notes = new List<string>();
            Dictionary<string, string> disk = DiskStamps(app);
            foreach (IModelDoc2 od in open)
            {
                string dp = ""; try { dp = od.GetPathName(); } catch { }
                string listed; if (dp == "" || CreatedSet.Key(dp) == CreatedSet.Key(src) || !byName.TryGetValue(Path.GetFileName(dp), out listed) || CreatedSet.Key(listed) != CreatedSet.Key(dp)) continue;
                bool dirty = false; try { dirty = od.GetSaveFlag(); } catch { } if (!dirty) continue;
                int e1 = 0, w1 = 0; bool odStep = Changes.Writes && Delivered.InStep(dp);
                bool odSaved = od.Save3(1, ref e1, ref w1); if (odSaved && odStep) Delivered.Keep(dp);
                if (!odSaved) return ToolResult.Error("Saving " + dp + " failed, so nothing was delivered: error " + (Enum.GetName(typeof(swFileSaveError_e), e1) ?? e1.ToString()) + ", warning " + w1 + ". " +
                    (e1 == (int)swFileSaveError_e.swGenericSaveError ? "SOLIDWORKS refuses to save a part whose equations changed while an assembly that uses it is open: run sw_session save on the assembly (it closes the assembly, saves the parts and opens it again), then deliver. " : "") + Sw.BlockingText());
                notes.Add("saved " + dp + " first");
            }
            if (doc.GetSaveFlag())
            {
                int err = 0, warn = 0; bool srcStep = Changes.Writes && Delivered.InStep(src);
                bool saved = doc.Save3(1, ref err, ref warn); if (saved && srcStep) Delivered.Keep(src);
                if (!saved) return ToolResult.Error("Save failed, so nothing was delivered: error " + (Enum.GetName(typeof(swFileSaveError_e), err) ?? err.ToString()) + ", warning " + warn + ". " + Sw.BlockingText());
                notes.Add("saved " + src + " first");
            }

            // Pack and Go writes what it lists when it runs: the list is read again after the saves and must be the one checked above.
            List<string> again = PackSources(pg);
            foreignBad = PackForeign(title, again); if (foreignBad != null) return ToolResult.Error(foreignBad + (notes.Count > 0 ? " (" + string.Join("; ", notes.ToArray()) + ")" : ""));
            HashSet<string> was1 = new HashSet<string>(); foreach (string sn in sources) was1.Add(CreatedSet.Key(sn));
            HashSet<string> now1 = new HashSet<string>(); foreach (string sn in again) now1.Add(CreatedSet.Key(sn));
            if (!was1.SetEquals(now1))
                return ToolResult.Error("Pack and Go listed other documents after the saves than before (" + string.Join("; ", sources.ToArray()) + " against " + string.Join("; ", again.ToArray()) +
                    "), so nothing was delivered. Nothing was copied" + (notes.Count > 0 ? " (" + string.Join("; ", notes.ToArray()) + ")" : "") + ". Call deliver again.");

            // Pack and Go into the folder. What was written is read from the folder itself (each destination's stamp before and after;
            // the project folder's clock may differ from this machine's), with SavePackAndGo's statuses (0 = written, P74) for the reasons.
            Dictionary<string, string> before = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string d in dests) before[d] = FileStamp(d);
            Dictionary<string, string> folderBefore = FolderStamps(dir);   // finding 8: to find a file Pack and Go writes beyond its list
            List<string> madeDirs = new List<string>(); int[] st = null; string fail = null;
            // Pack and Go never writes over a file: with one there it writes nothing and returns status 2 (FileAlreadyExist), with
            // SetSaveToName(true, ..) or SetSaveToName2(true, ..) alike (PROBES P80). So for overwrite, the files this server delivered
            // there before (each checked above: delivered by this server and unchanged since) are moved aside first, deleted once the new
            // file is in place, and moved back for any file Pack and Go did not write. A SOLIDWORKS fault inside Pack and Go puts
            // every earlier file back (RollBackAsides); only this server dying in between leaves one under <name>.swmcp-replaced-<time>.
            List<KeyValuePair<string, string>> asides = new List<KeyValuePair<string, string>>(); HashSet<string> asideKeys = new HashSet<string>();
            // Pack and Go marks the work assembly as changed although nothing in it changed (P80: clean before, changed after, its parts
            // not): with the assembly saved just above, a flag that appears across Pack and Go alone is Pack and Go's, and the read-back
            // below closes the assembly without saving it (its file is the one saved before Pack and Go).
            bool cleanBefore = false, packDirtied = false;
            try
            {
                MakeFolders(toMake, madeDirs);
                string tag = ".swmcp-replaced-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                foreach (string d in dests)
                {
                    if (!File.Exists(d)) continue;
                    // Checked again here: the saves above take time, and a file changed in the project folder meanwhile is the user's (review 2026-12-12).
                    if (Delivered.Changed(d)) { fail = ChangedRefusal(d, "deliver into another folder") ; break; }
                    string aside = d + tag;
                    try { File.Move(d, aside); asides.Add(new KeyValuePair<string, string>(d, aside)); asideKeys.Add(CreatedSet.Key(aside)); }
                    catch (Exception mx) { fail = "Pack and Go does not write over a file, and " + d + " could not be moved aside for the overwrite (" + mx.Message + ")"; break; }
                }
                if (fail == null && !pg.SetSaveToName(true, dir)) fail = "Pack and Go did not take the folder " + dir + " (SetSaveToName returned false)";
                else if (fail == null)
                {
                    try { cleanBefore = !doc.GetSaveFlag(); } catch { }
                    Array sa = doc.Extension.SavePackAndGo(pg) as Array;
                    try { packDirtied = cleanBefore && doc.GetSaveFlag(); } catch { }
                    if (sa != null) { st = new int[sa.Length]; int k = 0; foreach (object o in sa) { int v = -1; try { v = Convert.ToInt32(o); } catch { } st[k++] = v; } }
                }
            }
            catch (Exception e)
            {
                if (Sw.LooksDead(e) || Sw.ServerFault(e))
                {
                    // SOLIDWORKS died or faulted inside Pack and Go: a file at a listed name may be half written, so nothing it wrote is kept
                    // over an earlier delivery. Each such file goes to <name>.swmcp-failed-<time> and the earlier one comes back (review
                    // 2026-12-12); what could not be done goes to server.log, as the reply is the fault's.
                    List<string> rb = RollBackAsides(asides);
                    if (rb.Count > 0) Program.Log("deliver " + src + " -> " + dir + ": Pack and Go faulted; " + string.Join("; ", rb.ToArray()));
                    throw;
                }
                fail = "Pack and Go failed: " + Sw.Describe(e);
            }
            HashSet<string> rewritten = PutAsidesBack(asides, notes);
            string dc = DiskChanges(disk); if (dc != null) notes.Add(dc);
            List<string> written = new List<string>(), notWritten = new List<string>(); string destAsm = null;
            for (int i = 0; i < dests.Count; i++)
            {
                string d = dests[i], real = d;
                try { string[] hit = Directory.GetFiles(dir, Path.GetFileName(d)); if (hit.Length > 0) real = hit[0]; } catch { }
                int code = st != null && i < st.Length ? st[i] : -1;
                string was = before[d], now = FileStamp(real);
                // Written when the file is new or its stamp moved. A status 0 alone does not count (review 2026-12-12, finding 9): the
                // statuses are matched to the files by their order, which P74 did not confirm.
                // A file moved aside for the overwrite and there again now was written by Pack and Go even when its stamp is the old one:
                // Pack and Go copies a document with no unsaved changes keeping its write time (P80), so an unchanged part reads the same.
                bool wrote = now != null && (was == null || was != now || rewritten.Contains(CreatedSet.Key(d)));
                if (!wrote)
                {
                    notWritten.Add(real + (now != null && was != null && code == 0 ? " (Pack and Go reported it written, but the file there is unchanged)" :
                        (code > 0 ? " (Pack and Go status " + code + ")" : "") + (now != null ? ", the file there is from before" : "")));
                    continue;
                }
                Created.Add(real); Delivered.Keep(real); written.Add(real);
                if (CreatedSet.Key(byName[Path.GetFileName(d)]) == CreatedSet.Key(src)) destAsm = real;
            }
            // Finding 8: files that changed in the folder beyond the documents Pack and Go listed (none in P74; an equation file or another
            // reference could be). Which ones cannot be known before the write, and a file new in the folder may be the user's, saved there
            // by someone else while Pack and Go ran: so none is recorded as the server's (verify 2026-12-12), only listed. One that was there
            // and changed was written over: the server's own file when it is in Created and was as this server left it (its stamp is kept),
            // else the user's, which is said (tell the user). With no listing before or after, nothing is classed, and that is said.
            HashSet<string> listedKeys = new HashSet<string>(); foreach (string d in dests) listedKeys.Add(CreatedSet.Key(d));
            List<string> extraWritten = new List<string>(), extraUser = new List<string>();
            Dictionary<string, string> folderAfter = folderBefore == null ? null : FolderStamps(dir);
            if (folderAfter == null) notes.Add("the folder could not be listed " + (folderBefore == null ? "before" : "after") + " Pack and Go, so a file it wrote beyond its list would not show here");
            else foreach (KeyValuePair<string, string> kv in folderAfter)
            {
                if (listedKeys.Contains(CreatedSet.Key(kv.Key)) || asideKeys.Contains(CreatedSet.Key(kv.Key)) || FolderNoise(Path.GetFileName(kv.Key))) continue;
                string was0; bool had = folderBefore.TryGetValue(kv.Key, out was0);
                if (had && was0 == kv.Value) continue;
                if (!had) { extraWritten.Add(kv.Key); continue; }
                // Pack and Go never writes over a file (P80), so a file that was there and changed was changed by someone else: never
                // taken as the server's (review 2026-12-12), only said.
                extraUser.Add(kv.Key);
            }
            if (extraUser.Count > 0) notes.Add("FILE IN THE PROJECT FOLDER CHANGED: " + string.Join("; ", extraUser.ToArray()) + (extraUser.Count == 1 ? " was" : " were") +
                " in the folder before and changed while Pack and Go ran, not by it (Pack and Go does not write over a file); tell the user");
            // D5b, as part deliver does: each delivered part's snapshot under its delivered path, read from the open work part, so the
            // user's first edits to the delivered file are reported. Read under CommandInProgress (as Changes reads); a failure is logged.
            // A deep read takes seconds on a large part (P37), so none is started once half the call's time limit is gone: the rest are
            // named; a change to them in the project folder is still caught by deliver's stamp check (Delivered).
            List<string> noSnap = new List<string>();
            if (written.Count > 0 && Changes.Writes)
            {
                Dictionary<string, IModelDoc2> openByKey = new Dictionary<string, IModelDoc2>();
                foreach (IModelDoc2 od in OpenDocs(app)) { string dp = ""; try { dp = od.GetPathName(); } catch { } if (dp != "") openByKey[CreatedSet.Key(dp)] = od; }
                Sw.GuardEnter("sw_session deliver");
                try
                {
                    foreach (string w in written)
                    {
                        string sp; IModelDoc2 sd; if (!byName.TryGetValue(Path.GetFileName(w), out sp) || !openByKey.TryGetValue(CreatedSet.Key(sp), out sd)) continue;
                        int sdt = 0; try { sdt = sd.GetType(); } catch { } if (sdt != 1) continue;
                        if ((DateTime.UtcNow - t0).TotalMilliseconds > limitMs / 2) { noSnap.Add(Path.GetFileName(w)); continue; }
                        try { Changes.SaveAs(sd, w); } catch (Exception cx) { if (Sw.LooksDead(cx) || Sw.ServerFault(cx)) throw; Program.Log("Changes.SaveAs after deliver failed for " + w + ": " + Sw.Describe(cx)); }
                    }
                }
                finally { Sw.GuardExit(); }
            }
            if (noSnap.Count > 0) notes.Add("no first-edit snapshot of " + string.Join(", ", noSnap.ToArray()) + ", for the time limit: a change made to them in SOLIDWORKS is not reported as the user's when this server opens them");
            string still = ""; try { still = doc.GetPathName(); } catch { }
            if (still != "" && CreatedSet.Key(still) != CreatedSet.Key(src)) notes.Add("WARNING: the open assembly now reads as " + still + " instead of " + src);

            StringBuilder sb = new StringBuilder();
            sb.Append((written.Count > 0 ? "Delivered " + title + " by Pack and Go to " + dir : "NOT DELIVERED: " + title) + " (" + written.Count + " of " + dests.Count + " files written" +
                (madeDirs.Count > 0 ? "; " + (madeDirs.Count == 1 ? "folder" : "folders") + " created: " + string.Join(", ", madeDirs.ToArray()) : "") + (notes.Count > 0 ? "; " + string.Join("; ", notes.ToArray()) : "") + ")" + (written.Count > 0 ? ":" : ".") + "\n");
            foreach (string w in written) sb.Append("  " + w + "\n");
            if (extraWritten.Count > 0)
            {
                sb.Append("Files new in the folder after Pack and Go, beyond the documents it listed (not recorded as this server's: one may be the user's, saved there meanwhile):\n");
                foreach (string w in extraWritten) sb.Append("  " + w + "\n");
            }
            if (fail != null || notWritten.Count > 0 || extraUser.Count > 0)
            {
                sb.Append((fail != null ? fail + ". " : "") + (notWritten.Count > 0 ? "Not written: " + string.Join("; ", notWritten.ToArray()) + ". " : "") + "The work files are unchanged; nothing was opened or closed." + PackFlagNote(packDirtied, src));
                ToolResult bad = new ToolResult().Text(sb.ToString()); bad.IsError = true; return bad;
            }
            if (destAsm == null) destAsm = Path.Combine(dir, Path.GetFileName(src));
            sb.Append("File to open: " + destAsm + ".\n");
            if (!A.B(a, "reopen", true)) { sb.Append("The read-back check was skipped (reopen false): open " + destAsm + " to check it. The work assembly " + src + " stays open and is the copy this server edits." + PackFlagNote(packDirtied, src)); return new ToolResult().Text(sb.ToString()); }

            // The read-back: the delivered assembly opened read-only, its components counted and checked, closed again. From the close of
            // the work assembly on, a finally closes the delivered copy and opens the work assembly again whatever is thrown, then brings
            // back the document that was active before this call when it was another one (deliver with name) (review 2026-12-12,
            // findings 2 and 11: a ServerFault in the read-back left the work assembly closed and the delivered copy active).
            int workAll = 0, workSup = 0;
            object[] wc = ((IAssemblyDoc)doc).GetComponents(false) as object[];
            if (wc != null) foreach (object o in wc) { IComponent2 c = o as IComponent2; if (c == null) continue; workAll++; try { if (c.IsSuppressed()) workSup++; } catch { } }
            string check = null; bool checkBad = false;
            if (doc.GetSaveFlag() && !packDirtied) { sb.Append("The read-back check was skipped: the work assembly has unsaved changes after Pack and Go, so it was not closed. Open " + destAsm + " to check it."); ToolResult r0 = new ToolResult().Text(sb.ToString()); r0.IsError = true; return r0; }
            // The active document when it is not the work assembly: activated by title, or by path when another open document has its title.
            string wasActive = null, wasActiveTitle = null;
            try
            {
                IModelDoc2 ad = app.ActiveDoc as IModelDoc2;
                if (ad != null && !object.ReferenceEquals(ad, doc))
                {
                    string ap = ""; try { ap = ad.GetPathName(); } catch { }
                    if (ap == "" || CreatedSet.Key(ap) != CreatedSet.Key(src)) { wasActiveTitle = ad.GetTitle(); wasActive = ap != "" && OtherWithTitle(app, ad) != null ? ap : wasActiveTitle; }
                }
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            IModelDoc2 nd = null, back = null; string ndPath = destAsm, inFront = null; int rerr = 0, rwarn = 0, e2 = 0; bool triedOpen = false;
            try
            {
                app.CloseDoc(src);   // by path: another open document may share the title. Inside the try: the finally reopens it whatever is thrown

                List<string> blockers = new List<string>(); bool srcLoaded = false;
                foreach (IModelDoc2 od in OpenDocs(app))
                {
                    string dp = ""; try { dp = od.GetPathName(); } catch { }
                    if (dp != "" && CreatedSet.Key(dp) == CreatedSet.Key(src)) srcLoaded = true;
                    string fn = dp != "" ? Path.GetFileName(dp) : od.GetTitle();
                    if (byName.ContainsKey(fn)) blockers.Add(od.GetTitle() + (dp != "" ? " (" + dp + ")" : ""));
                }
                if (srcLoaded) check = "The read-back check was skipped: the work assembly is still loaded (an open assembly or drawing uses it). Close those, then open " + destAsm + " to check it.";
                else if (blockers.Count > 0) check = "The read-back check was skipped: " + string.Join("; ", blockers.ToArray()) + (blockers.Count == 1 ? " is" : " are") + " open with the name of a delivered file, and SOLIDWORKS would use " + (blockers.Count == 1 ? "it" : "them") + " in place of the delivered copies. Close " + (blockers.Count == 1 ? "it" : "them") + ", then open " + destAsm + " to check it.";
                else
                {
                    int oerr = 0, owarn = 0; triedOpen = true; nd = app.OpenDoc6(destAsm, 2, 3, "", ref oerr, ref owarn);   // swDocASSEMBLY; Silent | ReadOnly
                    if (nd == null) { checkBad = true; check = "CHECK FAILED: the delivered assembly did not open (error " + (Enum.GetName(typeof(swFileLoadError_e), oerr) ?? oerr.ToString()) + ", warning " + owarn + "). " + Sw.BlockingText(); }
                    else
                    {
                        try { ndPath = nd.GetPathName(); } catch { }
                        int all = 0, sup = 0; List<string> missing = new List<string>(); string dirKey = CreatedSet.Key(dir);
                        // Finding 8: the equation files the delivered documents are linked to (Asm.LinkAll, P75). Pack and Go keeps the work
                        // copies' link, which may be a file in the work folder on this machine: a link outside the project folder breaks on any other seat.
                        Dictionary<string, List<string>> links = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase); List<string> linkOrder = new List<string>();
                        LinkOf(nd, "the assembly", links, linkOrder);
                        object[] dcs = ((IAssemblyDoc)nd).GetComponents(false) as object[];
                        if (dcs != null) foreach (object o in dcs)
                        {
                            IComponent2 c = o as IComponent2; if (c == null) continue; all++;
                            string cn = "?", cp = ""; bool cs = false; IModelDoc2 cm = null;
                            try { cn = c.Name2; cp = c.GetPathName() ?? ""; cs = c.IsSuppressed(); cm = c.GetModelDoc2() as IModelDoc2; } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                            if (cs) sup++;
                            if (cp == "" || !File.Exists(cp)) missing.Add(cn + " has no file" + (cp != "" ? " (" + cp + ")" : ""));
                            else if (CreatedSet.Key(Path.GetDirectoryName(cp)) != dirKey) missing.Add(cn + " uses " + cp + ", outside " + dir);
                            if (cm != null) LinkOf(cm, cn, links, linkOrder);
                        }
                        if (sup > workSup) missing.Add((sup - workSup) + " more suppressed than in the work assembly (" + sup + " against " + workSup + "; a reference SOLIDWORKS cannot find opens suppressed)");
                        if (all != workAll) missing.Add(all + " components against " + workAll + " in the work assembly");
                        List<string> linkOk = new List<string>();
                        foreach (string f in linkOrder)
                        {
                            string who = "linked into " + string.Join(", ", links[f].ToArray());
                            if (HostConfig.ProjectRelative(f) == null) missing.Add("the equation file " + f + " (" + who + ") is not in the project folder, so the link is broken on any other machine: link the work parts to a file in the project's folder inside the project folder (Asm.LinkAll with that path) and deliver again");
                            else if (!File.Exists(f)) missing.Add("the equation file " + f + " (" + who + ") is not there");
                            else linkOk.Add(f + " (" + who + ")");
                        }
                        checkBad = missing.Count > 0;
                        check = checkBad ? "CHECK FAILED: the delivered assembly opened read-only (warning " + (Enum.GetName(typeof(swFileLoadWarning_e), owarn) ?? owarn.ToString()) + "), but " + string.Join("; ", missing.ToArray()) + "."
                            : "Check: the delivered assembly opened read-only with " + all + " components, as the work assembly has, each from " + dir + "; none missing" +
                              (linkOk.Count > 0 ? "; linked equation file" + (linkOk.Count == 1 ? " " : "s ") + string.Join("; ", linkOk.ToArray()) +  ", in the project folder" : "") + ".";
                    }
                }
            }
            finally
            {
                // Closed by path whenever the open was tried: OpenDoc6 can throw after SOLIDWORKS opened it (a fault out of process), and then
                // nd is null. Anything open at destAsm now was opened by this call, since a delivery to an open destination is refused at
                // the start; and the work assembly cannot open again while a document of its file name is open.
                if (triedOpen)
                {
                    try
                    {
                        string k0 = CreatedSet.Key(nd != null ? ndPath : destAsm);
                        foreach (IModelDoc2 od in OpenDocs(app)) { string dp = ""; try { dp = od.GetPathName(); } catch { } if (dp != "" && CreatedSet.Key(dp) == k0) { app.CloseDoc(dp); break; } }
                    }
                    catch (Exception e) { if (Sw.LooksDead(e)) throw; }
                }
                try { back = app.OpenDoc6(src, 2, 1, "", ref rerr, ref rwarn); } catch (Exception e) { if (Sw.LooksDead(e)) throw; }
                try
                {
                    if (wasActive != null)
                    {
                        inFront = "none"; e2 = Activate(app, wasActive); IModelDoc2 ad2 = app.ActiveDoc as IModelDoc2;
                        if (ad2 != null) { string p2 = ""; try { p2 = ad2.GetPathName(); } catch { } inFront = ad2.GetTitle() + (p2 != "" ? " (" + p2 + ")" : ""); Settle(ad2, 750, false); }   // the user's selection stays
                        bool same = ad2 != null && string.Equals(ad2.GetTitle(), wasActiveTitle, StringComparison.OrdinalIgnoreCase);
                        if (same && wasActive != wasActiveTitle) { string p2 = ""; try { p2 = ad2.GetPathName(); } catch { } same = p2 != "" && CreatedSet.Key(p2) == CreatedSet.Key(wasActive); }
                        if (same) inFront = null;   // null: it is in front again
                    }
                    else if (back != null) { e2 = Activate(app, back.GetTitle()); Settle(back, 750, true); }
                }
                catch (Exception e) { if (Sw.LooksDead(e)) throw; }
            }
            if (nd != null)
            {
                bool ndOpen = false; string ndKey = CreatedSet.Key(ndPath);
                foreach (IModelDoc2 od in OpenDocs(app)) { string dp = ""; try { dp = od.GetPathName(); } catch { } if (dp != "" && CreatedSet.Key(dp) == ndKey) ndOpen = true; }
                if (ndOpen) { checkBad = true; check += " WARNING: it is still open (read-only); close it with sw_session close."; } else check += " It was closed again.";
            }
            sb.Append(check + "\n");
            if (back == null) { checkBad = true; sb.Append("The work assembly " + src + " could not be opened again (error " + (Enum.GetName(typeof(swFileLoadError_e), rerr) ?? rerr.ToString()) + "); open it with sw_session open. " + Sw.BlockingText()); }
            else sb.Append("The work assembly " + src + " was opened again" + (wasActive == null ? ActivateNote(e2) : "") + " and stays the copy this server edits: deliver again (overwrite true) after a change.");
            if (wasActive != null && inFront == null) sb.Append(" " + wasActiveTitle + ", the active document before this call, is in front again.");
            else if (wasActive != null) { checkBad = true; sb.Append(" WARNING: " + wasActiveTitle + ", the active document before this call, could not be brought to the front again" + ActivateNote(e2) + "; the active document is " + inFront + ". Activate it with sw_session activate."); }
            ToolResult res = new ToolResult().Text(sb.ToString()); res.IsError = checkBad; return res;
        }

        // The equation file d is linked to (SwLib.AsmRead.LinkedFile, P75), added to links with who links it (first seen first in order).
        static void LinkOf(IModelDoc2 d, string who, Dictionary<string, List<string>> links, List<string> order)
        {
            string f = SwLib.AsmRead.LinkedFile(d); if (f == null) return;
            List<string> l; if (!links.TryGetValue(f, out l)) { l = new List<string>(); links[f] = l; order.Add(f); }
            if (!l.Contains(who)) l.Add(who);
        }

        // After Pack and Go, each file moved aside for an overwrite: deleted when a new file is in its place, else moved back. What
        // cannot be done is noted (the old file is then left under its aside name). Returns the keys of the files written again.
        static HashSet<string> PutAsidesBack(List<KeyValuePair<string, string>> asides, List<string> notes)
        {
            HashSet<string> again = new HashSet<string>();
            foreach (KeyValuePair<string, string> kv in asides)
            {
                if (File.Exists(kv.Key)) again.Add(CreatedSet.Key(kv.Key));
                if (!File.Exists(kv.Value)) continue;
                try
                {
                    if (File.Exists(kv.Key)) File.Delete(kv.Value);
                    else File.Move(kv.Value, kv.Key);
                }
                catch (Exception e) { notes.Add("the earlier " + Path.GetFileName(kv.Key) + " is left as " + kv.Value + " (" + e.Message + ")"); }
            }
            asides.Clear();
            return again;
        }

        // The work assembly left open after Pack and Go set its changed flag (P80): what that means and how to close it.
        static string PackFlagNote(bool packDirtied, string src)
        {
            return packDirtied ? " SOLIDWORKS marks " + Path.GetFileName(src) + " as changed after Pack and Go although nothing in it changed; its file is as saved before Pack and Go, so close it with discard true." : "";
        }

        // After a SOLIDWORKS fault inside Pack and Go: each file moved aside comes back; a file found at its name (written by the faulted
        // Pack and Go, maybe partly) is renamed <name>.swmcp-failed-<time> first. Returns what was done and what failed, for the log.
        static List<string> RollBackAsides(List<KeyValuePair<string, string>> asides)
        {
            List<string> r = new List<string>(); string tag = ".swmcp-failed-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            foreach (KeyValuePair<string, string> kv in asides)
            {
                if (!File.Exists(kv.Value)) continue;
                try
                {
                    if (File.Exists(kv.Key)) { File.Move(kv.Key, kv.Key + tag); r.Add(kv.Key + " as written moved to " + kv.Key + tag); }
                    File.Move(kv.Value, kv.Key); r.Add(kv.Key + " put back");
                }
                catch (Exception e) { r.Add("the earlier " + kv.Key + " is left as " + kv.Value + " (" + e.Message + ")"); }
            }
            asides.Clear();
            return r;
        }

        // Files no Pack and Go writes: SOLIDWORKS' lock files (~$), a Mac's Finder files in the project folder (.DS_Store, ._*) and Explorer's.
        static bool FolderNoise(string name)
        {
            return name.StartsWith("~$", StringComparison.Ordinal) || name.StartsWith(".", StringComparison.Ordinal) ||
                string.Equals(name, "Thumbs.db", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase);
        }

        // Every file directly in dir with its FileStamp, by full path; empty when the folder is not there (finding 8). Fails closed: null
        // when the folder could not be listed or a file in it could not be read, so a partial listing is never taken for the whole.
        static Dictionary<string, string> FolderStamps(string dir)
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!Directory.Exists(dir)) return File.Exists(dir) ? null : r;
                foreach (string f in Directory.GetFiles(dir)) { string s = FileStamp(f); if (s == null) return null; r[f] = s; }
            }
            catch { return null; }
            return r;
        }

        // The documents Pack and Go would write for the assembly (PackAndGo.GetDocumentNames, P74), as full paths.
        static List<string> PackSources(PackAndGo pg)
        {
            object namesO = null; pg.GetDocumentNames(out namesO);
            List<string> sources = new List<string>(); object[] na = namesO as object[];
            if (na != null) foreach (object o in na) { string sn = Convert.ToString(o); if (!string.IsNullOrEmpty(sn)) sources.Add(sn); }
            return sources;
        }

        // The refusal when Pack and Go would copy a file this server did not create; null when every one is the server's.
        static string PackForeign(string title, List<string> sources)
        {
            List<string> foreign = new List<string>(); foreach (string sn in sources) if (!Created.Contains(sn)) foreign.Add(sn);
            if (foreign.Count == 0) return null;
            return "REFUSED: " + title + " uses " + (foreign.Count == 1 ? "a file" : foreign.Count + " files") + " this server did not create: " + string.Join("; ", foreign.ToArray()) +
                ". Pack and Go copies every file an assembly uses and this server does not make it leave one out, so delivering would copy the user's own " + (foreign.Count == 1 ? "file" : "files") +
                "; each keeps its own path. Nothing was copied. To deliver, work on copies: sw_session save_as with copy true writes a copy into " + WorkDir + "; put the copies in the assembly in place of the originals, then deliver again.";
        }

        // A file's write time and length, or null when it is not there.
        static string FileStamp(string f) { try { FileInfo fi = new FileInfo(f); return fi.Exists ? fi.LastWriteTimeUtc.Ticks + ":" + fi.Length : null; } catch { return null; } }

        static ToolResult Do(string action, Dictionary<string, object> a)
        {
            ISldWorks app = Sw.App; try { if (!File.Exists(ExeNote)) { Directory.CreateDirectory(Path.GetDirectoryName(ExeNote)); File.WriteAllText(ExeNote, app.GetExecutablePath() + "\\SLDWORKS.exe"); } } catch { }
            StringBuilder sb = new StringBuilder(); IModelDoc2 doc;
            switch (action)
            {
                case "list":
                    {
                        object[] docs = app.GetDocuments() as object[]; IModelDoc2 act = app.ActiveDoc as IModelDoc2; sb.Append("Open documents: " + (docs == null ? 0 : docs.Length) + "\n");
                        if (docs != null) foreach (object o in docs) { IModelDoc2 d = (IModelDoc2)o; sb.Append((SameDoc(act, d) ? "  * " : "    ") + d.GetTitle() + " (" + Measure.TypeName(d.GetType()) + (d.GetSaveFlag() ? ", unsaved changes" : "") + (d.IsOpenedReadOnly() ? ", read-only" : "") + ") " + d.GetPathName() + "\n"); }
                        return new ToolResult().Text(sb.ToString());
                    }
                case "open":
                    {
                        string path = A.S(a, "path", ""); if (!File.Exists(path)) return ToolResult.Error("File not found: " + path);
                        int type = DocType(path), err = 0, warn = 0;
                        // A file the server did not create opens read-only unless the caller says otherwise, so SOLIDWORKS itself refuses to save over it.
                        bool mine = Created.Contains(path), ro = A.B(a, "read_only", !mine);
                        if (type == 0) { doc = app.LoadFile4(path, "r", null, ref err) as IModelDoc2; }
                        else doc = app.OpenDoc6(path, type, 1 | (ro ? 2 : 0), "", ref err, ref warn);
                        if (doc == null) return ToolResult.Error("Open failed: error " + (Enum.GetName(typeof(swFileLoadError_e), err) ?? err.ToString()) + ", warning " + warn + ". " + Sw.BlockingText());
                        int e2 = Activate(app, doc.GetTitle()); Settle(doc, 750, true);
                        if (type == 0) Created.Add(doc.GetTitle());
                        bool isRo = false; try { isRo = doc.IsOpenedReadOnly(); } catch { }
                        string roNote = isRo ? (mine ? " read-only" : " read-only (this server did not create the file; pass read_only false to open it for editing)") : "";
                        // PROBES P94: SOLIDWORKS gives every component its file-based name again when an assembly opens; the purpose name
                        // survives in ComponentReference. An assembly this server created and the user can edit gets them back on its tree.
                        string namesNote = "";
                        if (doc.GetType() == 2 && mine && !isRo)
                        {
                            int back = PutPurposeNamesBack(doc);
                            if (back > 0) namesNote = "\n" + back + " component(s) given their purpose names again from ComponentReference (SOLIDWORKS resets them to file names on open); not saved yet.";
                        }
                        return new ToolResult().Text("Opened" + roNote + (warn != 0 ? " (warning " + (Enum.GetName(typeof(swFileLoadWarning_e), warn) ?? warn.ToString()) + ")" : "") + ActivateNote(e2) + ": " + Measure.Describe(Measure.Take(doc)) + namesNote);
                    }
                case "new":
                    {
                        string kind = A.S(a, "kind", "part").ToLowerInvariant(); int pref = kind == "assembly" ? 9 : kind == "drawing" ? 10 : 8;
                        string tpl = A.S(a, "template", ""); if (tpl == "") tpl = app.GetUserPreferenceStringValue(pref);
                        if (string.IsNullOrEmpty(tpl) || !File.Exists(tpl)) return ToolResult.Error("No usable " + kind + " template (default template setting is '" + tpl + "'). Pass template with a full path to a .prtdot/.asmdot/.drwdot file.");
                        int paper = 12; double pw = 0, ph = 0;
                        if (kind == "drawing") { string p = A.S(a, "paper", "A3"); try { paper = (int)Enum.Parse(typeof(swDwgPaperSizes_e), "swDwgPaper" + p + "size", true); } catch { return ToolResult.Error("Unknown paper '" + p + "'. Use A, B, C, D, E, A4, A3, A2, A1 or A0."); } }
                        doc = app.NewDocument(tpl, paper, pw, ph) as IModelDoc2;
                        if (doc == null) return ToolResult.Error("NewDocument returned nothing for template " + tpl + ". " + Sw.BlockingText());
                        Created.Add(doc.GetTitle()); Settle(doc, 500, true);
                        // Z1: the library writes and reads parameters in mm, so a new part or assembly is MMGS whatever the template has.
                        string unitNote = kind == "drawing" ? "" : UnitsToMm(doc, "the template " + Path.GetFileName(tpl));
                        return new ToolResult().Text("New " + kind + " from " + Path.GetFileName(tpl) + ": " + Measure.Describe(Measure.Take(doc)) + unitNote);
                    }
                case "units_mm":
                    {
                        doc = app.ActiveDoc as IModelDoc2; if (doc == null) return ToolResult.Error("No document is active.");
                        if (doc.GetType() == 3) return ToolResult.Error("units_mm is for parts and assemblies. Nothing was changed.");
                        if (!IsCreated(doc)) return ToolResult.Error("REFUSED: " + doc.GetTitle() + " was not created by this server, so its document settings are the user's. Work on a copy (sw_session save_as with copy true). Nothing was changed.");
                        string un = UnitsToMm(doc, doc.GetTitle());
                        return new ToolResult().Text(un == "" ? doc.GetTitle() + " is already in mm. Nothing was changed." : un.Trim());
                    }
                case "activate":
                    {
                        string ferr; doc = Find(app, A.S(a, "name", ""), out ferr); if (doc == null) return ToolResult.Error(ferr);
                        string want = ""; try { want = doc.GetPathName(); } catch { }
                        bool twin = OtherWithTitle(app, doc) != null;
                        if (twin && want == "") return ToolResult.Error("Another open document is titled '" + doc.GetTitle() + "' and this one has no file, so it cannot be brought to the front by path. Nothing changed.");
                        int err = Activate(app, twin ? want : doc.GetTitle()); doc = app.ActiveDoc as IModelDoc2;
                        if (twin)
                        {
                            string ap = ""; try { if (doc != null) ap = doc.GetPathName(); } catch { }
                            if (ap == "" || CreatedSet.Key(ap) != CreatedSet.Key(want))
                                return ToolResult.Error("SOLIDWORKS did not bring " + want + " to the front" + ActivateNote(err) + "; the active document is " + (doc == null ? "none" : doc.GetTitle() + (ap != "" ? " (" + ap + ")" : "")) +
                                    ". Two open documents share its title: bring it to the front in SOLIDWORKS by hand.");
                        }
                        Settle(doc, 750, true);
                        // An assembly made active again gives its components their file-based names (t30 2026-12-14, as on open: P94).
                        string actNames = "";
                        if (doc != null && doc.GetType() == 2 && IsCreated(doc))
                        {
                            bool aro = false; try { aro = doc.IsOpenedReadOnly(); } catch { }
                            int back = aro ? 0 : PutPurposeNamesBack(doc);
                            if (back > 0) actNames = "\n" + back + " component(s) given their purpose names again from ComponentReference (SOLIDWORKS resets them to file names when the assembly is opened or made active again).";
                        }
                        return new ToolResult().Text("Active" + ActivateNote(err) + (twin ? " (by path: " + want + ")" : "") + ": " + Measure.Describe(Measure.Take(doc)) + actNames);
                    }
                case "close":
                    {
                        if (A.S(a, "name", "").Trim() == "") return ToolResult.Error("close needs name: the title or path of the document to close (sw_status lists them). It never closes the active document by default. Nothing was closed.");
                        string ferr; doc = Find(app, A.S(a, "name", ""), out ferr); if (doc == null) return ToolResult.Error(ferr);
                        string title = doc.GetTitle();
                        if (doc.GetSaveFlag() && !A.B(a, "discard", false)) return ToolResult.Error(title + " has unsaved changes. Save it first, or pass discard true to throw the changes away.");
                        if (doc.GetSaveFlag() && !IsCreated(doc) && !A.B(a, "user_file_ok", false)) return ToolResult.Error(title + " has unsaved changes and was not created by this server: discarding them could lose the user's work. Nothing was closed. Pass user_file_ok true only if the user asked for these changes to be thrown away.");
                        int same = 0; foreach (IModelDoc2 d in OpenDocs(app)) if (string.Equals(d.GetTitle(), title, StringComparison.OrdinalIgnoreCase)) same++;
                        string dpath = doc.GetPathName();
                        if (same > 1 && dpath == "") return ToolResult.Error(same + " open documents share the title '" + title + "' and this one has no file, so it cannot be closed by path. Nothing was closed; close it in SOLIDWORKS by hand.");
                        // No document is closed with a motion study showing (MotionCloseGuard). With SWMCP_MOTION_CHECK_ONLY=1 in the
                        // server's environment the guard runs and nothing is closed: tests/t38 proves the guard that way before a real close.
                        string mnote; string mwhy = MotionCloseGuard(app, doc, out mnote);
                        if (mwhy != null) return ToolResult.Error(mwhy + " Nothing was closed.");
                        if (System.Environment.GetEnvironmentVariable("SWMCP_MOTION_CHECK_ONLY") == "1") return new ToolResult().Text("Motion check only, " + title + " was not closed: " + (mnote == "" ? "no motion study was showing." : mnote.Trim()));
                        if (same > 1)
                        {
                            // ISldWorks.CloseDoc takes a full path and closes that file only, with another document of the same title open
                            // (2026-12-12: two t01_plate from different folders; the other stayed open).
                            string key = CreatedSet.Key(dpath); doc = null;
                            app.CloseDoc(dpath);
                            bool still = false; int left = 0;
                            foreach (IModelDoc2 d in OpenDocs(app))
                            {
                                string dp = ""; try { dp = d.GetPathName(); } catch { }
                                if (dp != "" && CreatedSet.Key(dp) == key) still = true;
                                if (string.Equals(d.GetTitle(), title, StringComparison.OrdinalIgnoreCase)) left++;
                            }
                            if (still) return ToolResult.Error(dpath + " is still loaded: an open assembly or drawing that uses it keeps it loaded (its window may have closed), or SOLIDWORKS kept it open. Close those first, or close it in SOLIDWORKS by hand.");
                            IModelDoc2 act2 = app.ActiveDoc as IModelDoc2;
                            return new ToolResult().Text("Closed " + title + " (" + dpath + ", by its path: " + same + " open documents had that title" +
                                (left != same - 1 ? "; " + (same - left) + " of them closed, not 1" : "; the other" + (same > 2 ? "s stay" : " stays") + " open") + "). Active document now: " + (act2 == null ? "none" : act2.GetTitle()) + "." + mnote);
                        }
                        app.CloseDoc(title); IModelDoc2 act = app.ActiveDoc as IModelDoc2;
                        return new ToolResult().Text("Closed " + title + ". Active document now: " + (act == null ? "none" : act.GetTitle()) + "." + mnote);
                    }
                case "close_scratch":
                    return CloseScratch(app, a);
                case "save_as":
                    {
                        doc = Sw.RequireDoc(); string path = A.S(a, "path", ""); if (path == "" || !Path.IsPathRooted(path)) return ToolResult.Error("path must be a full path.");
                        int want = doc.GetType(), got = DocType(path); if (got != want) return ToolResult.Error("The extension does not match a " + Measure.TypeName(want) + " (use sw_export for STEP, DXF, PDF and the like).");
                        if (SwLib.Vendor.IsVendorFile(path) && !SwLib.Vendor.IsConvertedPath(path))
                            return ToolResult.Error("REFUSED: " + path + " is in the vendor library (" + SwLib.Vendor.Root + "), which this server reads and never writes. A vendor STEP converted to a part goes to " + SwLib.Vendor.ConvertedDir + ". Nothing was written.");
                        // Missing folders inside the work folder or the project folder are made, as sw_render save_to makes them
                        // (reported 2026-12-14: save_as refused a new project folder in the work folder). Made only once every refusal below has passed.
                        List<string> saveAsDirs = new List<string>(); string saveAsBad = MissingFolders(Path.GetDirectoryName(path), true, saveAsDirs);
                        if (saveAsBad != null) return ToolResult.Error(saveAsBad);
                        string key = CreatedSet.Key(path);
                        foreach (IModelDoc2 d in OpenDocs(app)) { string dp = d.GetPathName(); if (dp != "" && CreatedSet.Key(dp) == key) return ToolResult.Error(path + " is the file of the open document " + d.GetTitle() + "; save_as never writes over an open document's file. Use save for the active document's own file (it has its own guard), or choose another name."); }
                        bool existed = File.Exists(path);
                        if (existed && !A.B(a, "overwrite", false)) return ToolResult.Error("File exists: " + path + ". Choose another name or pass overwrite true.");
                        if (existed && !Created.Contains(path) && !A.B(a, "user_file_ok", false)) return ToolResult.Error("File exists and was not created by this server: " + path + ". Nothing was written. Choose another name, or pass user_file_ok true only if the user asked for this file to be replaced.");
                        // a delivered file changed in the project folder since (Delivered, review 2026-12-12) is the user's edit, as deliver treats it
                        if (existed && Delivered.Changed(path) && !A.B(a, "user_file_ok", false)) return ToolResult.Error(ChangedRefusal(path, "choose another name. Nothing was written. Pass user_file_ok true only if the user asked for this file to be replaced."));
                        string notInRoots = HostConfig.WriteRootRefusal(path); if (notInRoots != null) return ToolResult.Error(notInRoots);
                        bool copy = A.B(a, "copy", false);
                        if (!A.B(a, "user_file_ok", false)) { string dr = DirtyUserReferences(app, doc); if (dr != null) return ToolResult.Error(dr); }
                        Dictionary<string, string> disk = DiskStamps(app); // the user's files on disk, to notice one written along with this save
                        foreach (string mk in saveAsDirs) Directory.CreateDirectory(mk);
                        int err = 0, warn = 0; bool ok = doc.Extension.SaveAs3(path, 0, copy ? 3 : 1, null, null, ref err, ref warn);
                        string dc = DiskChanges(disk);
                        if (saveAsDirs.Count > 0) dc = "Created folder" + (saveAsDirs.Count == 1 ? " " : "s ") + string.Join(", ", saveAsDirs.ToArray()) + "." + (dc != null ? "\n" + dc : "");
                        bool saveAsDiskChanged = DiskChanges(disk) != null;
                        if (!ok || !File.Exists(path)) return ToolResult.Error("Save failed: error " + (Enum.GetName(typeof(swFileSaveError_e), err) ?? err.ToString()) + ", warning " + warn + ". " + Sw.BlockingText() + (dc != null ? "\n" + dc : ""));
                        if (!existed) Created.Add(path); // a file that was there before stays the user's file
                        if (existed && Delivered.Of(path) != null) Delivered.Keep(path);   // this server's own write over a file it delivered
                        ToolResult res;
                        if (copy) res = new ToolResult().Text("Saved a copy to " + path + " (" + new FileInfo(path).Length + " bytes). The open document is unchanged (" + doc.GetTitle() + "); open the copy with action open to work on it." + (dc != null ? "\n" + dc : ""));
                        else
                        {
                            if (!existed) Created.Add(doc.GetTitle());
                            res = new ToolResult().Text("Saved as " + path + " (" + new FileInfo(path).Length + " bytes). The open document is now " + doc.GetTitle() + "." + (dc != null ? "\n" + dc : ""));
                        }
                        res.IsError = saveAsDiskChanged; return res;
                    }
                case "save":
                    {
                        doc = Sw.RequireDoc(); string path = doc.GetPathName(); if (path == "") return ToolResult.Error("This document has never been saved; use save_as with a path.");
                        if (SwLib.Vendor.IsVendorFile(path)) return ToolResult.Error("REFUSED: " + path + " is a vendor file (" + (SwLib.Vendor.IsConvertedPath(path) ? "converted into " + SwLib.Vendor.ConvertedDir : "in the vendor library " + SwLib.Vendor.Root) + "); vendor files are read and inserted, never saved. Nothing was written.");
                        bool userOk = A.B(a, "user_file_ok", false);
                        if (!Created.Contains(path) && !userOk) return ToolResult.Error(path + " was not created by this server. Saving would overwrite the user's file: use save_as with a new name, or pass user_file_ok true only if the user asked for this file to be saved.");
                        if (!userOk) { string dr = DirtyUserReferences(app, doc); if (dr != null) return ToolResult.Error(dr); }
                        Dictionary<string, string> disk = DiskStamps(app); disk.Remove(path); // this document's own file is meant to change
                        // An assembly's parts that this server created and changed are saved with it, first: a link or a value changed
                        // through the assembly is otherwise in memory only, and the assembly on disk then disagrees with its parts (T9,
                        // 2026-12-14: Save3 of the assembly left six linked parts unsaved, and Save3 with SaveReferenced returned true
                        // and left them unsaved too). A part whose equations changed while the assembly is open is refused by SOLIDWORKS
                        // (PROBES P93): the assembly is then saved and closed, those parts saved, and the assembly opened again.
                        List<string> withIt = new List<string>(), notSaved = new List<string>(); List<IModelDoc2> refused = new List<IModelDoc2>();
                        if (doc.GetType() == 2)
                            foreach (IModelDoc2 od in ServerDirtyReferences(app, doc))
                            {
                                string dp = ""; try { dp = od.GetPathName(); } catch { }
                                int e1 = 0, w1 = 0; bool odOk = false;
                                try { odOk = od.Save3(1, ref e1, ref w1); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                                if (odOk) { disk.Remove(dp); withIt.Add(Path.GetFileName(dp)); } else refused.Add(od);
                            }
                        string reopened = "";
                        if (refused.Count > 0)
                        {
                            List<string> late = new List<string>(); string fail, names;
                            IModelDoc2 again = SaveWithAssemblyClosed(app, doc, refused, late, notSaved, out fail, out names);
                            foreach (string lp in late) { disk.Remove(lp); withIt.Add(Path.GetFileName(lp)); }
                            if (again == null)
                                return ToolResult.Error(fail + (withIt.Count > 0 ? " Saved: " + string.Join(", ", withIt.ToArray()) + "." : "") +
                                    (notSaved.Count > 0 ? " NOT SAVED (still open in their own windows, changes kept): " + string.Join(", ", notSaved.ToArray()) + "." : ""));
                            doc = again;
                            reopened = " SOLIDWORKS refuses to save a part whose equations changed while an assembly that uses it is open, so the assembly was saved and closed, " +
                                (late.Count > 0 ? string.Join(", ", late.Select(x => Path.GetFileName(x)).ToArray()) + " saved, " : "") + "and the assembly opened again" + names + ".";
                        }
                        int err = 0, warn = 0; bool ok = doc.Save3(1, ref err, ref warn);
                        string dc = DiskChanges(disk);
                        string parts = (withIt.Count > 0 ? " Its changed parts that this server created were saved: " + string.Join(", ", withIt.ToArray()) + "." : "") + reopened +
                            (notSaved.Count > 0 ? "\nNOT SAVED: " + string.Join(", ", notSaved.ToArray()) + ". They are open in their own windows with their changes; save each with sw_session save." : "");
                        if (!ok) return ToolResult.Error("Save failed: error " + (Enum.GetName(typeof(swFileSaveError_e), err) ?? err.ToString()) + ", warning " + warn + ". " + Sw.BlockingText() + parts + (dc != null ? "\n" + dc : ""));
                        ToolResult res = new ToolResult().Text("Saved " + path + "." + parts + (dc != null ? "\n" + dc : "")); res.IsError = dc != null || notSaved.Count > 0; return res;
                    }
                case "rebuild":
                    {
                        doc = Sw.RequireDoc(); Snap b = Measure.Take(doc); bool ok = doc.ForceRebuild3(false); Snap s = Measure.Take(doc);
                        return new ToolResult().Text("Forced rebuild returned " + ok + ".\n" + Measure.Delta(b, s));
                    }
                case "deliver":
                    {
                        // The work copy is closed at the end (unless reopen is false): no document is closed with a motion study showing.
                        string dnote = "";
                        if (A.B(a, "reopen", true))
                        {
                            string dferr; IModelDoc2 dd = Find(app, A.S(a, "name", ""), out dferr);
                            if (dd != null) { string dwhy = MotionCloseGuard(app, dd, out dnote); if (dwhy != null) return ToolResult.Error(dwhy + " Nothing was copied."); }
                        }
                        return WithNote(Deliver(app, a), dnote);
                    }
                case "load_host":
                case "unload_host":
                    return HostAction(app, action, a);
                case "undo":
                    {
                        doc = Sw.RequireDoc(); string refuse = UserFileRefusal(doc, a, "sw_session undo"); if (refuse != null) return ToolResult.Error(refuse);
                        Snap b = Measure.Take(doc); int steps = Math.Max(1, A.I(a, "steps", 1)); doc.EditUndo2(steps); Snap s = Measure.Take(doc);
                        return new ToolResult().Text("Undo " + steps + " step(s).\n" + Measure.Delta(b, s));
                    }
            }
            ToolResult more = null; DoMore(action, a, ref more);
            if (more != null) return more;
            return ToolResult.Error("Unknown action '" + action + "'.");
        }

        // Actions defined in other files (K1 checkpoints: src/Checkpoint.cs) set r; a partial method with no body is compiled away.
        static partial void DoMore(string action, Dictionary<string, object> a, ref ToolResult r);
    }

    public static partial class Tools
    {
        // The call's time limit from timeout_s, for sw_session (Session.Run): the one rule every other tool uses (TimeoutMs, src/Tools.cs).
        internal static int CallTimeoutMs(Dictionary<string, object> a, int def) { return TimeoutMs(a, def); }
    }
}
