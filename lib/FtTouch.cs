// Why an extrude or cut can fail with no reason given (2026-12-12: circles drawn exactly tangent to a wall): where a sketch circle or arc
// touches a line, another circle or a face of the part along a single line, the feature would have zero thickness there, and SOLIDWORKS
// makes no feature or one with a rebuild error and says nothing about where. Touches lists those places so Ft.Make's failure can name
// them. Tangent joins at shared end points (a slot's arcs, a path's tangent arc) are how profiles are drawn and are left out. Read only;
// any problem reading the model gives an empty list. C# 5.
using System;
using System.Collections.Generic;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static partial class Ft
    {
        // mm: closer than this counts as touching. Far below any size a design states (R23: 3 decimals), far above the solver's noise.
        const double TouchTol = 1e-4;

        sealed class TCurve
        {
            public string Id; public bool Line; public double Ax, Ay, Bx, By; // line ends, or arc ends (sketch mm)
            public double Cx, Cy, R; public bool Full, Ccw;                     // circle or arc
        }

        // The clause Make appends to a failure: empty when nothing touches.
        static string TouchNote(IModelDoc2 doc, IFeature sketch)
        {
            List<string> t = Touches(doc, sketch);
            if (t.Count == 0) return "";
            return ". In '" + sketch.Name + "' " + (t.Count == 1 ? "a curve touches" : t.Count + " curves touch") + " another curve or a face of the part along a single line, where the feature would have zero thickness, " +
                "which SOLIDWORKS does not build: " + string.Join("; ", t.Take(6).ToArray()) + (t.Count > 6 ? "; and " + (t.Count - 6) + " more" : "") +
                ". Leave a gap or an overlap there (move the circle or change its size by at least 0.01 mm)";
        }

        internal static List<string> Touches(IModelDoc2 doc, IFeature sketch)
        {
            List<string> r = new List<string>();
            try
            {
                ISketch sk = sketch.GetSpecificFeature2() as ISketch; if (sk == null) return r;
                SkXf xf = new SkXf(sk);
                List<TCurve> cs = TouchCurves(sk);
                List<TCurve> rounds = cs.Where(c => !c.Line).ToList();
                // circles and arcs against lines and other circles of the sketch
                foreach (TCurve c in rounds)
                {
                    foreach (TCurve l in cs.Where(x => x.Line))
                    {
                        double dx = l.Bx - l.Ax, dy = l.By - l.Ay, len = Math.Sqrt(dx * dx + dy * dy); if (len < 1e-9) continue;
                        double t = ((c.Cx - l.Ax) * dx + (c.Cy - l.Ay) * dy) / (len * len);
                        double fx = l.Ax + t * dx, fy = l.Ay + t * dy, d = Math.Sqrt((c.Cx - fx) * (c.Cx - fx) + (c.Cy - fy) * (c.Cy - fy));
                        if (Math.Abs(d - c.R) > TouchTol || t < -1e-9 || t > 1 + 1e-9 || !TouchOnArc(c, fx, fy)) continue;
                        if (TouchEnd(c, fx, fy) && TouchEnd(l, fx, fy)) continue; // a tangent join
                        r.Add(TouchName(c) + " touches line " + l.Id + " at (" + Ctx.N(fx) + ", " + Ctx.N(fy) + ")");
                    }
                    foreach (TCurve o in rounds)
                    {
                        if (string.CompareOrdinal(o.Id, c.Id) <= 0) continue;
                        double dx = o.Cx - c.Cx, dy = o.Cy - c.Cy, d = Math.Sqrt(dx * dx + dy * dy); if (d < TouchTol) continue;
                        bool outside = Math.Abs(d - (c.R + o.R)) <= TouchTol, inside = Math.Abs(d - Math.Abs(c.R - o.R)) <= TouchTol;
                        if (!outside && !inside) continue;
                        // the touch point lies on the line of centres, R from c's centre, towards o (outside, or inside a larger c) or away
                        double s = outside || c.R > o.R ? 1 : -1, px = c.Cx + s * dx / d * c.R, py = c.Cy + s * dy / d * c.R;
                        if (!TouchOnArc(c, px, py) || !TouchOnArc(o, px, py) || (TouchEnd(c, px, py) && TouchEnd(o, px, py))) continue;
                        r.Add(TouchName(c) + " touches " + TouchName(o) + " at (" + Ctx.N(px) + ", " + Ctx.N(py) + ")");
                    }
                }
                if (rounds.Count > 0) r.AddRange(FaceTouches(doc, xf, rounds));
            }
            catch { }
            return r;
        }

        static List<TCurve> TouchCurves(ISketch sk)
        {
            List<TCurve> r = new List<TCurve>(); object[] ss = sk.GetSketchSegments() as object[]; if (ss == null) return r;
            foreach (object o in ss)
            {
                try
                {
                    ISketchSegment g = (ISketchSegment)o; if (g.ConstructionGeometry) continue;
                    int type = g.GetType(); TCurve c = new TCurve(); c.Id = SkRead.SegId(g);
                    if (type == 0)
                    {
                        ISketchLine l = (ISketchLine)g; ISketchPoint a = (ISketchPoint)l.GetStartPoint2(), b = (ISketchPoint)l.GetEndPoint2();
                        c.Line = true; c.Ax = a.X * 1000; c.Ay = a.Y * 1000; c.Bx = b.X * 1000; c.By = b.Y * 1000; r.Add(c);
                    }
                    else if (type == 1)
                    {
                        ISketchArc a = (ISketchArc)g; ISketchPoint m = (ISketchPoint)a.GetCenterPoint2();
                        c.Cx = m.X * 1000; c.Cy = m.Y * 1000; c.R = a.GetRadius() * 1000; c.Full = a.IsCircle() == 1;
                        if (!c.Full)
                        {
                            ISketchPoint s = (ISketchPoint)a.GetStartPoint2(), e = (ISketchPoint)a.GetEndPoint2();
                            c.Ax = s.X * 1000; c.Ay = s.Y * 1000; c.Bx = e.X * 1000; c.By = e.Y * 1000; c.Ccw = a.GetRotationDir() == 1;
                        }
                        r.Add(c);
                    }
                }
                catch { }
            }
            return r;
        }

        static string TouchName(TCurve c) { return (c.Full ? "circle " : "arc ") + c.Id + " (\u00D8" + Ctx.N(2 * c.R) + ", centre " + Ctx.N(c.Cx) + ", " + Ctx.N(c.Cy) + ")"; }

        static bool TouchEnd(TCurve c, double x, double y)
        {
            if (!c.Line && c.Full) return false;
            return Math.Abs(c.Ax - x) + Math.Abs(c.Ay - y) < 2 * TouchTol || Math.Abs(c.Bx - x) + Math.Abs(c.By - y) < 2 * TouchTol;
        }

        // Whether the point, on the arc's circle, lies on the arc itself (between its ends in its own sense of rotation).
        static bool TouchOnArc(TCurve c, double x, double y)
        {
            if (c.Line || c.Full) return true;
            double a0 = Math.Atan2(c.Ay - c.Cy, c.Ax - c.Cx), a1 = Math.Atan2(c.By - c.Cy, c.Bx - c.Cx), ap = Math.Atan2(y - c.Cy, x - c.Cx);
            if (!c.Ccw) { double t = a0; a0 = a1; a1 = t; }
            double sweep = TouchNorm(a1 - a0), at = TouchNorm(ap - a0), slack = TouchTol / Math.Max(c.R, 1e-9);
            return at <= sweep + slack || at >= 2 * Math.PI - slack;
        }
        static double TouchNorm(double a) { while (a < 0) a += 2 * Math.PI; while (a >= 2 * Math.PI) a -= 2 * Math.PI; return a; }

        // Sketch circles and arcs against the part's planar faces square to the sketch and cylindrical faces whose axis is along its normal:
        // the touch runs along the sketch normal, which is the way the feature goes. Each candidate is checked on the face itself at the
        // sketch plane and 1 mm either side of it.
        static List<string> FaceTouches(IModelDoc2 doc, SkXf xf, List<TCurve> rounds)
        {
            List<string> r = new List<string>(); IPartDoc part = doc as IPartDoc; if (part == null) return r;
            object[] bs = part.GetBodies2(0, true) as object[]; if (bs == null) return r;
            double[] n = xf.Axis(2);
            foreach (object bo in bs)
            {
                object[] fs = ((IBody2)bo).GetFaces() as object[]; if (fs == null) continue;
                foreach (object fo in fs)
                {
                    IFace2 f = (IFace2)fo; ISurface s = f.GetSurface() as ISurface; if (s == null) continue;
                    bool plane = s.IsPlane(), cyl = !plane && s.IsCylinder(); if (!plane && !cyl) continue;
                    double[] p = plane ? s.PlaneParams as double[] : s.CylinderParams as double[]; if (p == null) continue;
                    foreach (TCurve c in rounds)
                    {
                        double[] cm = xf.ToModel(c.Cx, c.Cy); // model mm
                        double[] hit = null;
                        if (plane)
                        {
                            double[] u = TouchUnit(p[0], p[1], p[2]); if (Math.Abs(TouchDot(u, n)) > 1e-6) continue;
                            double d = (cm[0] - p[3] * 1000) * u[0] + (cm[1] - p[4] * 1000) * u[1] + (cm[2] - p[5] * 1000) * u[2];
                            if (Math.Abs(Math.Abs(d) - c.R) > TouchTol) continue;
                            double sg = d > 0 ? -1 : 1; hit = new double[] { cm[0] + sg * u[0] * c.R, cm[1] + sg * u[1] * c.R, cm[2] + sg * u[2] * c.R };
                        }
                        else
                        {
                            double[] ax = TouchUnit(p[3], p[4], p[5]); if (Math.Abs(Math.Abs(TouchDot(ax, n)) - 1) > 1e-6) continue;
                            double rc = p[6] * 1000, vx = cm[0] - p[0] * 1000, vy = cm[1] - p[1] * 1000, vz = cm[2] - p[2] * 1000, along = vx * ax[0] + vy * ax[1] + vz * ax[2];
                            vx -= along * ax[0]; vy -= along * ax[1]; vz -= along * ax[2];
                            double d = Math.Sqrt(vx * vx + vy * vy + vz * vz); if (d < TouchTol) continue;
                            bool outside = Math.Abs(d - (c.R + rc)) <= TouchTol, inside = Math.Abs(d - Math.Abs(c.R - rc)) <= TouchTol; if (!outside && !inside) continue;
                            double sg = outside || rc > c.R ? -1 : 1; // from the circle's centre towards the axis, or away from it
                            hit = new double[] { cm[0] + sg * vx / d * c.R, cm[1] + sg * vy / d * c.R, cm[2] + sg * vz / d * c.R };
                        }
                        double[] hs = xf.FromModel(hit[0], hit[1], hit[2]); if (!TouchOnArc(c, hs[0], hs[1])) continue;
                        bool on = false;
                        foreach (double k in new double[] { 0, 1, -1 })
                        {
                            double qx = (hit[0] + k * n[0]) / 1000, qy = (hit[1] + k * n[1]) / 1000, qz = (hit[2] + k * n[2]) / 1000;
                            double[] q = f.GetClosestPointOn(qx, qy, qz) as double[]; if (q == null) continue;
                            if (Math.Sqrt((q[0] - qx) * (q[0] - qx) + (q[1] - qy) * (q[1] - qy) + (q[2] - qz) * (q[2] - qz)) * 1000 < TouchTol) { on = true; break; }
                        }
                        if (on) r.Add(TouchName(c) + " touches the " + Pick.Describe(f) + " along model (" + Ctx.N(hit[0]) + ", " + Ctx.N(hit[1]) + ", " + Ctx.N(hit[2]) + ")");
                    }
                }
            }
            return r;
        }

        static double TouchDot(double[] a, double[] b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
        static double[] TouchUnit(double x, double y, double z) { double l = Math.Sqrt(x * x + y * y + z * z); return l > 0 ? new double[] { x / l, y / l, z / l } : new double[] { 0, 0, 0 }; }
    }
}
