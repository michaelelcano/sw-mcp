// Intent checks at Close (docs/DESIGN.md section 5): a fully defined sketch can still say the wrong thing. These read the library's own
// records (handles, dimensions with what they measure) and print SKETCH NOTE lines; Sk.StrictIntent turns them into a failure. C# 5.
//   R7   a size held twice, or a value equal to a parameter but not bound to it
//   R10  a sketch fillet (an arc tangent to two non-parallel lines): a square corner plus a Fillet feature reads better
//   R17  dimension names auto_N are reserved for automatic dimensions, which a part never contains (hard, in AddDim and Close)
//   R19  a dimension measured to a tangent point (an arc end where it meets another segment): it moves when the radius changes
//   R20  a profile centred on an origin axis but located by a dimension from the origin to one side
//   R22  a dimension name that does not say what it controls (generic, or contradicting its kind)
//   R23  an unbound value with more than 3 decimals (mm) or 2 (degrees): derived from something, so it should follow it
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public partial class SkSketch
    {
        static readonly Regex AutoName = new Regex(@"^auto_\d+$", RegexOptions.CultureInvariant);
        static readonly Regex GenericName = new Regex(@"^(d|dim|dimension|len|length|dist|distance|val|value|size|tmp|temp|test|new|x|y|z|w|h|r|a|l|t|n|ang|angle|rad|radius|dia|diameter)\d*$", RegexOptions.CultureInvariant);
        static readonly HashSet<string> DiaTokens = new HashSet<string> { "d", "dia", "diam", "diameter" };
        static readonly HashSet<string> RadTokens = new HashSet<string> { "r", "rad", "radius" };
        static readonly HashSet<string> AngTokens = new HashSet<string> { "ang", "angle", "deg" };

        internal static void CheckNotAuto(string name)
        {
            if (name != null && AutoName.IsMatch(name)) Ctx.Fail("dimension name '" + name + "' is reserved for automatic dimensions, which a part never contains (R17): name it for its purpose (hole_x, slot_w)");
        }

        // R17 for a sketch opened for editing that already carries automatic dimensions.
        void CheckNoAutoDims()
        {
            List<string> auto = Dims.Where(d => AutoName.IsMatch(d.Name ?? "")).Select(d => d.Name).ToList();
            if (auto.Count > 0) Ctx.Fail("sketch '" + Name + "' has automatic dimensions " + string.Join(", ", auto.ToArray()) + " (R17): delete each (s.DeleteDim(\"" + auto[0] + "\")), then Close lists what they held, and add the relation or named dimension that states the intent");
        }

        static bool Same(SkPoint a, SkPoint b) { return a != null && b != null && a.Id == b.Id; }
        static double[] Dir(SkLine l) { double dx = l.End.X - l.Start.X, dy = l.End.Y - l.Start.Y, n = Math.Sqrt(dx * dx + dy * dy); return n < 1e-12 ? new double[] { 0, 0 } : new double[] { dx / n, dy / n }; }

        // The non-construction segment other than 'a' that has p as an end, and whether 'a' (an arc) is tangent to it there.
        SkSeg Neighbour(SkArc a, SkPoint p, out bool tangent)
        {
            tangent = false;
            foreach (SkSeg s in Segs)
            {
                if (s == a || s.Construction) continue;
                SkLine l = s as SkLine; SkArc b = s as SkArc;
                if (l != null && (Same(l.Start, p) || Same(l.End, p)))
                {
                    double rx = p.X - a.Center.X, ry = p.Y - a.Center.Y, rn = Math.Sqrt(rx * rx + ry * ry); double[] d = Dir(l);
                    tangent = rn > 1e-9 && Math.Abs((rx * d[0] + ry * d[1]) / rn) < 1e-6; return s;
                }
                if (b != null && (Same(b.Start, p) || Same(b.End, p)))
                {
                    // two arcs are tangent where their centres and the joint are in line
                    double ax = p.X - a.Center.X, ay = p.Y - a.Center.Y, bx = p.X - b.Center.X, by = p.Y - b.Center.Y;
                    double cr = ax * by - ay * bx, na = Math.Sqrt(ax * ax + ay * ay), nb = Math.Sqrt(bx * bx + by * by);
                    tangent = na > 1e-9 && nb > 1e-9 && Math.Abs(cr / (na * nb)) < 1e-6; return s;
                }
            }
            return null;
        }

        // An arc's ends and every quarter point (0, 90, 180, 270 degrees) its sweep passes, for the profile's extent.
        static List<double[]> ArcExtremes(SkArc a)
        {
            List<double[]> r = new List<double[]> { new double[] { a.Start.X, a.Start.Y }, new double[] { a.End.X, a.End.Y } };
            double a1 = Math.Atan2(a.Start.Y - a.Center.Y, a.Start.X - a.Center.X), a2 = Math.Atan2(a.End.Y - a.Center.Y, a.End.X - a.Center.X);
            double lo = a.Ccw ? a1 : a2, sweep = a.Ccw ? a2 - a1 : a1 - a2; while (sweep <= 0) sweep += 2 * Math.PI;
            for (int k = 0; k < 4; k++)
            {
                double q = k * Math.PI / 2 - lo; while (q < 0) q += 2 * Math.PI; while (q >= 2 * Math.PI) q -= 2 * Math.PI;
                if (q < sweep - 1e-9) r.Add(new double[] { a.Center.X + a.Radius * Math.Cos(k * Math.PI / 2), a.Center.Y + a.Radius * Math.Sin(k * Math.PI / 2) });
            }
            return r;
        }

        List<string> IntentNotes()
        {
            List<string> r = new List<string>();
            List<SkArc> arcs = Segs.OfType<SkArc>().Where(a => !a.Construction).ToList();

            // R10: sketch fillets
            foreach (SkArc a in arcs)
            {
                bool t1, t2; SkLine l1 = Neighbour(a, a.Start, out t1) as SkLine, l2 = Neighbour(a, a.End, out t2) as SkLine;
                if (l1 == null || l2 == null || !t1 || !t2) continue;
                double[] d1 = Dir(l1), d2 = Dir(l2); if (Math.Abs(d1[0] * d2[1] - d1[1] * d2[0]) < 1e-6) continue; // parallel: a slot end or a cap
                r.Add(a.Id + " is a sketch fillet (" + Ctx.N(a.Radius) + " mm, tangent to " + l1.Id + " and " + l2.Id + "): unless the round is the profile's own shape, a square corner and a Fillet feature carry the radius where a modeler looks for it (R10)");
            }

            // R19: dimensions measured to a tangent point
            foreach (SkDim d in Dims)
            {
                if (d.Ents == null) continue;
                foreach (object e in d.Ents)
                {
                    SkPoint p = e as SkPoint; if (p == null || p.IsOrigin) continue;
                    foreach (SkArc a in arcs)
                    {
                        if (!Same(a.Start, p) && !Same(a.End, p)) continue;
                        bool t; SkSeg n = Neighbour(a, p, out t); if (n == null || !t) continue;
                        r.Add(d.Name + " measures to " + p.Id + ", where arc " + a.Id + " meets " + n.Id + " (a tangent point): it moves when the radius changes. Measure to the line itself or to the arc's centre (R19)");
                        break;
                    }
                }
            }

            // R20: centred on an origin axis but located from one side
            double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
            foreach (SkSeg s in Segs)
            {
                if (s.Construction) continue;
                SkLine l = s as SkLine; SkArc a = s as SkArc; SkCircle c = s as SkCircle;
                if (l != null) foreach (SkPoint p in new SkPoint[] { l.Start, l.End }) { x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X); y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y); }
                if (a != null) foreach (double[] p in ArcExtremes(a)) { x0 = Math.Min(x0, p[0]); x1 = Math.Max(x1, p[0]); y0 = Math.Min(y0, p[1]); y1 = Math.Max(y1, p[1]); }
                if (c != null) { x0 = Math.Min(x0, c.Center.X - c.Diameter / 2); x1 = Math.Max(x1, c.Center.X + c.Diameter / 2); y0 = Math.Min(y0, c.Center.Y - c.Diameter / 2); y1 = Math.Max(y1, c.Center.Y + c.Diameter / 2); }
            }
            if (x0 < x1)
            {
                foreach (SkDim d in Dims)
                {
                    if (d.Ents == null || d.Ents.Length != 2 || d.IsAngle || d.Bound != null) continue;
                    SkPoint o0 = d.Ents[0] as SkPoint, o1 = d.Ents[1] as SkPoint; object other = o0 != null && o0.IsOrigin ? d.Ents[1] : o1 != null && o1.IsOrigin ? d.Ents[0] : null;
                    if (other == null) continue;
                    for (int axis = 0; axis < 2; axis++)
                    {
                        if (axis == 0 && d.Kind == 2 || axis == 1 && d.Kind == 1) continue;
                        double lo = axis == 0 ? x0 : y0, hi = axis == 0 ? x1 : y1, o = axis == 0 ? Origin.X : Origin.Y;
                        if (Math.Abs((lo + hi) / 2 - o) > 1e-6 || hi - lo < 1e-6) continue;
                        double? at = null; SkPoint p = other as SkPoint; SkLine l = other as SkLine;
                        // an aligned dimension to a point measures along this axis only when the point is level with the origin across it
                        if (p != null && (d.Kind != 0 || Math.Abs((axis == 0 ? p.Y - Origin.Y : p.X - Origin.X)) < 1e-6)) at = axis == 0 ? p.X : p.Y;
                        else if (l != null && (axis == 0 ? l.IsVertical : l.IsHorizontal)) at = axis == 0 ? l.Start.X : l.Start.Y;
                        if (at == null || Math.Abs(Math.Abs(at.Value - o) - (hi - lo) / 2) > 1e-6) continue;
                        r.Add("'" + Name + "' is centred on the origin's " + (axis == 0 ? "vertical" : "horizontal") + " axis, but " + d.Name + " (" + Ctx.N(d.Value) + " mm) locates it from the origin to one side, so changing its " +
                              (axis == 0 ? "width" : "height") + " moves only that side. If it is centred by intent, hold it centred (s.Midpoint(s.Origin, <line across it>), a CenterRect centre on the origin, or s.Symmetric about a centre line) and drop " + d.Name + " (R20)");
                    }
                }
            }

            // R22: names
            foreach (SkDim d in Dims)
            {
                string n = d.Name ?? ""; string[] tok = n.Split('_'); string last = tok[tok.Length - 1];
                if (GenericName.IsMatch(n)) { r.Add(n + " does not say what it controls (" + (d.Measures ?? Ctx.N(d.Value)) + "): name it for its purpose, such as hole_x, plate_w or slot_len (R22)"); continue; }
                if (d.Kind == 4 && DiaTokens.Contains(last)) r.Add(n + " is a radius (" + Ctx.N(d.Value) + " mm); a name ending in _" + last + " reads as a diameter (R22)");
                if (d.Kind == 3 && RadTokens.Contains(last)) r.Add(n + " is a diameter (" + Ctx.N(d.Value) + " mm); a name ending in _" + last + " reads as a radius (R22)");
                if (!d.IsAngle && d.Kind >= 0 && AngTokens.Contains(last)) r.Add(n + " is a length (" + Ctx.N(d.Value) + " mm); a name ending in _" + last + " reads as an angle (R22)");
            }

            // R23: values that look derived
            foreach (SkDim d in Dims)
            {
                if (d.Bound != null || d.Linked || d.IsDriven) continue;
                double val = double.IsNaN(d.SnapTo) ? d.Value : d.SnapTo; // a size off by rounding only is judged by the value Close sets
                double scale = d.IsAngle ? 100 : 1000, v = val * scale;
                if (Math.Abs(v - Math.Round(v)) > 1e-6 * scale) r.Add(d.Name + " = " + Ctx.N(val) + (d.IsAngle ? " deg has more than 2 decimals" : " mm has more than 3 decimals") + " and no parameter: if it comes from another size, bind it (.Bind(\"...\")) so it follows; if not, round it (R23)");
            }

            // R7 (b): a value that equals a parameter but is not bound to it
            Dictionary<string, double> lengths = null, angles = null; try { lengths = Par.Globals(0); angles = Par.Globals(1); } catch { }
            if (lengths != null && angles != null && lengths.Count + angles.Count > 0)
                foreach (SkDim d in Dims)
                {
                    if (d.Bound != null || d.Linked || d.IsDriven) continue;
                    Dictionary<string, double> pars = d.IsAngle ? angles : lengths;
                    string hit = pars.Where(kv => Math.Abs(kv.Value - d.Value) < 1e-6).Select(kv => kv.Key).FirstOrDefault();
                    if (hit != null) r.Add(d.Name + " (" + Ctx.N(d.Value) + (d.IsAngle ? " deg" : " mm") + ") equals parameter '" + hit + "' but is not bound to it: if it is that size by intent, .Bind(\"" + hit + "\") so it follows; if it is equal by coincidence, leave it (R7)");
                }
            return r;
        }
    }
}
