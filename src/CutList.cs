// The cut list of a multibody panel part (docs/DESIGN.md W3) and what the panel DXFs need of it (W4): each visible solid body measured in
// its own frame, its holes read from its cylindrical faces, identical bodies grouped. sw-mcp's own list: the SOLIDWORKS weldment cut
// list is not used (PROBES P46). Reads only, so it runs out of process (no library context needed).
//
// A panel's frame: T runs along the normal of its largest planar face; L along the model axis recorded for it by Cab.Panel
// (custom property swmcp_panel:<creating feature>, lib/Cab.cs), which is the grain axis when grain is L; W across. A body with no
// record takes L as its longer side. A panel is named by the feature that made it, the first of IBody2.GetFeatures(): a body's own
// name changes with every feature that touches it.
//
// Not registered as a tool here: sw_inspect's cutlist section and sw_export's table "cutlist" call CutList.Lines and CutList.Csv.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace SwMcp
{
    // One hole of a panel: a closed cylindrical face (or coaxial faces) with a circular opening in a planar face square to its axis.
    public class CutHole
    {
        public double[] At;       // centre of the opening, model mm
        public double[] Dir;      // unit axis from the opening into the material
        public double Dia, Depth; // mm; a through hole's depth is the material it passes
        public bool Through;      // open at both ends
        public string Kind = "";  // "face": opens on the panel's face (the DXF's); "back": on the opposite face; "edge": into an edge; "angled"
    }

    public class CutPanel
    {
        public string Name; public IBody2 Body; public SwLib.CabPanel Rec;
        public double L, W, T, Volume; public int Faces;
        public IFace2 Face;                 // the face the frame is taken from (the DXF's outline)
        public double[] N, LDir, WDir;      // unit model directions of T (that face's outward normal), L and W
        public double[] Corner;             // the body's low corner along LDir, WDir and -N from the face, model mm
        public string LAxis = "";           // "Y" when LDir is a model axis, else ""
        public List<CutHole> Holes = new List<CutHole>(); public int UnreadCylinders;
        public string Band = ""; public double BandMm;
        public string Problem;              // why the frame could not be read, or null
    }

    public class CutRow { public List<CutPanel> Panels = new List<CutPanel>(); public CutPanel First { get { return Panels[0]; } } }

    public static class CutList
    {
        internal static string F(double v) { double r = Math.Round(v, 2); if (r == 0) r = 0; return r.ToString("0.##", CultureInfo.InvariantCulture); }
        static double Dot(double[] a, double[] b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
        static double[] Sub(double[] a, double[] b) { return new double[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] }; }
        static double[] Cross(double[] a, double[] b) { return new double[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] }; }
        static double[] Unit(double[] v) { double l = Math.Sqrt(Dot(v, v)); return l < 1e-12 ? null : new double[] { v[0] / l, v[1] / l, v[2] / l }; }
        static readonly string[] AxisNames = { "X", "Y", "Z" };
        static string AxisOf(double[] d) { for (int i = 0; i < 3; i++) if (Math.Abs(Math.Abs(d[i]) - 1) < 1e-9) return AxisNames[i]; return ""; }
        static string Signed(double[] d) { for (int i = 0; i < 3; i++) if (Math.Abs(Math.Abs(d[i]) - 1) < 1e-9) return (d[i] < 0 ? "-" : "+") + AxisNames[i]; return "(" + F(d[0]) + ", " + F(d[1]) + ", " + F(d[2]) + ")"; }

        // The body's size along the unit direction d in mm, and the lowest coordinate along d; NaN when SOLIDWORKS gives no extreme point.
        static double Extent(IBody2 b, double[] d, out double low)
        {
            double x1, y1, z1, x2, y2, z2; low = 0;
            if (!b.GetExtremePoint(d[0], d[1], d[2], out x1, out y1, out z1) || !b.GetExtremePoint(-d[0], -d[1], -d[2], out x2, out y2, out z2)) return double.NaN;
            low = (x2 * d[0] + y2 * d[1] + z2 * d[2]) * 1000; return ((x1 - x2) * d[0] + (y1 - y2) * d[1] + (z1 - z2) * d[2]) * 1000;
        }

        static int InnerLoops(IFace2 f)
        {
            int n = 0; object[] ls = null; try { ls = f.GetLoops() as object[]; } catch { }
            if (ls != null) foreach (object o in ls) { ILoop2 l = o as ILoop2; if (l != null && !l.IsOuter()) n++; }
            return n;
        }

        // Every visible solid body of the part as a panel. normal, when given, picks each panel's face looking that way for the frame
        // instead of the default: of its two largest faces the one with more openings, then the one looking into the cabinet.
        public static List<CutPanel> Read(IModelDoc2 doc, double[] normal = null)
        {
            List<CutPanel> r = new List<CutPanel>(); if (doc == null || doc.GetType() != 1) return r;
            List<SwLib.CabPanel> recs = SwLib.Cab.Read(doc);
            double[] lo = { double.MaxValue, double.MaxValue, double.MaxValue }, hi = { double.MinValue, double.MinValue, double.MinValue };
            foreach (SwLib.CabPanel c in recs)
            {
                double[] b = null; try { b = c.Body.GetBodyBox() as double[]; } catch { }
                if (b == null) continue;
                for (int i = 0; i < 3; i++) { lo[i] = Math.Min(lo[i], b[i] * 1000); hi[i] = Math.Max(hi[i], b[i + 3] * 1000); }
            }
            double[] centre = { (lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2 };
            double[] want = normal != null && normal.Length == 3 ? Unit(normal) : null;
            foreach (SwLib.CabPanel c in recs) r.Add(MeasurePanel(c, centre, want));
            return r;
        }

        static CutPanel MeasurePanel(SwLib.CabPanel rec, double[] cabCentre, double[] want)
        {
            CutPanel p = new CutPanel(); p.Name = rec.Name; p.Body = rec.Body; p.Rec = rec; IBody2 b = rec.Body;
            try { double[] mp = b.GetMassProperties(1.0) as double[]; p.Volume = mp != null && mp.Length >= 4 ? mp[3] * 1e9 : double.NaN; } catch { p.Volume = double.NaN; }
            object[] fs = null; try { fs = b.GetFaces() as object[]; } catch { }
            p.Faces = fs == null ? 0 : fs.Length;
            List<IFace2> planar = new List<IFace2>(); double big = 0;
            if (fs != null) foreach (object o in fs)
            {
                IFace2 f = (IFace2)o; ISurface su = f.GetSurface() as ISurface; if (su == null || !su.IsPlane()) continue;
                planar.Add(f); big = Math.Max(big, f.GetArea());
            }
            if (planar.Count == 0) { p.Problem = "no planar face"; return p; }
            // candidates: the faces of at least half the largest area (a drilled face is a little smaller than its plain twin)
            IFace2 best = null; double bestScore = double.MinValue;
            foreach (IFace2 f in planar)
            {
                double[] n = f.Normal as double[]; if (n == null) continue; double area = f.GetArea();
                if (want != null) { if (Dot(n, want) < 0.999) continue; if (area > bestScore) { bestScore = area; best = f; } continue; }
                if (area < big * 0.5) continue;
                double[] fb = f.GetBox() as double[]; if (fb == null || fb.Length < 6) continue; double[] fc = { (fb[0] + fb[3]) * 500, (fb[1] + fb[4]) * 500, (fb[2] + fb[5]) * 500 };
                double score = InnerLoops(f) * 10 + (Dot(Sub(cabCentre, fc), n) > 1e-6 ? 1 : 0) + area / big * 0.5;
                if (score > bestScore) { bestScore = score; best = f; }
            }
            if (best == null) { p.Problem = want != null ? "no planar face looking along (" + F(want[0]) + ", " + F(want[1]) + ", " + F(want[2]) + ")" : "no face normal"; return p; }
            p.Face = best; p.N = Unit(best.Normal as double[]);
            // L: the recorded axis when it lies in the face, else the face's longest straight edge
            double[] ld = null; int la = SwLib.Cab.AxisIndex(rec.Length);
            if (rec.Recorded && la >= 0 && Math.Abs(p.N[la]) < 1e-6) { ld = new double[3]; ld[la] = 1; }
            if (ld == null)
            {
                double longest = 0; object[] es = null; try { es = best.GetEdges() as object[]; } catch { }
                if (es != null) foreach (object o in es)
                {
                    IEdge e = (IEdge)o; ICurve cu = null; try { cu = e.GetCurve() as ICurve; } catch { } if (cu == null || !cu.IsLine()) continue;
                    double[] cp = e.GetCurveParams2() as double[]; if (cp == null || cp.Length < 6) continue;
                    double[] v = { cp[3] - cp[0], cp[4] - cp[1], cp[5] - cp[2] }; double len = Math.Sqrt(Dot(v, v));
                    if (len > longest + 1e-9) { longest = len; ld = Unit(v); }
                }
                if (ld == null) { int k = Math.Abs(p.N[0]) < 0.9 ? 0 : 1; double[] ax = new double[3]; ax[k] = 1; ld = Unit(Cross(p.N, Cross(ax, p.N))); }
                for (int i = 0; i < 3; i++) if (Math.Abs(Math.Abs(ld[i]) - 1) < 1e-9 && ld[i] < 0) ld = new double[] { -ld[0], -ld[1], -ld[2] };
            }
            double[] wd = Unit(Cross(p.N, ld));
            for (int i = 0; i < 3; i++) if (Math.Abs(Math.Abs(wd[i]) - 1) < 1e-9 && wd[i] < 0) wd = new double[] { -wd[0], -wd[1], -wd[2] };
            double l0, w0, t0; p.L = Extent(b, ld, out l0); p.W = Extent(b, wd, out w0); p.T = Extent(b, p.N, out t0);
            if (double.IsNaN(p.L) || double.IsNaN(p.W) || double.IsNaN(p.T)) { p.Problem = "SOLIDWORKS gave no extreme points"; return p; }
            if (!(rec.Recorded && la >= 0 && Math.Abs(p.N[la]) < 1e-6) && p.W > p.L + 1e-9) { double[] sw = ld; ld = wd; wd = sw; double sv = p.L; p.L = p.W; p.W = sv; sv = l0; l0 = w0; w0 = sv; }
            p.LDir = ld; p.WDir = wd; p.LAxis = AxisOf(ld);
            double top = t0 + p.T; // the face's level along N
            p.Corner = new double[] { ld[0] * l0 + wd[0] * w0 + p.N[0] * top, ld[1] * l0 + wd[1] * w0 + p.N[1] * top, ld[2] * l0 + wd[2] * w0 + p.N[2] * top };

            int unread; p.Holes = Holes(b, out unread); p.UnreadCylinders = unread;
            foreach (CutHole h in p.Holes)
            {
                double along = Dot(h.Dir, p.N);
                h.Kind = Math.Abs(along) > 0.999999 ? (along < 0 || h.Through ? "face" : "back") : Math.Abs(along) < 1e-6 ? "edge" : "angled";
                if (h.Kind == "face" && along > 0) { h.At = new double[] { h.At[0] + h.Dir[0] * h.Depth, h.At[1] + h.Dir[1] * h.Depth, h.At[2] + h.Dir[2] * h.Depth }; h.Dir = new double[] { -h.Dir[0], -h.Dir[1], -h.Dir[2] }; }
            }
            // banding: each banded side's edge runs along the in-plane axis that is not its own
            if (rec.Recorded && rec.Band != "")
            {
                List<string> parts = new List<string>(); int thin = SwLib.Cab.AxisIndex(rec.Thin);
                foreach (string raw in rec.Band.Split(','))
                {
                    string e = raw.Trim(); if (e == "") continue; int c = e.IndexOf(':'); string side = (c >= 0 ? e.Substring(0, c) : e).Trim();
                    double[] sd = SwLib.Cab.SideDir(side); int ax = -1; if (sd != null) for (int i = 0; i < 3; i++) if (Math.Abs(sd[i]) > 0.5) ax = i;
                    if (ax < 0 || thin < 0 || ax == thin) { parts.Add(e); continue; }
                    int run = 3 - ax - thin; double[] rd = new double[3]; rd[run] = 1; double low; double len = Extent(b, rd, out low);
                    bool alongL = Math.Abs(Dot(rd, ld)) > 0.999;
                    parts.Add(e + " (" + (alongL ? "L " : "W ") + F(len) + ")"); if (!double.IsNaN(len)) p.BandMm += len;
                }
                p.Band = string.Join(", ", parts.ToArray());
            }
            return p;
        }

        sealed class Cyl { public IFace2 F; public double[] P, A; public double R; public int Group; }

        // The holes of a body, from its cylindrical faces (so they are read the same from the master and from a part saved from it).
        // A hole has a closed circular rim that is an opening in a planar face square to its axis, that face looking away from the
        // hole's middle. Fillets, slot ends and bosses are not holes; unread counts closed cylinders with no such rim.
        public static List<CutHole> Holes(IBody2 body, out int unread)
        {
            List<CutHole> r = new List<CutHole>(); unread = 0; List<Cyl> cs = new List<Cyl>();
            object[] fs = null; try { fs = body.GetFaces() as object[]; } catch { }
            if (fs == null) return r;
            foreach (object o in fs)
            {
                IFace2 f = (IFace2)o; ISurface su = f.GetSurface() as ISurface; if (su == null || !su.IsCylinder()) continue;
                double[] cp = su.CylinderParams as double[]; if (cp == null || cp.Length < 7) continue;
                Cyl c = new Cyl(); c.F = f; c.P = new double[] { cp[0], cp[1], cp[2] }; c.A = Unit(new double[] { cp[3], cp[4], cp[5] }); c.R = cp[6]; c.Group = -1;
                if (c.A == null) continue;
                for (int i = 0; i < cs.Count && c.Group < 0; i++)
                {
                    Cyl q = cs[i]; if (Math.Abs(q.R - c.R) > 1e-9 || Math.Abs(Math.Abs(Dot(q.A, c.A)) - 1) > 1e-9) continue;
                    double[] d = Sub(c.P, q.P); double al = Dot(d, q.A); if (Math.Sqrt(Math.Max(0, Dot(d, d) - al * al)) < 1e-7) c.Group = q.Group;
                }
                if (c.Group < 0) c.Group = cs.Count == 0 ? 0 : cs.Max(x => x.Group) + 1;
                cs.Add(c);
            }
            foreach (IGrouping<int, Cyl> g in cs.GroupBy(x => x.Group))
            {
                Cyl a = g.First(); List<double[]> rims = new List<double[]>(); // [t along the axis, entry 1 / floor -1 / neither 0]
                foreach (Cyl c in g)
                {
                    object[] es = null; try { es = c.F.GetEdges() as object[]; } catch { }
                    if (es == null) continue;
                    foreach (object eo in es)
                    {
                        IEdge e = (IEdge)eo; ICurve cu = null; try { cu = e.GetCurve() as ICurve; } catch { }
                        if (cu == null || !cu.IsCircle()) continue;
                        double[] ep = e.GetCurveParams2() as double[]; if (ep == null || ep.Length < 6) continue;
                        if (Math.Abs(ep[0] - ep[3]) + Math.Abs(ep[1] - ep[4]) + Math.Abs(ep[2] - ep[5]) > 1e-9) continue; // an arc: a fillet or a slot end
                        double[] cc = cu.CircleParams as double[]; if (cc == null || cc.Length < 3) continue;
                        double t = Dot(Sub(new double[] { cc[0], cc[1], cc[2] }, a.P), a.A); int role = 0;
                        object[] adj = null; try { adj = e.GetTwoAdjacentFaces2() as object[]; } catch { }
                        if (adj != null) foreach (object fo in adj)
                        {
                            IFace2 of = fo as IFace2; if (of == null || g.Any(x => x.F.IsSame(of))) continue;
                            ISurface os = of.GetSurface() as ISurface; if (os == null || !os.IsPlane()) continue;
                            double[] n = of.Normal as double[]; if (n == null) continue; double na = Dot(n, a.A); if (Math.Abs(Math.Abs(na) - 1) > 1e-6) continue;
                            // The rim is an opening in that face when the circle's centre is not on the face (the face has the hole in it),
                            // and a floor when it is (the disc at a blind hole's end): the face's nearest point to the centre tells.
                            double[] near = null; try { near = of.GetClosestPointOn(cc[0], cc[1], cc[2]) as double[]; } catch { }
                            if (near == null || near.Length < 3) continue;
                            double gap = Math.Sqrt((near[0] - cc[0]) * (near[0] - cc[0]) + (near[1] - cc[1]) * (near[1] - cc[1]) + (near[2] - cc[2]) * (near[2] - cc[2]));
                            role = gap > a.R / 2 ? 2 : -2; rims.Add(new double[] { t, role, na });
                        }
                        if (role == 0) rims.Add(new double[] { t, 0, 0 });
                    }
                }
                if (rims.Count == 0) continue; // an open cylinder: a fillet, a slot end
                double tmin = rims.Min(x => x[0]), tmax = rims.Max(x => x[0]), mid = (tmin + tmax) / 2;
                if (tmax - tmin < 1e-9) continue;
                // an entry: the rim in an inner loop of a face looking away from the middle
                List<double> entries = new List<double>();
                foreach (double[] x in rims) if (x[1] == 2 && (mid - x[0]) * x[2] < 0 && !entries.Any(y => Math.Abs(y - x[0]) < 1e-9)) entries.Add(x[0]);
                if (entries.Count == 0) { unread++; continue; }
                CutHole h = new CutHole(); double te = entries.Min(); bool fromLow = Math.Abs(te - tmin) < 1e-9;
                if (!fromLow) te = entries.Max();
                double sg = Math.Abs(te - tmin) < 1e-9 ? 1 : -1;
                h.At = new double[] { (a.P[0] + a.A[0] * te) * 1000, (a.P[1] + a.A[1] * te) * 1000, (a.P[2] + a.A[2] * te) * 1000 };
                h.Dir = new double[] { a.A[0] * sg, a.A[1] * sg, a.A[2] * sg }; h.Dia = a.R * 2000; h.Depth = (tmax - tmin) * 1000;
                h.Through = entries.Any(y => Math.Abs(y - tmin) < 1e-9) && entries.Any(y => Math.Abs(y - tmax) < 1e-9);
                r.Add(h);
            }
            return r;
        }

        // The panel called name: by the feature that made it, else by the body's present name.
        public static CutPanel Find(List<CutPanel> all, string name)
        {
            string n = (name ?? "").Trim();
            CutPanel hit = all.FirstOrDefault(p => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase));
            if (hit == null) hit = all.FirstOrDefault(p => { try { return string.Equals(p.Body.Name, n, StringComparison.OrdinalIgnoreCase); } catch { return false; } });
            return hit;
        }

        static bool Same(CutPanel a, CutPanel b)
        {
            if (a.Problem != null || b.Problem != null) return false;
            return Math.Abs(a.L - b.L) < 0.01 && Math.Abs(a.W - b.W) < 0.01 && Math.Abs(a.T - b.T) < 0.01 && a.Faces == b.Faces &&
                Math.Abs(a.Volume - b.Volume) <= 1e-6 * Math.Max(1, Math.Abs(a.Volume)) &&
                a.Rec.Material == b.Rec.Material && a.Rec.Grain == b.Rec.Grain && a.Rec.Recorded == b.Rec.Recorded && BandKey(a) == BandKey(b);
        }
        static string BandKey(CutPanel p) { return System.Text.RegularExpressions.Regex.Replace(p.Band, @"\b(left|right|bottom|top|back|front)\b", "side"); }

        // One row per panel body, identical bodies together: the same L, W, T, volume and face count, and the same material, grain and
        // banding (a left and a right side are one row: mirror images cut from the same blank).
        public static List<CutRow> Rows(List<CutPanel> panels)
        {
            List<CutRow> rows = new List<CutRow>();
            foreach (CutPanel p in panels)
            {
                CutRow row = rows.FirstOrDefault(x => Same(x.First, p));
                if (row == null) { row = new CutRow(); rows.Add(row); }
                row.Panels.Add(p);
            }
            return rows;
        }

        static string HoleText(CutPanel p)
        {
            if (p.Holes.Count == 0) return "no holes";
            List<string> parts = new List<string>();
            foreach (IGrouping<string, CutHole> g in p.Holes.GroupBy(h => "dia " + F(h.Dia) + (h.Through ? " through" : " x " + F(h.Depth) + " deep") + " (" + h.Kind + ")")) parts.Add(g.Count() + " x " + g.Key);
            return p.Holes.Count + " hole" + (p.Holes.Count == 1 ? "" : "s") + ": " + string.Join(", ", parts.ToArray());
        }

        // The cut list as text: a heading, a line per row, the sheet area per material and thickness.
        public static List<string> Lines(IModelDoc2 doc)
        {
            List<string> o = new List<string>();
            if (doc == null || doc.GetType() != 1) { o.Add("Cut list: only a part has one (the cabinet's master, or a part saved from it)."); return o; }
            List<CutPanel> panels = Read(doc); List<CutRow> rows = Rows(panels);
            if (panels.Count == 0) { o.Add("Cut list: the part has no solid body."); return o; }
            o.Add("Cut list of " + SwLib.Cab.DocName(doc) + ": " + panels.Count + " panel" + (panels.Count == 1 ? "" : "s") + " in " + rows.Count + " row" + (rows.Count == 1 ? "" : "s") +
                " (L x W x T mm; T across the largest face, L along the panel's recorded length axis, the grain's when grain is L):");
            Dictionary<string, double> area = new Dictionary<string, double>(); double band = 0;
            foreach (CutRow row in rows)
            {
                CutPanel p = row.First; string names = string.Join(", ", row.Panels.Select(x => x.Name).ToArray());
                if (p.Problem != null) { o.Add("  " + row.Panels.Count + " x " + names + ": not measured (" + p.Problem + ")"); continue; }
                string what = p.Rec.Recorded
                    ? (p.Rec.Material == "" ? "no material" : p.Rec.Material) + ", " + (p.Rec.Grain == "" ? "no grain" : "grain " + p.Rec.Grain) + (p.LAxis != "" ? " (L along " + p.LAxis + ")" : "") + ", " + (p.Band == "" ? "no banding" : "banded " + p.Band)
                    : "no panel record (not made with Cab.Panel): L is the longer side";
                o.Add("  " + row.Panels.Count + " x " + names + ": " + F(p.L) + " x " + F(p.W) + " x " + F(p.T) + " mm, " + what + "; " + HoleText(p) +
                    (p.UnreadCylinders > 0 ? "; " + p.UnreadCylinders + " closed cylinder(s) not read as holes" : ""));
                string key = (p.Rec.Material == "" ? "unnamed material" : p.Rec.Material) + " " + F(p.T) + " mm"; double had; area.TryGetValue(key, out had);
                area[key] = had + p.L * p.W * row.Panels.Count / 1e6; band += p.BandMm * row.Panels.Count;
            }
            o.Add("  Sheet area (L x W, no kerf or waste): " + string.Join("; ", area.Select(kv => kv.Key + " " + kv.Value.ToString("0.###", CultureInfo.InvariantCulture) + " m2").ToArray()) +
                (band > 0 ? "; edge banding " + (band / 1000).ToString("0.###", CultureInfo.InvariantCulture) + " m" : "; no edge banding") + ".");
            return o;
        }

        static string Q(string s) { s = s ?? ""; return s.IndexOfAny(new char[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; }

        // The cut list as a CSV file (one row per group of identical panels). Returns the line that says what was written.
        public static string Csv(IModelDoc2 doc, string path)
        {
            List<CutPanel> panels = Read(doc); List<CutRow> rows = Rows(panels);
            StringBuilder b = new StringBuilder();
            b.Append("qty,panels,length_mm,width_mm,thickness_mm,material,grain,length_axis,banding,banding_mm,holes,volume_mm3\r\n");
            foreach (CutRow row in rows)
            {
                CutPanel p = row.First; string names = string.Join("; ", row.Panels.Select(x => x.Name).ToArray());
                if (p.Problem != null) { b.Append(row.Panels.Count + "," + Q(names) + ",,,,,,,,,," + Q("not measured: " + p.Problem) + "\r\n"); continue; }
                b.Append(row.Panels.Count + "," + Q(names) + "," + F(p.L) + "," + F(p.W) + "," + F(p.T) + "," + Q(p.Rec.Material) + "," + Q(p.Rec.Recorded ? (p.Rec.Grain == "" ? "none" : p.Rec.Grain) : "") + "," + p.LAxis + "," +
                    Q(p.Band) + "," + F(p.BandMm) + "," + p.Holes.Count + "," + (double.IsNaN(p.Volume) ? "" : p.Volume.ToString("0.###", CultureInfo.InvariantCulture)) + "\r\n");
            }
            File.WriteAllText(path, b.ToString(), new UTF8Encoding(false));
            return "Cut list: " + rows.Count + " row" + (rows.Count == 1 ? "" : "s") + " for " + panels.Count + " panel" + (panels.Count == 1 ? "" : "s") + " of " + SwLib.Cab.DocName(doc) +
                " (qty, panels, length, width, thickness, material, grain, length axis, banding, banding mm, holes, volume).";
        }

        // Where a hole's opening is in the panel's frame: along L and W from the panel's corner, and below the face along T (mm).
        public static double[] InFrame(CutPanel p, double[] at)
        {
            double[] d = Sub(at, p.Corner); return new double[] { Dot(d, p.LDir), Dot(d, p.WDir), -Dot(d, p.N) };
        }

        // The holes the face DXF cannot carry (edge bores, holes from the other face, angled ones) as <panel>.holes.csv: where each
        // opens (model mm and in the panel's frame), its axis into the material, diameter, depth and the face it enters. Returns the
        // number of rows; writes no file when there is none.
        public static int HolesCsv(CutPanel p, string path)
        {
            List<CutHole> rest = p.Holes.Where(h => h.Kind != "face").ToList(); if (rest.Count == 0) return 0;
            StringBuilder b = new StringBuilder();
            b.Append("panel,entry,x_mm,y_mm,z_mm,axis_x,axis_y,axis_z,dia_mm,depth_mm,through,along_l_mm,along_w_mm,below_face_mm\r\n");
            foreach (CutHole h in rest)
            {
                double[] fr = InFrame(p, h.At); double[] outward = { -h.Dir[0], -h.Dir[1], -h.Dir[2] };
                string entry = h.Kind == "back" ? "back face" : h.Kind == "edge"
                    ? "edge " + (Math.Abs(Dot(outward, p.LDir)) > 0.999 ? (Dot(outward, p.LDir) > 0 ? "+L" : "-L") : Math.Abs(Dot(outward, p.WDir)) > 0.999 ? (Dot(outward, p.WDir) > 0 ? "+W" : "-W") : "angled") + " (model " + Signed(outward) + ")"
                    : "angled (model " + Signed(outward) + ")";
                b.Append(Q(p.Name) + "," + Q(entry) + "," + F(h.At[0]) + "," + F(h.At[1]) + "," + F(h.At[2]) + "," + F(h.Dir[0]) + "," + F(h.Dir[1]) + "," + F(h.Dir[2]) + "," + F(h.Dia) + "," + F(h.Depth) + "," +
                    (h.Through ? "yes" : "no") + "," + F(fr[0]) + "," + F(fr[1]) + "," + F(fr[2]) + "\r\n");
            }
            File.WriteAllText(path, b.ToString(), new UTF8Encoding(false));
            return rest.Count;
        }

        // The DXF layer of a hole that opens on the panel's face: DRILL_<diameter>_D<depth>, a through hole at the panel's thickness.
        public static string DrillLayer(CutPanel p, CutHole h) { return "DRILL_" + F(h.Dia) + "_D" + F(h.Through ? p.T : h.Depth); }
    }

    // A panel's face DXF (W4): every curve on CUT, each circle that is a hole opening on its DRILL_<d>_D<depth> layer. ASCII DXF, group
    // code and value on alternate lines; text entities (the licence watermark) are left as they are.
    static class PanelDxf
    {
        sealed class Ent { public string Type; public int Start, End, LayerAt = -1; public double X, Y, R; public bool HasX, HasY, HasR; }
        static int Code(List<string> l, int i) { int c; return int.TryParse(l[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out c) ? c : int.MinValue; }
        static readonly string[] Curves = { "LINE", "ARC", "CIRCLE", "LWPOLYLINE", "POLYLINE", "VERTEX", "SEQEND", "SPLINE", "ELLIPSE", "POINT" };

        static int[] Section(List<string> l, string name)
        {
            for (int i = 0; i + 3 < l.Count; i += 2)
                if (Code(l, i) == 0 && l[i + 1].Trim() == "SECTION" && Code(l, i + 2) == 2 && l[i + 3].Trim() == name)
                    for (int j = i + 4; j + 1 < l.Count; j += 2) if (Code(l, j) == 0 && l[j + 1].Trim() == "ENDSEC") return new int[] { i + 4, j };
            return new int[] { -1, -1 };
        }

        // Rewrites the layers of the DXF at path for panel p, whose face outline it is. d is the file as DxfInfo read it (extents
        // without text, drawing units). Returns the report lines; bad is set when an opening of the face has no circle at its place.
        public static string Layer(string path, CutPanel p, DxfInfo d, ref bool bad)
        {
            List<string> l = new List<string>(File.ReadAllLines(path, Encoding.Default)); if (l.Count % 2 == 1) l.Add("");
            int[] sec = Section(l, "ENTITIES"); if (sec[0] < 0) { bad = true; return "LAYERS NOT SET: the DXF has no ENTITIES section.\n"; }
            List<Ent> ents = new List<Ent>(); Ent cur = null;
            for (int i = sec[0]; i < sec[1]; i += 2)
            {
                int c = Code(l, i);
                if (c == 0) { if (cur != null) { cur.End = i; ents.Add(cur); } cur = new Ent(); cur.Type = l[i + 1].Trim(); cur.Start = i; continue; }
                if (cur == null) continue; double v;
                if (c == 8) cur.LayerAt = i + 1;
                else if ((c == 10 || c == 20 || c == 40) && cur.Type == "CIRCLE" && double.TryParse(l[i + 1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                { if (c == 10) { cur.X = v; cur.HasX = true; } else if (c == 20) { cur.Y = v; cur.HasY = true; } else { cur.R = v; cur.HasR = true; } }
            }
            if (cur != null) { cur.End = sec[1]; ents.Add(cur); }
            double k = d.Units == 1 ? 25.4 : 1.0; // drawing units to mm
            List<Ent> circles = ents.Where(e => e.Type == "CIRCLE" && e.HasX && e.HasY && e.HasR).ToList();
            List<CutHole> open = p.Holes.Where(h => h.Kind == "face").ToList();
            List<double[]> uv = open.Select(h => CutList.InFrame(p, h.At)).ToList();
            double dw = (d.MaxX - d.MinX) * k, dh = (d.MaxY - d.MinY) * k;

            // The file's axes against the panel's: eight ways (swapped or not, each axis mirrored or not); the one that puts most circles on openings.
            int[] bestMatch = null; int bestCount = -1, ways = 0;
            for (int m = 0; m < 8 && d.HasExtents; m++)
            {
                bool swap = (m & 1) != 0, fx = (m & 2) != 0, fy = (m & 4) != 0; double A = swap ? p.W : p.L, B = swap ? p.L : p.W;
                if (Math.Abs(A - dw) > 0.02 + A * 1e-4 || Math.Abs(B - dh) > 0.02 + B * 1e-4) continue;
                int[] match = new int[circles.Count]; bool[] used = new bool[open.Count]; int n = 0;
                for (int ci = 0; ci < circles.Count; ci++)
                {
                    match[ci] = -1; double cx = (circles[ci].X - d.MinX) * k, cy = (circles[ci].Y - d.MinY) * k, cr = circles[ci].R * k;
                    for (int hi = 0; hi < open.Count; hi++)
                    {
                        if (used[hi] || Math.Abs(open[hi].Dia / 2 - cr) > 0.01) continue;
                        double a = swap ? uv[hi][1] : uv[hi][0], b = swap ? uv[hi][0] : uv[hi][1]; double x = fx ? A - a : a, y = fy ? B - b : b;
                        if (Math.Abs(x - cx) > 0.02 || Math.Abs(y - cy) > 0.02) continue;
                        match[ci] = hi; used[hi] = true; n++; break;
                    }
                }
                if (n > bestCount) { bestCount = n; bestMatch = match; ways = 1; }
                else if (n == bestCount && bestMatch != null)
                {
                    bool sameLayers = true; for (int ci = 0; ci < circles.Count; ci++) { string x = bestMatch[ci] < 0 ? "" : CutList.DrillLayer(p, open[bestMatch[ci]]), y = match[ci] < 0 ? "" : CutList.DrillLayer(p, open[match[ci]]); if (x != y) sameLayers = false; }
                    if (!sameLayers) ways++;
                }
            }
            Dictionary<string, int> counts = new Dictionary<string, int>(); int cut = 0, stray = 0;
            for (int i = 0; i < ents.Count; i++)
            {
                Ent e = ents[i]; if (Array.IndexOf(Curves, e.Type) < 0 || e.LayerAt < 0) continue;
                string layer = "CUT"; int ci = circles.IndexOf(e);
                if (ci >= 0)
                {
                    if (bestMatch != null && bestMatch[ci] >= 0) layer = CutList.DrillLayer(p, open[bestMatch[ci]]);
                    else
                    {
                        // no opening at its place: by diameter, when every opening of that diameter has one depth
                        List<string> byDia = open.Where(h => Math.Abs(h.Dia / 2 - e.R * k) <= 0.01).Select(h => CutList.DrillLayer(p, h)).Distinct().ToList();
                        if (byDia.Count == 1 && bestMatch == null) layer = byDia[0]; else stray++;
                    }
                }
                l[e.LayerAt] = layer;
                if (layer == "CUT") cut++; else { int had; counts.TryGetValue(layer, out had); counts[layer] = had + 1; }
            }
            List<string> names = new List<string>(); names.Add("CUT"); names.AddRange(counts.Keys.OrderBy(x => x, StringComparer.Ordinal));
            AddLayers(l, names);
            File.WriteAllLines(path, l.ToArray(), Encoding.Default);

            StringBuilder sb = new StringBuilder();
            sb.Append("Layers: CUT " + cut + " entit" + (cut == 1 ? "y" : "ies") + " (the outline" + (stray > 0 ? " and " + stray + " circle(s) that are no hole of the panel" : "") + ")");
            foreach (string nme in names.Skip(1)) sb.Append("; " + nme + " " + counts[nme] + " circle" + (counts[nme] == 1 ? "" : "s"));
            sb.Append(".\n");
            int placed = bestMatch == null ? 0 : bestMatch.Count(x => x >= 0);
            if (open.Count == 0 && circles.Count == 0) sb.Append("Hole check: the face has no hole openings and the DXF no circles.\n");
            else if (bestMatch != null && placed == open.Count && placed == circles.Count)
                sb.Append("Hole check: " + placed + " of " + open.Count + " openings of the face are circles at their places, 1:1" + (ways > 1 ? " (the panel fits the file " + ways + " ways with different layers; the first was taken: check the depths)" : "") + ".\n");
            else
            {
                sb.Append("HOLE CHECK FAILED: the face has " + open.Count + " hole opening(s), the DXF " + circles.Count + " circle(s), and " + placed + " are at an opening's place" +
                    (bestMatch == null ? " (the file's extents " + CutList.F(dw) + " x " + CutList.F(dh) + " mm are not the panel's " + CutList.F(p.L) + " x " + CutList.F(p.W) + ")" : "") + ".\n");
                bad = true;
            }
            if (ways > 1) bad = true;
            return sb.ToString();
        }

        // Adds LAYER table records by copying the first one (as lib/FtSheet.cs does for the bend layers); entities name their layer either way.
        static void AddLayers(List<string> l, List<string> names)
        {
            int[] tab = Section(l, "TABLES"); if (tab[0] < 0) return;
            int t0 = -1;
            for (int i = tab[0]; i + 3 < tab[1]; i += 2) if (Code(l, i) == 0 && l[i + 1].Trim() == "TABLE" && Code(l, i + 2) == 2 && l[i + 3].Trim() == "LAYER") { t0 = i; break; }
            if (t0 < 0) return;
            int end = -1, first = -1; HashSet<string> have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = t0 + 4; i + 1 < tab[1]; i += 2)
            {
                if (Code(l, i) != 0) continue;
                string v = l[i + 1].Trim(); if (v == "ENDTAB") { end = i; break; }
                if (v == "LAYER") { if (first < 0) first = i; for (int j = i + 2; j + 1 < tab[1] && Code(l, j) != 0; j += 2) if (Code(l, j) == 2) have.Add(l[j + 1].Trim()); }
            }
            if (end < 0 || first < 0) return;
            int fe = first + 2; while (fe + 1 < l.Count && Code(l, fe) != 0) fe += 2;
            List<string> proto = l.GetRange(first, fe - first);
            long seed = 0; for (int i = 0; i + 1 < l.Count; i += 2) if (Code(l, i) == 5 || Code(l, i) == 105) { long h; if (long.TryParse(l[i + 1].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out h)) seed = Math.Max(seed, h); }
            List<string> add = new List<string>(); int added = 0;
            for (int n = 0; n < names.Count; n++)
            {
                if (have.Contains(names[n])) continue;
                List<string> rec = new List<string>(proto);
                for (int j = 0; j + 1 < rec.Count; j += 2)
                {
                    int c; int.TryParse(rec[j].Trim(), out c);
                    if (c == 2) rec[j + 1] = names[n]; else if (c == 62) rec[j + 1] = (n == 0 ? 7 : 1 + (n - 1) % 6).ToString(CultureInfo.InvariantCulture); else if (c == 6) rec[j + 1] = "CONTINUOUS";
                    else if (c == 5) rec[j + 1] = (++seed).ToString("X", CultureInfo.InvariantCulture); else if (c == 70) rec[j + 1] = "0";
                }
                add.AddRange(rec); added++;
            }
            if (added == 0) return;
            l.InsertRange(end, add);
            for (int j = t0 + 4; j + 1 < l.Count && Code(l, j) != 0; j += 2) if (Code(l, j) == 70) { int c; if (int.TryParse(l[j + 1].Trim(), out c)) l[j + 1] = (c + added).ToString(CultureInfo.InvariantCulture); break; }
            // $HANDSEED past the handles just used
            int[] head = Section(l, "HEADER");
            if (head[0] >= 0) for (int i = head[0]; i + 3 < head[1]; i += 2)
                if (Code(l, i) == 9 && l[i + 1].Trim() == "$HANDSEED") { long h; if (long.TryParse(l[i + 3].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out h) && h <= seed) l[i + 3] = (seed + 1).ToString("X", CultureInfo.InvariantCulture); break; }
        }
    }
}
