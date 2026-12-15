// The fastener wizard (docs/DESIGN.md Y4; PROBES P81 to P84). Inside an sw_exec script on the active assembly:
//   Fast.Holes()                          every hole of every part component: whose it is, what it is for (a Hole Wizard hole says so
//                                         itself; a plain cylinder is matched to ISO 273 within 0.1 mm, else "unknown"), where it is
//                                         and which way it runs in assembly coordinates, and its named faces. One line each.
//   Fast.Hole("Plate", "Mount hole")      one of them, by component and hole feature (index: which point of the feature)
//   Fast.Plan(hole, head: "shcs", end: "auto", material: null)
//                                         the holes on that hole's axis (within 0.05 mm and 0.5 deg) in the order a screw passes them,
//                                         the clamped stack, what the screw ends in (a tapped hole, an insert, or a nut when the last
//                                         hole goes through), the engagement wanted (nut: its height + 2 pitches; tapped: 1.0 d in
//                                         steel, 2.0 d in aluminium, 2.5 d in plastic or a print; insert: its length - 0.5), and the
//                                         shortest standard length that gives it and stays 0.5 mm off a blind floor. Prints the plan.
//   Fast.Place(plan, name: null)          puts the screw in (and the nut, the washers, the insert): the vendor's file when the plan
//                                         carries a part number (plan.ScrewPn = "..."), else a simplified part made once per size and
//                                         length under <work>\fasteners; mated seat first, then the axis, then a parallel that stops
//                                         it turning, so it reads fully placed. Run sw_check interference afterwards.
//   Fast.MakeScrew("M3", "shcs", 10), Fast.MakeNut, Fast.MakeWasher, Fast.MakeInsert   the generated parts on their own
// A generated screw is a head and a shank: over its threaded length the shank has the thread's root diameter (FastTable.RootDia), so it
// passes a tapped hole's drill without reading as interference; no helix is modelled. Its faces carry names ("seat", "shank"; a nut
// and a washer "seat", "top", "bore"; an insert "top", "shank", "bore"). Standard lengths only (lib/FastTable.cs). C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // One hole of a component, in assembly coordinates (mm). P is the centre of its mouth (the open end; for a through hole the end
    // with a counterbore or countersink, else one of the two), Dir the unit direction from there into the hole, End its other end on
    // the axis (the floor, or where it comes out). Kind: clear, cbore, csk, tap, insert or unknown.
    public class FastHole
    {
        public string Comp = "", Feature = "", Kind = "unknown", Size = "", Fit = "", Seat = "", InsertSeries = "";
        public int Index = 1;                       // which point of the hole feature (1 from the first)
        public bool Through, SizeGuessed;           // SizeGuessed: the size was read from the diameter (ISO 273), not from a Hole Wizard feature
        public double Dia, Depth, ThreadDepth, SeatDia, SeatDepth, SeatAngle, InsertLength;
        public double[] P = new double[3], End = new double[3], Dir = new double[] { 0, 0, 1 };
        public string AxisFace = "", SeatFace = "", FloorFace = "";   // the names the hole's faces carry in the part ("" when none)
        internal IComponent2 C; internal IFace2 Wall, SeatF, MouthF, EndF, FloorF; internal double[] Dc = new double[] { 0, 0, 1 };

        // "Plate 'Mount hole'", "Plate 'Mount holes' (2)"
        public override string ToString() { return Comp + " '" + Feature + "'" + (Index > 1 ? " (" + Index.ToString(CultureInfo.InvariantCulture) + ")" : ""); }

        public string What()
        {
            string by = SizeGuessed ? ", by its diameter" : "";
            if (Kind == "clear") return "clearance " + Size + (Fit != "" ? " (" + Fit + " fit" + by + ")" : by != "" ? " (" + by.Substring(2) + ")" : "");
            if (Kind == "cbore") return "counterbored " + Size;
            if (Kind == "csk") return "countersunk " + Size;
            if (Kind == "tap") return "tapped " + (FastTable.Known(Size) ? FastTable.Thread(Size) : Size);
            if (Kind == "insert") return "insert pilot " + Size;
            return "plain (no screw size read)";
        }

        // "Plate 'Mount hole': clearance M3 (normal fit), dia 3.4, through 5; at (10, 5, 0) along -Y; faces 'Mount hole.axis'"
        public string Text()
        {
            string seat = Seat == "cbore" ? ", counterbore " + Ctx.N(SeatDia) + " x " + Ctx.N(SeatDepth) : Seat == "csk" ? ", countersink " + Ctx.N(SeatDia) + " at " + Ctx.N(Math.Round(SeatAngle, 1)) + " deg" :
                Seat == "chamfer" ? ", lead-in to " + Ctx.N(SeatDia) : "";
            string depth = Through ? "through " + Ctx.N(Depth) : "blind " + Ctx.N(Depth) + (FloorFace != "" || FloorF != null ? ", flat bottom" : "");
            string thread = Kind == "tap" ? ", thread " + (Through ? "through" : Ctx.N(ThreadDepth) + " deep") : Kind == "insert" && InsertLength > 0 ? ", insert " + Ctx.N(InsertLength) + " long" : "";
            List<string> names = new List<string>(); foreach (string n in new string[] { AxisFace, SeatFace, FloorFace }) if (n != "") names.Add("'" + n + "'");
            return ToString() + ": " + What() + ", dia " + Ctx.N(Dia) + seat + ", " + depth + thread + "; at (" + Ctx.N(P[0]) + ", " + Ctx.N(P[1]) + ", " + Ctx.N(P[2]) + ") along " + Fast.DirText(Dir) +
                (names.Count > 0 ? "; faces " + string.Join(", ", names.ToArray()) : "; no named faces");
        }
    }

    // What Fast.Plan worked out. Holes are in the order the screw passes them: the first is under the head, the last is the tapped
    // hole or insert pilot it ends in (for a nut, the last hole it goes through). Lengths in mm. ScrewPn, NutPn and WasherPn are
    // vendor part numbers: set them and Fast.Place inserts the vendor's files (Asm.InsertVendor) in place of generated parts.
    public class FastPlan
    {
        public string Size = "", Head = "shcs", End = "", Material = "", MaterialClass = "";
        public double Length, Stack, Engagement, Wanted, Tip = double.NaN, Protrusion = double.NaN;
        public bool Washer, InsertPart = true;      // InsertPart: Fast.Place also puts a stand-in for the heat-set insert into its pilot
        public List<FastHole> Holes = new List<FastHole>();
        public double[] Dir = new double[] { 0, 0, 1 };   // the way the screw points, assembly coordinates
        public string ScrewPn, NutPn, WasherPn;
        public List<string> Warnings = new List<string>();
        public FastHole Top { get { return Holes.Count > 0 ? Holes[0] : null; } }
        public FastHole Last { get { return Holes.Count > 0 ? Holes[Holes.Count - 1] : null; } }
        // "shcs M3x0.5 x 12"
        public string Screw { get { return Head + " " + FastTable.Thread(Size) + " x " + Ctx.N(Length); } }
        public override string ToString() { return Screw + (End == "nut" ? " with a nut" : End == "insert" ? " into an insert" : " into a tapped hole"); }
    }

    public static class Fast
    {
        // ------------------------------------------------------------------ small geometry

        static double[] Neg(double[] v) { return new double[] { -v[0], -v[1], -v[2] }; }
        static double[] Pt(double[] o, double[] a, double t) { return new double[] { o[0] + a[0] * t, o[1] + a[1] * t, o[2] + a[2] * t }; }
        static double[] Mid(FastHole h) { return new double[] { (h.P[0] + h.End[0]) / 2, (h.P[1] + h.End[1]) / 2, (h.P[2] + h.End[2]) / 2 }; }
        static double Z(double[] p, double[] o, double[] d) { return AsmShape.Along(p, o, d); }
        static double ZIn(FastHole h, double[] o, double[] d) { return Math.Min(Z(h.P, o, d), Z(h.End, o, d)); }
        static double ZOut(FastHole h, double[] o, double[] d) { return Math.Max(Z(h.P, o, d), Z(h.End, o, d)); }
        static string I(int n) { return n.ToString(CultureInfo.InvariantCulture); }

        // "+Y", "-Z", or "(0.707, 0.707, 0)" for a direction off the axes.
        internal static string DirText(double[] d)
        {
            string[] nm = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++) if (Math.Abs(Math.Abs(d[i]) - 1) < 1e-6) return (d[i] > 0 ? "+" : "-") + nm[i];
            return "(" + Ctx.N(Math.Round(d[0], 3)) + ", " + Ctx.N(Math.Round(d[1], 3)) + ", " + Ctx.N(Math.Round(d[2], 3)) + ")";
        }

        // ------------------------------------------------------------------ reading the holes

        class Seg { public ShapeCyl C; public double Lo, Hi; }
        class Grp { public double[] O, A; public List<Seg> Segs = new List<Seg>(); }
        // One end of a hole: T where it is on the axis; What: plane (it opens on a flat face square to it), csk (it opens through a
        // cone that widens), open (it opens some other way), floor (a flat bottom) or tip (a drill point).
        class EndInfo { public bool Open = true; public string What = "open"; public double T, ConeDia, ConeAngle, ConeLen; public IFace2 Plane, Cone; }

        static bool OnAxis(double[] o, double[] a, Grp g) { return Math.Abs(AsmFree.Dot(a, g.A)) > 1 - 1e-9 && AsmShape.OffLine(o, g.O, g.A) < 0.01; }

        // The faces on the other side of the face's edges that lie at t on the group's axis (its rim at that end).
        static List<IFace2> Beside(IFace2 face, Grp g, double t)
        {
            List<IFace2> r = new List<IFace2>(); object[] es = null; try { es = face.GetEdges() as object[]; } catch { }
            if (es == null) return r;
            foreach (object e in es)
            {
                try
                {
                    double[] cp = ((IEdge)e).GetCurveParams2() as double[]; if (cp == null || cp.Length < 6) continue;
                    double a = AsmShape.Along(new double[] { cp[0] * 1000, cp[1] * 1000, cp[2] * 1000 }, g.O, g.A), b = AsmShape.Along(new double[] { cp[3] * 1000, cp[4] * 1000, cp[5] * 1000 }, g.O, g.A);
                    if (Math.Abs(a - t) > 0.01 || Math.Abs(b - t) > 0.01) continue;
                    object[] two = ((IEdge)e).GetTwoAdjacentFaces2() as object[]; if (two == null) continue;
                    foreach (object o in two) { IFace2 f = o as IFace2; if (f != null) r.Add(f); }
                }
                catch { }
            }
            return r;
        }

        // A cone about the group's axis by its circular edges: the largest and smallest circle and where each is on the axis.
        static bool ConeRead(IFace2 cone, Grp g, out double rMax, out double tMax, out double rMin, out double tMin)
        {
            rMax = 0; tMax = 0; rMin = double.MaxValue; tMin = 0; int n = 0; object[] es = null; try { es = cone.GetEdges() as object[]; } catch { }
            if (es != null) foreach (object e in es)
            {
                try
                {
                    ICurve cv = ((IEdge)e).GetCurve() as ICurve; if (cv == null || !cv.IsCircle()) continue;
                    double[] cp = cv.CircleParams as double[]; if (cp == null || cp.Length < 7) continue;
                    double[] c = new double[] { cp[0] * 1000, cp[1] * 1000, cp[2] * 1000 }; if (AsmShape.OffLine(c, g.O, g.A) > 0.01) continue;
                    double r = cp[6] * 1000, t = AsmShape.Along(c, g.O, g.A); n++;
                    if (r > rMax) { rMax = r; tMax = t; }
                    if (r < rMin) { rMin = r; tMin = t; }
                }
                catch { }
            }
            if (n == 1) { rMin = 0; tMin = tMax; }   // a drill point: one circle and the apex
            return n > 0;
        }

        // What is at one end of a run of coaxial cylinders: seg the cylinder there, t its end on the axis, u the unit direction out of
        // the hole at that end (component coordinates).
        static EndInfo EndOf(Grp g, Seg seg, double t, double[] u)
        {
            EndInfo e = new EndInfo(); e.T = t;
            IFace2 floor = null, mouth = null, wide = null; bool tip = false; double wr = 0, wt = t, wr0 = 0, wt0 = t;
            foreach (IFace2 f in Beside(seg.C.F, g, t))
            {
                try
                {
                    ISurface su = f.GetSurface() as ISurface; if (su == null) continue;
                    if (su.IsCylinder()) continue;   // the wall itself, its other half, or a crossing bore
                    if (su.IsPlane())
                    {
                        double[] n = AsmShape.FlatNormal(f); if (n == null) continue; double d = AsmFree.Dot(n, u);
                        if (d > 0.999) mouth = f; else if (d < -0.999) floor = f;
                    }
                    else if (su.IsCone())
                    {
                        double rMax, tMax, rMin, tMin; if (!ConeRead(f, g, out rMax, out tMax, out rMin, out tMin)) continue;
                        if (rMax > seg.C.R + 1e-3) { wide = f; wr = rMax; wt = tMax; wr0 = rMin; wt0 = tMin; } else tip = true;
                    }
                }
                catch { }
            }
            if (floor != null) { e.Open = false; e.What = "floor"; e.Plane = floor; }
            else if (tip) { e.Open = false; e.What = "tip"; }
            else if (wide != null)
            {
                e.What = "csk"; e.Cone = wide; e.T = wt; e.ConeDia = 2 * wr; e.ConeLen = Math.Abs(wt - wt0);
                e.ConeAngle = e.ConeLen > 1e-9 ? 2 * Math.Atan((wr - wr0) / e.ConeLen) * 180 / Math.PI : 0;
                foreach (IFace2 f in Beside(wide, g, wt)) { double[] n = AsmShape.FlatNormal(f); if (n != null && AsmFree.Dot(n, u) > 0.999) e.Plane = f; }
            }
            else if (mouth != null) { e.What = "plane"; e.Plane = mouth; }
            return e;
        }

        // swWzdHoleTypes_e as IWizardHoleFeatureData2.Type reads back, with the fastener type to tell a screw clearance from a
        // drill size (PROBES P82, P83: countersink 44, screw clearance 22, tapped 31 on this install).
        static string WizKind(int type, int ft)
        {
            if (type == 2 || type == 7 || (type >= 10 && type <= 21)) return "cbore";
            if (type == 3 || type == 8 || type == 24 || type == 29 || type == 30 || (type >= 43 && type <= 45)) return "csk";
            if ((type >= 31 && type <= 36) || (type >= 46 && type <= 56)) return "tap";
            if (type >= 37 && type <= 42) return "pipe";
            return ft == 144 || ft == 22 ? "clear" : "drill";
        }

        static string FitOf(string size, double dia)
        {
            foreach (string f in new string[] { "normal", "close", "loose" }) if (Math.Abs(FastTable.Clearance(size, f) - dia) < 0.011) return f;
            return "";
        }

        static double Num(string s) { double v; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0; }

        static FastHole FromRun(IComponent2 c, string cn, IModelDoc2 md, double[] xf, Grp g, List<Seg> run)
        {
            double lo = run.Min(x => x.Lo), hi = run.Max(x => x.Hi), rmin = run.Min(x => x.C.R);
            List<Seg> walls = run.Where(x => x.C.R < rmin + 1e-3).ToList();
            double wlo = walls.Min(x => x.Lo), whi = walls.Max(x => x.Hi);
            Seg segLo = run.Where(x => x.Lo < lo + 0.01).OrderByDescending(x => x.C.R).First(), segHi = run.Where(x => x.Hi > hi - 0.01).OrderByDescending(x => x.C.R).First();
            double[] up = g.A, down = Neg(g.A);
            EndInfo eLo = EndOf(g, segLo, lo, down), eHi = EndOf(g, segHi, hi, up);
            if (!eLo.Open && !eHi.Open) return null;   // closed at both ends: a void, not a hole
            Seg boreLo = run.Where(x => x.C.R > rmin + 1e-3 && x.Hi <= wlo + 0.01).OrderByDescending(x => x.C.R).FirstOrDefault();
            Seg boreHi = run.Where(x => x.C.R > rmin + 1e-3 && x.Lo >= whi - 0.01).OrderByDescending(x => x.C.R).FirstOrDefault();
            bool through = eLo.Open && eHi.Open, seatLo = boreLo != null || eLo.What == "csk", seatHi = boreHi != null || eHi.What == "csk";
            bool mouthLo = through ? (seatLo || !seatHi) : eLo.Open;
            EndInfo m = mouthLo ? eLo : eHi, far = mouthLo ? eHi : eLo; Seg bore = mouthLo ? boreLo : boreHi;

            FastHole h = new FastHole(); h.C = c; h.Comp = cn; h.Through = through; h.Dia = 2 * rmin; h.Depth = Math.Abs(far.T - m.T);
            double[] pc = Pt(g.O, g.A, m.T), ec = Pt(g.O, g.A, far.T); h.Dc = mouthLo ? up : down;
            h.P = AsmShape.ToAsm(pc, xf); h.End = AsmShape.ToAsm(ec, xf); h.Dir = AsmFree.Unit(AsmRead.Rot(h.Dc, xf)) ?? h.Dc;
            h.Wall = walls.OrderByDescending(x => x.Hi - x.Lo).First().C.F;
            h.MouthF = m.Plane; h.EndF = far.Open ? far.Plane : null; h.FloorF = far.What == "floor" ? far.Plane : null;
            if (bore != null)
            {
                h.Seat = "cbore"; h.SeatDia = 2 * bore.C.R; h.SeatDepth = Math.Abs((mouthLo ? bore.Hi : bore.Lo) - m.T);   // from the mouth to its floor (a rim chamfer counts)
                double[] toMouth = mouthLo ? down : up;
                foreach (IFace2 f in Beside(bore.C.F, g, mouthLo ? bore.Hi : bore.Lo)) { double[] n = AsmShape.FlatNormal(f); if (n != null && AsmFree.Dot(n, toMouth) > 0.999) h.SeatF = f; }
            }
            else if (m.What == "csk")
            {
                // A countersink for a flat head is about twice the hole; anything much smaller is a deburring chamfer or a lead-in.
                h.Seat = m.ConeDia >= 1.4 * h.Dia ? "csk" : "chamfer"; h.SeatDia = m.ConeDia; h.SeatAngle = m.ConeAngle; h.SeatDepth = m.ConeLen; h.SeatF = m.Cone;
            }

            // What the hole is for: the Hole Wizard feature says so itself; an insert pilot by the record Ft.Insert left.
            string fname = ""; try { IFeature ff = h.Wall.GetFeature() as IFeature; if (ff != null) fname = ff.Name ?? ""; } catch { }
            if (fname == "")
            {
                // The face of a component's body may not name its feature: the same face in the part's own document does.
                try { IFace2 own = md.Extension.GetCorrespondingEntity(h.Wall) as IFace2; IFeature fo = own == null ? null : own.GetFeature() as IFeature; if (fo != null) fname = fo.Name ?? ""; } catch { }
            }
            h.Feature = fname; IPartDoc pd = md as IPartDoc;
            try
            {
                IFeature pf = fname == "" || pd == null ? null : pd.FeatureByName(fname) as IFeature;
                IWizardHoleFeatureData2 wz = pf != null && pf.GetTypeName2() == "HoleWzd" ? pf.GetDefinition() as IWizardHoleFeatureData2 : null;
                if (wz != null)
                {
                    int type = -1, ft = -1, tec = 0; string fs = ""; double td = 0;
                    try { type = wz.Type; } catch { } try { ft = wz.FastenerType2; } catch { } try { fs = wz.FastenerSize ?? ""; } catch { }
                    string kind = WizKind(type, ft), key = FastTable.Key(fs);
                    if (kind == "tap")
                    {
                        try { td = wz.ThreadDepth * 1000; } catch { } try { tec = wz.ThreadEndCondition; } catch { }
                        h.Kind = "tap"; if (FastTable.Known(key)) h.Size = key;
                        h.ThreadDepth = through || tec == 1 || !(td > 0) ? h.Depth : Math.Min(td, h.Depth);
                    }
                    else if (kind == "cbore" || kind == "csk" || kind == "clear")
                    {
                        h.Kind = kind; if (FastTable.Known(key)) { h.Size = key; h.Fit = kind == "clear" ? FitOf(key, h.Dia) : ""; }
                        if (kind == "csk" && h.Seat == "chamfer") h.Seat = "csk";
                    }
                }
            }
            catch { }
            try
            {
                string rec = fname == "" ? "" : Vendor.Prop(md, Ft.HoleRecPrefix + fname); string[] q = rec.Split('|');
                if (q.Length >= 6 && q[0] == "v1" && q[1] == "insert") { h.Kind = "insert"; h.Size = FastTable.Key(q[2]); h.InsertSeries = q[3]; h.InsertLength = Num(q[4]); if (h.Seat == "csk") h.Seat = "chamfer"; }
            }
            catch { }
            if (h.Kind == "unknown")
            {
                string fit; string sz = FastTable.SizeOfClearance(h.Dia, out fit, 0.1);
                if (sz != null) { h.Kind = "clear"; h.Size = sz; h.Fit = fit ?? ""; h.SizeGuessed = true; }
            }

            // The names its faces carry in the part (Ft.Hole names them: "<hole>.axis", "<hole>.2.axis", ...).
            if (fname != "" && pd != null)
                for (int i = 1; i <= 400; i++)
                {
                    string pre = i == 1 ? fname : fname + "." + I(i);
                    IFace2 nf = null; try { nf = pd.GetEntityByName(pre + ".axis", 2) as IFace2; } catch { }   // swSelectType_e faces 2 (Pick.Named)
                    if (nf == null) break;
                    try
                    {
                        ISurface su = nf.GetSurface() as ISurface; if (su == null || !su.IsCylinder()) continue;
                        double[] cp = su.CylinderParams as double[];
                        if (AsmShape.OffLine(pc, new double[] { cp[0] * 1000, cp[1] * 1000, cp[2] * 1000 }, AsmFree.Unit(new double[] { cp[3], cp[4], cp[5] })) > 0.01) continue;
                        h.AxisFace = pre + ".axis"; h.Index = i;
                        if (pd.GetEntityByName(pre + ".seat", 2) != null) h.SeatFace = pre + ".seat";
                        if (pd.GetEntityByName(pre + ".floor", 2) != null) h.FloorFace = pre + ".floor";
                        break;
                    }
                    catch { }
                }
            return h;
        }

        // What Fast.Place leaves in the assembly for each fastener it put in: swmcp_fastener:<name> = "v1|<screw>|<component>|..."
        // (the screw first, then its washers, nut and insert).
        internal const string RecPrefix = "swmcp_fastener:";

        // The components Fast.Place put in, by its records: the bore of a washer or a nut is not a hole to plan a screw for.
        static HashSet<string> Hardware(IModelDoc2 asm)
        {
            HashSet<string> r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                ICustomPropertyManager pm = asm.Extension.get_CustomPropertyManager(""); string[] names = pm == null ? null : pm.GetNames() as string[];
                if (names != null) foreach (string n in names)
                {
                    if (n == null || !n.StartsWith(RecPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    string[] q = Vendor.Prop(asm, n).Split('|');
                    for (int i = 2; i < q.Length; i++) if (q[i] != "") r.Add(q[i]);
                }
            }
            catch { }
            return r;
        }

        static bool InDir(string file, string dir)
        {
            try { return file != "" && string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        // Every hole of every part component of the assembly. Not read: sub-assemblies, suppressed components, the fasteners
        // Fast.Place put in and every generated fastener part (<work>\fasteners).
        internal static List<FastHole> Scan(IModelDoc2 asm)
        {
            List<FastHole> r = new List<FastHole>(); HashSet<string> hw = Hardware(asm); string fdir = FastDir();
            foreach (IComponent2 c in AsmRead.Comps(asm))
            {
                string cn = "?"; try { cn = c.Name2; } catch { }
                bool sup = false; try { sup = c.IsSuppressed(); } catch { } if (sup) continue;
                if (hw.Contains(cn)) continue;
                string cfile = ""; try { cfile = c.GetPathName() ?? ""; } catch { }
                if (InDir(cfile, fdir)) continue;
                IModelDoc2 md = null; try { md = c.GetModelDoc2() as IModelDoc2; } catch { }
                if (md == null || md.GetType() != 1) continue;
                double[] xf = AsmRead.Xf(c); List<IFace2> faces = AsmShape.Faces(c); if (faces.Count == 0) continue;
                bool opp = AsmShape.TrueIsOpposite(faces); List<Grp> groups = new List<Grp>();
                foreach (IFace2 f in faces)
                {
                    ShapeCyl s = AsmShape.Cyl(f, opp); if (s == null || !s.Hole || !(s.Len > 1e-6)) continue;
                    Grp g = null; foreach (Grp x in groups) if (OnAxis(s.O, s.A, x)) { g = x; break; }
                    if (g == null) { g = new Grp(); g.O = s.O; g.A = s.A; groups.Add(g); }
                    Seg sg = new Seg(); sg.C = s;
                    double a0 = AsmShape.Along(Pt(s.O, s.A, s.T0), g.O, g.A), a1 = AsmShape.Along(Pt(s.O, s.A, s.T1), g.O, g.A);
                    sg.Lo = Math.Min(a0, a1); sg.Hi = Math.Max(a0, a1); g.Segs.Add(sg);
                }
                List<FastHole> mine = new List<FastHole>();
                foreach (Grp g in groups)
                {
                    List<Seg> segs = g.Segs.OrderBy(x => x.Lo).ThenBy(x => x.Hi).ToList(); int i = 0;
                    while (i < segs.Count)
                    {
                        // Cylinders that follow one another on the axis are one hole (a counterbore and its hole); a gap starts the next.
                        List<Seg> run = new List<Seg>(); run.Add(segs[i]); double hi = segs[i].Hi; i++;
                        while (i < segs.Count && segs[i].Lo <= hi + 0.01) { run.Add(segs[i]); hi = Math.Max(hi, segs[i].Hi); i++; }
                        FastHole h = null; try { h = FromRun(c, cn, md, xf, g, run); } catch { }
                        if (h != null) mine.Add(h);
                    }
                }
                // Holes of one feature with no named faces are numbered in the order read, after the named ones.
                foreach (IGrouping<string, FastHole> grp in mine.GroupBy(h => h.Feature))
                {
                    List<int> used = grp.Where(x => x.AxisFace != "").Select(x => x.Index).ToList(); int next = 1;
                    foreach (FastHole h in grp.Where(x => x.AxisFace == "").ToList()) { while (used.Contains(next)) next++; h.Index = next; used.Add(next); }
                }
                r.AddRange(mine.OrderBy(h => h.Feature, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Index));
            }
            return r;
        }

        // Every hole in every part component of the active assembly, one line each.
        public static List<FastHole> Holes()
        {
            IModelDoc2 doc = Asm.AsmDoc("Fast.Holes"); List<FastHole> r = Scan(doc);
            Ctx.Print("Holes in " + AsmRead.DocName(doc) + ": " + r.Count + (r.Count == 0 ? " (no cylindrical hole in any part component; sub-assemblies are not read)" : ""));
            int i = 0; foreach (FastHole h in r) Ctx.Print("  " + I(++i) + "  " + h.Text());
            return r;
        }

        // One hole by its component and hole feature; index: which point of the feature (1 from the first).
        public static FastHole Hole(string comp, string feature, int index = 1)
        {
            IModelDoc2 doc = Asm.AsmDoc("Fast.Hole"); List<FastHole> all = Scan(doc);
            List<FastHole> ofComp = all.Where(h => string.Equals(h.Comp, comp, StringComparison.OrdinalIgnoreCase)).ToList();
            FastHole hit = ofComp.FirstOrDefault(h => string.Equals(h.Feature, feature, StringComparison.OrdinalIgnoreCase) && h.Index == index);
            if (hit == null)
                Ctx.Fail("Fast.Hole: " + (ofComp.Count == 0 ? "no hole was read in a component '" + comp + "' (components with holes: " + string.Join(", ", all.Select(h => h.Comp).Distinct().ToArray()) + ")" :
                    comp + " has no hole '" + feature + "'" + (index != 1 ? " (" + I(index) + ")" : "") + "; its holes: " + string.Join(", ", ofComp.Select(h => "'" + h.Feature + "'" + (h.Index > 1 ? " (" + I(h.Index) + ")" : "")).ToArray())));
            return hit;
        }

        // The same hole in a fresh read: by component, feature, point and diameter; a hole of no feature by where it is.
        static FastHole Again(List<FastHole> all, FastHole h)
        {
            foreach (FastHole x in all)
                if (h.Feature != "" && string.Equals(x.Comp, h.Comp, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Feature, h.Feature, StringComparison.OrdinalIgnoreCase) && x.Index == h.Index && Math.Abs(x.Dia - h.Dia) < 1e-3) return x;
            foreach (FastHole x in all)
                if (string.Equals(x.Comp, h.Comp, StringComparison.OrdinalIgnoreCase) && Math.Abs(x.Dia - h.Dia) < 1e-3 && AsmShape.OffLine(x.P, h.P, h.Dir) < 0.01 && Math.Abs(Z(x.P, h.P, h.Dir)) < 0.01) return x;
            return null;
        }

        // On one axis: within 0.5 deg and 0.05 mm (DESIGN Y4).
        static bool Coaxial(FastHole a, FastHole b)
        {
            return Math.Abs(AsmFree.Dot(a.Dir, b.Dir)) >= Math.Cos(0.5 * Math.PI / 180) && AsmShape.OffLine(b.P, a.P, a.Dir) <= 0.05;
        }

        // ------------------------------------------------------------------ the plan

        static string EndName(string end, string call)
        {
            string e = (end ?? "auto").Trim().ToLowerInvariant();
            if (e == "" || e == "auto") return "auto";
            if (e == "tap" || e == "tapped" || e == "tapped hole" || e == "thread") return "tap";
            if (e == "nut") return "nut";
            if (e == "insert" || e == "heat-set" || e == "heatset") return "insert";
            Ctx.Fail(call + ": end is \"auto\" (what the last hole on the axis is), \"tap\", \"insert\" or \"nut\", not '" + end + "'"); return null;
        }

        static string MaterialOf(IComponent2 c)
        {
            try
            {
                IModelDoc2 md = c.GetModelDoc2() as IModelDoc2; IPartDoc pd = md as IPartDoc; if (pd == null) return "";
                string db; string m = pd.GetMaterialPropertyName2("", out db); if (!string.IsNullOrEmpty(m)) return m;
                return Vendor.Prop(md, "Material");
            }
            catch { return ""; }
        }

        // The first standard length from min up to max; when none reaches min, the longest up to max (reaches false); NaN when
        // none fits at all.
        static double PickLength(double[] ls, double min, double max, out bool reaches)
        {
            reaches = true;
            foreach (double l in ls) if (l >= min - 1e-9 && l <= max + 1e-9) return l;
            reaches = false; double best = double.NaN;
            foreach (double l in ls) if (l <= max + 1e-9) best = l;
            return best;
        }

        static string Series(double[] ls, double around)
        {
            List<string> r = new List<string>(); int at = 0; for (int i = 0; i < ls.Length; i++) if (ls[i] <= around + 1e-9) at = i;
            for (int i = Math.Max(0, at - 2); i <= Math.Min(ls.Length - 1, at + 2); i++) r.Add(Ctx.N(ls[i]));
            return string.Join(", ", r.ToArray());
        }

        // Plans the fastener for the hole the head sits on. head: "shcs", "button" or "csk". end: "auto" (what the last hole on the
        // axis is), "tap", "insert" or "nut". material: what the tapped hole is cut into ("aluminium", "steel", "PETG" ...); null
        // reads the material of that part. washer: a plain washer under the head (and under the nut). size: the screw size when no
        // hole on the axis says it.
        public static FastPlan Plan(FastHole hole, string head = "shcs", string end = "auto", string material = null, bool washer = false, string size = null)
        {
            const string call = "Fast.Plan";
            IModelDoc2 doc = Asm.AsmDoc(call);
            if (hole == null) Ctx.Fail(call + " needs a hole: one of Fast.Holes(), or Fast.Hole(\"component\", \"hole feature\")");
            string hd = FastTable.HeadName(head), en = EndName(end, call);
            List<FastHole> all = Scan(doc); FastHole given = Again(all, hole);
            if (given == null) Ctx.Fail(call + ": the hole " + hole + " is not in the assembly as it is now; read the holes again (Fast.Holes())");
            List<FastHole> line = all.Where(h => ReferenceEquals(h, given) || Coaxial(given, h)).ToList();
            List<FastHole> ends = line.Where(h => h.Kind == "tap" || h.Kind == "insert" || !h.Through).ToList();
            if (ends.Count > 1)
                Ctx.Fail(call + ": " + I(ends.Count) + " threaded or blind holes lie on this axis (" + string.Join("; ", ends.Select(h => h + ", " + h.What() + (h.Through ? "" : ", blind")).ToArray()) +
                    "), and a screw ends in one. Plan from the hole of the part that is clamped, with the parts mated where they belong (sw_inspect components)");
            double[] o = given.P, d; FastHole last; List<FastHole> pass; List<string> notes = new List<string>(); FastPlan plan = new FastPlan();
            if (ends.Count == 1)
            {
                last = ends[0]; List<FastHole> others = line.Where(h => !ReferenceEquals(h, last)).ToList();
                if (others.Count == 0)
                    Ctx.Fail(call + ": " + last + " is " + last.What() + (last.Through ? "" : ", blind") + ", and no other hole lies on its axis (within 0.05 mm and 0.5 deg), so nothing is clamped. " +
                        "Pass the clearance hole of the part on top, and check that part is mated over this hole (Fast.Holes() lists every hole with its position)");
                if (!last.Through) d = last.Dir;
                else { double lm = Z(Mid(last), o, given.Dir), om = others.Average(h => Z(Mid(h), o, given.Dir)); d = lm >= om ? given.Dir : Neg(given.Dir); }
                double zl = last.Through ? ZIn(last, o, d) : Z(last.P, o, d);
                pass = others.Where(h => ZOut(h, o, d) <= zl + 0.05).OrderBy(h => ZIn(h, o, d)).ToList();
                List<FastHole> beyond = others.Where(h => !pass.Contains(h)).ToList();
                if (pass.Count == 0) Ctx.Fail(call + ": the other holes on this axis (" + string.Join(", ", others.Select(h => h.ToString()).ToArray()) + ") lie past the mouth of " + last + ", not in front of it, so nothing is clamped onto it");
                if (beyond.Count > 0) notes.Add("not in the stack, past " + last + ": " + string.Join(", ", beyond.Select(h => h.ToString()).ToArray()));
                if (!ReferenceEquals(given, pass[0])) notes.Add("the head goes on " + pass[0] + ", the outermost hole on this axis, not on " + given);
            }
            else
            {
                List<FastHole> others = line.Where(h => !ReferenceEquals(h, given)).ToList(); d = given.Dir;
                if (others.Count > 0)
                {
                    double gm = Z(Mid(given), o, given.Dir); int ahead = others.Count(h => Z(Mid(h), o, given.Dir) > gm), behind = others.Count - ahead;
                    if (ahead > 0 && behind > 0) Ctx.Fail(call + ": " + given + " lies between other holes on its axis (" + string.Join(", ", others.Select(h => h.ToString()).ToArray()) + "): pass the outer hole, the one the head sits on");
                    if (behind > 0) d = Neg(given.Dir);
                }
                pass = line.OrderBy(h => ZIn(h, o, d)).ToList(); last = pass[pass.Count - 1];
            }
            string endKind = last.Kind == "tap" ? "tap" : last.Kind == "insert" ? "insert" : ends.Count == 0 ? "nut" : null;
            if (endKind == null)
                Ctx.Fail(call + ": the axis ends in " + last + ", a blind hole that is neither tapped nor an insert pilot (" + last.What() + ", dia " + Ctx.N(last.Dia) + "). Make it with Ft.Hole and Ft.Tap or Ft.Insert in its part: the thread is read from the Hole Wizard feature");
            if (en != "auto" && en != endKind)
                Ctx.Fail(call + ": end \"" + en + "\" was asked, and the axis ends in " + last + " (" + last.What() + (last.Through ? ", through" : ", blind") + "), which takes " +
                    (endKind == "nut" ? "a nut" : endKind == "tap" ? "the screw in its thread (end: \"tap\")" : "an insert (end: \"insert\")") + ". Leave end at \"auto\", or change the hole");
            FastHole top = pass[0];
            List<FastHole> holes = new List<FastHole>(pass); if (endKind != "nut") holes.Add(last);

            // The screw size: the thread it ends in, else what the clearance holes say, else the caller.
            string sz = size == null ? null : FastTable.Key(size);
            if (sz != null && !FastTable.Known(sz)) FastTable.Dia(sz);   // fails, naming the sizes the table holds
            if (sz == null && endKind != "nut" && FastTable.Known(last.Size)) sz = last.Size;
            if (sz == null) { FastHole k = pass.FirstOrDefault(h => FastTable.Known(h.Size) && !h.SizeGuessed) ?? pass.FirstOrDefault(h => FastTable.Known(h.Size)); if (k != null) sz = k.Size; }
            if (sz == null) Ctx.Fail(call + ": no hole on this axis says its screw size (" + string.Join(", ", holes.Select(h => h + " dia " + Ctx.N(h.Dia)).ToArray()) + "): pass size: \"M3\", or make the holes with Ft.Clear / Ft.Tap");
            double d0 = FastTable.Dia(sz), pitch = FastTable.Pitch(sz);
            if (endKind != "nut" && FastTable.Known(last.Size) && last.Size != sz) Ctx.Fail(call + ": the screw is " + sz + " and " + last + " is " + last.What() + ": the thread decides the size");
            foreach (FastHole h in pass)
            {
                if (h.Dia < d0 - 1e-6) Ctx.Fail(call + ": a " + sz + " screw (dia " + Ctx.N(d0) + ") does not pass " + h + " (dia " + Ctx.N(h.Dia) + ")");
                if (FastTable.Known(h.Size) && !h.SizeGuessed && h.Size != sz) plan.Warnings.Add(h + " is " + h.What() + ", and the screw is " + sz);
            }

            // Where the head sits.
            double zTop = ZIn(top, o, d); bool topAtMouth = Z(top.P, o, d) <= Z(top.End, o, d);
            double[] hdm = FastTable.Head(sz, hd); double zSeat = zTop; double[] wsh = FastTable.Washer(sz); double wt = washer ? wsh[2] : 0;
            if (hd == "csk")
            {
                if (!(top.Seat == "csk" && topAtMouth)) Ctx.Fail(call + ": a countersunk screw needs a countersunk hole, and " + top + " is " + top.What() + (top.Seat == "csk" ? " with its countersink on the far side" : " with none") + ": make it with Ft.Csk(\"" + sz + "\"), or take head: \"shcs\"");
                if (washer) Ctx.Fail(call + ": a countersunk head takes no washer under it");
                if (top.SeatDia < hdm[0] - 0.05) plan.Warnings.Add("the countersink of " + top + " is dia " + Ctx.N(top.SeatDia) + ", under the head's " + Ctx.N(hdm[0]) + ": the head stands proud by " + Ctx.N((hdm[0] - top.SeatDia) / 2 / Math.Tan(FastTable.Csk(sz)[1] * Math.PI / 360)) + " mm");
            }
            else
            {
                if (top.Seat == "csk" && topAtMouth) Ctx.Fail(call + ": " + top + " is countersunk (dia " + Ctx.N(top.SeatDia) + "), which takes a flat head: head: \"csk\"");
                if (top.Seat == "cbore" && topAtMouth)
                {
                    zSeat = zTop + top.SeatDepth; double need = washer ? Math.Max(hdm[0], wsh[1]) : hdm[0];
                    if (need > top.SeatDia + 1e-6) Ctx.Fail(call + ": the " + (washer && wsh[1] > hdm[0] ? "washer (dia " + Ctx.N(wsh[1]) + ")" : hd + " head (dia " + Ctx.N(hdm[0]) + ")") + " does not fit the counterbore of " + top + " (dia " + Ctx.N(top.SeatDia) + ")");
                    if (hdm[1] + wt > top.SeatDepth + 1e-6) notes.Add("the head stands " + Ctx.N(hdm[1] + wt - top.SeatDepth) + " mm proud of the counterbore (" + Ctx.N(top.SeatDepth) + " deep, head " + Ctx.N(hdm[1]) + (washer ? " + washer " + Ctx.N(wt) : "") + ")");
                }
                else if (top.Seat == "cbore") plan.Warnings.Add("the counterbore of " + top + " faces the joint, not the head");
                if ((topAtMouth ? top.MouthF : top.EndF) == null && !(top.Seat == "cbore" && topAtMouth)) plan.Warnings.Add(top + " does not open on a flat face square to it, so the head has nothing flat to sit on");
            }
            double zEnd = endKind == "nut" ? ZOut(last, o, d) : (last.Through ? ZIn(last, o, d) : Z(last.P, o, d));
            double stack = zEnd - zSeat;
            if (!(stack > 1e-6)) Ctx.Fail(call + ": nothing is clamped between the head's seat and " + (endKind == "nut" ? "the far side of " : "the mouth of ") + last + " (" + Ctx.N(stack) + " mm)");
            List<string> parts = new List<string>(); FastHole prev = null;
            foreach (FastHole h in holes)
            {
                if (prev != null)
                {
                    double gap = ZIn(h, o, d) - ZOut(prev, o, d); if (!h.Through && !ReferenceEquals(h, top)) gap = Z(h.P, o, d) - ZOut(prev, o, d);
                    if (gap > 0.01) { parts.Add("gap " + Ctx.N(gap)); plan.Warnings.Add("a gap of " + Ctx.N(gap) + " mm lies between " + prev.Comp + " and " + h.Comp + " on this axis: the stack counts it, the screw closes it or bends over it"); }
                    else if (gap < -0.01) plan.Warnings.Add(prev.Comp + " and " + h.Comp + " overlap by " + Ctx.N(-gap) + " mm on this axis (sw_check interference)");
                }
                if (pass.Contains(h)) parts.Add(h.Comp + " " + Ctx.N(ZOut(h, o, d) - Math.Max(ZIn(h, o, d), zSeat)));
                prev = h;
            }

            // What it ends in, the engagement wanted, and the length.
            double[] ls = FastTable.Lengths(sz); double under = stack + wt, wanted, L, eng, tip = double.NaN, prot = double.NaN; bool reaches; string endText, engText, cls = "", matText = "";
            if (endKind == "nut")
            {
                double[] nut = FastTable.Nut(sz); under += wt; wanted = nut[1] + 2 * pitch;
                L = PickLength(ls, under + wanted, double.MaxValue, out reaches);
                if (double.IsNaN(L) || !reaches) Ctx.Fail(call + ": no standard " + sz + " length reaches through a stack of " + Ctx.N(under) + " mm and a nut (" + Ctx.N(under + wanted) + " mm wanted; the longest in the table is " + Ctx.N(ls[ls.Length - 1]) + ")");
                eng = nut[1]; prot = L - under - nut[1];
                endText = "a nut on the far side of " + last + " (height " + Ctx.N(nut[1]) + ", " + Ctx.N(nut[0]) + " across flats)";
                engText = "the nut's height " + Ctx.N(nut[1]) + " + 2 pitches " + Ctx.N(2 * pitch) + " = " + Ctx.N(wanted) + " mm past the stack; the tip stands " + Ctx.N(prot) + " mm past the nut";
            }
            else
            {
                double avail, limit = double.MaxValue;
                if (endKind == "tap")
                {
                    matText = material ?? MaterialOf(last.C); cls = FastTable.MaterialClass(matText) ?? "";
                    double fac = FastTable.EngageFactor(cls == "" ? null : cls); wanted = fac * d0;
                    if (cls == "") notes.Add((matText == "" ? last.Comp + " has no material" : "the table does not know the material '" + matText + "' of " + last.Comp) + ": the thread is taken as cut into plastic (2.5 d). Pass material: \"aluminium\", \"steel\" or the plastic, or give the part its material");
                    avail = last.ThreadDepth > 0 ? last.ThreadDepth : last.Depth;
                    endText = "the tapped hole " + last + " (" + FastTable.Thread(sz) + ", thread " + (last.Through ? "through " : "") + Ctx.N(avail) + " deep" + (last.Through ? "" : ", hole " + Ctx.N(last.Depth) + " deep") + ")";
                    engText = Ctx.N(fac) + " d in " + (cls == "" ? "plastic (assumed)" : cls) + " = " + Ctx.N(wanted) + " mm";
                }
                else
                {
                    double il = last.InsertLength; if (!(il > 0)) { try { il = FastTable.Insert(sz).Length; } catch (__ScriptFail) { il = Math.Max(last.Depth - 1, pitch); } }
                    wanted = il - 0.5; avail = il;
                    endText = "the insert in " + last + " (" + sz + ", " + Ctx.N(il) + " long" + (last.Through ? "" : ", pilot " + Ctx.N(last.Depth) + " deep") + ")";
                    engText = "the insert's length " + Ctx.N(il) + " - 0.5 = " + Ctx.N(wanted) + " mm";
                }
                // How deep it may go: a tapped hole to the end of its thread, an insert's pilot to its floor; 0.5 mm off the floor either way.
                if (!last.Through) limit = endKind == "insert" ? last.Depth - 0.5 : Math.Min(avail, last.Depth - 0.5);
                double want2 = last.Through ? Math.Min(wanted, avail) : wanted;
                L = PickLength(ls, under + want2, last.Through ? double.MaxValue : under + limit, out reaches);
                if (double.IsNaN(L) || !(L - under > 1e-6))
                    Ctx.Fail(call + ": no standard " + sz + " length fits: the stack is " + Ctx.N(under) + " mm and the screw may go " + (last.Through ? "any depth" : "at most " + Ctx.N(limit) + " mm") + " into " + last +
                        " (" + (endKind == "insert" ? "0.5 mm off the pilot's floor" : "its thread, and 0.5 mm off the floor") + "); the standard lengths near that are " + Series(ls, under + (last.Through ? want2 : limit)) + ". Drill and tap deeper, or change the stack");
                eng = Math.Min(L - under, avail);
                if (!last.Through) tip = last.Depth - (L - under); else if (L - under > avail + 1e-6) prot = L - under - avail;
                if (eng < wanted - 1e-6)
                    plan.Warnings.Add("the engagement is " + Ctx.N(eng) + " mm, under the " + Ctx.N(wanted) + " mm wanted (" + engText + "): " +
                        (last.Through ? last + " is only " + Ctx.N(avail) + " mm deep" : endKind == "insert" ? "the next standard length would come within 0.5 mm of the pilot's floor (" + Ctx.N(last.Depth) + " deep)" :
                            "the next standard length would go past the thread (" + Ctx.N(avail) + " deep) or within 0.5 mm of the floor (" + Ctx.N(last.Depth) + " deep)") +
                        (endKind == "insert" ? ". A deeper pilot or a thinner stack would give it" : ". A deeper thread, a thinner stack or a nut would give it"));
                engText += " wanted; " + Ctx.N(L) + " - " + Ctx.N(under) + " = " + Ctx.N(L - under) + " mm goes in, " + Ctx.N(eng) + " mm of it in thread" +
                    (!double.IsNaN(tip) ? ", the tip " + Ctx.N(tip) + " mm off the floor" : !double.IsNaN(prot) ? ", the tip " + Ctx.N(prot) + " mm out of the far side" : "");
            }

            plan.Size = sz; plan.Head = hd; plan.End = endKind; plan.Material = matText; plan.MaterialClass = cls; plan.Length = L; plan.Stack = stack; plan.Engagement = eng; plan.Wanted = wanted;
            plan.Tip = tip; plan.Protrusion = prot; plan.Washer = washer; plan.Holes = holes; plan.Dir = d;
            Ctx.Print("Fastener plan: " + plan.Screw + " (" + FastTable.LengthText(sz, L) + "), head on " + top + " (" + top.What() + ", dia " + Ctx.N(top.Dia) + (top.Seat == "cbore" && topAtMouth ? ", in its counterbore" : "") + "), into " + endText + ", pointing " + DirText(d) + ".");
            Ctx.Print("  stack " + Ctx.N(stack) + " mm: " + string.Join(" + ", parts.ToArray()) + (washer ? "; washer " + Ctx.N(wt) + " under the head" + (endKind == "nut" ? " and under the nut" : "") + ", so " + Ctx.N(under) + " mm under the head" : ""));
            Ctx.Print("  engagement: " + engText + ".");
            Ctx.Print("  length " + Ctx.N(L) + " mm: " + (reaches ? "the shortest standard length that does it" : "the longest standard length that fits, short of the engagement wanted") + " (" + Series(ls, L) + " are standard).");
            foreach (string n in notes) Ctx.Print("  NOTE: " + n + ".");
            foreach (string w in plan.Warnings) Ctx.Print("  WARNING: " + w + ".");
            Ctx.Print("  Fast.Place(plan) puts it in" + (washer || endKind != "tap" ? " with " + string.Join(" and ", new string[] { washer ? "the washer" + (endKind == "nut" ? "s" : "") : null, endKind == "nut" ? "the nut" : endKind == "insert" ? "the insert" : null }.Where(x => x != null).ToArray()) : "") +
                "; a vendor's part in place of a generated one: plan.ScrewPn = \"<part number>\" first.");
            return plan;
        }

        // ------------------------------------------------------------------ placing

        class PartRefs { public AsmRef Seat, Top, Axis; public double[] AxisDir = new double[] { 0, 0, 1 }; }

        static string Clean(string s) { foreach (char ch in "@\"/\\<>|:*?") s = s.Replace(ch, '-'); return s.Trim(); }

        static AsmRef WallRef(FastHole h)
        {
            // By its name when it has one (Ft.Hole names it); if the name does not resolve in the assembly, the face as its shape reads.
            if (h.AxisFace != "") { try { return Asm.Comp(h.Comp).Face(h.AxisFace); } catch (__ScriptFail) { } }
            return Asm.ShapeRef(h.Wall, h.Comp, "cyl", "the wall of hole '" + h.Feature + "'" + (h.Index > 1 ? " " + I(h.Index) : ""), h.Dc);
        }

        // The face a head sits on in a counterbore or a countersink: by its name ("<hole>.seat"), else as its shape reads; null when neither.
        static AsmRef SeatRef(FastHole h, string type, string how)
        {
            if (h.SeatFace != "") { try { return Asm.Comp(h.Comp).Face(h.SeatFace); } catch (__ScriptFail) { } }
            if (h.SeatF == null) return null;
            return Asm.ShapeRef(h.SeatF, h.Comp, type, how + " '" + h.Feature + "'" + (h.Index > 1 ? " " + I(h.Index) : ""), type == "flat" ? Neg(h.Dc) : h.Dc);
        }

        static AsmRef FlatRef(IFace2 f, FastHole h, string how, double[] normal, string call, string what)
        {
            if (f == null) Ctx.Fail(call + ": " + what + " has no flat face to sit on: " + h + " does not open on a face that is flat and square to it there. Mate it by hand (Asm.Coincident, Asm.Concentric)");
            return Asm.ShapeRef(f, h.Comp, "flat", how + " '" + h.Feature + "'" + (h.Index > 1 ? " " + I(h.Index) : ""), normal);
        }

        // The mate faces of a fastener part: by name on a generated part, by shape on a vendor's.
        static PartRefs RefsOf(AsmComp c, bool vendor, string what, string size, string call)
        {
            PartRefs r = new PartRefs();
            if (!vendor)
            {
                // A generated part carries names. If one does not resolve in the assembly, its faces are read by shape as a vendor's
                // are (a countersunk head's cone has no such reading, so that failure stands).
                try
                {
                    if (what == "screw") { r.Seat = c.Face("seat"); r.Axis = c.Face("shank"); }
                    else if (what == "csk") { r.Seat = c.Face("seat"); r.Axis = c.Face("shank"); r.Top = c.Face("top"); }
                    else if (what == "insert") { r.Top = c.Face("top"); r.Axis = c.Face("shank"); }
                    else { r.Seat = c.Face("seat"); r.Top = c.Face("top"); r.Axis = c.Face("bore"); }
                    return r;
                }
                catch (__ScriptFail) { if (what == "csk") throw; r = new PartRefs(); }
            }
            string byHand = ". Mate this part by hand: Asm.Comp(\"" + c.Name + "\").Cyl(dia) and .FlatAt(axis) with Asm.Concentric and Asm.Coincident (sw_guide vendor-parts)";
            if (what == "csk") Ctx.Fail(call + ": a vendor's countersunk screw is not placed by Fast.Place (its seat is a cone)" + byHand);
            string the = vendor ? "the vendor " : "the ";
            List<IFace2> faces = AsmShape.Faces(c.Component); if (faces.Count == 0) Ctx.Fail(call + ": SOLIDWORKS gave no solid body for the part '" + c.Name + "'" + byHand);
            bool opp = AsmShape.TrueIsOpposite(faces); List<ShapeCyl> cyls = new List<ShapeCyl>();
            foreach (IFace2 f in faces) { ShapeCyl s = AsmShape.Cyl(f, opp); if (s != null) cyls.Add(s); }
            double d0 = FastTable.Dia(size); ShapeCyl ax;
            if (what == "screw")
            {
                ShapeCyl headC = cyls.Where(s => !s.Hole).OrderByDescending(s => s.R).FirstOrDefault();
                if (headC == null) Ctx.Fail(call + ": " + the + "screw '" + c.Name + "' has no cylindrical face to centre it by (a hex head and a modelled thread)" + byHand);
                ax = cyls.Where(s => !s.Hole && 2 * s.R >= 0.75 * d0 && 2 * s.R <= 1.02 * d0 && Math.Abs(AsmFree.Dot(s.A, headC.A)) > 1 - 1e-9 && AsmShape.OffLine(s.O, headC.O, headC.A) < 0.01).OrderByDescending(s => s.Len).FirstOrDefault() ?? headC;
                double lo = double.MaxValue, hi = double.MinValue;
                foreach (IFace2 f in faces) { double a, b; if (AsmShape.Extent(f, headC.O, headC.A, out a, out b)) { lo = Math.Min(lo, a); hi = Math.Max(hi, b); } }
                double hm = (headC.T0 + headC.T1) / 2, bm = (lo + hi) / 2;
                if (Math.Abs(hm - bm) < 1e-3) Ctx.Fail(call + ": the head of " + the + "screw '" + c.Name + "' could not be told from its shank" + byHand);
                double sgn = hm < bm ? 1 : -1; double[] toTip = sgn > 0 ? headC.A : Neg(headC.A); double under = sgn > 0 ? headC.T1 : headC.T0;
                IFace2 seat = null; double area = 0;
                foreach (IFace2 f in faces)
                {
                    double[] n = AsmShape.FlatNormal(f); if (n == null || AsmFree.Dot(n, toTip) < 0.999) continue;
                    double[] p = AsmShape.FlatPoint(f); if (p == null || Math.Abs(AsmShape.Along(p, headC.O, headC.A) - under) > 0.05) continue;
                    double a = 0; try { a = f.GetArea(); } catch { } if (seat == null || a > area) { seat = f; area = a; }
                }
                if (seat == null) Ctx.Fail(call + ": " + the + "screw '" + c.Name + "' has no flat face under its head (a countersunk, shouldered or flanged screw)" + byHand);
                r.Seat = Asm.ShapeRef(seat, c.Name, "flat", "the face under its head", toTip); r.Axis = Asm.ShapeRef(ax.F, c.Name, "cyl", ReferenceEquals(ax, headC) ? "its head" : "its shank", ax.A); r.AxisDir = headC.A;
                return r;
            }
            ax = what == "nut" ? cyls.Where(s => s.Hole && 2 * s.R >= 0.7 * d0 && 2 * s.R <= 1.05 * d0).OrderByDescending(s => s.Len).FirstOrDefault() : cyls.Where(s => s.Hole).OrderBy(s => s.R).FirstOrDefault();
            if (ax == null) Ctx.Fail(call + ": " + the + what + " '" + c.Name + "' has no plain bore to centre it by (its thread is modelled)" + byHand);
            IFace2 low = null, high = null; double tl = double.MaxValue, th = double.MinValue;
            foreach (IFace2 f in faces)
            {
                double[] n = AsmShape.FlatNormal(f); if (n == null || Math.Abs(AsmFree.Dot(n, ax.A)) < 0.999) continue;
                double[] p = AsmShape.FlatPoint(f); if (p == null) continue; double t = AsmShape.Along(p, ax.O, ax.A);
                if (t < tl - 1e-6 && AsmFree.Dot(n, ax.A) < 0) { tl = t; low = f; }
                if (t > th + 1e-6 && AsmFree.Dot(n, ax.A) > 0) { th = t; high = f; }
            }
            if (low == null || high == null) Ctx.Fail(call + ": " + the + what + " '" + c.Name + "' has no two flat faces square to its bore" + byHand);
            r.Seat = Asm.ShapeRef(low, c.Name, "flat", "its lower face", Neg(ax.A)); r.Top = Asm.ShapeRef(high, c.Name, "flat", "its upper face", ax.A);
            r.Axis = Asm.ShapeRef(ax.F, c.Name, "cyl", "its bore", ax.A); r.AxisDir = ax.A;
            return r;
        }

        // Stops the part turning about its own axis: one of its planes that holds the axis, parallel to a plane of the part the hole
        // is in (else of the assembly) that runs along the hole. Returns null, or why no such mate was made.
        static string TurnStop(IModelDoc2 doc, AsmComp fc, double[] axisInPart, FastHole host, double[] d, string mate, List<string> mates)
        {
            IModelDoc2 md = null; try { md = fc.Component.GetModelDoc2() as IModelDoc2; } catch { }
            if (md == null) return "its document is not loaded";
            string own = null;
            foreach (KeyValuePair<string, double[]> p in AsmRead.BasePlanes(md, null)) if (Math.Abs(AsmFree.Dot(p.Value, axisInPart)) < 1e-6) { own = p.Key; break; }
            if (own == null) return "none of its own planes holds its axis";
            AsmRef to = null; IModelDoc2 hm = null; try { hm = host.C.GetModelDoc2() as IModelDoc2; } catch { }
            if (hm != null) foreach (KeyValuePair<string, double[]> p in AsmRead.BasePlanes(hm, AsmRead.Xf(host.C))) if (Math.Abs(AsmFree.Dot(p.Value, d)) < 1e-6) { to = Asm.Comp(host.Comp).Plane(p.Key); break; }
            if (to == null) foreach (KeyValuePair<string, double[]> p in AsmRead.BasePlanes(doc, null)) if (Math.Abs(AsmFree.Dot(p.Value, d)) < 1e-6) { to = Asm.Plane(p.Key); break; }
            if (to == null) return "no plane of " + host.Comp + " or of the assembly runs along the hole";
            Asm.Parallel(mate, fc.Plane(own), to); mates.Add(mate);
            return null;
        }

        // A generated part made on the way. When it cannot be made from inside Fast.Place (a new part document is opened, saved and
        // closed while the assembly waits), the failure gives the one call that makes it on its own; Place then finds the file.
        static string Made(string call, string exact, Func<string> make)
        {
            try { return make(); }
            catch (__ScriptFail e)
            {
                Ctx.Fail(call + ": a fastener part could not be made from inside this call (" + e.Message + "). Nothing was inserted. Make it in an sw_exec call of its own, then call Fast.Place again (the file is reused): " + exact + ";");
                return null;
            }
        }

        static string VendorFile(string pn, string call)
        {
            string searched; string path = Vendor.Find(pn, out searched);
            if (path == null) Ctx.Fail(call + ": " + Vendor.Missing(pn, searched));
            return Vendor.PartFor(path, call);
        }

        // Puts the planned fastener in: the screw (name; default "Screw <component> <hole>"), "<name> washer", "<name> nut",
        // "<name> insert" as the plan has them, each mated by its seat, its axis and a parallel that stops it turning. A part the plan
        // gives a vendor part number for comes from the vendor library folder; the others are generated once under <work>\fasteners.
        // If anything fails, what this call inserted is taken out again. Returns the components, the screw first.
        public static List<AsmComp> Place(FastPlan plan, string name = null)
        {
            const string call = "Fast.Place";
            IModelDoc2 doc = Asm.AsmWrite(call);
            if (plan == null || plan.Holes.Count == 0 || !(plan.Length > 0) || !FastTable.Known(plan.Size)) Ctx.Fail(call + " needs a plan from Fast.Plan(hole)");
            List<FastHole> all = Scan(doc), hs = new List<FastHole>();
            foreach (FastHole h in plan.Holes) { FastHole now = Again(all, h); if (now == null) Ctx.Fail(call + ": the hole " + h + " of the plan is not in the assembly as it is now: plan again (Fast.Plan)"); hs.Add(now); }
            FastHole top = hs[0], last = hs[hs.Count - 1]; double[] d = plan.Dir;
            foreach (FastHole h in hs)
                if (Math.Abs(AsmFree.Dot(d, h.Dir)) < Math.Cos(0.5 * Math.PI / 180) || AsmShape.OffLine(h.P, top.P, d) > 0.05)
                    Ctx.Fail(call + ": " + h + " is no longer on the axis the plan was made for (a part has moved): plan again (Fast.Plan)");
            string hd = FastTable.HeadName(plan.Head); bool nut = plan.End == "nut", ins = plan.End == "insert" && plan.InsertPart, wash = plan.Washer;
            string nm = name ?? Clean("Screw " + top.Comp + " " + top.Feature + (top.Index > 1 ? " " + I(top.Index) : ""));
            List<string> comps = new List<string>(); comps.Add(nm); if (wash) comps.Add(nm + " washer"); if (nut) comps.Add(nm + " nut"); if (nut && wash) comps.Add(nm + " nut washer"); if (ins) comps.Add(nm + " insert");
            foreach (string c in comps) { Asm.CheckName(doc, c, "component"); foreach (string m in new string[] { " seat", " axis", " turn" }) Asm.CheckName(doc, c + m, "mate"); }

            // The files first, so nothing is inserted when one cannot be had.
            string title = doc.GetTitle();
            string sq = "\"" + plan.Size + "\"";
            string screwFile = plan.ScrewPn != null ? VendorFile(plan.ScrewPn, call) : Made(call, "Fast.MakeScrew(" + sq + ", \"" + hd + "\", " + Ctx.N(plan.Length) + ")", () => MakeScrew(plan.Size, hd, plan.Length));
            string washerFile = !wash ? null : plan.WasherPn != null ? VendorFile(plan.WasherPn, call) : Made(call, "Fast.MakeWasher(" + sq + ")", () => MakeWasher(plan.Size));
            string nutFile = !nut ? null : plan.NutPn != null ? VendorFile(plan.NutPn, call) : Made(call, "Fast.MakeNut(" + sq + ")", () => MakeNut(plan.Size));
            double il = last.InsertLength; if (ins && !(il > 0)) { try { il = FastTable.Insert(plan.Size).Length; } catch (__ScriptFail) { il = Math.Max(last.Depth - 1, 1); } }
            double insD = last.Dia;
            string insFile = !ins ? null : Made(call, "Fast.MakeInsert(" + sq + ", " + Ctx.N(il) + ", " + Ctx.N(insD) + ")", () => MakeInsert(plan.Size, il, insD));
            IModelDoc2 act = Ctx.App.ActiveDoc as IModelDoc2;
            if (act == null || act.GetTitle() != title)
                Ctx.Fail(call + ": the assembly " + title + " is not the active document after the fastener parts were made (" + (act == null ? "none is" : act.GetTitle() + " is") + "). Activate it (sw_session activate) and call Fast.Place again: the parts exist now and are reused");

            List<AsmComp> made = new List<AsmComp>(); List<string> mates = new List<string>(), still = new List<string>();
            try
            {
                bool topAtMouth = Z(top.P, top.P, d) <= Z(top.End, top.P, d);
                double[] ph = topAtMouth ? top.P : top.End; AsmRef wall = WallRef(top), onto;
                if (hd == "csk") onto = SeatRef(top, "cone", "the countersink of hole");
                else if (top.Seat == "cbore" && topAtMouth)
                {
                    onto = SeatRef(top, "flat", "the counterbore floor of hole");
                    if (onto == null) Ctx.Fail(call + ": the counterbore of " + top + " has no flat floor for the head to sit on. Mate it by hand (Asm.Coincident, Asm.Concentric)");
                }
                else onto = FlatRef(topAtMouth ? top.MouthF : top.EndF, top, "the face around hole", topAtMouth ? Neg(top.Dc) : top.Dc, call, "the head");

                if (wash)
                {
                    string wn = nm + " washer"; AsmComp w = Asm.Insert(washerFile, wn, ph[0], ph[1], ph[2]); made.Add(w);
                    PartRefs wr = RefsOf(w, plan.WasherPn != null, "washer", plan.Size, call);
                    Asm.Coincident(wn + " seat", wr.Seat, onto, true); mates.Add(wn + " seat");
                    Asm.ConcentricClosest(wn + " axis", wr.Axis, wall); mates.Add(wn + " axis");
                    string why = TurnStop(doc, w, wr.AxisDir, top, d, wn + " turn", mates); if (why != null) still.Add(wn + " (" + why + ")");
                    onto = wr.Top;
                }

                AsmComp s = Asm.Insert(screwFile, nm, ph[0], ph[1], ph[2]); made.Insert(0, s);   // the screw first in what is returned
                PartRefs sr = RefsOf(s, plan.ScrewPn != null, hd == "csk" ? "csk" : "screw", plan.Size, call);
                if (hd == "csk")
                {
                    // Cone on cone holds the axis and the height at once. Which alignment nests them is tried; if SOLIDWORKS takes
                    // neither, the head is set flush with the face instead.
                    bool nested = false;
                    if (onto != null)
                        foreach (bool flip in new bool[] { false, true })
                        {
                            try { Asm.Coincident(nm + " seat", sr.Seat, onto, flip); mates.Add(nm + " seat"); nested = true; break; } catch (__ScriptFail) { }
                        }
                    if (!nested)
                    {
                        Asm.Coincident(nm + " seat", sr.Top, FlatRef(top.MouthF, top, "the face around hole", Neg(top.Dc), call, "the head"), false); mates.Add(nm + " seat");
                        Asm.ConcentricClosest(nm + " axis", sr.Axis, wall); mates.Add(nm + " axis");
                        Ctx.Print("FASTENER NOTE: SOLIDWORKS took no cone-on-cone mate for '" + nm + "', so its head is set flush with the face around " + top + "; a countersink smaller than the head would hold it higher.");
                    }
                }
                else
                {
                    Asm.Coincident(nm + " seat", sr.Seat, onto, true); mates.Add(nm + " seat");
                    Asm.ConcentricClosest(nm + " axis", sr.Axis, wall); mates.Add(nm + " axis");
                }
                string swhy = TurnStop(doc, s, sr.AxisDir, top, d, nm + " turn", mates); if (swhy != null) still.Add(nm + " (" + swhy + ")");

                if (nut)
                {
                    bool lastAtMouth = Z(last.P, top.P, d) <= Z(last.End, top.P, d);
                    double[] pe = lastAtMouth ? last.End : last.P; AsmRef lw = WallRef(last);
                    AsmRef far = FlatRef(lastAtMouth ? last.EndF : last.MouthF, last, "the far face around hole", lastAtMouth ? last.Dc : Neg(last.Dc), call, "the nut");
                    if (wash)
                    {
                        string wn = nm + " nut washer"; AsmComp w = Asm.Insert(washerFile, wn, pe[0], pe[1], pe[2]); made.Add(w);
                        PartRefs wr = RefsOf(w, plan.WasherPn != null, "washer", plan.Size, call);
                        Asm.Coincident(wn + " seat", wr.Seat, far, true); mates.Add(wn + " seat");
                        Asm.ConcentricClosest(wn + " axis", wr.Axis, lw); mates.Add(wn + " axis");
                        string why = TurnStop(doc, w, wr.AxisDir, last, d, wn + " turn", mates); if (why != null) still.Add(wn + " (" + why + ")");
                        far = wr.Top;
                    }
                    string nn = nm + " nut"; AsmComp n = Asm.Insert(nutFile, nn, pe[0], pe[1], pe[2]); made.Add(n);
                    PartRefs nr = RefsOf(n, plan.NutPn != null, "nut", plan.Size, call);
                    Asm.Coincident(nn + " seat", nr.Seat, far, true); mates.Add(nn + " seat");
                    Asm.ConcentricClosest(nn + " axis", nr.Axis, lw); mates.Add(nn + " axis");
                    string nwhy = TurnStop(doc, n, nr.AxisDir, last, d, nn + " turn", mates); if (nwhy != null) still.Add(nn + " (" + nwhy + ")");
                }

                if (ins)
                {
                    string iname = nm + " insert"; AsmComp ic = Asm.Insert(insFile, iname, last.P[0], last.P[1], last.P[2]); made.Add(ic);
                    PartRefs ir = RefsOf(ic, false, "insert", plan.Size, call);
                    Asm.Coincident(iname + " seat", ir.Top, FlatRef(last.MouthF, last, "the face around hole", Neg(last.Dc), call, "the insert"), false); mates.Add(iname + " seat");   // flush with the face
                    Asm.ConcentricClosest(iname + " axis", ir.Axis, WallRef(last)); mates.Add(iname + " axis");
                    string iwhy = TurnStop(doc, ic, ir.AxisDir, last, d, iname + " turn", mates); if (iwhy != null) still.Add(iname + " (" + iwhy + ")");
                }
            }
            catch (__ScriptFail e)
            {
                List<string> left = new List<string>();
                for (int i = mates.Count - 1; i >= 0; i--) { try { Asm.DeleteMate(mates[i]); } catch { } }
                for (int i = made.Count - 1; i >= 0; i--) { bool gone = false; try { gone = Asm.Remove(doc, made[i].Component); } catch { } if (!gone) left.Add(made[i].Name); }
                try { doc.EditRebuild3(); doc.ClearSelection2(true); } catch { }
                Ctx.Fail(call + " '" + nm + "' was not finished: " + e.Message + (made.Count == 0 ? "" : left.Count == 0 ? ". What it had inserted was taken out again" : ". Still in the assembly, to delete by hand: " + string.Join(", ", left.ToArray())));
            }

            try { doc.Extension.get_CustomPropertyManager("").Add3(RecPrefix + nm, 30, "v1|" + plan.Screw + "|" + string.Join("|", made.Select(x => x.Name).ToArray()), 1); } catch { }   // 30 text, 1 delete and add
            List<string> state = new List<string>();
            foreach (AsmComp c in made) { IComponent2 lc = AsmRead.FindComp(doc, c.Name); int st = lc == null ? 0 : AsmRead.Status(lc); state.Add("'" + c.Name + "' " + (st == 3 ? "fully placed" : st == 2 ? "NOT fully placed" : "status " + I(st))); }
            Ctx.Print("Fastener '" + nm + "': " + plan.Screw + " (" + Path.GetFileName(screwFile) + (plan.ScrewPn != null ? ", vendor part " + plan.ScrewPn : ", generated") + ") through " +
                string.Join(" -> ", hs.Select(h => h.ToString()).ToArray()) + (nut ? ", nut " + Path.GetFileName(nutFile) : "") + (wash ? ", washer " + Path.GetFileName(washerFile) : "") + (ins ? ", insert " + Path.GetFileName(insFile) : "") +
                "; " + string.Join(", ", state.ToArray()) + ". Check it: sw_check interference.");
            if (still.Count > 0) Ctx.Print("FASTENER NOTE: no mate stops turning about its own axis for " + string.Join("; ", still.ToArray()) + ". It is round, so this changes nothing in the model; Asm.Close(allowFree: \"round fasteners may turn\") accepts it, or add an Asm.Parallel.");
            return made;
        }

        // ------------------------------------------------------------------ generated parts

        static string FastDir()
        {
            string w = Vendor.WorkDir;
            if (w == "") w = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "sw-mcp-work");
            return Path.Combine(w, "fasteners");
        }

        static void RequireHost(string what)
        {
            if (!Ctx.InHost) Ctx.Fail(what + " makes a part from temporary bodies, which this server does only inside SOLIDWORKS: the in-process host is not loaded (sw_status; sw_session load_host)");
            if (Ctx.App == null) Ctx.Fail(what + ": no SOLIDWORKS application in the library context");
        }

        static IModeler Modeler() { IModeler m = Ctx.App.GetModeler() as IModeler; if (m == null) Ctx.Fail("GetModeler returned nothing"); return m; }

        static void CheckVolume(IBody2 b, double want, string what)
        {
            double v = Bodies.Volume(b);
            if (double.IsNaN(v) || Math.Abs(v - want) > 0.002 * want + 1e-6)
                Ctx.Fail(what + " came out at " + Ctx.N(v) + " mm3 where " + Ctx.N(want) + " mm3 was asked: the array this install's IModeler takes is laid out differently from the API help. Report this (lib/Fast.cs)");
        }

        // A cylinder about Z from z0 to z1 (mm). IModeler.CreateBodyFromCyl: base centre, axis, radius, height (m), as the API help
        // gives it; UNCONFIRMED on this install, so the volume is checked.
        static IBody2 TCyl(double z0, double z1, double r)
        {
            IBody2 b = Modeler().CreateBodyFromCyl(new double[] { 0, 0, Ctx.M(z0), 0, 0, 1, Ctx.M(r), Ctx.M(z1 - z0) }) as IBody2;
            if (b == null) Ctx.Fail("CreateBodyFromCyl returned nothing for a cylinder of radius " + Ctx.N(r) + " from z " + Ctx.N(z0) + " to " + Ctx.N(z1));
            CheckVolume(b, Math.PI * r * r * (z1 - z0), "a cylinder (CreateBodyFromCyl)");
            double[] bx = Bodies.Box(b);
            if (Math.Abs(bx[2] - z0) > 1e-3 || Math.Abs(bx[5] - z1) > 1e-3) Ctx.Fail("a cylinder asked from z " + Ctx.N(z0) + " to " + Ctx.N(z1) + " came out from " + Ctx.N(bx[2]) + " to " + Ctx.N(bx[5]) + " (CreateBodyFromCyl): report this (lib/Fast.cs)");
            return b;
        }

        // A cone frustum about Z: radius r0 at z0, r1 at z1 (mm). IModeler.CreateBodyFromCone: base centre, axis, base radius, top
        // radius, height (m), as the API help gives it; UNCONFIRMED on this install, so the volume is checked.
        static IBody2 TCone(double z0, double z1, double r0, double r1)
        {
            IBody2 b = Modeler().CreateBodyFromCone(new double[] { 0, 0, Ctx.M(z0), 0, 0, 1, Ctx.M(r0), Ctx.M(r1), Ctx.M(z1 - z0) }) as IBody2;
            if (b == null) Ctx.Fail("CreateBodyFromCone returned nothing for a cone of radius " + Ctx.N(r0) + " to " + Ctx.N(r1) + " from z " + Ctx.N(z0) + " to " + Ctx.N(z1));
            CheckVolume(b, Math.PI * (z1 - z0) * (r0 * r0 + r0 * r1 + r1 * r1) / 3, "a cone (CreateBodyFromCone)");
            return b;
        }

        // A hexagonal prism about Z, af across flats, from z0 to z1: three slabs turned 60 deg apart, intersected.
        static IBody2 THex(double af, double z0, double z1)
        {
            IBody2 a = Bodies.TBox(-af / 2, af / 2, -af, af, z0, z1);
            for (int k = 1; k <= 2; k++) a = Bodies.Op(a, Bodies.Apply(Bodies.TBox(-af / 2, af / 2, -af, af, z0, z1), Bodies.RotZ(0, 0, 60 * k, 0, 0, 0)), Bodies.OpIntersect, "the hexagon");
            CheckVolume(a, Math.Sqrt(3) / 2 * af * af * (z1 - z0), "a hexagon");
            return a;
        }

        static IBody2 Join(IBody2 a, IBody2 b, string what) { return Bodies.Op(a, b, Bodies.OpAdd, what); }

        static List<IFace2> PartFaces(IPartDoc pd)
        {
            List<IFace2> r = new List<IFace2>(); object[] bs = pd.GetBodies2(0, true) as object[];
            if (bs != null) foreach (object b in bs) { object[] fs = ((IBody2)b).GetFaces() as object[]; if (fs != null) foreach (object f in fs) r.Add((IFace2)f); }
            return r;
        }

        // The flat face facing +Z (nz 1) or -Z (nz -1) at height z, the largest when several.
        static IFace2 FlatFace(List<IFace2> faces, double nz, double z)
        {
            IFace2 hit = null; double area = 0;
            foreach (IFace2 f in faces)
            {
                double[] n = AsmShape.FlatNormal(f); if (n == null || Math.Abs(n[2] - nz) > 1e-6) continue;
                double[] p = AsmShape.FlatPoint(f); if (p == null || Math.Abs(p[2] - z) > 1e-3) continue;
                double a = f.GetArea(); if (hit == null || a > area) { hit = f; area = a; }
            }
            return hit;
        }

        // The cylindrical face about Z of radius r whose extent reaches height z (NaN: anywhere), the longest when several.
        static IFace2 CylFace(List<IFace2> faces, double r, double z)
        {
            IFace2 hit = null; double len = -1; double[] o = new double[3], a = new double[] { 0, 0, 1 };
            foreach (IFace2 f in faces)
            {
                ISurface su = f.GetSurface() as ISurface; if (su == null || !su.IsCylinder()) continue;
                double[] cp = su.CylinderParams as double[]; if (cp == null || Math.Abs(cp[6] * 1000 - r) > 1e-3 || Math.Abs(cp[0]) > 1e-9 || Math.Abs(cp[1]) > 1e-9) continue;
                double t0, t1; AsmShape.Extent(f, o, a, out t0, out t1);
                if (!double.IsNaN(z) && (z < t0 - 1e-3 || z > t1 + 1e-3)) continue;
                if (t1 - t0 > len) { hit = f; len = t1 - t0; }
            }
            return hit;
        }

        static IFace2 ConeFace(List<IFace2> faces)
        {
            foreach (IFace2 f in faces) { ISurface su = f.GetSurface() as ISurface; if (su != null && su.IsCone()) return f; }
            return null;
        }

        // A new part holding the body as one feature, its faces named, a library material, saved as path, recorded as this server's,
        // and closed again; the document that was active is active again afterwards. names: face name and the face (null: not found).
        static void SavePart(string path, IBody2 body, string feature, string description, string material, Func<List<IFace2>, List<KeyValuePair<string, IFace2>>> names, string call)
        {
            ISldWorks app = Ctx.App; IModelDoc2 was = app.ActiveDoc as IModelDoc2; string wasTitle = null; try { if (was != null) wasTitle = was.GetTitle(); } catch { }
            double vol = Bodies.Volume(body);   // read now: the body is handed to SOLIDWORKS below
            string tpl = app.GetUserPreferenceStringValue(8);   // swUserPreferenceStringValue_e swDefaultTemplatePart
            if (string.IsNullOrEmpty(tpl) || !File.Exists(tpl)) Ctx.Fail(call + ": SOLIDWORKS has no usable default part template ('" + tpl + "'): set one in its options (Default Templates)");
            if (app.GetOpenDocumentByName(path) != null) Ctx.Fail(call + ": " + path + " is open in SOLIDWORKS; close it first");
            IModelDoc2 nd = null; bool saved = false; string note = "";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                nd = app.NewDocument(tpl, 12, 0, 0) as IModelDoc2;
                if (nd == null || nd.GetType() != 1) Ctx.Fail(call + ": SOLIDWORKS made no new part (NewDocument on " + tpl + ")");
                IPartDoc pd = (IPartDoc)nd;
                IFeature f = pd.CreateFeatureFromBody3(body, false, 1) as IFeature;
                if (f == null) Ctx.Fail(call + ": the body did not become a feature (CreateFeatureFromBody3 returned nothing)");
                try { f.Name = feature; } catch { }
                List<string> lost = new List<string>();
                foreach (KeyValuePair<string, IFace2> kv in names(PartFaces(pd)))
                {
                    bool ok = false; try { ok = kv.Value != null && pd.SetEntityName(kv.Value, kv.Key); } catch { }
                    if (!ok) lost.Add("'" + kv.Key + "'" + (kv.Value == null ? " (not found)" : " (SetEntityName refused)"));
                }
                if (lost.Count > 0) Ctx.Fail(call + ": the part's faces could not be named: " + string.Join(", ", lost.ToArray()) + ". Fast.Place mates by these names, so the part was not saved. Report this (lib/Fast.cs)");
                if (material != null)
                {
                    // An unknown name changes nothing and reports nothing (PROBES P84): read back.
                    string got = ""; try { pd.SetMaterialPropertyName2("", "SOLIDWORKS Materials", material); string db; got = pd.GetMaterialPropertyName2("", out db) ?? ""; } catch { }
                    note = got != "" ? ", material " + got : ", no material (the SOLIDWORKS library has no '" + material + "' here)";
                }
                try
                {
                    ICustomPropertyManager pm = nd.Extension.get_CustomPropertyManager("");
                    pm.Add3("Description", 30, description, 1);
                    pm.Add3("swmcp_waiver:" + feature, 30, "generated fastener: a simplified body, no sketch (lib/Fast.cs)", 1);
                }
                catch { }
                nd.EditRebuild3();
                int e = 0, w = 0; try { saved = nd.Extension.SaveAs3(path, 0, 1, null, null, ref e, ref w); } catch { }   // current version, silent
                if (!saved || !File.Exists(path)) { saved = false; Ctx.Fail(call + ": the part was not saved to " + path + " (SaveAs3 error " + I(e) + ")"); }
                Par.RecordMade(path);
            }
            finally
            {
                try { if (nd != null) app.CloseDoc(saved ? path : nd.GetTitle()); } catch { }
                try
                {
                    IModelDoc2 now = app.ActiveDoc as IModelDoc2;
                    if (wasTitle != null && (now == null || now.GetTitle() != wasTitle)) { int e2 = 0; app.ActivateDoc3(wasTitle, false, 1, ref e2); }   // 1: do not rebuild on activation
                }
                catch { }
                // The assembly gives its components their file-based names again when it is active again (t30 2026-12-14).
                try { IModelDoc2 back = app.ActiveDoc as IModelDoc2; if (back != null && back.GetType() == 2) Asm.RestoreNames(back); } catch { }
            }
            Ctx.Print("Made " + Path.GetFileName(path) + " in " + Path.GetDirectoryName(path) + ": " + description + note + "; " + Ctx.N(vol) + " mm3. It is reused from now on (delete the file to have it made again).");
        }

        static KeyValuePair<string, IFace2> NF(string n, IFace2 f) { return new KeyValuePair<string, IFace2>(n, f); }

        // A simplified screw as a part file under <work>\fasteners, made once and reused: head "shcs", "button" or "csk", length the
        // nominal length in mm (a countersunk screw's includes its head). Its axis is the part's Z, the head toward +Z; the seat
        // (under the head; a countersunk head's cone) is named "seat", the shank "shank", a countersunk head's top "top". The shank
        // has the thread's root diameter over the threaded length (2 d + 12 from the tip, all of it on a short screw). Returns the path.
        public static string MakeScrew(string size, string head = "shcs", double length = 0)
        {
            const string call = "Fast.MakeScrew"; string sz = FastTable.Key(size), hd = FastTable.HeadName(head);
            double d0 = FastTable.Dia(sz), root = FastTable.RootDia(sz), L = length; double[] h = FastTable.Head(sz, hd);
            if (!(L > 0)) Ctx.Fail(call + " needs the nominal length in mm: Fast.MakeScrew(\"" + sz + "\", \"" + hd + "\", 10)");
            string path = Path.Combine(FastDir(), hd + "_" + FastTable.FileLabel(sz) + "x" + Ctx.N(L) + ".SLDPRT");
            if (File.Exists(path)) return path;
            RequireHost(call);
            double dk = h[0], k = h[1], s = h[2], thread = 2 * d0 + 12, plain = L - thread; IBody2 body; double rs, zs;
            if (hd == "csk")
            {
                double tan = Math.Tan(FastTable.Csk(sz)[1] * Math.PI / 360), kd = (dk - d0) / 2 / tan, kr = (dk - root) / 2 / tan;
                bool shank = plain > kd + 1; rs = (shank ? d0 : root) / 2; zs = -(shank ? kd : kr);
                if (!(L > -zs + 0.5)) Ctx.Fail(call + ": a countersunk " + sz + " screw " + Ctx.N(L) + " long is shorter than its own head (" + Ctx.N(-zs) + " mm)");
                // Each piece runs up into the one above it (it is the narrower one), so no boolean meets on a shared face.
                body = TCone(zs, 0, rs, dk / 2);
                if (shank) body = Join(body, TCyl(-plain, zs / 2, d0 / 2), "the shank");
                body = Join(body, TCyl(-L, zs / 2, root / 2), "the thread");
                try { body = Bodies.Op(body, THex(s, -Math.Min(0.6 * k, -zs * 0.8), 1), Bodies.OpCut, "the socket"); } catch (__ScriptFail) { }
            }
            else
            {
                if (plain < 1) plain = 0;
                rs = (plain > 0 ? d0 : root) / 2; zs = 0;
                if (hd == "button")
                {
                    // A cone frustum stands in for the dome (a cylinder if this install makes no cone).
                    try { body = TCone(0, k, dk / 2, 0.3 * dk); } catch (__ScriptFail) { body = TCyl(0, k, dk / 2); }
                }
                else body = TCyl(0, k, dk / 2);
                // Each piece runs up into the head (it is the narrower one), so no boolean meets on a shared face.
                if (plain > 0) body = Join(body, TCyl(-plain, 0.3 * k, d0 / 2), "the shank");
                body = Join(body, TCyl(-L, 0.3 * k, root / 2), "the thread");
                try { body = Bodies.Op(body, THex(s, k - 0.5 * k, k + 1), Bodies.OpCut, "the socket"); } catch (__ScriptFail) { }
            }
            string desc = (hd == "shcs" ? "Socket head cap screw" : hd == "button" ? "Button head socket screw" : "Flat head socket screw") + " " + FastTable.Thread(sz) + " x " + FastTable.LengthText(sz, L) +
                " (simplified: no thread, root diameter " + Ctx.N(Math.Round(root, 3)) + " over the threaded length)";
            SavePart(path, body, "Screw", desc, "AISI 304", faces =>
            {
                List<KeyValuePair<string, IFace2>> r = new List<KeyValuePair<string, IFace2>>();
                if (hd == "csk") { r.Add(NF("seat", ConeFace(faces))); r.Add(NF("top", FlatFace(faces, 1, 0))); r.Add(NF("shank", CylFace(faces, rs, zs))); }
                else { r.Add(NF("seat", FlatFace(faces, -1, 0))); r.Add(NF("shank", CylFace(faces, rs, 0))); }
                return r;
            }, call);
            return path;
        }

        // A simplified hexagon nut: its axis the part's Z, from z 0 (the face named "seat") to its height ("top"), the hole named
        // "bore" at the tap drill diameter. Returns the path.
        public static string MakeNut(string size)
        {
            const string call = "Fast.MakeNut"; string sz = FastTable.Key(size); double[] n = FastTable.Nut(sz); double bore = FastTable.TapDrill(sz) / 2;
            string path = Path.Combine(FastDir(), "nut_" + FastTable.FileLabel(sz) + ".SLDPRT");
            if (File.Exists(path)) return path;
            RequireHost(call);
            IBody2 body = Bodies.Op(THex(n[0], 0, n[1]), TCyl(-1, n[1] + 1, bore), Bodies.OpCut, "the nut's bore");
            SavePart(path, body, "Nut", "Hexagon nut " + FastTable.Thread(sz) + ", " + Ctx.N(n[0]) + " across flats, " + Ctx.N(n[1]) + " high (simplified: no thread, bore at the tap drill)", "AISI 304", faces =>
            {
                List<KeyValuePair<string, IFace2>> r = new List<KeyValuePair<string, IFace2>>();
                r.Add(NF("seat", FlatFace(faces, -1, 0))); r.Add(NF("top", FlatFace(faces, 1, n[1]))); r.Add(NF("bore", CylFace(faces, bore, double.NaN)));
                return r;
            }, call);
            return path;
        }

        // A plain washer: from z 0 ("seat") to its thickness ("top"), the hole "bore". Returns the path.
        public static string MakeWasher(string size)
        {
            const string call = "Fast.MakeWasher"; string sz = FastTable.Key(size); double[] w = FastTable.Washer(sz);
            string path = Path.Combine(FastDir(), "washer_" + FastTable.FileLabel(sz) + ".SLDPRT");
            if (File.Exists(path)) return path;
            RequireHost(call);
            IBody2 body = Bodies.Op(TCyl(0, w[2], w[1] / 2), TCyl(-1, w[2] + 1, w[0] / 2), Bodies.OpCut, "the washer's hole");
            SavePart(path, body, "Washer", "Plain washer for " + sz + ", " + Ctx.N(w[0]) + " x " + Ctx.N(w[1]) + " x " + Ctx.N(w[2]), "AISI 304", faces =>
            {
                List<KeyValuePair<string, IFace2>> r = new List<KeyValuePair<string, IFace2>>();
                r.Add(NF("seat", FlatFace(faces, -1, 0))); r.Add(NF("top", FlatFace(faces, 1, w[2]))); r.Add(NF("bore", CylFace(faces, w[0] / 2, double.NaN)));
                return r;
            }, call);
            return path;
        }

        // A stand-in for a heat-set insert: a sleeve from z 0 (its face "top", flush with the part's face) down to -length, its
        // outside ("shank") at od, the pilot's diameter, so it sits in its pilot without reading as interference, its hole ("bore")
        // at the tap drill. length and od default to the table's generic insert and its pilot. Returns the path.
        public static string MakeInsert(string size, double length = 0, double od = 0)
        {
            const string call = "Fast.MakeInsert"; string sz = FastTable.Key(size); double bore = FastTable.TapDrill(sz) / 2;
            if (!(length > 0) || !(od > 0)) { FastInsert row = FastTable.Insert(sz); if (!(length > 0)) length = row.Length; if (!(od > 0)) od = row.Pilot; }
            if (!(od / 2 > bore + 0.2)) Ctx.Fail(call + ": an insert for " + sz + " (tap drill " + Ctx.N(2 * bore) + ") needs an outside diameter well above that, not " + Ctx.N(od));
            string path = Path.Combine(FastDir(), "insert_" + FastTable.FileLabel(sz) + "x" + Ctx.N(length) + "_d" + Ctx.N(od) + ".SLDPRT");
            if (File.Exists(path)) return path;
            RequireHost(call);
            IBody2 body = Bodies.Op(TCyl(-length, 0, od / 2), TCyl(-length - 1, 1, bore), Bodies.OpCut, "the insert's hole");
            SavePart(path, body, "Insert", "Heat-set insert " + sz + ", " + Ctx.N(length) + " long (a stand-in: a sleeve of the pilot's diameter " + Ctx.N(od) + ")", "Brass", faces =>
            {
                List<KeyValuePair<string, IFace2>> r = new List<KeyValuePair<string, IFace2>>();
                r.Add(NF("top", FlatFace(faces, 1, 0))); r.Add(NF("shank", CylFace(faces, od / 2, double.NaN))); r.Add(NF("bore", CylFace(faces, bore, double.NaN)));
                return r;
            }, call);
            return path;
        }
    }
}
