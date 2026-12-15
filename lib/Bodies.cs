// Solid bodies (docs/DESIGN.md C7, ported from an earlier SOLIDWORKS script library; E5's comparison, ported from dock2_compare.py).
// Reads (All, Volume, Box, Report, Only, Other, Largest, Total, PartVolMax) work anywhere. Everything that imports a file, makes a
// temporary body, selects or adds a feature (StepBodies, TBox, Copy, Op, Pieces, Combine, CombineMany, AddBody, Compare) runs only
// inside SOLIDWORKS (the in-process host, through sw_exec or a built-in script): it fails otherwise. Units: mm, mm3 and degrees at the
// surface, metres and radians to SOLIDWORKS. No COM reference is kept between calls. C# 5.
//
// G1, temporary use of reference geometry (STEP from others): StepBodies gives TEMPORARY bodies, copies of the file's bodies in its own
// coordinates. They are not in the feature tree, are never saved with the part and are gone when the script ends; the imported document
// is closed again inside StepBodies, also when it fails, and the part is made active again. Compare (and sw_check compare, which runs it
// as a built-in script) only moves those copies and copies of the part's body, so the part is never changed; sw_check compare measures
// the part before and after and says so. Only AddBody puts a body into the part (a feature), and that is a deliberate build step; a named,
// hidden reference body placed by a transform is G2 (Phase 6).
//
// Transforms are given as 16 numbers, a 4x4 matrix row by row, applied to a column vector: p' = M [x y z 1]; the rotation is the top
// left 3x3, the translation (mm) the 4th, 8th and 12th numbers, the last row 0, 0, 0, 1. Only rigid motions are accepted. SOLIDWORKS'
// own MathTransform array is [R (9) rows, t (3, m), scale, 3 unused] with p' = p R + t (DESIGN 12), so R there is M's rotation transposed.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // The result of Bodies.Compare. Volumes in mm3; a difference is what one body has that the other does not.
    public class BodyCompare
    {
        public string Part, File, RefBody, TransformText;
        public double PartVolume, RefVolume, PartMinusRef, RefMinusPart, Common, Tolerance;
        public int PartMinusRefPieces, RefMinusPartPieces;
        public bool Match;
        public string Verdict { get { return Match ? "MATCH" : "DIFFERENT"; } }
    }

    public static class Bodies
    {
        // swBodyOperationType_e
        public const int OpIntersect = 15901, OpCut = 15902, OpAdd = 15903;
        // InsertCombineFeature selection marks (DESIGN 12, verified for cut and add): cut = main body mark 1, tools mark 2; add = every body
        // mark 2. Common (intersect) uses mark 2 for every body as add does (not verified live yet).
        const int MarkMain = 1, MarkTool = 2;

        static string OpName(int op) { return op == OpAdd ? "add" : op == OpCut ? "subtract" : op == OpIntersect ? "common" : "operation " + op; }

        static void RequireHost(string what)
        {
            if (!Ctx.InHost) Ctx.Fail(what + " runs only inside SOLIDWORKS: the in-process host is not loaded (see sw_status; sw_session load_host). It imports, makes bodies or selects, which this server does only inside SOLIDWORKS.");
        }

        static IPartDoc Part(IModelDoc2 doc)
        {
            IPartDoc p = doc as IPartDoc;
            if (p == null || doc.GetType() != 1) Ctx.Fail("Bodies works on parts; the active document is " + (doc == null ? "none" : doc.GetType() == 2 ? "an assembly" : doc.GetType() == 3 ? "a drawing" : "not a part"));
            return p;
        }

        static void NoOpenSketch(IModelDoc2 doc) { if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is still open: Close() it first"); }

        static IMathUtility MathU()
        {
            if (Ctx.App == null) Ctx.Fail("no SOLIDWORKS application in the library context");
            IMathUtility mu = Ctx.App.GetMathUtility() as IMathUtility; if (mu == null) Ctx.Fail("GetMathUtility returned nothing");
            return mu;
        }

        // ---------------------------------------------------------------- reads

        // The part's visible solid bodies (hidden bodies, such as a future reference body, are left out; as Pick and the server's measures).
        public static List<IBody2> All()
        {
            List<IBody2> r = new List<IBody2>(); object[] bs = Part(Ctx.Model()).GetBodies2(0, true) as object[];
            if (bs != null) foreach (object b in bs) r.Add((IBody2)b);
            return r;
        }

        // mm3 (default mass-property accuracy, good to about 1 part in a million); NaN when SOLIDWORKS gives nothing.
        public static double Volume(IBody2 b)
        {
            if (b == null) Ctx.Fail("Bodies.Volume needs a body, not null");
            double[] p = b.GetMassProperties(1.0) as double[];
            return p == null || p.Length < 4 ? double.NaN : p[3] * 1e9;
        }

        // [x0, y0, z0, x1, y1, z1] in mm.
        public static double[] Box(IBody2 b)
        {
            if (b == null) Ctx.Fail("Bodies.Box needs a body, not null");
            double[] x = b.GetBodyBox() as double[]; if (x == null || x.Length < 6) Ctx.Fail("SOLIDWORKS gave no box for the body");
            double[] r = new double[6]; for (int i = 0; i < 6; i++) r[i] = x[i] * 1000.0;
            return r;
        }

        // "[-20, 0, -15, 20, 20, 15]" (mm).
        public static string BoxText(IBody2 b) { return "[" + string.Join(", ", Box(b).Select(v => Ctx.N(v)).ToArray()) + "]"; }

        static string BodyName(IBody2 b) { try { return b.Name; } catch { return "?"; } }

        static string BodyLine(IBody2 b) { return BodyName(b) + ": " + Ctx.N(Volume(b)) + " mm3, " + b.GetFaceCount() + " faces, box " + BoxText(b); }

        static string Listing(List<IBody2> bs) { return bs.Count == 0 ? "" : ": " + string.Join("; ", bs.Select(x => BodyLine(x)).ToArray()); }

        static string Solids(int n) { return n + " solid " + (n == 1 ? "body" : "bodies"); }

        // "tag: 2 solid bodies, total 48000 mm3" and one line per body.
        public static void Report(string tag)
        {
            List<IBody2> bs = All(); double tot = 0; foreach (IBody2 b in bs) tot += Volume(b);
            Ctx.Print(tag + ": " + Solids(bs.Count) + ", total " + Ctx.N(tot) + " mm3");
            foreach (IBody2 b in bs) Ctx.Print("  " + BodyLine(b));
        }

        // The part's only solid body; fails, naming what it found, when there is not exactly one.
        public static IBody2 Only(string why)
        {
            List<IBody2> bs = All();
            if (bs.Count != 1) Ctx.Fail(why + ": expected one solid body, found " + bs.Count + Listing(bs));
            return bs[0];
        }

        // A solid body of the part other than notThis.
        public static IBody2 Other(IBody2 notThis)
        {
            List<IBody2> bs = All(); string n = notThis == null ? null : BodyName(notThis);
            foreach (IBody2 b in bs) if (BodyName(b) != n && !Pick.Same(b, notThis)) return b;
            Ctx.Fail("there is no solid body other than '" + n + "' (found " + bs.Count + ")"); return null;
        }

        public static IBody2 Largest()
        {
            IBody2 best = null; double bv = -1;
            foreach (IBody2 b in All()) { double v = Volume(b); if (v > bv) { bv = v; best = b; } }
            if (best == null) Ctx.Fail("the part has no solid body");
            return best;
        }

        // Sum of the solid bodies' volumes, mm3.
        public static double Total() { double t = 0; foreach (IBody2 b in All()) t += Volume(b); return t; }

        // The part's volume from document-level mass properties, mm3, as Measure reads it. The name is kept from swlib; PROBES P18 found
        // every AccuracyLevel gives the same volume and that setting it changes document state, so it is never set (E6).
        public static double PartVolMax()
        {
            IModelDoc2 doc = Ctx.Model(); Part(doc);
            IMassProperty2 mp = doc.Extension.CreateMassProperty2() as IMassProperty2; if (mp == null) Ctx.Fail("CreateMassProperty2 returned nothing");
            mp.UseSystemUnits = true;
            return mp.Volume * 1e9;
        }

        // ---------------------------------------------------------------- transforms (no document change; allowed anywhere)

        static double R(double[] m, int i, int j) { return m[4 * i + j]; }

        // Null when m is null (identity) or a rigid 4x4 matrix as described at the top; else what is wrong with it.
        public static string CheckMatrix(double[] m)
        {
            if (m == null) return null;
            if (m.Length != 16) return "a transform is 16 numbers (a 4x4 matrix, row by row, translation in mm as the 4th, 8th and 12th numbers), not " + m.Length;
            foreach (double v in m) if (double.IsNaN(v) || double.IsInfinity(v)) return "the transform has a number that is not finite";
            bool lastRow = Math.Abs(m[12]) <= 1e-9 && Math.Abs(m[13]) <= 1e-9 && Math.Abs(m[14]) <= 1e-9 && Math.Abs(m[15] - 1) <= 1e-9;
            if (!lastRow)
            {
                bool transposed = Math.Abs(m[3]) <= 1e-9 && Math.Abs(m[7]) <= 1e-9 && Math.Abs(m[11]) <= 1e-9 && Math.Abs(m[15] - 1) <= 1e-9;
                return "the transform's last row must be 0, 0, 0, 1, not " + Num(m[12]) + ", " + Num(m[13]) + ", " + Num(m[14]) + ", " + Num(m[15]) +
                    (transposed ? ": the translation is in the last row. Give the matrix row by row with the translation (x, y, z in mm) as the 4th, 8th and 12th numbers" : "");
            }
            double worst = 0;
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++)
            {
                double d = R(m, i, 0) * R(m, j, 0) + R(m, i, 1) * R(m, j, 1) + R(m, i, 2) * R(m, j, 2);
                worst = Math.Max(worst, Math.Abs(d - (i == j ? 1 : 0)));
            }
            double det = R(m, 0, 0) * (R(m, 1, 1) * R(m, 2, 2) - R(m, 1, 2) * R(m, 2, 1)) - R(m, 0, 1) * (R(m, 1, 0) * R(m, 2, 2) - R(m, 1, 2) * R(m, 2, 0)) + R(m, 0, 2) * (R(m, 1, 0) * R(m, 2, 1) - R(m, 1, 1) * R(m, 2, 0));
            if (worst > 1e-6 || det < 0)
                return "the transform's rotation (the first three numbers of the first three rows) must be a rotation: unit rows at right angles, determinant +1, no scaling or mirroring (" +
                    (det < 0 ? "determinant " + Num(det) + ", a mirror" : "rows off by " + worst.ToString("0.###e+0", CultureInfo.InvariantCulture)) + "). Give at least 7 significant digits (cos 45 deg = 0.70710678)";
            return null;
        }

        public static bool IsIdentity(double[] m)
        {
            if (m == null) return true;
            if (m.Length != 16) return false;
            for (int i = 0; i < 16; i++) if (Math.Abs(m[i] - (i % 5 == 0 ? 1 : 0)) > 1e-12) return false;
            return true;
        }

        static string Num(double v)
        {
            double r = Math.Round(v, 9); if (r == 0) r = 0; // no "-0"
            return r.ToString("0.#########", CultureInfo.InvariantCulture);
        }

        // "identity", or "[1, 0, 0, 5; 0, 1, 0, 0; 0, 0, 1, 0; 0, 0, 0, 1]" (rows separated by ;).
        public static string MatrixText(double[] m)
        {
            if (IsIdentity(m)) return "identity";
            if (m == null || m.Length != 16) return "(not a 4x4 matrix)";
            List<string> rows = new List<string>();
            for (int i = 0; i < 4; i++) rows.Add(Num(m[4 * i]) + ", " + Num(m[4 * i + 1]) + ", " + Num(m[4 * i + 2]) + ", " + Num(m[4 * i + 3]));
            return "[" + string.Join("; ", rows.ToArray()) + "]";
        }

        // A SOLIDWORKS MathTransform from a rigid 4x4 matrix (16 numbers, row by row, translation in mm; see the top of the file).
        public static MathTransform Xf(double[] m)
        {
            string bad = CheckMatrix(m); if (bad != null) Ctx.Fail(bad);
            if (m == null) m = new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
            double[] a = new double[16];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) a[3 * i + j] = m[4 * j + i]; // p' = p R + t: R is M's rotation transposed
            a[9] = Ctx.M(m[3]); a[10] = Ctx.M(m[7]); a[11] = Ctx.M(m[11]); a[12] = 1;
            MathTransform t = MathU().CreateTransform(a) as MathTransform; if (t == null) Ctx.Fail("CreateTransform returned nothing");
            return t;
        }

        // Rotation by degs about the model Z axis through (cx, cy), then a move by (dx, dy, dz); mm and degrees.
        public static MathTransform RotZ(double cx, double cy, double degs, double dx, double dy, double dz)
        {
            double a = degs * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
            return Xf(new double[] { c, -s, 0, cx - (cx * c - cy * s) + dx, s, c, 0, cy - (cx * s + cy * c) + dy, 0, 0, 1, dz, 0, 0, 0, 1 });
        }

        // ---------------------------------------------------------------- temporary bodies (inside SOLIDWORKS only)

        // A temporary box body, model mm.
        public static IBody2 TBox(double x0, double x1, double y0, double y1, double z0, double z1)
        {
            RequireHost("Bodies.TBox");
            double ax = Math.Min(x0, x1), bx = Math.Max(x0, x1), ay = Math.Min(y0, y1), by = Math.Max(y0, y1), az = Math.Min(z0, z1), bz = Math.Max(z0, z1);
            if (!(bx - ax > 1e-9 && by - ay > 1e-9 && bz - az > 1e-9)) Ctx.Fail("Bodies.TBox needs a size in every direction (" + Ctx.N(bx - ax) + " x " + Ctx.N(by - ay) + " x " + Ctx.N(bz - az) + " mm)");
            IModeler md = Ctx.App.GetModeler() as IModeler; if (md == null) Ctx.Fail("GetModeler returned nothing");
            IBody2 b = md.CreateBodyFromBox3(new double[] { Ctx.M((ax + bx) / 2), Ctx.M((ay + by) / 2), Ctx.M(az), 0, 0, 1, Ctx.M(bx - ax), Ctx.M(by - ay), Ctx.M(bz - az) }) as IBody2;
            if (b == null) Ctx.Fail("CreateBodyFromBox3 returned nothing");
            return b;
        }

        // A temporary copy of a body (of the part, or another temporary body).
        public static IBody2 Copy(IBody2 b)
        {
            RequireHost("Bodies.Copy");
            if (b == null) Ctx.Fail("Bodies.Copy needs a body, not null");
            IBody2 c = b.Copy2(false) as IBody2; if (c == null) Ctx.Fail("SOLIDWORKS could not copy the body '" + BodyName(b) + "'");
            return c;
        }

        // Moves a temporary body (in place) and returns it.
        public static IBody2 Apply(IBody2 b, MathTransform t)
        {
            RequireHost("Bodies.Apply");
            if (b == null || t == null) Ctx.Fail("Bodies.Apply needs a body and a transform");
            if (!b.ApplyTransform(t)) Ctx.Fail("SOLIDWORKS did not move the body '" + BodyName(b) + "' (ApplyTransform returned false; only temporary bodies can be moved: Bodies.Copy it first)");
            return b;
        }

        // The bodies a boolean of a and b leaves (OpIntersect, OpCut = a minus b, OpAdd), worked on copies so a and b stay as they are:
        // null when SOLIDWORKS returned nothing (error holds its swBodyOperationError_e code), else the list, which may be empty.
        public static List<IBody2> Pieces(IBody2 a, IBody2 b, int op, out int error)
        {
            RequireHost("Bodies.Pieces");
            if (op != OpIntersect && op != OpCut && op != OpAdd) Ctx.Fail("op must be Bodies.OpIntersect, Bodies.OpCut or Bodies.OpAdd, not " + op);
            IBody2 ac = Copy(a), bc = Copy(b); error = 0;
            object[] r = ac.Operations2(op, bc, out error) as object[];
            if (r == null) return null;
            List<IBody2> l = new List<IBody2>(); foreach (object o in r) { IBody2 x = o as IBody2; if (x != null) l.Add(x); }
            return l;
        }

        // The one body a boolean leaves; fails with what happened otherwise.
        public static IBody2 Op(IBody2 a, IBody2 b, int op, string what)
        {
            int err; List<IBody2> r = Pieces(a, b, op, out err);
            if (r == null || r.Count == 0) Ctx.Fail(what + ": Operations2(" + OpName(op) + ") gave no body (error code " + err + ")");
            if (r.Count > 1) Ctx.Fail(what + ": Operations2(" + OpName(op) + ") gave " + r.Count + " bodies; use Bodies.Pieces to take several");
            return r[0];
        }

        // ---------------------------------------------------------------- STEP reference bodies (G1; inside SOLIDWORKS only)

        // Temporary copies of a STEP file's solid bodies, in the file's coordinates (an assembly keeps each component's placement), whose
        // name ("component/body" in an assembly) contains filter (any case; null or "" keeps all). The file is imported from a uniquely
        // named temporary copy, so the imported document can never share a title with an open one, and that document is closed again and
        // the part made active again (ActivateDoc3, no rebuild) whether this succeeds or fails. Fails when nothing is kept.
        public static List<IBody2> StepBodies(string path, string filter = null)
        {
            RequireHost("Bodies.StepBodies");
            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) Ctx.Fail("Bodies.StepBodies needs a full path to a STEP file, not '" + path + "'");
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".step" && ext != ".stp") Ctx.Fail("Bodies.StepBodies reads STEP files (.step, .stp), not " + Path.GetFileName(path));
            if (!System.IO.File.Exists(path)) Ctx.Fail("STEP file not found: " + path);
            if (filter == "") filter = null;
            ISldWorks app = Ctx.App; IModelDoc2 doc = Ctx.Model(); string title = doc.GetTitle(), docPath = doc.GetPathName();
            string dir = Path.Combine(Path.GetTempPath(), "sw-mcp-import"); Directory.CreateDirectory(dir);
            string copy = Path.Combine(dir, "__swmcp_ref_" + Guid.NewGuid().ToString("N").Substring(0, 12) + ext);
            System.IO.File.Copy(path, copy, true);
            IModelDoc2 src = null; List<IBody2> r = new List<IBody2>(); List<string> seen = new List<string>(); int typ = 0;
            try
            {
                int err = 0;
                src = app.LoadFile4(copy, "r", null, ref err) as IModelDoc2;
                if (src == null) Ctx.Fail("SOLIDWORKS could not import " + Path.GetFileName(path) + " (LoadFile4 error " + err + ")");
                typ = src.GetType();
                if (typ == 1)
                {
                    object[] bs = ((IPartDoc)src).GetBodies2(0, false) as object[];
                    if (bs != null) foreach (object o in bs)
                    {
                        IBody2 b = (IBody2)o; string n = BodyName(b); seen.Add(n + " " + Ctx.N(Volume(b)) + " mm3");
                        if (filter != null && n.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        r.Add(Copy(b));
                    }
                }
                else if (typ == 2)
                {
                    object[] comps = ((IAssemblyDoc)src).GetComponents(false) as object[];
                    if (comps != null) foreach (object co in comps)
                    {
                        IComponent2 c = (IComponent2)co; object[] bs = c.GetBodies2(0) as object[]; if (bs == null) continue;
                        foreach (object o in bs)
                        {
                            IBody2 b = (IBody2)o; string n = c.Name2 + "/" + BodyName(b); seen.Add(n + " " + Ctx.N(Volume(b)) + " mm3");
                            if (filter != null && n.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            IBody2 cp = Copy(b); MathTransform t = c.Transform2 as MathTransform; if (t != null) cp.ApplyTransform(t);
                            r.Add(cp);
                        }
                    }
                }
                else Ctx.Fail("the import of " + Path.GetFileName(path) + " is a " + (typ == 3 ? "drawing" : "document of type " + typ) + ", not a part or assembly");
            }
            finally
            {
                // Close what was imported (never the part: the copy's unique name cannot be an open document's title), make the part
                // active again, and delete the temporary copy.
                try { if (src != null) { string st = src.GetTitle(); if (st != title) app.CloseDoc(st); } } catch { }
                try
                {
                    IModelDoc2 now = app.ActiveDoc as IModelDoc2;
                    if (now == null || now.GetTitle() != title || now.GetPathName() != docPath) { int e2 = 0; app.ActivateDoc3(title, false, 1, ref e2); }
                }
                catch { }
                try { System.IO.File.Delete(copy); } catch { }
            }
            IModelDoc2 back = app.ActiveDoc as IModelDoc2;
            if (back == null || back.GetTitle() != title) Ctx.Fail("after importing " + Path.GetFileName(path) + ", '" + title + "' could not be made the active document again (now: " + (back == null ? "none" : back.GetTitle()) + ")");
            if (seen.Count == 0) Ctx.Fail(Path.GetFileName(path) + " has no solid body");
            if (r.Count == 0) Ctx.Fail("no body in " + Path.GetFileName(path) + " matches '" + filter + "'; its bodies: " + string.Join("; ", seen.ToArray()));
            Ctx.Print("STEP " + Path.GetFileName(path) + ": " + (typ == 2 ? "assembly" : "part") + ", " + Solids(seen.Count) + " (" + string.Join("; ", seen.ToArray()) + "), kept " + r.Count +
                (filter != null ? " matching '" + filter + "'" : "") + "; the imported document was closed again.");
            return r;
        }

        // ---------------------------------------------------------------- features from bodies (inside SOLIDWORKS only)

        // Puts a temporary body into the part as a feature of its own (a separate body, not merged). Not parametric: for reference geometry
        // and boolean builds; parametric shapes are sketches and Ft features.
        public static IFeature AddBody(string name, IBody2 b)
        {
            RequireHost("Bodies.AddBody");
            IModelDoc2 doc = Ctx.WriteModel("Bodies.AddBody"); IPartDoc part = Part(doc); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "body feature");
            if (b == null) Ctx.Fail("Bodies.AddBody needs a body, not null");
            double v = Volume(b); string box = BoxText(b);
            List<IBody2> was = All(); double before = Total();
            IFeature f = part.CreateFeatureFromBody3(b, false, 1) as IFeature;
            if (f == null) Ctx.Fail("body feature '" + name + "' was not created (CreateFeatureFromBody3 returned nothing; the body may be invalid)");
            f.Name = name; if (f.Name != name) Ctx.Fail(Sk.NameRefused(doc, f, name, "feature"));
            double after = Total(); int now = All().Count;
            Ctx.Print("Feature '" + name + "' [" + f.GetTypeName2() + "]: a body of " + Ctx.N(v) + " mm3, box " + box + "; solid bodies " + was.Count + " -> " + now + ", volume " + Ctx.N(before) + " -> " + Ctx.N(after) + " mm3.");
            return f;
        }

        public static IFeature Combine(string name, int op, IBody2 main, IBody2 tool) { return CombineMany(name, op, main, new IBody2[] { tool }); }

        // A Combine feature of the part's bodies: OpCut takes the tools away from main, OpAdd joins them, OpIntersect keeps what they share.
        public static IFeature CombineMany(string name, int op, IBody2 main, IEnumerable<IBody2> tools)
        {
            RequireHost("Bodies.Combine");
            IModelDoc2 doc = Ctx.WriteModel("Bodies.CombineMany"); Part(doc); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "combine");
            if (op != OpIntersect && op != OpCut && op != OpAdd) Ctx.Fail("op must be Bodies.OpCut, Bodies.OpAdd or Bodies.OpIntersect, not " + op);
            if (main == null) Ctx.Fail("combine '" + name + "' needs a main body");
            List<IBody2> ts = tools == null ? new List<IBody2>() : tools.Where(t => t != null).ToList();
            if (ts.Count == 0) Ctx.Fail("combine '" + name + "' needs at least one tool body");
            string mainName = BodyName(main), toolNames = string.Join(", ", ts.Select(t => "'" + BodyName(t) + "'").ToArray());
            int nb = All().Count; double before = Total();
            ISelectionMgr sm = (ISelectionMgr)doc.SelectionManager;
            doc.ClearSelection2(true);
            SelectData d1 = sm.CreateSelectData(); d1.Mark = op == OpCut ? MarkMain : MarkTool;
            if (!main.Select2(false, d1)) { doc.ClearSelection2(true); Ctx.Fail("could not select the main body '" + mainName + "' for '" + name + "' (it must be a body of the part: put a temporary body in with Bodies.AddBody first)"); }
            foreach (IBody2 t in ts)
            {
                SelectData d2 = sm.CreateSelectData(); d2.Mark = MarkTool;
                if (!t.Select2(true, d2)) { doc.ClearSelection2(true); Ctx.Fail("could not select the tool body '" + BodyName(t) + "' for '" + name + "' (it must be a body of the part: put a temporary body in with Bodies.AddBody first)"); }
            }
            IFeature f = doc.FeatureManager.InsertCombineFeature(op, null, null) as IFeature;
            doc.ClearSelection2(true);
            if (f == null) Ctx.Fail("combine '" + name + "' (" + OpName(op) + " of '" + mainName + "' with " + toolNames + ") was not created" + (op == OpCut || op == OpIntersect ? ": the bodies may not overlap" : ""));
            f.Name = name; if (f.Name != name) Ctx.Fail(Sk.NameRefused(doc, f, name, "feature"));
            doc.EditRebuild3(); bool warn = false; int code = f.GetErrorCode2(out warn);
            if (code != 0 && !warn) Ctx.Fail("'" + name + "' has a rebuild error (" + Track.ErrorName(code) + ", code " + code + ")");
            double after = Total(); int na = All().Count;
            Ctx.Print("Feature '" + name + "' [" + f.GetTypeName2() + "]: " + OpName(op) + " of '" + mainName + "' with " + toolNames + "; solid bodies " + nb + " -> " + na + ", volume " + Ctx.N(before) + " -> " + Ctx.N(after) + " mm3.");
            return f;
        }

        // ---------------------------------------------------------------- E5 compare (inside SOLIDWORKS only)

        class Side { public int Pieces; public double Volume; public List<string> Spots = new List<string>(); public string Note; }

        // A volume for a difference: up to 6 decimals below 1 mm3 (so a residue shows), else as Ctx.N.
        static string Vol(double v)
        {
            if (Math.Abs(v) >= 1) return Ctx.N(v);
            double r = Math.Round(v, 6); if (r == 0) r = 0;
            return r.ToString("0.######", CultureInfo.InvariantCulture);
        }

        static bool BoxesOverlap(double[] a, double[] b)
        {
            for (int i = 0; i < 3; i++) if (a[i + 3] < b[i] - 1e-6 || b[i + 3] < a[i] - 1e-6) return false;
            return true;
        }

        // Volume noise of two mass-property reads of about v mm3 (DESIGN 12: about 1 ppm; E2's floor 2.5e-6 x V).
        static double Noise(double v) { return Math.Max(1e-6, 2.5e-6 * Math.Abs(v)); }

        // What a has that b does not (a minus b). When SOLIDWORKS returns no body that is taken as "nothing left" only if the common
        // volume says so (va - common within the mass-property noise), and as "all of a" only if the boxes do not even overlap;
        // otherwise the comparison fails rather than guess.
        static Side Minus(IBody2 a, IBody2 b, double va, double common, bool commonOk, bool overlap, string what)
        {
            Side s = new Side(); int err; List<IBody2> r = Pieces(a, b, OpCut, out err);
            if (r != null)
            {
                foreach (IBody2 x in r)
                {
                    double v = Volume(x); s.Volume += v; s.Pieces++;
                    if (s.Spots.Count < 5) s.Spots.Add(BoxText(x) + " " + Vol(v) + " mm3"); else if (s.Spots.Count == 5) s.Spots.Add("...");
                }
                return s;
            }
            if (!overlap) { s.Pieces = 1; s.Volume = va; s.Note = "the bodies do not overlap, so all of it; SOLIDWORKS returned no body, error code " + err; return s; }
            double left = va - common;
            if (commonOk && Math.Abs(left) <= Noise(va))
            {
                s.Note = "SOLIDWORKS returned no body (error code " + err + "): nothing left, which the common volume confirms to " + Vol(Math.Abs(left)) + " mm3";
                return s;
            }
            Ctx.Fail("the comparison could not be made: SOLIDWORKS returned no body for " + what + " (Operations2 error code " + err + ")" +
                (commonOk ? ", although the volumes say about " + Vol(left) + " mm3 should be left" : " and none for the common volume either") + ". Nothing in the part was changed.");
            return null;
        }

        static string SideText(Side s)
        {
            return s.Pieces + (s.Pieces == 1 ? " piece, " : " pieces, ") + Vol(s.Volume) + " mm3" + (s.Spots.Count > 0 ? ": " + string.Join("; ", s.Spots.ToArray()) : "") + (s.Note != null ? " (" + s.Note + ")" : "");
        }

        // The part's single solid body against a body of a STEP file, both ways, with temporary bodies only (port of dock2_compare.py).
        // transform (16 numbers, see the top of the file; null = identity) moves the STEP bodies into the part's frame. filter (any case,
        // part of the body name; null = all) picks STEP bodies; of several left, the one closest in volume to the part is compared.
        // tolerance: the largest volume (mm3) each one-way difference (part minus STEP, STEP minus part) may have for MATCH; default 0.01.
        // Prints the transform used and every number, ending with the line "COMPARE: MATCH (...)" or "COMPARE: DIFFERENT (...)", and
        // returns them. A difference is a result, not a failure; the call fails only when the comparison cannot be made.
        public static BodyCompare Compare(string stepPath, double[] transform = null, double tolerance = 0.01, string filter = null)
        {
            RequireHost("Bodies.Compare");
            string bad = CheckMatrix(transform); if (bad != null) Ctx.Fail(bad);
            if (double.IsNaN(tolerance) || double.IsInfinity(tolerance) || tolerance < 0) Ctx.Fail("tolerance must be a volume in mm3, 0 or more (" + tolerance.ToString(CultureInfo.InvariantCulture) + ")");
            IModelDoc2 doc = Ctx.Model(); Part(doc); NoOpenSketch(doc); string title = doc.GetTitle();
            List<IBody2> mine = All();
            if (mine.Count != 1) Ctx.Fail("compare works on a part with one solid body; '" + title + "' has " + mine.Count + Listing(mine));
            IBody2 me = mine[0]; double vme = Volume(me);

            List<IBody2> refs = StepBodies(stepPath, filter);
            if (!IsIdentity(transform)) { MathTransform xf = Xf(transform); foreach (IBody2 r in refs) Apply(r, xf); }
            IBody2 rf = refs.Count == 1 ? refs[0] : refs.OrderBy(x => Math.Abs(Volume(x) - vme)).First();
            double vrf = Volume(rf);
            string which = refs.Count == 1 ? "" : " (the closest in volume to the part of the " + refs.Count + " kept)";

            BodyCompare c = new BodyCompare(); c.Part = title; c.File = Path.GetFileName(stepPath); c.RefBody = BodyName(rf); c.TransformText = MatrixText(transform);
            c.PartVolume = vme; c.RefVolume = vrf; c.Tolerance = tolerance;
            Ctx.Print("Compare '" + title + "' with " + c.File + " body '" + c.RefBody + "'" + which + "; temporary bodies only, the part is not changed:");
            Ctx.Print("  transform applied to the STEP bodies (4x4, row by row, mm): " + c.TransformText);
            Ctx.Print("  part: " + Ctx.N(vme) + " mm3, " + me.GetFaceCount() + " faces, box " + BoxText(me));
            Ctx.Print("  STEP: " + Ctx.N(vrf) + " mm3, " + rf.GetFaceCount() + " faces, box " + BoxText(rf) + (IsIdentity(transform) ? "" : " after the transform"));

            bool overlap = BoxesOverlap(Box(me), Box(rf));
            int cerr; List<IBody2> com = Pieces(me, rf, OpIntersect, out cerr);
            bool commonOk = com != null || !overlap; double common = 0;
            if (com != null) foreach (IBody2 x in com) common += Volume(x);
            Side a = Minus(me, rf, vme, common, commonOk, overlap, "part minus STEP");
            Side b = Minus(rf, me, vrf, common, commonOk, overlap, "STEP minus part");
            string commonNote = "";
            if (com == null && overlap) { common = vme - a.Volume; commonNote = " (SOLIDWORKS returned no common body, error code " + cerr + "; worked out as the part minus 'part minus STEP')"; }
            c.PartMinusRef = a.Volume; c.PartMinusRefPieces = a.Pieces; c.RefMinusPart = b.Volume; c.RefMinusPartPieces = b.Pieces; c.Common = common;
            c.Match = a.Volume <= tolerance && b.Volume <= tolerance;
            Ctx.Print("  part minus STEP: " + SideText(a));
            Ctx.Print("  STEP minus part: " + SideText(b));
            Ctx.Print("  common: " + Vol(common) + " mm3 (" + Ctx.N(vme > 0 ? 100 * common / vme : 0) + "% of the part)" + commonNote);
            Ctx.Print("COMPARE: " + c.Verdict + " (part minus STEP " + Vol(a.Volume) + " mm3, STEP minus part " + Vol(b.Volume) + " mm3; tolerance " + Vol(tolerance) + " mm3 each way)");
            return c;
        }
    }
}
