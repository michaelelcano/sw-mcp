// Parameters shared between parts (docs/DESIGN.md X5; 2026-12-12: no parameter could be shared between parts). One text file of global
// variables, a line "name" = value 'note each, is written from the part that owns the values (Par.Share) and linked into each part that
// uses them (Par.Link, through IEquationMgr.FilePath and LinkToFile); Par.Refresh reads a changed file again. The file holds global
// variables only: a dimension link names a sketch of one part and stays in that part. Linking appends the file's equations to the
// part's own, writes nothing into the file, and a change made in the part to a linked equation does not take (PROBES P75, P75b), so
// the file is the one place a shared value changes. Link still checks what SOLIDWORKS did, and when the file or the part's own
// equations changed, the file is put back, the link removed and the script stopped. Par.Import copies the values once and links
// nothing. C# 5.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static partial class Par
    {
        sealed class FileVar { public string Name, Expr, Note, Line; }   // Name null: a line that is not "name" = ..., kept as it is

        static readonly Regex QuotedRx = new Regex("\"([^\"]+)\"", RegexOptions.CultureInvariant);

        static string FilePathOf(string path, string what)
        {
            string p = (path ?? "").Trim();
            if (p == "") Ctx.Fail(what + " needs the full path of the equation file (a .txt file in the project folder)");
            if (!Path.IsPathRooted(p)) Ctx.Fail(what + ": '" + p + "' is not a full path; give the whole path of the equation file, in the project folder");
            try { p = Path.GetFullPath(p); } catch (Exception e) { Ctx.Fail(what + ": '" + path + "' is not a usable path (" + e.Message + ")"); }
            if (!p.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) Ctx.Fail(what + ": an equation file is a .txt file, not '" + Path.GetFileName(p) + "'");
            return p;
        }

        static bool SamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try { return string.Equals(Path.GetFullPath(a.Trim()), Path.GetFullPath(b.Trim()), StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }

        // created.txt, the server's record of what it made (src/Session.cs CreatedSet): a lower-case full path a line, or #<SOLIDWORKS
        // pid>|<lower-case title> for a document never saved. The server reads each path line through CreatedSet.Key, which also maps an
        // 8.3 spelling; here paths are compared as plain full lower-case paths, so a file named by such a spelling
        // reads as not made by the server and is refused (the safe side).
        static string CreatedFile() { return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp", "created.txt"); }
        static List<string> CreatedLines()
        {
            try { string f = CreatedFile(); if (File.Exists(f)) return File.ReadAllLines(f).Select(l => l.Trim()).Where(l => l != "").ToList(); } catch { }
            return new List<string>();
        }

        // Is the file one this server made?
        internal static bool ServerMade(string path)
        {
            string k; try { k = Path.GetFullPath((path ?? "").Trim()).ToLowerInvariant(); } catch { return false; }
            foreach (string t in CreatedLines())
            {
                if (t.StartsWith("#", StringComparison.Ordinal)) continue;
                try { if (Path.GetFullPath(t).ToLowerInvariant() == k) return true; } catch { }
            }
            return false;
        }

        // Is the never-saved document of this title in this SOLIDWORKS session (pid) one this server made?
        internal static bool ServerMadeTitle(int pid, string title)
        {
            if (pid <= 0 || string.IsNullOrEmpty(title)) return false;
            string k = "#" + pid + "|" + title.Trim().ToLowerInvariant();
            return CreatedLines().Contains(k);
        }

        // Records a file the library made in created.txt, as CreatedSet.Add does (appended, once).
        internal static void RecordMade(string path)
        {
            try
            {
                string k = Path.GetFullPath(path.Trim()).ToLowerInvariant(); if (ServerMade(k)) return;
                string f = CreatedFile(); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.AppendAllText(f, k + "\r\n");
            }
            catch { }
        }

        // The right side without its comment, and the comment.
        static string Bare(string rhs) { string e = rhs ?? ""; int c = CommentAt(e); return (c >= 0 ? e.Substring(0, c) : e).Trim(); }
        static string Comment(string rhs) { string e = rhs ?? ""; int c = CommentAt(e); return c >= 0 ? e.Substring(c + 1).Trim() : null; }
        static List<string> Uses(string expr) { List<string> r = new List<string>(); foreach (Match m in QuotedRx.Matches(Bare(expr))) r.Add(m.Groups[1].Value); return r; }
        static string Squash(string s) { return Regex.Replace(s ?? "", @"\s+", "").ToLowerInvariant(); }

        static List<FileVar> ReadVars(string path)
        {
            List<FileVar> r = new List<FileVar>();
            foreach (string raw in File.ReadAllLines(path))
            {
                string t = raw.Trim(); if (t == "") continue;
                FileVar v = new FileVar(); v.Line = t; string l, rh;
                if (SplitEquation(t, out l, out rh)) { v.Name = l; v.Expr = Bare(rh); v.Note = Comment(rh); }
                r.Add(v);
            }
            return r;
        }

        static string LineOf(FileVar v) { return "\"" + v.Name + "\" = " + v.Expr + (string.IsNullOrEmpty(v.Note) ? "" : " '" + v.Note); }

        // Each variable after the ones it uses; a loop fails.
        static List<FileVar> InOrder(List<FileVar> vs)
        {
            HashSet<string> names = new HashSet<string>(vs.Select(q => q.Name), StringComparer.OrdinalIgnoreCase);
            List<FileVar> r = new List<FileVar>(); HashSet<string> done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int pass = 0; pass <= vs.Count && r.Count < vs.Count; pass++)
                foreach (FileVar v in vs)
                    if (!done.Contains(v.Name) && Uses(v.Expr).All(u => done.Contains(u) || !names.Contains(u))) { r.Add(v); done.Add(v.Name); }
            if (r.Count < vs.Count) Ctx.Fail("the parameters " + string.Join(", ", vs.Where(q => !done.Contains(q.Name)).Select(q => q.Name).ToArray()) + " refer to each other in a loop");
            return r;
        }

        // Writes these global variables of the active document (all of them when none is named) into the equation file at path, which is
        // made if it does not exist. Variables already in the file keep their place unless named here, which replaces them. A variable
        // that names a dimension is refused (another part does not have it), and so is one that uses a variable neither shared here nor
        // already in the file.
        // The user's files are read-only (review 2026-12-12: a script could rewrite the user's own equation file, or write at the project folder's
        // root). A script sees the work folder (Vendor.WorkDir, compiled into it from the host settings) but not the project folder
        // (project_root is read by sw-mcp.exe only), so Share refuses what it can tell: a path at the root of a drive or network share,
        // and an existing file this server did not write (created.txt), wherever it is. It does not hold a script to those two folders
        // (audit 2026-12-14, B9: that needs project_root in the script's host facts). A file it makes is recorded in created.txt as the
        // server records its own. sw_parameters share runs its own check (src/Params.cs ShareFileRefusal) and calls ShareChecked.
        public static void Share(string path, params string[] names) { ShareTo(path, names, true); }

        // sw_parameters share, after ShareFileRefusal, which knows the work folder and the share root; the server records the file in
        // Session.Created itself. Only sw-mcp.exe's own copy of the library skips the guard: in a script's copy (compiled into the script,
        // run inside SOLIDWORKS or out of process) the entry assembly is another, and this is Share.
        internal static void ShareChecked(string path, string[] names)
        {
            bool server = false; try { server = typeof(Par).Assembly == System.Reflection.Assembly.GetEntryAssembly(); } catch { }
            ShareTo(path, names, !server);
        }

        static void ShareTo(string path, string[] names, bool guard)
        {
            string p = FilePathOf(path, "Par.Share");
            bool had = File.Exists(p);
            if (guard)
            {
                string dir = Path.GetDirectoryName(p) ?? "", root = Path.GetPathRoot(p) ?? "";
                if (dir == "" || string.Equals(dir.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    Ctx.Fail("Par.Share writes the equation file into a project folder or the work folder, never at the root of " + root + " (" + p + ")");
                if (had && !ServerMade(p))
                    Ctx.Fail(p + " exists and this server did not write it (it is not in %LOCALAPPDATA%\\sw-mcp\\created.txt), so it counts as the user's file and Par.Share does not rewrite it. Give a new .txt name in the project folder or the work folder");
            }
            List<ParInfo> all = ParRead.List(), pick = new List<ParInfo>();
            if (names == null || names.Length == 0) pick.AddRange(all);
            else foreach (string n in names) { ParInfo hit = all.FirstOrDefault(q => string.Equals(q.Name, (n ?? "").Trim().Trim('"'), StringComparison.OrdinalIgnoreCase)); if (hit == null) Ctx.Fail("there is no parameter '" + n + "' in this part to share"); if (!pick.Contains(hit)) pick.Add(hit); }
            if (pick.Count == 0) Ctx.Fail("this part has no parameters to share (Par.Set makes one)");
            List<FileVar> file = File.Exists(p) ? ReadVars(p) : new List<FileVar>();
            // Only an equation file is rewritten: every line "name" = value or a ' comment. Any other text file (notes.txt) is refused
            // whole rather than reordered (review 2026-12-12).
            FileVar odd = file.FirstOrDefault(q => q.Name == null && !q.Line.StartsWith("'"));
            if (odd != null) Ctx.Fail(p + " is not an equation file: the line '" + (odd.Line.Length > 60 ? odd.Line.Substring(0, 60) + "..." : odd.Line) + "' is neither \"name\" = value nor a ' comment. Par.Share rewrites only equation files; give a new .txt path in the project folder");
            HashSet<string> have = new HashSet<string>(file.Where(q => q.Name != null).Select(q => q.Name), StringComparer.OrdinalIgnoreCase);
            HashSet<string> sharing = new HashSet<string>(pick.Select(q => q.Name), StringComparer.OrdinalIgnoreCase);
            foreach (ParInfo x in pick)
                foreach (string u in Uses(x.Expression))
                {
                    if (u.IndexOf('@') >= 0) Ctx.Fail(x.Name + " = " + x.Expression + " names the dimension \"" + u + "\" of this part, which another part does not have: share a value, or an expression of other parameters");
                    if (!sharing.Contains(u) && !have.Contains(u)) Ctx.Fail(x.Name + " = " + x.Expression + " uses \"" + u + "\", which is neither shared here nor in " + Path.GetFileName(p) + ": share it too (Par.Share(path, ..., \"" + u + "\"))");
                }
            List<string> other = file.Where(q => q.Name == null).Select(q => q.Line).ToList();
            List<FileVar> vars = new List<FileVar>(); List<string> said = new List<string>();
            foreach (FileVar v in file) if (v.Name != null && !sharing.Contains(v.Name)) vars.Add(v);
            foreach (ParInfo x in pick) { FileVar v = new FileVar(); v.Name = x.Name; v.Expr = x.Expression; v.Note = x.Note; vars.Add(v); said.Add(x.Name + " = " + x.Expression); }
            List<string> lines = new List<string>(other); foreach (FileVar v in InOrder(vars)) lines.Add(LineOf(v));
            // Checked outside the try: Ctx.Fail throws, and the catch below would wrap its message in "could not write".
            string folder = Path.GetDirectoryName(p);
            if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder)) Ctx.Fail("the folder " + folder + " does not exist; Par.Share makes no folders (sw_parameters share makes them in the project folder or the work folder)");
            try { File.WriteAllText(p, string.Join("\r\n", lines.ToArray()) + "\r\n"); }
            catch (Exception e) { Ctx.Fail("could not write " + p + ": " + e.Message); }
            // A new file is recorded whichever copy of the library wrote it: sw_parameters share (guard off) adds to Session.Created only
            // files outside the work folder, and a later script's Par.Share must find a work-folder file it made too. RecordMade skips a
            // path already listed. A file that was there passed the guard (or the server's own check), so it is the server's already.
            if (!had) RecordMade(p);
            string linked = LinkedFile(); bool self = linked != null && SamePath(linked, p);
            Ctx.Print("Shared " + pick.Count + " parameter" + (pick.Count == 1 ? "" : "s") + " to " + p + ": " + string.Join(", ", said.ToArray()) + "; the file holds " + vars.Count + "." +
                (self ? " This part is linked to that file: Par.Refresh() reads it back." : ""));
        }

        // Copies variables from the equation file into the active document (all of them when none is named; the variables they use come
        // along), as Par.Set does: an existing variable takes the file's expression, so geometry it drives moves, and each change is said.
        // Returns the changes. Links nothing.
        public static List<string> Import(string path, params string[] names)
        {
            string p = FilePathOf(path, "Par.Import");
            List<FileVar> take = Chosen(p, names, "Par.Import");
            List<string> ch = CopyIn(take);
            Ctx.Print("Imported " + take.Count + " parameter" + (take.Count == 1 ? "" : "s") + " from " + p + (ch.Count > 0 ? ": " + string.Join("; ", ch.ToArray()) : ": this part already had the same expressions") + ". Not linked: Par.Import again after the file changes.");
            return ch;
        }

        static List<FileVar> Chosen(string p, string[] names, string what)
        {
            if (!File.Exists(p)) Ctx.Fail(what + ": there is no equation file " + p + " (Par.Share writes one from the part that owns the values)");
            List<FileVar> file = ReadVars(p).Where(q => q.Name != null).ToList();
            if (file.Count == 0) Ctx.Fail(what + ": " + p + " holds no \"name\" = value lines");
            Dictionary<string, FileVar> by = new Dictionary<string, FileVar>(StringComparer.OrdinalIgnoreCase); foreach (FileVar v in file) by[v.Name] = v;
            List<FileVar> take = new List<FileVar>(); HashSet<string> got = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Queue<string> want = new Queue<string>();
            if (names == null || names.Length == 0) foreach (FileVar v in file) want.Enqueue(v.Name);
            else foreach (string n in names) { string k = (n ?? "").Trim().Trim('"'); if (!by.ContainsKey(k)) Ctx.Fail(what + ": " + Path.GetFileName(p) + " has no parameter '" + n + "' (it has " + string.Join(", ", file.Select(q => q.Name).ToArray()) + ")"); want.Enqueue(k); }
            while (want.Count > 0)
            {
                string k = want.Dequeue(); if (!got.Add(k)) continue; FileVar v = by[k]; take.Add(v);
                foreach (string u in Uses(v.Expr))
                {
                    if (u.IndexOf('@') >= 0) Ctx.Fail(what + ": " + v.Name + " = " + v.Expr + " in " + Path.GetFileName(p) + " names a dimension, which belongs to one part: the file can share values and expressions of its own parameters only");
                    if (!by.ContainsKey(u)) Ctx.Fail(what + ": " + v.Name + " = " + v.Expr + " uses \"" + u + "\", which is not in " + Path.GetFileName(p));
                    want.Enqueue(u);
                }
            }
            return InOrder(take);
        }

        // Writes the file's variables into the part; returns "name: was -> now" for each one that changed or is new.
        static List<string> CopyIn(List<FileVar> take)
        {
            IEquationMgr em = EM(); List<string> ch = new List<string>();
            foreach (FileVar v in take)
            {
                int i = Find(v.Name); double was = double.NaN; string old = null;
                if (i >= 0)
                {
                    if (em.get_GlobalVariable(i) == false) Ctx.Fail("'" + v.Name + "' is a dimension link in this part, not a global variable: the file's " + v.Name + " cannot take its place");
                    string l, r; SplitEquation(em.get_Equation(i), out l, out r); old = Bare(r);
                    if (Squash(old) == Squash(v.Expr)) continue;
                    was = em.get_Value(i);
                }
                Write(v.Name, v.Expr, v.Note);
                double now = double.NaN; try { em.EvaluateAll(); now = em.get_Value(Find(v.Name)); } catch { }
                ch.Add(i < 0 ? "new " + v.Name + " = " + v.Expr : v.Name + " " + old + " -> " + v.Expr + (double.IsNaN(was) || double.IsNaN(now) ? "" : " (" + Ctx.N(was) + " -> " + Ctx.N(now) + ")"));
            }
            em.EvaluateAll();
            return ch;
        }

        // The equation file the active document is linked to, or null.
        public static string LinkedFile()
        {
            try { IModelDoc2 d = Ctx.Model(); IEquationMgr em = d == null ? null : d.GetEquationMgr() as IEquationMgr; if (em != null && em.LinkToFile) { string f = em.FilePath; return string.IsNullOrEmpty(f) ? null : f; } }
            catch { }
            return null;
        }

        static List<string> EqTexts(IEquationMgr em) { List<string> r = new List<string>(); int n = em.GetCount(); for (int i = 0; i < n; i++) r.Add(em.get_Equation(i)); return r; }
        static List<double> EqValues(IEquationMgr em) { List<double> r = new List<double>(); int n = em.GetCount(); for (int i = 0; i < n; i++) { double v = double.NaN; try { v = em.get_Value(i); } catch { } r.Add(v); } return r; }

        static void LinkOff(IEquationMgr em, string oldPath)
        {
            try { em.LinkToFile = false; } catch { }
            try { em.FilePath = oldPath ?? ""; } catch { }
        }

        // The linked equation file when the variable name is one of its own, else null.
        internal static string FromLinkedFile(string name)
        {
            string f = LinkedFile(); if (f == null) return null;
            try { if (File.Exists(f) && ReadVars(f).Any(v => v.Name != null && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))) return f; } catch { }
            return null;
        }

        // Every equation's left side (the name between the quotes, spaces and case ignored) with its value; the first of a repeated one.
        static Dictionary<string, double> EqByLhs(IEquationMgr em)
        {
            Dictionary<string, double> r = new Dictionary<string, double>(); int n = em.GetCount();
            for (int i = 0; i < n; i++)
            {
                string l, rh; if (!SplitEquation(em.get_Equation(i), out l, out rh)) continue; string k = Squash(l); if (r.ContainsKey(k)) continue;
                double v = double.NaN; try { v = em.get_Value(i); } catch { } r[k] = v;
            }
            return r;
        }
        static bool SameValue(double a, double b) { return (double.IsNaN(a) && double.IsNaN(b)) || Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Abs(a)); }

        // Links the active document's equations to the equation file at path. SOLIDWORKS then appends the file's equations to the part's
        // own and writes none of the part's into the file, and a change made in the part to a linked equation does not take (PROBES
        // P75b): the file, written by the part that owns the values with Par.Share, is the one place a shared value changes. So the part
        // must not have its own variable of a name the file has (Par.Import copies values into such a part without a link), and names,
        // when given, are the variables this part needs: Link fails before linking when the file lacks one. After linking, the file and
        // every equation the part had must read as before and each of the file's variables must be in the part; if not, the link is
        // removed, the file put back and the script stopped (sw_exec then puts the equations back). If SOLIDWORKS does not keep the
        // link, the values are copied in instead and a NOTE says so. A failure later in the same script puts the equations back but not
        // the link: link at the end of a script, or with sw_parameters action link.
        public static void Link(string path, params string[] names) { LinkTo(path, false, names); }

        // Links as Par.Link does, and hands the part's own copies of the file's variables over to the file: the way duplicated variables
        // of a module's parts move into the project's one equation file (T9). Each own copy must be a global variable. Nothing is
        // deleted: when the file is linked SOLIDWORKS puts the file's equation in the place of the part's own of the same name, where it
        // stood, so the equations that use it keep working (PROBES P91; deleting the own copies first left every equation that used
        // them in error, reading 0). The file's variable must then read exactly what the part's own did, with every other equation of
        // the part reading as before. If one does not, the link is removed, the part's equations are put back as they were and the
        // script stops, naming the values that differ: change the part (Par.Set) or the file (Par.Share from its owner) first.
        public static void LinkTakeOver(string path, params string[] names) { LinkTo(path, true, names); }

        static void LinkTo(string path, bool takeOver, string[] names)
        {
            string p = FilePathOf(path, takeOver ? "Par.LinkTakeOver" : "Par.Link"); IModelDoc2 doc = Ctx.WriteModel(takeOver ? "Par.LinkTakeOver" : "Par.Link"); IEquationMgr em = EM();
            bool wasLinked = false; string wasPath = null; try { wasLinked = em.LinkToFile; wasPath = em.FilePath; } catch { }
            if (wasLinked && !SamePath(wasPath, p)) Ctx.Fail("this part is already linked to the equation file " + wasPath + ": Par.Unlink() it first");
            List<FileVar> file = Chosen(p, null, "Par.Link");   // the file comes in whole
            if (names != null)
                foreach (string n in names)
                {
                    string k = (n ?? "").Trim().Trim('"');
                    if (!file.Any(v => string.Equals(v.Name, k, StringComparison.OrdinalIgnoreCase))) Ctx.Fail("Par.Link: " + Path.GetFileName(p) + " has no parameter '" + n + "' (it has " + string.Join(", ", file.Select(q => q.Name).ToArray()) + ")");
                }
            string list = string.Join(", ", file.Select(q => q.Name).ToArray());
            if (wasLinked) { Refresh(); Ctx.Print("Linked to " + p + " already: " + list + "."); return; }
            List<string> own = file.Where(v => Find(v.Name) >= 0).Select(v => v.Name).ToList();
            if (own.Count > 0 && !takeOver)
                Ctx.Fail("this part has its own " + string.Join(", ", own.ToArray()) + ", which " + Path.GetFileName(p) + " also defines: a linked file's equation takes the place of the part's own of the same name (PROBES P91), and the part can then no longer change it. " +
                    "Par.LinkTakeOver(path) hands the part's own copies over to the file when their values are the same; Par.Import(path) copies the file's values into the part's own parameters without a link");

            byte[] fileWas = File.ReadAllBytes(p); List<string> texts = EqTexts(em); List<double> values = EqValues(em);
            // Take over (PROBES P91): the part's own copies stay where they are, remembered with their text and values.
            Dictionary<string, string> handedText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); Dictionary<string, double> handedValue = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (string o in own)
            {
                int i = Find(o);
                if (em.get_GlobalVariable(i) == false) Ctx.Fail("'" + o + "' is a dimension link in this part, not a global variable: the file's " + o + " cannot take its place");
                handedText[o] = texts[i]; handedValue[o] = values[i];
            }
            HashSet<string> hadBefore = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string t in texts) { string tl, tr; if (SplitEquation(t, out tl, out tr)) hadBefore.Add(Squash(tl)); }
            int n0 = texts.Count;
            string err = null; bool read = false;
            try { em.FilePath = p; } catch (Exception e) { err = "setting FilePath: " + e.Message; }
            if (err == null) try { em.LinkToFile = true; } catch (Exception e) { err = "setting LinkToFile: " + e.Message; }
            if (err == null) try { read = em.UpdateValuesFromExternalEquationFile(); } catch (Exception e) { err = "UpdateValuesFromExternalEquationFile: " + e.Message; }
            try { em.EvaluateAll(); } catch { }
            doc.EditRebuild3();
            bool fileSame = false; try { fileSame = File.ReadAllBytes(p).SequenceEqual(fileWas); } catch { }
            // the part's own equations, by left side: as they were
            Dictionary<string, double> now = EqByLhs(em); List<string> moved = new List<string>();
            for (int i = 0; i < n0; i++)
            {
                string l, rh; if (!SplitEquation(texts[i], out l, out rh)) continue; double v;
                if (!now.TryGetValue(Squash(l), out v)) moved.Add(texts[i] + " is gone");
                else if (!SameValue(values[i], v)) moved.Add(handedValue.ContainsKey(l.Trim().Trim('"')) ? "\"" + l.Trim().Trim('"') + "\": this part had " + Ctx.N(values[i]) + ", the file gives " + Ctx.N(v) : texts[i] + ": " + Ctx.N(values[i]) + " -> " + Ctx.N(v));
            }
            bool kept = false; string at = null; try { kept = em.LinkToFile; at = em.FilePath; } catch { }
            List<string> missing = file.Where(v => !now.ContainsKey(Squash(v.Name))).Select(v => v.Name).ToList();
            if (err != null || !fileSame || moved.Count > 0 || (kept && missing.Count > 0))
            {
                LinkOff(em, wasPath); string back = "";
                // the part's equations go back as they were: its own copies get their own text again, where they stand, and what the
                // file added goes (highest index first)
                foreach (KeyValuePair<string, string> ht in handedText)
                {
                    try { int i = Find(ht.Key); if (i >= 0) em.set_Equation(i, ht.Value); else em.Add2(-1, ht.Value, false); } catch { }
                }
                try
                {
                    for (int i = em.GetCount() - 1; i >= 0; i--)
                    {
                        string al, ar; if (!SplitEquation(em.get_Equation(i), out al, out ar) || hadBefore.Contains(Squash(al))) continue;
                        if (file.Any(q => string.Equals(Squash(q.Name), Squash(al), StringComparison.OrdinalIgnoreCase))) em.Delete(i);
                    }
                }
                catch { }
                if (handedText.Count > 0) back = "; this part's own " + string.Join(", ", handedValue.Keys.ToArray()) + " have their own values again";
                if (!fileSame) { try { File.WriteAllBytes(p, fileWas); back += " and the file put back"; } catch (Exception e) { back += "; the file could NOT be put back (" + e.Message + ")"; } }
                try { em.EvaluateAll(); } catch { }
                Ctx.Fail("linking to " + p + (err != null ? " failed (" + err + ")" : !fileSame ? " rewrote the file" : moved.Count > 0 ? " changed this part's own equations: " + string.Join("; ", moved.Take(6).ToArray()) :
                    " did not bring " + string.Join(", ", missing.ToArray()) + " into the part") + ". The link was removed" + back + ". Par.Import copies the values without a link");
            }
            if (!kept || !SamePath(at, p))
            {
                LinkOff(em, wasPath);
                List<string> ch = CopyIn(InOrder(file));
                Ctx.Print("NOTE: SOLIDWORKS did not keep the link (LinkToFile reads " + kept + ", FilePath '" + at + "'), so " + list + " were copied from " + p + " instead" +
                    (ch.Count > 0 ? " (" + string.Join("; ", ch.ToArray()) + ")" : "") + ", and the part is not linked; Par.Import copies them again after the file changes (PROBES P75).");
                return;
            }
            List<string> got = new List<string>(); foreach (FileVar v in file) { double x; if (now.TryGetValue(Squash(v.Name), out x)) got.Add(v.Name + " = " + Ctx.N(x)); }
            Ctx.Print("Linked to " + p + ": " + string.Join(", ", got.ToArray()) + "." + (handedValue.Count > 0 ? " Handed over to the file (this part's own copies, same values): " + string.Join(", ", handedValue.Keys.ToArray()) + "." : "") +
                (read ? "" : " UpdateValuesFromExternalEquationFile returned false, though the values came in.") +
                " They change only in the file (Par.Share from the part that owns them); Par.Refresh() reads it again.");
        }

        // Reads the linked equation file again and says which values changed.
        public static List<string> Refresh()
        {
            IModelDoc2 doc = Ctx.WriteModel("Par.Refresh"); IEquationMgr em = EM(); string p = LinkedFile();
            if (p == null) Ctx.Fail("this part is not linked to an equation file (Par.Link links one; Par.Import copies values without a link)");
            Dictionary<string, double> was = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase); foreach (ParInfo x in ParRead.List()) was[x.Name] = x.Value;
            bool ok = false; try { ok = em.UpdateValuesFromExternalEquationFile(); } catch (Exception e) { Ctx.Fail("SOLIDWORKS could not read " + p + ": " + e.Message); }
            if (!ok) Ctx.Fail("SOLIDWORKS could not read " + p + " (UpdateValuesFromExternalEquationFile returned false)");
            em.EvaluateAll(); doc.EditRebuild3();
            List<string> ch = new List<string>();
            foreach (ParInfo x in ParRead.List()) { double w; if (!was.TryGetValue(x.Name, out w)) ch.Add("new " + x.Name + " = " + Ctx.N(x.Value) + x.Unit); else if (Math.Abs(w - x.Value) > 1e-9) ch.Add(x.Name + " " + Ctx.N(w) + " -> " + Ctx.N(x.Value) + x.Unit); }
            Ctx.Print("Read " + p + " again: " + (ch.Count > 0 ? string.Join("; ", ch.ToArray()) : "no value changed") + ".");
            return ch;
        }

        // Ends the link to the equation file; the variables stay in the part with their values. If SOLIDWORKS takes the file's equations
        // away with the link, they are written back as the part's own with the file's expressions. Fails, with the link put back, if any
        // value then differs from before.
        public static void Unlink()
        {
            IModelDoc2 doc = Ctx.WriteModel("Par.Unlink"); IEquationMgr em = EM(); string p = LinkedFile();
            if (p == null) Ctx.Fail("this part is not linked to an equation file");
            List<FileVar> file = new List<FileVar>(); try { if (File.Exists(p)) file = ReadVars(p).Where(q => q.Name != null).ToList(); } catch { }
            Dictionary<string, double> was = EqByLhs(em);
            try { em.LinkToFile = false; } catch (Exception e) { Ctx.Fail("SOLIDWORKS refused to end the link to " + p + ": " + e.Message); }
            try { em.EvaluateAll(); } catch { }
            doc.EditRebuild3();
            List<string> back = new List<string>();
            foreach (FileVar v in file)
                if (was.ContainsKey(Squash(v.Name)) && Find(v.Name) < 0) { Write(v.Name, v.Expr, v.Note); back.Add(v.Name); }
            if (back.Count > 0) { em.EvaluateAll(); doc.EditRebuild3(); }
            Dictionary<string, double> now = EqByLhs(em); List<string> d = new List<string>();
            foreach (KeyValuePair<string, double> kv in was) { double v; if (!now.TryGetValue(kv.Key, out v)) d.Add(kv.Key + " is gone"); else if (!SameValue(kv.Value, v)) d.Add(kv.Key + " " + Ctx.N(kv.Value) + " -> " + Ctx.N(v)); }
            if (d.Count > 0)
            {
                try { em.FilePath = p; em.LinkToFile = true; em.UpdateValuesFromExternalEquationFile(); em.EvaluateAll(); doc.EditRebuild3(); } catch { }
                Ctx.Fail("ending the link to " + p + " changed equations (" + string.Join("; ", d.Take(6).ToArray()) + "); the link was put back");
            }
            Ctx.Print("Unlinked from " + p + ": " + (back.Count > 0 ? "SOLIDWORKS took the file's equations away with the link, so " + string.Join(", ", back.ToArray()) + " were written back as this part's own; " : "") +
                "every equation keeps its value, and a change in the file no longer reaches this part.");
        }
    }
}
