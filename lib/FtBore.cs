// Cabinet boring (docs/DESIGN.md W2, probe P46): the 32 mm system's line bore and the hinge cup, as cuts on a panel's face.
//
// Ft.LineBore is one sketch with the first hole, located from the panel's front edge and bottom edge, a blind cut ('<name> seed') and
// a linear pattern ('<name>') along the front edge whose count is the equation int((length - first - last) / pitch) + 1, so the row
// grows and shrinks with the panel (P46: 21 holes at cab_h 720, 23 at 800). Ft.HingeCup is one sketch with a cup near each end of
// the door's hinge edge and a blind cut. Every value is a number, a parameter name or an expression in mm; the defaults are the
// parameters Cab.Start sets.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static partial class Ft
    {
        static double BoreDot(double[] a, double[] b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
        static double[] BoreSub(double[] a, double[] b) { return new double[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] }; }
        static double[] BoreAdd(double[] a, double[] d, double k) { return new double[] { a[0] + d[0] * k, a[1] + d[1] * k, a[2] + d[2] * k }; }
        static double[] BoreCross(double[] a, double[] b) { return new double[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] }; }

        // The planar face a bore goes into; n is its outward normal, centre its box centre (mm), thick the body's size along n (mm).
        static IFace2 BoreFace(object face, string call, out double[] n, out double[] centre, out double thick)
        {
            n = null; centre = null; thick = 0; SkRef rf = face as SkRef; if (rf != null) face = rf.E;
            IFace2 f = face as IFace2;
            if (f == null) Ctx.Fail(call + ": the face is a panel's planar face, such as Cab.Face(\"Side left\", \"right\") or Pick.Face(1, 0, 0), not " + (face == null ? "null" : face.GetType().Name));
            ISurface su = f.GetSurface() as ISurface; if (su == null || !su.IsPlane()) Ctx.Fail(call + ": the face is not planar (" + Pick.Describe(f) + ")");
            n = f.Normal as double[]; double[] b = f.GetBox() as double[];
            if (n == null || b == null) Ctx.Fail(call + ": SOLIDWORKS gave no normal or box for the face");
            centre = new double[] { (b[0] + b[3]) * 500, (b[1] + b[4]) * 500, (b[2] + b[5]) * 500 };
            IBody2 body = f.GetBody() as IBody2; double x1, y1, z1, x2, y2, z2;
            if (body != null && body.GetExtremePoint(n[0], n[1], n[2], out x1, out y1, out z1) && body.GetExtremePoint(-n[0], -n[1], -n[2], out x2, out y2, out z2))
                thick = ((x1 - x2) * n[0] + (y1 - y2) * n[1] + (z1 - z2) * n[2]) * 1000;
            return f;
        }

        // A straight edge lying in the face's plane: its ends a and b (mm) and its unit direction d (a to b).
        static IEdge BoreEdge(object edge, IFace2 face, double[] n, string call, string what, out double[] a, out double[] b, out double[] d)
        {
            a = b = d = null; SkRef rf = edge as SkRef; if (rf != null) edge = rf.E;
            IEdge e = edge as IEdge;
            if (e == null) Ctx.Fail(call + ": " + what + " is a straight edge of the face, such as Cab.Edge(\"Side left\", \"right\", \"front\") or Pick.EdgeAt(x, y, z), not " + (edge == null ? "null" : edge.GetType().Name));
            ICurve cu = null; try { cu = e.GetCurve() as ICurve; } catch { }
            double[] cp = e.GetCurveParams2() as double[];
            if (cu == null || !cu.IsLine() || cp == null || cp.Length < 6) Ctx.Fail(call + ": " + what + " is not a straight edge (" + Pick.Describe(e) + ")");
            a = new double[] { cp[0] * 1000, cp[1] * 1000, cp[2] * 1000 }; b = new double[] { cp[3] * 1000, cp[4] * 1000, cp[5] * 1000 };
            double[] v = BoreSub(b, a); double len = Math.Sqrt(BoreDot(v, v)); if (len < 1e-6) Ctx.Fail(call + ": " + what + " has no length");
            d = new double[] { v[0] / len, v[1] / len, v[2] / len };
            // An edge in the face's plane has its start on the face or level with it: the face's nearest point is then square to the normal.
            double[] fp = face.GetClosestPointOn(cp[0], cp[1], cp[2]) as double[];
            if (fp == null || fp.Length < 3) Ctx.Fail(call + ": SOLIDWORKS gave no point of the face to check " + what + " against");
            double[] onFace = { fp[0] * 1000, fp[1] * 1000, fp[2] * 1000 };
            if (Math.Abs(BoreDot(BoreSub(a, onFace), n)) > 0.001 || Math.Abs(BoreDot(d, n)) > 1e-6)
                Ctx.Fail(call + ": " + what + " (" + Pick.Describe(e) + ") does not lie in the face's plane; give an edge of the face the holes go into");
            return e;
        }

        static double BoreLen(double[] a, double[] b) { double[] v = BoreSub(b, a); return Math.Sqrt(BoreDot(v, v)); }

        // The straight outer edge of the face square to the edge (a, d) whose line passes nearest the point at (mm), or null.
        static IEdge BoreEndEdge(IFace2 face, double[] d, double[] at)
        {
            IEdge best = null; double near = double.MaxValue;
            foreach (IEdge e in Pick.OuterEdges(face))
            {
                ICurve cu = null; try { cu = e.GetCurve() as ICurve; } catch { } if (cu == null || !cu.IsLine()) continue;
                double[] cp = e.GetCurveParams2() as double[]; if (cp == null || cp.Length < 6) continue;
                double[] p = { cp[0] * 1000, cp[1] * 1000, cp[2] * 1000 }, q = { cp[3] * 1000, cp[4] * 1000, cp[5] * 1000 }, v = BoreSub(q, p);
                double len = Math.Sqrt(BoreDot(v, v)); if (len < 1e-6 || Math.Abs(BoreDot(v, d)) / len > 1e-6) continue;
                double off = Math.Abs(BoreDot(BoreSub(p, at), d)); if (off < near - 1e-9) { near = off; best = e; }
            }
            return near < 0.001 ? best : null;
        }

        // "+Y", "-X" when v runs along a model axis, else null.
        static string BoreAxis(double[] v)
        {
            string[] nm = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++) if (Math.Abs(Math.Abs(v[i]) - 1) < 1e-9) return (v[i] < 0 ? "-" : "+") + nm[i];
            return null;
        }

        // A value as it goes into an equation: a number as it is, a parameter name quoted, an expression in brackets.
        static string BoreTerm(object given, string expr, double value)
        {
            if (expr == null) return value.ToString("0.######", CultureInfo.InvariantCulture);
            string r = Par.Rhs(expr.Trim());
            bool simple = r.Length > 1 && r[0] == '"' && r.IndexOf('"', 1) == r.Length - 1;
            return simple ? r : "(" + r + ")";
        }

        // An argument left out stands for a cabinet parameter, which must exist.
        static object BoreArg(object given, string parameter, string arg, string call)
        {
            if (given != null) return given;
            if (Par.Find(parameter) < 0) Ctx.Fail(call + ": " + arg + " was left out, which means the parameter " + parameter + ", and the part has none. Cab.Start() sets the cabinet parameters, or pass " + arg + ": as a number, a parameter name or an expression.");
            return parameter;
        }

        // A row of system holes on a panel's face (W2). panelFace is the face the holes go into and frontEdge its front edge; the row
        // runs along that edge, setback from it, the first hole first above the bottom edge and the last at least last below the
        // other end. length is the panel's size along the row as an expression (default "cab_h": pass "cab_h" - "toe_h" or the like for
        // a shorter panel); it must equal the front edge's length now, and it makes the count follow the parameters. bottomEdge is the
        // face's edge the first hole is measured from; left out, it is the lower end (model Y) of a vertical front edge. Makes sketch
        // '<name> sketch', cut '<name> seed' and pattern '<name>' (returned). The cut goes into the panel whichever way the sketch faces; reverse turns it round.
        public static IFeature LineBore(string name, object panelFace, object frontEdge, object setback = null, object pitch = null, object dia = null, object depth = null,
            object first = null, object last = null, object length = null, object bottomEdge = null, bool reverse = false)
        {
            const string call = "Ft.LineBore";
            IModelDoc2 doc = Ctx.WriteModel("Ft.LineBore"); NoOpenSketch(doc);
            Sk.CheckFeatureName(doc, name, "line bore"); Sk.CheckFeatureName(doc, name + " seed", "line bore seed"); Sk.CheckFeatureName(doc, name + " sketch", "line bore sketch");
            double[] n, centre, fa, fb, fd; double thick;
            IFace2 face = BoreFace(panelFace, call, out n, out centre, out thick);
            IEdge front = BoreEdge(frontEdge, face, n, call, "frontEdge", out fa, out fb, out fd);
            double[] ba, bb, bd; IEdge bottom;
            if (bottomEdge != null) bottom = BoreEdge(bottomEdge, face, n, call, "bottomEdge", out ba, out bb, out bd);
            else
            {
                if (Math.Abs(fd[1]) < 0.999999) Ctx.Fail(call + " '" + name + "': the front edge is not vertical (it runs along model " + SkXf.AxisName(fd) + "), so name the edge the first hole is measured from: bottomEdge: <the face's edge at the row's start>");
                double[] low = fa[1] <= fb[1] ? fa : fb;
                bottom = BoreEndEdge(face, fd, low);
                if (bottom == null) Ctx.Fail(call + " '" + name + "': the face has no straight edge square to the front edge at its lower end; pass bottomEdge:");
                bottom = BoreEdge(bottom, face, n, call, "bottomEdge", out ba, out bb, out bd);
            }
            if (Math.Abs(BoreDot(fd, bd)) > 1e-6) Ctx.Fail(call + " '" + name + "': the bottom edge must be square to the front edge (they are " + Ctx.N(Math.Acos(Math.Min(1, Math.Abs(BoreDot(fd, bd)))) * 180 / Math.PI) + " deg apart)");

            string eSet, ePitch, eDia, eDepth, eFirst, eLast, eLen;
            double vSet = Val(BoreArg(setback, "sys_setback", "setback", call), "setback", out eSet), vPitch = Val(BoreArg(pitch, "sys_pitch", "pitch", call), "pitch", out ePitch);
            double vDia = Val(BoreArg(dia, "pin_d", "dia", call), "dia", out eDia), vDepth = Val(BoreArg(depth, "pin_depth", "depth", call), "depth", out eDepth);
            double vFirst = Val(BoreArg(first, "sys_first", "first", call), "first", out eFirst), vLast = Val(BoreArg(last, "sys_last", "last", call), "last", out eLast);
            double vLen = Val(BoreArg(length, "cab_h", "length", call), "length", out eLen);
            if (!(vSet > 0) || !(vPitch > 0) || !(vDia > 0) || !(vDepth > 0) || !(vFirst > 0) || vLast < 0)
                Ctx.Fail(call + " '" + name + "': setback, pitch, dia, depth and first must be positive and last not negative (" + Ctx.N(vSet) + ", " + Ctx.N(vPitch) + ", " + Ctx.N(vDia) + ", " + Ctx.N(vDepth) + ", " + Ctx.N(vFirst) + ", " + Ctx.N(vLast) + ")");
            if (vDia >= 2 * vSet || vDia >= 2 * vFirst) Ctx.Fail(call + " '" + name + "': a " + Ctx.N(vDia) + " mm hole " + Ctx.N(vSet) + " mm from the front edge and " + Ctx.N(vFirst) + " mm from the bottom edge breaks out of an edge");
            if (vDia >= vPitch) Ctx.Fail(call + " '" + name + "': " + Ctx.N(vDia) + " mm holes on a " + Ctx.N(vPitch) + " mm pitch run into each other");
            if (thick > 0 && vDepth > thick + 1e-6) Ctx.Fail(call + " '" + name + "': depth " + Ctx.N(vDepth) + " mm is more than the panel's " + Ctx.N(thick) + " mm, so the cut would go on into whatever is behind it; for a through bore pass the panel's thickness (\"ply_t\")");
            double edgeLen = BoreLen(fa, fb);
            if (Math.Abs(vLen - edgeLen) > 0.01)
                Ctx.Fail(call + " '" + name + "': length " + (eLen ?? Ctx.N(vLen)) + " is " + Ctx.N(vLen) + " mm, and the front edge is " + Ctx.N(edgeLen) + " mm long. length is the expression of the panel's size along the row " +
                    "(it sets the hole count): pass length: \"cab_h\" - \"toe_h\" or whatever this panel's height is.");
            string countExpr = "int((" + BoreTerm(length, eLen, vLen) + " - " + BoreTerm(first, eFirst, vFirst) + " - " + BoreTerm(last, eLast, vLast) + ") / " + BoreTerm(pitch, ePitch, vPitch) + ") + 1";
            double cnt = Math.Floor((vLen - vFirst - vLast) / vPitch + 1e-9) + 1;
            if (cnt < 2) Ctx.Fail(call + " '" + name + "': (" + Ctx.N(vLen) + " - " + Ctx.N(vFirst) + " - " + Ctx.N(vLast) + ") / " + Ctx.N(vPitch) + " leaves room for " + Ctx.N(Math.Max(cnt, 0)) + " hole(s), and a row needs at least 2 " +
                "(SOLIDWORKS makes no pattern of one). Shorten first or last, or drill the single hole with a sketch and Ft.Cut.");

            // Where the row starts: the point of the front edge's line level with the bottom edge, then in from the edge and up the row.
            double[] foot = BoreAdd(fa, fd, BoreDot(BoreSub(ba, fa), fd));
            double[] up = BoreDot(BoreSub(centre, foot), fd) >= 0 ? fd : new double[] { -fd[0], -fd[1], -fd[2] };
            double[] w = BoreCross(n, fd); if (BoreDot(BoreSub(centre, foot), w) < 0) w = new double[] { -w[0], -w[1], -w[2] };
            double[] at = BoreAdd(BoreAdd(foot, w, vSet), up, vFirst);

            SkSketch s = Sk.Begin(face, name + " sketch").For(Sk.Use.Cut);
            bool into = BoreDot(s.Xf.Axis(2), n) < 0; // Ft.Cut runs against the sketch normal: turned when that normal looks into the panel
            double[] c2 = s.FromModel(at[0], at[1], at[2]);
            SkCircle c = s.Circle(c2[0], c2[1], vDia);
            SkDim dSet = s.Dist(c.Center, s.Ref(front), "setback", vSet); if (eSet != null) dSet.Bind(eSet);
            SkDim dFirst = s.Dist(c.Center, s.Ref(bottom), "first", vFirst); if (eFirst != null) dFirst.Bind(eFirst);
            SkDim dDia = s.Dia(c, "dia", vDia); if (eDia != null) dDia.Bind(eDia);
            s.Close();
            Cut(name + " seed", name + " sketch", Blind(eDepth != null ? (object)eDepth : vDepth), reverse ^ into);

            string axis = BoreAxis(up); IFeature f;
            if (axis != null) f = LinearPattern(name, name + " seed", axis, countExpr, ePitch != null ? (object)ePitch : vPitch);
            else
            {
                f = LinearPattern(name, name + " seed", front, countExpr, ePitch != null ? (object)ePitch : vPitch);
                List<IFeature> seeds = new List<IFeature>(); seeds.Add(Sk.Feature(doc, name + " seed"));
                if (Sense(seeds, f, up) < 0)
                {
                    Delete(name, false);
                    f = LinearPattern(name, name + " seed", front, countExpr, ePitch != null ? (object)ePitch : vPitch, null, null, null, true);
                    if (Sense(seeds, f, up) < 0) Ctx.Fail(call + " '" + name + "': the pattern runs off the panel in both senses of the front edge; pattern '" + name + " seed' by hand with Ft.LinearPattern");
                }
            }
            Ctx.Print("Line bore '" + name + "': " + Ctx.N(cnt) + " holes dia " + Ctx.N(vDia) + " x " + Ctx.N(vDepth) + " mm deep on a " + Ctx.N(vPitch) + " mm pitch along model " + SkXf.AxisName(up) + ", " +
                Ctx.N(vSet) + " mm from the front edge, the first " + Ctx.N(vFirst) + " mm from the bottom edge, the last " + Ctx.N(vLen - vFirst - (cnt - 1) * vPitch) + " mm from the far end; count = " + countExpr +
                " (seed cut '" + name + " seed', sketch '" + name + " sketch').");
            return f;
        }

        // The cups of a door's concealed hinges (W2): on the door's inside face, along its hinge edge. Each cup is cupD across and depth
        // deep; its edge is boringDistance in from the hinge edge (so its centre is boringDistance + cupD / 2 in), and its centre is
        // inset from the door's end. both false makes one cup, inset from the hinge edge's lower end (model Y; its first end when the
        // edge is not vertical). Makes sketch '<name> sketch' and the cut '<name>' (returned); reverse as in LineBore.
        public static IFeature HingeCup(string name, object face, object edge, object cupD = null, object boringDistance = null, object depth = null, object inset = null,
            bool both = true, bool reverse = false)
        {
            const string call = "Ft.HingeCup";
            IModelDoc2 doc = Ctx.WriteModel("Ft.HingeCup"); NoOpenSketch(doc);
            Sk.CheckFeatureName(doc, name, "hinge cup"); Sk.CheckFeatureName(doc, name + " sketch", "hinge cup sketch");
            double[] n, centre, ea, eb, ed; double thick;
            IFace2 fc = BoreFace(face, call, out n, out centre, out thick);
            IEdge hinge = BoreEdge(edge, fc, n, call, "edge (the hinge edge)", out ea, out eb, out ed);
            string eCup, eBore, eDepth, eInset;
            double vCup = Val(BoreArg(cupD, "hinge_cup_d", "cupD", call), "cupD", out eCup), vBore = Val(BoreArg(boringDistance, "hinge_bore", "boringDistance", call), "boringDistance", out eBore);
            double vDepth = Val(BoreArg(depth, "hinge_depth", "depth", call), "depth", out eDepth), vInset = Val(BoreArg(inset, "hinge_inset", "inset", call), "inset", out eInset);
            if (!(vCup > 0) || !(vBore > 0) || !(vDepth > 0) || !(vInset > 0)) Ctx.Fail(call + " '" + name + "': cupD, boringDistance, depth and inset must be positive (" + Ctx.N(vCup) + ", " + Ctx.N(vBore) + ", " + Ctx.N(vDepth) + ", " + Ctx.N(vInset) + ")");
            if (thick > 0 && vDepth >= thick - 1e-6) Ctx.Fail(call + " '" + name + "': a cup " + Ctx.N(vDepth) + " mm deep breaks through a door " + Ctx.N(thick) + " mm thick");
            double len = BoreLen(ea, eb);
            if (vInset <= vCup / 2) Ctx.Fail(call + " '" + name + "': inset " + Ctx.N(vInset) + " mm puts the " + Ctx.N(vCup) + " mm cup over the door's end");
            if (both && 2 * vInset + vCup >= len) Ctx.Fail(call + " '" + name + "': two cups " + Ctx.N(vInset) + " mm from the ends do not fit a hinge edge " + Ctx.N(len) + " mm long; pass both: false for one cup");
            if (!both && vInset + vCup / 2 >= len) Ctx.Fail(call + " '" + name + "': inset " + Ctx.N(vInset) + " mm is past the end of a hinge edge " + Ctx.N(len) + " mm long");

            double[] lowEnd = ea, highEnd = eb, up = ed;
            if (Math.Abs(ed[1]) > 1e-9 && eb[1] < ea[1]) { lowEnd = eb; highEnd = ea; up = new double[] { -ed[0], -ed[1], -ed[2] }; }
            double[] w = BoreCross(n, ed); if (BoreDot(BoreSub(centre, lowEnd), w) < 0) w = new double[] { -w[0], -w[1], -w[2] };
            IEdge endLow = BoreEndEdge(fc, ed, lowEnd), endHigh = both ? BoreEndEdge(fc, ed, highEnd) : null;
            if (endLow == null || (both && endHigh == null)) Ctx.Fail(call + " '" + name + "': the face needs a straight edge square to the hinge edge at " + (endLow == null ? "its lower end" : "its upper end") + " to measure the inset from (a rectangular door has one)");
            double off = vBore + vCup / 2;
            string offExpr = eBore == null && eCup == null ? null : BoreTerm(boringDistance, eBore, vBore) + " + " + BoreTerm(cupD, eCup, vCup) + " / 2";

            SkSketch s = Sk.Begin(fc, name + " sketch").For(Sk.Use.Cut);
            bool into = BoreDot(s.Xf.Axis(2), n) < 0; // as in LineBore
            double[] p1 = BoreAdd(BoreAdd(lowEnd, up, vInset), w, off), q1 = s.FromModel(p1[0], p1[1], p1[2]);
            SkCircle c1 = s.Circle(q1[0], q1[1], vCup);
            SkDim d1 = s.Dist(c1.Center, s.Ref(hinge), "edge_to_centre", off); if (offExpr != null) d1.Bind(offExpr);
            SkDim i1 = s.Dist(c1.Center, s.Ref(endLow), "inset", vInset); if (eInset != null) i1.Bind(eInset);
            SkDim dd = s.Dia(c1, "cup_d", vCup); if (eCup != null) dd.Bind(eCup);
            if (both)
            {
                double[] p2 = BoreAdd(BoreAdd(highEnd, up, -vInset), w, off), q2 = s.FromModel(p2[0], p2[1], p2[2]);
                SkCircle c2 = s.Circle(q2[0], q2[1], vCup);
                SkDim d2 = s.Dist(c2.Center, s.Ref(hinge), "edge_to_centre_2", off); if (offExpr != null) d2.Bind(offExpr);
                SkDim i2 = s.Dist(c2.Center, s.Ref(endHigh), "inset_2", vInset); if (eInset != null) i2.Bind(eInset);
                s.Equal(c1, c2);
            }
            s.Close();
            IFeature f = Cut(name, name + " sketch", Blind(eDepth != null ? (object)eDepth : vDepth), reverse ^ into);
            Ctx.Print("Hinge cups '" + name + "': " + (both ? "2 cups" : "1 cup") + " dia " + Ctx.N(vCup) + " x " + Ctx.N(vDepth) + " mm deep, centre " + Ctx.N(off) + " mm from the hinge edge (boring distance " + Ctx.N(vBore) +
                " + half the cup), " + Ctx.N(vInset) + " mm from " + (both ? "each end" : "the lower end") + " of the " + Ctx.N(len) + " mm edge; the door keeps " + (thick > 0 ? Ctx.N(thick - vDepth) + " mm" : "an unread thickness") + " under the cup (sketch '" + name + " sketch').");
            return f;
        }
    }
}
