// Reading an assembly back in the library's vocabulary (docs/DESIGN.md X2, X3): each component with its file, fixed or floating, whether
// it is fully placed and what is still free, and where its origin is; each mate with its kind, its two entities by component and datum,
// its value and parameter, and its state; the equation file it is linked to. Problems gives the assembly rules (A1 to A4, R28) for
// sw_check health and for Asm.Close, so the two never disagree. Read-only: nothing is selected, opened or written, and nothing here
// needs Ctx (sw-mcp.exe calls it out of process on any assembly, the user's included). PROBES P70 to P75. C# 5.
//
// A mate made by Asm carries a record, the custom property swmcp_mate:<mate name> = "v1|kind|compA|endA|datumA|compB|endB|datumB" (comp
// empty for the assembly's own datum; end plane, axis, origin, face (a face named in the part, R28), shape (a face of a vendor or
// imported part found by its shape, Y2: AsmComp.Cyl, AsmComp.FlatAt; its datum says how it was found), entity (anything else) or
// component (Lock)). The record names the datums, which SOLIDWORKS' mate entities do not, and lets the placement read say what is free.
// A mate made some other way is read through IMate2 and IMateEntity2 (probe P78) and, failing that, by its feature type only.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // The record Asm writes for each mate it makes.
    internal class AsmMateRec
    {
        public string Kind = "";
        public string[] Comp = { "", "" }, End = { "", "" }, Datum = { "", "" };
        internal const string Prefix = "swmcp_mate:";
        static string Clean(string s) { return (s ?? "").Replace('|', '/'); }
        public string Text()
        {
            return "v1|" + Clean(Kind) + "|" + Clean(Comp[0]) + "|" + Clean(End[0]) + "|" + Clean(Datum[0]) + "|" + Clean(Comp[1]) + "|" + Clean(End[1]) + "|" + Clean(Datum[1]);
        }
        public static AsmMateRec Parse(string s)
        {
            if (string.IsNullOrEmpty(s) || !s.StartsWith("v1|", StringComparison.Ordinal)) return null;
            string[] p = s.Split('|'); if (p.Length < 8) return null;
            AsmMateRec r = new AsmMateRec(); r.Kind = p[1];
            r.Comp[0] = p[2]; r.End[0] = p[3]; r.Datum[0] = p[4]; r.Comp[1] = p[5]; r.End[1] = p[6]; r.Datum[1] = p[7];
            return r;
        }
        // "Pin Top Plane", "the assembly's Front Plane", "Pin face 'Pin side'".
        public string EndText(int i)
        {
            string c = Comp[i], e = End[i], d = Datum[i];
            if (e == "component") return c;
            string who = c == "" ? "the assembly's" : c;
            if (e == "face") return who + " face '" + d + "'";
            if (e == "entity") return (c == "" ? "the assembly" : c) + " " + (d == "" ? "entity" : d);
            if (e == "shape") return (c == "" ? "the assembly" : c) + " " + ShapeText(d);
            return who + " " + d;
        }
        // A shape end's datum (Y2): "<cyl, flat or cone>;<how it was found>;<its axis or outward normal in the component's own
        // coordinates>", as in "cyl;Cyl(3);0 1 0" and "flat;FlatAt('-Y');0 -1 0". ShapeDatum writes it, ShapeText words it, ShapeDir
        // reads the direction back for the placement read.
        internal static string ShapeDatum(string type, string how, double[] dir)
        {
            string h = (how ?? "").Replace(';', ',').Replace('|', '/').Replace('"', '\'');
            return type + ";" + h + ";" + (dir == null ? "" : Ctx.N(dir[0], 6) + " " + Ctx.N(dir[1], 6) + " " + Ctx.N(dir[2], 6));
        }
        internal static bool ShapeIsCyl(string datum) { return (datum ?? "").StartsWith("cyl;", StringComparison.Ordinal); }
        internal static bool ShapeIsCone(string datum) { return (datum ?? "").StartsWith("cone;", StringComparison.Ordinal); }
        // "cylindrical face Cyl(3) (found by shape)"
        internal static string ShapeText(string datum)
        {
            string[] p = (datum ?? "").Split(';');
            return (ShapeIsCyl(datum) ? "cylindrical face" : ShapeIsCone(datum) ? "conical face" : "planar face") + (p.Length > 1 && p[1] != "" ? " " + p[1] : "") + " (found by shape)";
        }
        // The call that finds the face again on its component, for the two AsmComp calls ("Cyl(3)", "FlatAt(\"-Y\")"); "" for a
        // face the fastener wizard found (Fast.Place).
        internal static string ShapeCall(string datum)
        {
            string h = ShapeHow(datum);
            return h.StartsWith("Cyl(", StringComparison.Ordinal) || h.StartsWith("FlatAt(", StringComparison.Ordinal) ? h.Replace('\'', '"') : "";
        }
        // How it was found, as the call to find it again: "Cyl(3)".
        internal static string ShapeHow(string datum) { string[] p = (datum ?? "").Split(';'); return p.Length > 1 ? p[1] : ""; }
        internal static double[] ShapeDir(string datum)
        {
            string[] p = (datum ?? "").Split(';'); if (p.Length < 3) return null;
            string[] v = p[2].Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (v.Length != 3) return null;
            double[] r = new double[3];
            for (int i = 0; i < 3; i++) if (!double.TryParse(v[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r[i])) return null;
            return r;
        }
        public int Index(string comp)
        {
            for (int i = 0; i < 2; i++) if (Comp[i] != "" && string.Equals(Comp[i], comp, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
    }

    // One mate feature as read: its state from GetErrorCode2 (PROBES P71: the mate in error reads 47, the one it fights 46 as a warning).
    internal class AsmMateInfo
    {
        public IFeature F; public string Name = "?", Type = "", Kind = "mate"; public int Code; public bool Warn, Suppressed, Readable = true;
        public AsmMateRec Rec;
        public List<string> Comps = new List<string>();   // components it involves (from the record, else IMate2)
        public bool FaceEnd;                              // a mate not made by Asm that takes a face (R28)
        public bool Involves(string comp) { return Comps.Any(c => string.Equals(c, comp, StringComparison.OrdinalIgnoreCase)); }
    }

    // What still moves: the translation and rotation directions the mates hold, in assembly coordinates (unit vectors, orthonormal).
    internal class AsmFree
    {
        public List<double[]> T = new List<double[]>(), R = new List<double[]>();
        public bool Exact = true;
        internal static readonly double[][] E3 = { new double[] { 1, 0, 0 }, new double[] { 0, 1, 0 }, new double[] { 0, 0, 1 } };
        public void FixT(double[] d) { Add(T, d); }
        public void FixR(double[] d) { Add(R, d); }
        public void FixT(List<double[]> ds) { foreach (double[] d in ds) Add(T, d); }
        public void FixR(List<double[]> ds) { foreach (double[] d in ds) Add(R, d); }
        public void All() { foreach (double[] e in E3) { Add(T, e); Add(R, e); } }
        internal static double Dot(double[] a, double[] b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
        internal static double[] Cross(double[] a, double[] b) { return new double[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] }; }
        internal static double[] Unit(double[] v)
        {
            if (v == null) return null; double n = Math.Sqrt(Dot(v, v)); if (!(n > 1e-9)) return null;
            return new double[] { v[0] / n, v[1] / n, v[2] / n };
        }
        static void Add(List<double[]> basis, double[] d)
        {
            if (d == null) return; double[] v = (double[])d.Clone();
            foreach (double[] b in basis) { double k = Dot(v, b); for (int i = 0; i < 3; i++) v[i] -= k * b[i]; }
            double[] u = Unit(v); if (u != null) basis.Add(u);
        }
        // The directions not held: the rest of X, Y, Z once the held ones are taken out.
        internal static List<double[]> Free(List<double[]> held)
        {
            List<double[]> all = new List<double[]>(held), r = new List<double[]>();
            foreach (double[] e in E3) { int n = all.Count; Add(all, e); if (all.Count > n) r.Add(all[all.Count - 1]); }
            return r;
        }
        internal static List<double[]> Perps(double[] d) { return Free(new List<double[]> { d }); }
        // "Y", or "(0.7071, 0, 0.7071)" for a direction off the axes; the sign does not matter for a freedom.
        internal static string Name(double[] v)
        {
            string[] n = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++) if (Math.Abs(Math.Abs(v[i]) - 1) < 1e-6) return n[i];
            int big = 0; for (int i = 1; i < 3; i++) if (Math.Abs(v[i]) > Math.Abs(v[big])) big = i;
            double s = v[big] < 0 ? -1 : 1;
            return "(" + Ctx.N(s * v[0], 3) + ", " + Ctx.N(s * v[1], 3) + ", " + Ctx.N(s * v[2], 3) + ")";
        }
        // "it moves freely", "it still slides along Y", "it still slides along Y and turns about Y", or "" when nothing is free.
        public string Text()
        {
            List<double[]> ft = Free(T), fr = Free(R);
            if (ft.Count == 3 && fr.Count == 3) return "it moves freely";
            List<string> parts = new List<string>();
            if (ft.Count == 3) parts.Add("moves in every direction"); else if (ft.Count > 0) parts.Add("slides along " + string.Join(" and ", ft.Select(v => Name(v)).ToArray()));
            if (fr.Count == 3) parts.Add("turns any way"); else if (fr.Count > 0) parts.Add("turns about " + string.Join(" and ", fr.Select(v => Name(v)).ToArray()));
            return parts.Count == 0 ? "" : "it still " + string.Join(" and ", parts.ToArray());
        }
    }

    // A mate end's geometry in assembly coordinates: plane (normal), line (direction), point, component (Lock), or none (unknown).
    internal class AsmGeo { public string G = "none"; public double[] D; }

    public static class AsmRead
    {
        // ------------------------------------------------------------------ the contract (sw_inspect components, sw_check health)

        // Read-back of an assembly for sw_inspect (X3): one line per component ("Pin: p70_pin.SLDPRT, floating, fully placed, origin at (0, -6, 0) mm"),
        // then one per mate ("mate 'Pin lift': distance 3 mm = lift, Pin Top Plane to Base plate Top Plane, ok"), then the linked equation file and
        // its values when there is one. Never throws: unreadable items are listed as such.
        public static List<string> Lines(IModelDoc2 asm)
        {
            List<string> o = new List<string>();
            try
            {
                if (asm == null) { o.Add("No assembly."); return o; }
                int type = 0; try { type = asm.GetType(); } catch { }
                if (type != 2) { o.Add(DocName(asm) + " is not an assembly."); return o; }
                List<IComponent2> comps = new List<IComponent2>(); string compErr = null;
                try { comps = Comps(asm); } catch (Exception e) { compErr = e.Message; }
                List<AsmMateInfo> mates = new List<AsmMateInfo>(); string mateErr = null;
                try { mates = Mates(asm); } catch (Exception e) { mateErr = e.Message; }
                o.Add("Assembly " + DocName(asm) + ": " + comps.Count + (comps.Count == 1 ? " component, " : " components, ") + mates.Count + (mates.Count == 1 ? " mate." : " mates."));
                if (compErr != null) o.Add("  components: unreadable (" + compErr + ")");
                foreach (IComponent2 c in comps) o.Add("  " + CompLine(asm, c, mates));
                if (mateErr != null) o.Add("  mates: unreadable (" + mateErr + ")");
                foreach (AsmMateInfo m in mates) o.Add("  " + MateLine(asm, m));
                o.AddRange(LinkLines(asm, comps));
            }
            catch (Exception e) { o.Add("  (the read-back stopped: " + e.Message + ")"); }
            return o;
        }

        // Problems for sw_check health on an assembly, each line exactly "ERROR <rule> <subject>: <text> Fix: <fix>" or "NOTE <rule> <subject>: <text>"
        // (rules: A1 component not fully placed, A2 mate in error or over defining, A3 component file missing or suppressed, A4 mate to a fillet, chamfer or pattern-copy face, R28 mate to an unnamed face),
        // empty when clean. Never throws.
        public static List<string> Problems(IModelDoc2 asm)
        {
            List<string> r = new List<string>();
            try
            {
                if (asm == null) return r;
                int type = 0; try { type = asm.GetType(); } catch { }
                if (type != 2) return r;
                List<AsmMateInfo> mates = new List<AsmMateInfo>();
                try { mates = Mates(asm); } catch (Exception e) { r.Add("NOTE A2 assembly: its mates could not be read (" + e.Message + "), so no mate was checked"); }
                List<IComponent2> comps = new List<IComponent2>();
                try { comps = Comps(asm); } catch (Exception e) { r.Add("NOTE A3 assembly: its components could not be read (" + e.Message + "), so none was checked"); }

                foreach (IComponent2 c in comps)
                {
                    string name = "?"; try { name = c.Name2; } catch { }
                    string subj = "component '" + name + "'";
                    try
                    {
                        bool sup = false; try { sup = c.IsSuppressed(); } catch { }
                        string path = ""; try { path = c.GetPathName() ?? ""; } catch { }
                        if (path != "" && !File.Exists(path)) { r.Add("ERROR A3 " + subj + ": its file " + path + " is missing, so SOLIDWORKS shows an empty placeholder. Fix: put the file back at that path, or replace the component in SOLIDWORKS with the file it should use."); continue; }
                        if (sup) { r.Add("NOTE A3 " + subj + ": it is suppressed, so no mate, check or interference test sees it."); continue; }
                        bool fixd = false; try { fixd = c.IsFixed(); } catch { }
                        int st = Status(c);
                        if (st == 4) { r.Add("ERROR A2 " + subj + ": it is over defined: two mates hold the same freedom" + Fought(mates, name) + ". Fix: delete the mate in error (Asm.DeleteMate(\"name\"); sw_inspect lists the mates and their state), or change the mate it fights."); continue; }
                        if (st >= 5) { r.Add("ERROR A2 " + subj + ": SOLIDWORKS finds no position that meets all its mates (constrained status " + st + ")" + Fought(mates, name) + ". Fix: read its mates in sw_inspect, then change or delete (Asm.DeleteMate) the one whose value cannot be met."); continue; }
                        if (fixd || st == 3) continue;
                        if (st != 2) { r.Add("NOTE A1 " + subj + ": its placement could not be read (constrained status " + st + ")."); continue; }
                        string fix; AsmFree free = FreeOf(asm, c, mates, out fix);
                        string moves = free.Text(); if (moves == "") moves = "SOLIDWORKS reads it as not fully placed, and what is still free could not be read (an angle, tangent or other mate the library cannot follow, or a mate not made by Asm)";
                        List<AsmMateInfo> its = mates.Where(m => m.Involves(name)).ToList();
                        string has = its.Count == 0 ? name + " has no mates" : name + " has " + its.Count + (its.Count == 1 ? " mate (" : " mates (") + string.Join(", ", its.Select(m => m.Name).ToArray()) + ")";
                        string waiver = Waiver(asm, name);
                        if (waiver != null) r.Add("NOTE A1 " + subj + ": " + has + " and is not fully placed: " + moves + ". Waived: " + waiver + ".");
                        else r.Add("ERROR A1 " + subj + ": " + has + " and is not fully placed: " + moves + ". Fix: " + fix + "; or Asm.Close(allowFree: \"reason\") when it is meant to move.");
                    }
                    catch (Exception e) { r.Add("NOTE A3 " + subj + ": it could not be read (" + e.Message + ")."); }
                }

                foreach (AsmMateInfo m in mates)
                {
                    string subj = "mate '" + m.Name + "'";
                    if (!m.Readable) { r.Add("NOTE A2 " + subj + ": its state could not be read."); continue; }
                    if (m.Suppressed) continue;
                    string avoided = AvoidedEnd(asm, m.Name);
                    if (avoided != null) r.Add("ERROR A4 " + subj + ": " + avoided + ": a change to that radius, size or count removes or remakes the face and breaks the mate (guide R34). Fix: mate to the component's planes, origin or a core face (Asm.DeleteMate(\"" + m.Name + "\"), then make it again).");
                    if (m.Code != 0 && !m.Warn)
                    {
                        List<string> warned = mates.Where(x => x != m && x.Warn && x.Code != 0).Select(x => "'" + x.Name + "'").ToList();
                        r.Add("ERROR A2 " + subj + ": it is in error (SOLIDWORKS " + CodeText(m.Code, false) + ")" + (warned.Count > 0 ? "; it fights " + string.Join(", ", warned.ToArray()) + ", which report a warning" : "") +
                            ". Fix: delete it (Asm.DeleteMate(\"" + m.Name + "\")), or change the mate it fights: each freedom of a component is held by one mate.");
                    }
                    else if (m.Code != 0) r.Add("NOTE A2 " + subj + ": it reports a warning (SOLIDWORKS " + CodeText(m.Code, true) + "); another mate may hold the same freedom.");
                    if (m.Rec != null)
                    {
                        for (int i = 0; i < 2; i++)
                            if (m.Rec.End[i] == "shape")
                                r.Add("NOTE R28 " + subj + ": it takes " + m.Rec.EndText(i) + ": a face of a part that carries no names (a vendor or imported part), found by its shape, which is the way to mate such a part (Y2). If that part's file is replaced, the same call finds the face again" +
                                    (m.Rec.Comp[i] != "" && AsmMateRec.ShapeCall(m.Rec.Datum[i]) != "" ? ": Asm.Comp(\"" + m.Rec.Comp[i] + "\")." + AsmMateRec.ShapeCall(m.Rec.Datum[i]) : " (Fast.Place)") + ".");
                            else if (m.Rec.End[i] == "entity")
                                r.Add("NOTE R28 " + subj + ": it takes " + m.Rec.EndText(i) + ", found some other way than a datum or a face named in its part: a rebuild that remakes that face or edge can break the mate. Mate the part's planes, axes or origin, or a face named with Pick.Name in the part (comp.Face(name)).");
                    }
                    else if (m.FaceEnd)
                        r.Add("NOTE R28 " + subj + ": it was not made by Asm and takes a face; unless that face is named in its part, a rebuild that remakes it can break the mate. Mate datums, or a face named with Pick.Name (comp.Face(name)).");
                }
            }
            catch (Exception e) { r.Add("NOTE A2 assembly: the check stopped early (" + e.Message + ")."); }
            return r;
        }

        // ------------------------------------------------------------------ components

        internal static string DocName(IModelDoc2 d)
        {
            string p = ""; try { p = d.GetPathName() ?? ""; } catch { }
            if (p != "") return Path.GetFileName(p);
            try { return d.GetTitle(); } catch { return "?"; }
        }

        // Top-level components in FeatureManager order, as the user sees them: each top-level "Reference" node's specific feature is its
        // IComponent2 (PROBES P78). GetComponents(true) gives no stable order (t28 2026-12-12: the pin before the plate once names had
        // been put back after an insert, P79), so it only checks the count: if the tree does not account for every component, its
        // order is used as it is.
        internal static List<IComponent2> Comps(IModelDoc2 asm)
        {
            List<IComponent2> r = new List<IComponent2>();
            object[] cs = ((IAssemblyDoc)asm).GetComponents(true) as object[];
            if (cs != null) foreach (object o in cs) { IComponent2 c = o as IComponent2; if (c != null) r.Add(c); }
            List<IComponent2> tree = new List<IComponent2>();
            try
            {
                IFeature f = asm.FirstFeature() as IFeature; int guard = 0;
                while (f != null && guard++ < 20000)
                {
                    string t = ""; try { t = f.GetTypeName2() ?? ""; } catch { }
                    if (t == "Reference") { object sp = null; try { sp = f.GetSpecificFeature2(); } catch { } IComponent2 c = sp as IComponent2; if (c != null) tree.Add(c); }
                    f = f.GetNextFeature() as IFeature;
                }
            }
            catch { return r; }
            return tree.Count == r.Count ? tree : r;
        }

        // By name; failing that, by the purpose name kept in ComponentReference (PROBES P94: SOLIDWORKS gives every component its
        // file-based name again when the assembly is opened, and the reference survives), when exactly one component carries it.
        internal static IComponent2 FindComp(IModelDoc2 asm, string name)
        {
            IComponent2 byRef = null; int refs = 0;
            foreach (IComponent2 c in Comps(asm))
            {
                string n = null; try { n = c.Name2; } catch { }
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return c;
                string r = null; try { r = c.ComponentReference; } catch { }
                if (!string.IsNullOrEmpty(r) && string.Equals(r, name, StringComparison.OrdinalIgnoreCase)) { byRef = c; refs++; }
            }
            return refs == 1 ? byRef : null;
        }

        // swConstrainedStatus_e (PROBES P72): fixed 3, free 2, fully mated 3, over defined 4; 5 and up no solution. 0 when unreadable.
        internal static int Status(IComponent2 c) { try { return c.GetConstrainedStatus(); } catch { return 0; } }

        // The component's transform as 16 numbers: rotation rows (the part's X, Y, Z axes in assembly coordinates), translation (m), scale.
        internal static double[] Xf(IComponent2 c)
        {
            try { MathTransform t = c.Transform2 as MathTransform; double[] a = t == null ? null : t.ArrayData as double[]; if (a != null && a.Length >= 12) return a; } catch { }
            return null;
        }

        // A part direction in assembly coordinates (row vectors, as IRefPlane.Transform: lib/FtMore.cs PlaneText, lib/Part.cs Axes).
        internal static double[] Rot(double[] v, double[] xf)
        {
            if (v == null) return null; if (xf == null) return v;
            double[] r = new double[3];
            for (int j = 0; j < 3; j++) r[j] = v[0] * xf[j] + v[1] * xf[3 + j] + v[2] * xf[6 + j];
            return r;
        }

        static string CompLine(IModelDoc2 asm, IComponent2 c, List<AsmMateInfo> mates)
        {
            string name = "?"; try { name = c.Name2; } catch { }
            try
            {
                string path = ""; try { path = c.GetPathName() ?? ""; } catch { }
                string file = path == "" ? "(no file)" : Path.GetFileName(path);
                bool sup = false; try { sup = c.IsSuppressed(); } catch { }
                if (path != "" && !File.Exists(path)) return name + ": " + file + ", file missing (" + path + ")";
                if (sup) return name + ": " + file + ", suppressed";
                bool fixd = false; try { fixd = c.IsFixed(); } catch { }
                string place;
                if (fixd) place = "fixed";
                else
                {
                    int st = Status(c);
                    if (st == 3) { string mw = MovesWithin(asm, c, mates); place = mw == "" ? "floating, fully placed" : "floating, fully placed by SOLIDWORKS' reading, but " + mw; }
                    else if (st == 4) place = "floating, over defined";
                    else if (st >= 5) place = "floating, no solution (constrained status " + st + ")";
                    else if (st != 2) place = "floating, placement unreadable (constrained status " + st + ")";
                    else
                    {
                        string fix; string moves = FreeOf(asm, c, mates, out fix).Text(); string w = Waiver(asm, name);
                        List<string> why = new List<string>(); if (moves != "") why.Add(moves); if (w != null) why.Add(w);
                        place = "floating, not fully placed" + (why.Count > 0 ? " (" + string.Join("; ", why.ToArray()) + ")" : "");
                    }
                }
                double[] xf = Xf(c);
                string at = xf == null ? ", origin unreadable" : ", origin at (" + Ctx.N(xf[9] * 1000) + ", " + Ctx.N(xf[10] * 1000) + ", " + Ctx.N(xf[11] * 1000) + ") mm";
                return name + ": " + file + ", " + place + at + Vendor.CompText(c);   // Y1: vendor, part number and description from the file
            }
            catch (Exception e) { return name + ": unreadable (" + e.Message + ")"; }
        }

        // An accepted free component (Asm.Close(allowFree: ...)), stored in the assembly as swmcp_waiver:component:<name>, or null.
        internal static string Waiver(IModelDoc2 asm, string comp) { return Rules.Prop(asm, WaiverKey(comp)); }
        internal static string WaiverKey(string comp) { return "swmcp_waiver:component:" + comp; }

        // ------------------------------------------------------------------ mates

        // The mates: the sub-features of the MateGroup feature(s) (PROBES P70, p70c Mates()).
        internal static List<IFeature> MateFeatures(IModelDoc2 asm)
        {
            List<IFeature> r = new List<IFeature>(); int guard = 0;
            IFeature f = asm.FirstFeature() as IFeature;
            while (f != null && guard++ < 20000)
            {
                string t = ""; try { t = f.GetTypeName2() ?? ""; } catch { }
                if (t == "MateGroup")
                {
                    IFeature m = f.GetFirstSubFeature() as IFeature; int g2 = 0;
                    while (m != null && g2++ < 20000) { r.Add(m); m = m.GetNextSubFeature() as IFeature; }
                }
                f = f.GetNextFeature() as IFeature;
            }
            return r;
        }

        internal static IFeature MateFeature(IModelDoc2 asm, string name)
        {
            foreach (IFeature m in MateFeatures(asm)) { string n = null; try { n = m.Name; } catch { } if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return m; }
            return null;
        }

        internal static AsmMateRec Record(IModelDoc2 asm, string mate) { return AsmMateRec.Parse(Rules.Prop(asm, AsmMateRec.Prefix + mate)); }

        // "MateCoincident" -> coincident, "MateDistanceDim" -> distance, "MatePlanarAngleDim" -> angle (type names beyond MateCoincident
        // and MateDistanceDim UNCONFIRMED, probe P78).
        internal static string KindOf(string type)
        {
            string t = type ?? "";
            if (t.StartsWith("Mate", StringComparison.Ordinal)) t = t.Substring(4);
            if (t.EndsWith("Dim", StringComparison.Ordinal)) t = t.Substring(0, t.Length - 3);
            t = t.ToLowerInvariant();
            if (t == "planarangle") return "angle";
            if (t == "limitdistance") return "distance limit";      // PROBES P99: MateLimitDistanceDim
            if (t == "limitplanarangle") return "angle limit";      // MateLimitPlanarAngleDim
            if (t == "profilecenter") return "profile center";
            return t == "" ? "mate" : t;
        }

        internal static List<AsmMateInfo> Mates(IModelDoc2 asm)
        {
            List<AsmMateInfo> r = new List<AsmMateInfo>();
            foreach (IFeature f in MateFeatures(asm))
            {
                AsmMateInfo m = new AsmMateInfo(); m.F = f;
                try { m.Name = f.Name; } catch { }
                try { m.Type = f.GetTypeName2() ?? ""; } catch { }
                try { bool w; m.Code = f.GetErrorCode2(out w); m.Warn = w; } catch { m.Readable = false; }
                try { m.Suppressed = f.IsSuppressed(); } catch { }
                m.Rec = Record(asm, m.Name);
                m.Kind = m.Rec != null && m.Rec.Kind != "" ? m.Rec.Kind : KindOf(m.Type);
                if (m.Rec != null) { for (int i = 0; i < 2; i++) if (m.Rec.Comp[i] != "" && !m.Involves(m.Rec.Comp[i])) m.Comps.Add(m.Rec.Comp[i]); }
                else MateEnds(f, m);
                r.Add(m);
            }
            return r;
        }

        // A mate not made by Asm: its components and whether it takes a face, through IMate2 (GetMateEntityCount, MateEntity(i)) and
        // IMateEntity2 (ReferenceComponent, ReferenceType2), typed as the installed interop has them (2026-12-12; what they return on a
        // mate: probe P78). Nothing when the mate's specific feature is not an IMate2.
        static void MateEnds(IFeature f, AsmMateInfo m)
        {
            IMate2 mate = null; try { mate = f.GetSpecificFeature2() as IMate2; } catch { }
            if (mate == null) return;
            int n = 0; try { n = mate.GetMateEntityCount(); } catch { }
            for (int i = 0; i < n && i < 4; i++)
            {
                IMateEntity2 me = null; try { me = mate.MateEntity(i) as IMateEntity2; } catch { }
                if (me == null) continue;
                string cn = null; try { IComponent2 c = me.ReferenceComponent as IComponent2; if (c != null) cn = c.Name2; } catch { }
                if (!string.IsNullOrEmpty(cn) && !m.Involves(cn)) m.Comps.Add(cn);
                try { if (me.ReferenceType2 == 2) m.FaceEnd = true; } catch { }   // swSelectType_e: faces 2
            }
        }

        // "error 47" or "error 47 (swFeatureErrorMate...)" when the interop names it.
        internal static string CodeText(int code, bool warning)
        {
            string n = null; try { n = Enum.GetName(typeof(SolidWorks.Interop.swconst.swFeatureError_e), code); } catch { }
            return (warning ? "warning " : "error ") + code + (n != null ? " (" + n + ")" : "");
        }

        // The mate's driving dimension, D1@<mate> (PROBES P71), in mm or degrees; NaN when it has none.
        // SOLIDWORKS reads a component as fully constrained (status 3) when a limit mate is all that holds one of its motions,
        // though it still moves within the range (a 20-part test assembly, 2026-12-15). "" when the component has no limit mate, or when
        // its other mates hold everything; else "it moves within the limit mate 'Lid stop' (range 0 to 110 deg): it still turns
        // about X". When the other mates cannot all be followed, the motion is left out and the text says "unless another mate
        // holds that motion".
        internal static string MovesWithin(IModelDoc2 asm, IComponent2 c, List<AsmMateInfo> mates)
        {
            try
            {
                string name = c.Name2; List<string> lim = new List<string>();
                foreach (AsmMateInfo m in mates)
                    if (m.Involves(name) && !m.Suppressed && m.Kind.EndsWith(" limit", StringComparison.Ordinal)) lim.Add(("'" + m.Name + "' " + LimitText(asm, m.Name)).Trim());
                if (lim.Count == 0) return "";
                string fix; AsmFree fr = FreeOf(asm, c, mates, out fix); string t = fr.Text();
                if (t == "" && fr.Exact) return "";
                string within = "it moves within the limit mate" + (lim.Count > 1 ? "s " : " ") + string.Join(" and ", lim.ToArray());
                if (t != "" && fr.Exact) return within + ": " + t;
                return within + ", unless another mate holds that motion";
            }
            catch { return ""; }
        }

        // "(range 10 to 30 mm)" for a distance or angle limit mate, read from its definition (PROBES P99); "" when unreadable.
        internal static string LimitText(IModelDoc2 asm, string mate)
        {
            try
            {
                IFeature f = OwnFeature(asm, mate); object def = f == null ? null : f.GetDefinition();
                IDistanceMateFeatureData dd = def as IDistanceMateFeatureData;
                if (dd != null && dd.IsAdvancedMate) return "(range " + Ctx.N(dd.MinimumDistance * 1000) + " to " + Ctx.N(dd.MaximumDistance * 1000) + " mm)";
                IAngleMateFeatureData ad = def as IAngleMateFeatureData;
                if (ad != null && ad.IsAdvancedMate) return "(range " + Ctx.N(ad.MinimumAngle * 180 / Math.PI) + " to " + Ctx.N(ad.MaximumAngle * 180 / Math.PI) + " deg)";
            }
            catch { }
            return "";
        }

        // A4 (guide R34, Phase 12 MR11): "its end on Pin is a face of a fillet ('Edge round')" when an entity the mate takes was made by a
        // fillet, chamfer or pattern copy; null otherwise or when unreadable.
        internal static string AvoidedEnd(IModelDoc2 asm, string mate)
        {
            try
            {
                IFeature f = OwnFeature(asm, mate); IMate2 mt = f == null ? null : f.GetSpecificFeature2() as IMate2; if (mt == null) return null;
                int n = mt.GetMateEntityCount();
                for (int i = 0; i < n; i++)
                {
                    IMateEntity2 me = mt.MateEntity(i) as IMateEntity2; if (me == null) continue;
                    string fn; string why = FeatClass.AvoidedOwner(me.Reference, out fn); if (why == null) continue;
                    string cn = ""; try { IComponent2 c = me.ReferenceComponent as IComponent2; if (c != null) cn = c.Name2; } catch { }
                    return "its end" + (cn != "" ? " on " + cn : "") + " is a face of " + why + " ('" + fn + "')";
                }
            }
            catch { }
            return null;
        }

        internal static double MateValue(IModelDoc2 asm, string mate, bool angle)
        {
            try
            {
                IDimension d = asm.Parameter("D1@" + mate) as IDimension; if (d == null) return double.NaN;
                double v = ((double[])d.GetSystemValue3(1, null))[0];
                return angle ? v * 180.0 / Math.PI : v * 1000.0;
            }
            catch { return double.NaN; }
        }

        // The right side of the equation that drives D1@<mate>: lift (a plain variable, quotes taken off) or the expression; null if none.
        internal static string MateBinding(IModelDoc2 asm, string mate)
        {
            try
            {
                IEquationMgr em = asm.GetEquationMgr() as IEquationMgr; if (em == null) return null;
                string want = "D1@" + mate; int n = em.GetCount();
                for (int i = 0; i < n; i++)
                {
                    string l, rh; if (!Par.SplitEquation(em.get_Equation(i), out l, out rh)) continue;
                    if (!string.Equals(l, want, StringComparison.OrdinalIgnoreCase) && !l.StartsWith(want + "@", StringComparison.OrdinalIgnoreCase)) continue;
                    string e = rh ?? ""; int c = Par.CommentAt(e); if (c >= 0) e = e.Substring(0, c); e = e.Trim();
                    if (e.Length > 2 && e[0] == '"' && e[e.Length - 1] == '"' && e.IndexOf('"', 1) == e.Length - 1) e = e.Substring(1, e.Length - 2);
                    return e;
                }
            }
            catch { }
            return null;
        }

        internal static string MateLine(IModelDoc2 asm, AsmMateInfo m)
        {
            try
            {
                StringBuilder b = new StringBuilder("mate '" + m.Name + "': " + m.Kind);
                if (m.Kind == "distance" || m.Kind == "angle" || m.Kind == "distance limit" || m.Kind == "angle limit")
                {
                    bool ang = m.Kind == "angle" || m.Kind == "angle limit"; double v = MateValue(asm, m.Name, ang);
                    b.Append(double.IsNaN(v) ? " (value unreadable)" : " " + Ctx.N(v) + (ang ? " deg" : " mm"));
                    if (m.Kind.EndsWith(" limit", StringComparison.Ordinal)) b.Append(" " + LimitText(asm, m.Name));
                    string bind = MateBinding(asm, m.Name); if (bind != null) b.Append(" = " + bind);
                }
                if (m.Rec != null) b.Append(m.Rec.Kind == "lock" ? ", " + m.Rec.Comp[0] + " to " + m.Rec.Comp[1] : ", " + m.Rec.EndText(0) + " to " + m.Rec.EndText(1));
                else b.Append(" (not made by Asm" + (m.Comps.Count > 0 ? "; between " + string.Join(" and ", m.Comps.ToArray()) : "") + ")");
                b.Append(", " + (!m.Readable ? "state unreadable" : m.Suppressed ? "suppressed" : m.Code == 0 ? "ok" : m.Warn ? "warning (SOLIDWORKS " + CodeText(m.Code, true) + ")" : "ERROR (SOLIDWORKS " + CodeText(m.Code, false) + ")"));
                return b.ToString();
            }
            catch (Exception e) { return "mate '" + m.Name + "': unreadable (" + e.Message + ")"; }
        }

        // ", against 'Pin lift'" from the mates of comp that read an error or warning.
        static string Fought(List<AsmMateInfo> mates, string comp)
        {
            List<string> bad = mates.Where(m => m.Involves(comp) && m.Code != 0).Select(m => "'" + m.Name + "' " + (m.Warn ? "(warning " + m.Code + ")" : "(error " + m.Code + ")")).ToList();
            return bad.Count == 0 ? "" : " (mates reporting it: " + string.Join(", ", bad.ToArray()) + ")";
        }

        // ------------------------------------------------------------------ the linked equation file

        static List<string> LinkLines(IModelDoc2 asm, List<IComponent2> comps)
        {
            List<string> o = new List<string>();
            try
            {
                // file -> who is linked to it, in order: the assembly, then each component's document (each file once)
                Dictionary<string, List<string>> by = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase); List<string> order = new List<string>();
                Action<IModelDoc2, string> look = (d, who) =>
                {
                    string f = LinkedFile(d); if (f == null) return;
                    List<string> l; if (!by.TryGetValue(f, out l)) { l = new List<string>(); by[f] = l; order.Add(f); }
                    if (!l.Contains(who)) l.Add(who);
                };
                look(asm, "the assembly");
                foreach (IComponent2 c in comps)
                {
                    IModelDoc2 md = null; string n = "?"; try { n = c.Name2; md = c.GetModelDoc2() as IModelDoc2; } catch { }
                    if (md != null) look(md, n);
                }
                foreach (string f in order) o.Add("  equation file " + f + ": linked into " + string.Join(", ", by[f].ToArray()) + "; " + FileText(f));
            }
            catch (Exception e) { o.Add("  equation file: unreadable (" + e.Message + ")"); }
            return o;
        }

        // The equation file a document is linked to (IEquationMgr LinkToFile and FilePath, PROBES P75), or null.
        internal static string LinkedFile(IModelDoc2 d)
        {
            try { IEquationMgr em = d.GetEquationMgr() as IEquationMgr; if (em != null && em.LinkToFile) { string f = em.FilePath; return string.IsNullOrEmpty(f) ? null : f; } } catch { }
            return null;
        }

        // "it holds lift = 3mm, gap = 0.3mm" from the file's own lines.
        static string FileText(string f)
        {
            try
            {
                if (!File.Exists(f)) return "the file is missing";
                List<string> vs = new List<string>();
                foreach (string raw in File.ReadAllLines(f))
                {
                    string l, rh; if (!Par.SplitEquation(raw.Trim(), out l, out rh)) continue;
                    string e = rh ?? ""; int c = Par.CommentAt(e); if (c >= 0) e = e.Substring(0, c);
                    vs.Add(l + " = " + e.Trim());
                }
                if (vs.Count == 0) return "it holds no variables";
                return "it holds " + string.Join(", ", vs.Take(12).ToArray()) + (vs.Count > 12 ? " and " + (vs.Count - 12) + " more" : "");
            }
            catch (Exception e) { return "it could not be read (" + e.Message + ")"; }
        }

        // ------------------------------------------------------------------ what is still free (A1, Asm.Close, Asm mate lines)

        // The freedoms of c left by its mates, worked out from the mate records: each mate holds directions of c, as if the other end
        // were placed (a chain of floating parts is read one link at a time, so this is a guide, not SOLIDWORKS' own solve). fix: the
        // call that holds the first free direction.
        internal static AsmFree FreeOf(IModelDoc2 asm, IComponent2 c, List<AsmMateInfo> mates, out string fix)
        {
            AsmFree fr = new AsmFree(); fix = "add the mate that holds what is left (sw_inspect lists its mates; sw_guide assemblies)";
            string name = "?"; try { name = c.Name2; } catch { }
            try
            {
                foreach (AsmMateInfo m in mates)
                {
                    if (!m.Involves(name) || m.Suppressed) continue;
                    if (m.Rec == null) { fr.Exact = false; continue; }
                    int me = m.Rec.Index(name); if (me < 0) { fr.Exact = false; continue; }
                    int other = 1 - me;
                    if (m.Rec.Kind == "lock") { fr.All(); continue; }
                    AsmGeo a = GeoOf(asm, m.Rec.Comp[me], m.Rec.End[me], m.Rec.Datum[me]), b = GeoOf(asm, m.Rec.Comp[other], m.Rec.End[other], m.Rec.Datum[other]);
                    Effect(fr, m.Rec.Kind, a, b);
                }
                fix = FixText(asm, c, name, fr);
            }
            catch { fr.Exact = false; }
            return fr;
        }

        // What one mate holds of the component at end a (other end b).
        static void Effect(AsmFree fr, string kind, AsmGeo a, AsmGeo b)
        {
            string ga = a.G, gb = b.G;
            if (kind == "coincident" || kind == "distance")
            {
                if (ga == "plane" && gb == "plane") { fr.FixT(a.D); fr.FixR(AsmFree.Perps(a.D)); }
                else if (ga == "line" && gb == "line") { if (kind == "distance") { fr.FixR(AsmFree.Perps(a.D)); fr.Exact = false; } else { fr.FixT(AsmFree.Perps(a.D)); fr.FixR(AsmFree.Perps(a.D)); } }
                else if (ga == "point" && gb == "point") { if (kind == "distance") fr.Exact = false; else foreach (double[] e in AsmFree.E3) fr.FixT(e); }
                else if (ga == "point" && gb == "plane") fr.FixT(b.D);
                else if (ga == "plane" && gb == "point") fr.FixT(a.D);
                else if (ga == "line" && gb == "plane") { fr.FixT(b.D); fr.FixR(AsmFree.Unit(AsmFree.Cross(a.D, b.D))); }
                else if (ga == "plane" && gb == "line") { fr.FixT(a.D); fr.FixR(AsmFree.Unit(AsmFree.Cross(a.D, b.D))); }
                else if (ga == "point" && gb == "line") fr.FixT(AsmFree.Perps(b.D));
                else if (ga == "line" && gb == "point") fr.FixT(AsmFree.Perps(a.D));
                else fr.Exact = false;
            }
            else if (kind == "locked concentric")
            {
                if (ga == "line" && gb == "line") { fr.FixT(AsmFree.Perps(a.D)); fr.FixR(AsmFree.Perps(a.D)); fr.FixR(a.D); }
                else fr.Exact = false;
            }
            else if (kind == "tangent")
            {
                // a cylinder on a plane: its axis keeps its distance from the plane and stays parallel to it (PROBES P99)
                if (ga == "line" && gb == "plane") { fr.FixT(b.D); fr.FixR(AsmFree.Unit(AsmFree.Cross(a.D, b.D))); }
                else if (ga == "plane" && gb == "line") { fr.FixT(a.D); fr.FixR(AsmFree.Unit(AsmFree.Cross(a.D, b.D))); }
                else fr.Exact = false;
            }
            else if (kind == "width")
            {
                // centred across the width; whether it also holds the turns depends on the faces, so the read is marked inexact
                if (ga == "plane") fr.FixT(a.D); else if (gb == "plane") fr.FixT(b.D);
                fr.Exact = false;
            }
            else if (kind == "profile center" || kind == "locked profile center")
            {
                // face on face and centred; a rectangle also holds the turn about the face normal, a circle only when locked
                double[] n = ga == "plane" ? a.D : gb == "plane" ? b.D : null;
                if (n == null) { fr.Exact = false; }
                else { foreach (double[] e in AsmFree.E3) fr.FixT(e); fr.FixR(AsmFree.Perps(n)); if (kind == "locked profile center") fr.FixR(n); else fr.Exact = false; }
            }
            else if (kind == "distance limit" || kind == "angle limit") { }   // a range holds no freedom: the component still moves within it
            else if (kind == "concentric")
            {
                if (ga == "line" && gb == "line") { fr.FixT(AsmFree.Perps(a.D)); fr.FixR(AsmFree.Perps(a.D)); }
                else if (ga == "line" && gb == "point") fr.FixT(AsmFree.Perps(a.D));
                else if (ga == "point" && gb == "line") fr.FixT(AsmFree.Perps(b.D));
                else fr.Exact = false;
            }
            else if (kind == "parallel")
            {
                if ((ga == "plane" && gb == "plane") || (ga == "line" && gb == "line")) fr.FixR(AsmFree.Perps(a.D));
                else if ((ga == "line" && gb == "plane") || (ga == "plane" && gb == "line")) fr.FixR(AsmFree.Unit(AsmFree.Cross(a.D, b.D)));
                else fr.Exact = false;
            }
            else if (kind == "angle" || kind == "perpendicular")
            {
                double[] x = (ga == "plane" || ga == "line") && (gb == "plane" || gb == "line") ? AsmFree.Unit(AsmFree.Cross(a.D, b.D)) : null;
                if (x != null) fr.FixR(x); else fr.Exact = false;
            }
            else fr.Exact = false;
        }

        // The feature of that name in the document's own tree, at any depth (a mate under Mates, a plane in a folder), without going into
        // a component's node: Sk.FeatureDeep would also find the features of the parts inside it.
        internal static IFeature OwnFeature(IModelDoc2 d, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            IFeature f = null; try { f = d.FirstFeature() as IFeature; } catch { }
            int guard = 0;
            while (f != null && guard++ < 20000) { IFeature hit = OwnFeatureWithin(f, name, 0); if (hit != null) return hit; try { f = f.GetNextFeature() as IFeature; } catch { f = null; } }
            return null;
        }
        static IFeature OwnFeatureWithin(IFeature f, string name, int depth)
        {
            string n = null, t = ""; try { n = f.Name; t = f.GetTypeName2() ?? ""; } catch { }
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return f;
            if (depth > 6 || t == "Reference") return null;
            IFeature s = null; try { s = f.GetFirstSubFeature() as IFeature; } catch { }
            int guard = 0;
            while (s != null && guard++ < 5000) { IFeature hit = OwnFeatureWithin(s, name, depth + 1); if (hit != null) return hit; try { s = s.GetNextSubFeature() as IFeature; } catch { s = null; } }
            return null;
        }

        // The geometry of a recorded end in assembly coordinates.
        internal static AsmGeo GeoOf(IModelDoc2 asm, string comp, string end, string datum)
        {
            AsmGeo g = new AsmGeo();
            try
            {
                if (end == "entity") return g;
                if (end == "component") { g.G = "component"; return g; }
                IModelDoc2 d = asm; double[] xf = null;
                if (!string.IsNullOrEmpty(comp))
                {
                    IComponent2 c = FindComp(asm, comp); if (c == null) return g;
                    d = c.GetModelDoc2() as IModelDoc2; if (d == null) return g; xf = Xf(c);
                }
                if (end == "origin") { g.G = "point"; return g; }
                if (end == "shape")
                {
                    // Y2: the direction is in the record, in the component's own coordinates, so no face has to be found again.
                    // A cone is left unread: it holds its axis and its place along it at once, which the freedom read has no kind for.
                    double[] sd = AsmMateRec.ShapeDir(datum); if (sd == null || AsmMateRec.ShapeIsCone(datum)) return g;
                    g.D = AsmFree.Unit(Rot(sd, xf)); if (g.D == null) return g;
                    g.G = AsmMateRec.ShapeIsCyl(datum) ? "line" : "plane";
                    return g;
                }
                if (end == "face")
                {
                    IPartDoc pd = d as IPartDoc; IFace2 f = pd == null ? null : pd.GetEntityByName(datum, 2) as IFace2; if (f == null) return g;   // swSelectType_e faces 2 (Pick.Named)
                    ISurface s = f.GetSurface() as ISurface; if (s == null) return g;
                    if (s.IsPlane()) { g.G = "plane"; g.D = AsmFree.Unit(Rot(f.Normal as double[], xf)); }
                    else if (s.IsCylinder()) { double[] p = s.CylinderParams as double[]; g.G = "line"; g.D = AsmFree.Unit(Rot(new double[] { p[3], p[4], p[5] }, xf)); }
                    if (g.D == null) g.G = "none";
                    return g;
                }
                IFeature ft = OwnFeature(d, datum); if (ft == null) return g;
                string t = ""; try { t = ft.GetTypeName2() ?? ""; } catch { }
                if (t == "RefPlane") { g.G = "plane"; g.D = AsmFree.Unit(Rot(PlaneNormal(ft), xf)); }
                else if (t == "RefAxis")
                {
                    double[] p = ((IRefAxis)ft.GetSpecificFeature2()).GetRefAxisParams() as double[];
                    if (p != null && p.Length >= 6) { g.G = "line"; g.D = AsmFree.Unit(Rot(new double[] { p[3] - p[0], p[4] - p[1], p[5] - p[2] }, xf)); }
                }
                else if (t == "OriginProfileFeature") g.G = "point";
                if ((g.G == "plane" || g.G == "line") && g.D == null) g.G = "none";
            }
            catch { g.G = "none"; }
            return g;
        }

        // A RefPlane's normal: the third row of IRefPlane.Transform (lib/FtMore.cs PlaneText).
        internal static double[] PlaneNormal(IFeature plane)
        {
            try { double[] t = ((MathTransform)((IRefPlane)plane.GetSpecificFeature2()).Transform).ArrayData as double[]; return new double[] { t[6], t[7], t[8] }; }
            catch { return null; }
        }

        // The first three planes of a document (its Front, Top and Right planes) with their normals in the given frame.
        internal static List<KeyValuePair<string, double[]>> BasePlanes(IModelDoc2 d, double[] xf)
        {
            List<KeyValuePair<string, double[]>> r = new List<KeyValuePair<string, double[]>>(); int guard = 0;
            try
            {
                IFeature f = d.FirstFeature() as IFeature;
                while (f != null && r.Count < 3 && guard++ < 2000)
                {
                    string t = ""; try { t = f.GetTypeName2() ?? ""; } catch { }
                    if (t == "RefPlane") { double[] n = AsmFree.Unit(Rot(PlaneNormal(f), xf)); if (n != null) r.Add(new KeyValuePair<string, double[]>(f.Name, n)); }
                    f = f.GetNextFeature() as IFeature;
                }
            }
            catch { }
            return r;
        }

        // The plane of the list facing d most (best true) or least (best false), or null.
        static KeyValuePair<string, double[]>? Facing(List<KeyValuePair<string, double[]>> planes, double[] d, bool best)
        {
            KeyValuePair<string, double[]>? hit = null; double score = best ? -1 : 2;
            foreach (KeyValuePair<string, double[]> p in planes)
            {
                double k = Math.Abs(AsmFree.Dot(p.Value, d));
                if (best ? k > score : k < score) { score = k; hit = p; }
            }
            return hit;
        }

        static string Q(string s) { return "\"" + s + "\""; }

        // "add a Distance or Coincident from Pin's Top Plane (it faces Y) to ..." for the first free translation, else the first free rotation.
        static string FixText(IModelDoc2 asm, IComponent2 c, string name, AsmFree fr)
        {
            List<double[]> ft = AsmFree.Free(fr.T), frr = AsmFree.Free(fr.R);
            IModelDoc2 md = null; try { md = c.GetModelDoc2() as IModelDoc2; } catch { }
            List<KeyValuePair<string, double[]>> own = md == null ? new List<KeyValuePair<string, double[]>>() : BasePlanes(md, Xf(c));
            List<KeyValuePair<string, double[]>> top = BasePlanes(asm, null);
            string comp = "Asm.Comp(" + Q(name) + ")";
            if (ft.Count == 3 && frr.Count == 3)
                return "mate it to placed parts or to the assembly's planes until it is fully placed: three plane pairs, for example Asm.Coincident(\"<purpose>\", " + comp + ".Plane(\"Right Plane\"), Asm.Plane(\"Right Plane\")) and the same for its Top and Front planes, or a Concentric and a Distance (sw_guide assemblies)";
            if (ft.Count > 0)
            {
                double[] d = ft[0]; string ax = AsmFree.Name(d);
                KeyValuePair<string, double[]>? p = Facing(own, d, true), q = Facing(top, d, true);
                string pn = p.HasValue ? p.Value.Key : "a plane facing " + ax, qn = q.HasValue ? q.Value.Key : null;
                return "add a Distance or Coincident from " + name + "'s " + pn + " (it faces " + ax + ") to a plane facing " + ax + " of a placed component" + (qn != null ? " or to the assembly's " + qn : "") +
                    ", for example Asm.Distance(\"<purpose>\", " + comp + ".Plane(" + Q(pn) + "), " + (qn != null ? "Asm.Plane(" + Q(qn) + ")" : "<plane>") + ", <mm>)";
            }
            if (frr.Count > 0)
            {
                double[] a = frr[0]; string ax = AsmFree.Name(a);
                KeyValuePair<string, double[]>? p = Facing(own, a, false);
                if (p.HasValue)
                {
                    string fx = AsmFree.Name(p.Value.Value); KeyValuePair<string, double[]>? q = Facing(top, p.Value.Value, true); string qn = q.HasValue ? q.Value.Key : null;
                    return "to stop it turning about " + ax + ", add a Parallel or Coincident from " + name + "'s " + p.Value.Key + " (it faces " + fx + ") to a plane facing " + fx + " of a placed component" + (qn != null ? " or to the assembly's " + qn : "") +
                        ", for example Asm.Parallel(\"<purpose>\", " + comp + ".Plane(" + Q(p.Value.Key) + "), " + (qn != null ? "Asm.Plane(" + Q(qn) + ")" : "<plane>") + ")";
                }
                return "to stop it turning about " + ax + ", add a Parallel or Coincident between one of " + name + "'s planes and a plane of a placed component";
            }
            return "read its mates in sw_inspect and add the mate that holds what is left (sw_guide assemblies)";
        }
    }
}
