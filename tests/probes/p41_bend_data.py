# P41 (docs/DESIGN.md section 6, Phase 5; N4): what can be read about each bend with the part flattened, and is the part folded again
# afterwards? It decides N4 (lib/FtSheet.cs: Sm.Bends, Sm.ReadFlat, Sm.BendsCsv) and the bend-line half of N3's layer match.
# Decides
#   - the Flat-Pattern's sub-features with the part flattened (Flat-Pattern unsuppressed): their order, types (UiBend? OneBend?),
#     definition interfaces, every IOneBendFeatureData property (angle, radius, direction, order), their parents (which flange or bend
#     each belongs to) and whether FlatPatternSketchSegments(2) gives each bend's line;
#   - the Bend-Lines sketch: IsBendLine and GetBendLineDirection (1 up, 2 down) per line, its ends in sketch and model coordinates and
#     their lengths, so a bend line is paired with its bend (FtSheet pairs them by order: this says whether that holds);
#   - the flat face (largest planar face parallel to the bend-line sketch): straight outer-loop edges, the distance from each bend
#     line to the farthest parallel outer edge on each side (the backgauge numbers), the hole as an inner loop, the flat box;
#   - suppressing the Flat-Pattern again in a finally: suppressed again, volume back, and IModelDoc2.GetSaveFlag before and after;
#   - IPartDoc.GetBendState / SetBendState (swSMBendState_e) as the other way to flatten, put back after;
#   - whether the same read works out of process (unload_host, the read, load_host).
# Signatures assumed, and why: typed calls only where lib/ or src/ already compile against them (SetSuppression2, IsSuppressed,
# GetParents, GetSketchSegments, ISketchSegment.IsBendLine and ISketchLine.GetBendLineDirection, both in
# docs/api-reference-sketch-params.txt); IOneBendFeatureData and IFlatPatternFeatureData are dumped by reflection over the interop
# interface and their candidate methods (FlatPatternSketchSegments, FlatPatternSketchSegments2, GetBendLines, ...) called late
# bound; GetBendState / SetBendState through typeof(IPartDoc) so a missing member prints instead of failing the compile.
# Scratch part <work_dir>\probes\p41_part.SLDPRT; closed at the end discarding changes.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402
from p39_sheet_metal import SM_MEMBERS, SM_SKETCH  # noqa: E402
from p40_flat_dxf import P40_MEMBERS  # noqa: E402

PART = WORK + r"\p41_part.SLDPRT"

DOCS = ("sw_api_docs", {"query": "IOneBendFeatureData.*;IFlatPatternFeatureData.*;IPartDoc.*Bend*;enum:swSMBendState_e;enum:*BendDirection*;"
                        "ISketchLine.GetBendLineDirection;ISketchSegment.IsBendLine;FlatPatternSketchSegments", "max_lines": 200})

P41_MEMBERS = r'''
static string V3(double[] v) { return "(" + N(v[0]) + ", " + N(v[1]) + ", " + N(v[2]) + ")"; }
static object PartCall(string m, params object[] a)
{
  System.Reflection.MethodInfo mi = typeof(IPartDoc).GetMethod(m); if (mi == null) return "threw: IPartDoc has no " + m;
  try { return mi.Invoke((IPartDoc)doc, a); } catch (Exception x) { return "threw " + Msg(x); }
}
static string Segs41(object r)
{
  Array a = r as Array; if (a == null) return "";
  List<string> l = new List<string>();
  foreach (object o in a)
  {
    ISketchLine sl = o as ISketchLine; if (sl == null) { l.Add(Show(o)); continue; }
    ISketchPoint p = (ISketchPoint)sl.GetStartPoint2(), q = (ISketchPoint)sl.GetEndPoint2();
    l.Add("line (" + N(p.X * 1000) + ", " + N(p.Y * 1000) + ")-(" + N(q.X * 1000) + ", " + N(q.Y * 1000) + ")");
  }
  return " {" + string.Join("; ", l.ToArray()) + "}";
}
// Flattens (unsuppresses the Flat-Pattern), reads everything N4 needs, and folds again in the finally.
static string Read41(string tag)
{
  StringBuilder b = new StringBuilder();
  IFeature fp = AllOf("FlatPattern").FirstOrDefault(); if (fp == null) return tag + " no FlatPattern feature; types: " + Types();
  bool was = fp.IsSuppressed(), dirty0 = doc.GetSaveFlag(); double v0 = Vol();
  b.Append(tag + " before: '" + fp.Name + "' suppressed " + was + ", GetSaveFlag " + dirty0 + ", volume " + v0 + ", GetBendState " + Show(PartCall("GetBendState")) + "\n");
  try
  {
    if (was) { b.Append(tag + " unsuppress: SetSuppression2(1, 1, null) -> " + fp.SetSuppression2(1, 1, null) + "\n"); doc.EditRebuild3(); }
    b.Append(tag + " flattened: suppressed " + fp.IsSuppressed() + ", GetBendState " + Show(PartCall("GetBendState")) + ", " + Box() + "\n");
    object fd = fp.GetDefinition();
    foreach (string i in Ifaces(fd)) b.Append(tag + " " + Dump(fd, i) + "\n");
    foreach (string m in new string[] { "GetBendLines", "GetBendLineCount", "GetFixedFace", "GetFlatPatternSketchSegments" }) b.Append(tag + " flat-pattern data " + m + "() -> " + Show(Late(fd, m)) + "\n");
    int order = 0;
    for (IFeature s = fp.GetFirstSubFeature() as IFeature; s != null; s = s.GetNextSubFeature() as IFeature)
    {
      object sd = null; try { sd = s.GetDefinition(); } catch { }
      List<string> ifs = Ifaces(sd); object[] ps = null; try { ps = s.GetParents() as object[]; } catch { }
      string parents = ps == null ? "none" : string.Join(", ", ps.Select(q => { IFeature pf = q as IFeature; return pf == null ? "?" : "'" + pf.Name + "' [" + pf.GetTypeName2() + "]"; }).ToArray());
      b.Append(tag + " sub " + (++order) + " '" + s.Name + "' [" + s.GetTypeName2() + "] suppressed " + s.IsSuppressed() + ": definition " + string.Join("/", ifs.ToArray()) + "; parents " + parents + "; dims " + DimsOf(s) + "\n");
      foreach (string i in ifs) if (i.EndsWith("FeatureData")) b.Append(tag + "   " + Dump(sd, i) + "\n");
      if (ifs.Contains("IOneBendFeatureData"))
        foreach (string m in new string[] { "FlatPatternSketchSegments", "FlatPatternSketchSegments2", "GetFlatPatternSketchSegments", "GetFlatPatternSketchSegmentCount", "GetBendLines" })
        {
          object r = GetP(sd, m); if (Threw(r)) r = Late(sd, m);
          b.Append(tag + "   " + m + " -> " + Show(r) + Segs41(r) + "\n");
        }
    }
    IFeature blf = BendLinesOf(fp); ISketch bl = blf == null ? null : blf.GetSpecificFeature2() as ISketch;
    List<double[]> lines = new List<double[]>(); SkXf xf = null;
    if (bl == null) b.Append(tag + " no bend-line sketch under '" + fp.Name + "': " + Subs(fp) + "\n");
    else
    {
      xf = new SkXf(bl);
      b.Append(tag + " bend-line sketch '" + blf.Name + "' suppressed " + blf.IsSuppressed() + ", normal " + V3(xf.Axis(2)) + ", x axis " + V3(xf.Axis(0)) + ", y axis " + V3(xf.Axis(1)) + "\n");
      foreach (object o in (object[])bl.GetSketchSegments())
      {
        ISketchSegment g = (ISketchSegment)o; bool isBend = false; try { isBend = g.IsBendLine(); } catch { }
        if (g.GetType() != 0) { b.Append(tag + "   segment type " + g.GetType() + ", IsBendLine " + isBend + "\n"); continue; }
        ISketchLine l = (ISketchLine)g; ISketchPoint p = (ISketchPoint)l.GetStartPoint2(), q = (ISketchPoint)l.GetEndPoint2();
        double[] a = { p.X * 1000, p.Y * 1000, q.X * 1000, q.Y * 1000 }; double len = Math.Sqrt((a[2] - a[0]) * (a[2] - a[0]) + (a[3] - a[1]) * (a[3] - a[1]));
        int dir = -9; try { dir = l.GetBendLineDirection(); } catch { }
        b.Append(tag + "   line: IsBendLine " + isBend + ", GetBendLineDirection " + dir + " (1 up, 2 down), construction " + g.ConstructionGeometry + ", sketch (" + N(a[0]) + ", " + N(a[1]) + ")-(" + N(a[2]) + ", " + N(a[3]) +
          "), model " + V3(xf.ToModel(a[0], a[1])) + "-" + V3(xf.ToModel(a[2], a[3])) + ", length " + N(len) + "\n");
        if (isBend) lines.Add(a);
      }
    }
    if (xf != null)
    {
      double[] n = xf.Axis(2); IFace2 flat = null; double best = 0;
      foreach (IFace2 f in Pick.AllFaces())
      {
        ISurface su = f.GetSurface() as ISurface; if (su == null || !su.IsPlane()) continue;
        double[] fn = f.Normal as double[]; if (fn == null || Math.Abs(fn[0] * n[0] + fn[1] * n[1] + fn[2] * n[2]) < 1 - 1e-9) continue;
        double ar = f.GetArea(); if (ar > best) { best = ar; flat = f; }
      }
      b.Append(tag + " flat face: " + (flat == null ? "none parallel to the bend-line sketch" : Pick.Describe(flat)) + "\n");
      if (flat != null)
      {
        List<double[]> outer = new List<double[]>(); int holes = 0;
        foreach (object lo in (object[])flat.GetLoops())
        {
          ILoop2 loop = (ILoop2)lo; object[] es = loop.GetEdges() as object[]; if (es == null) continue;
          if (!loop.IsOuter())
          {
            holes++; ICurve c0 = ((IEdge)es[0]).GetCurve() as ICurve; string what = es.Length + " edges";
            if (c0 != null && c0.IsCircle()) { double[] cp = c0.CircleParams as double[]; double[] cc = xf.FromModel(cp[0] * 1000, cp[1] * 1000, cp[2] * 1000); what = "circle d " + N(cp[6] * 2000) + " at sketch (" + N(cc[0]) + ", " + N(cc[1]) + ")"; }
            b.Append(tag + "   inner loop: " + what + "\n"); continue;
          }
          foreach (object eo in es)
          {
            IEdge e = (IEdge)eo; ICurve cv = e.GetCurve() as ICurve; if (cv == null || !cv.IsLine()) continue;
            double[] s0 = ((IVertex)e.GetStartVertex()).GetPoint() as double[], s1 = ((IVertex)e.GetEndVertex()).GetPoint() as double[];
            double[] a0 = xf.FromModel(s0[0] * 1000, s0[1] * 1000, s0[2] * 1000), a1 = xf.FromModel(s1[0] * 1000, s1[1] * 1000, s1[2] * 1000);
            outer.Add(new double[] { a0[0], a0[1], a1[0], a1[1] });
          }
        }
        b.Append(tag + " outer loop: " + outer.Count + " straight edges; " + holes + " inner loops\n");
        for (int j = 0; j < lines.Count; j++)
        {
          double[] q4 = lines[j]; double ux = q4[2] - q4[0], uy = q4[3] - q4[1], ul = Math.Sqrt(ux * ux + uy * uy); ux /= ul; uy /= ul;
          double nx = -uy, ny = ux, lo2 = 0, hi = 0;
          foreach (double[] e4 in outer)
          {
            double wx = e4[2] - e4[0], wy = e4[3] - e4[1], wl = Math.Sqrt(wx * wx + wy * wy); if (wl < 1e-9 || Math.Abs(ux * wy - uy * wx) / wl > 1e-6) continue;
            double sd = (e4[0] - q4[0]) * nx + (e4[1] - q4[1]) * ny; lo2 = Math.Min(lo2, sd); hi = Math.Max(hi, sd);
          }
          b.Append(tag + " bend line " + (j + 1) + ": length " + N(ul) + " mm, to the parallel outer edges " + N(-lo2) + " and " + N(hi) + " mm (sum " + N(hi - lo2) + ")\n");
        }
      }
      double[] ax = xf.Axis(0), ay = xf.Axis(1); double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
      foreach (double[] dv in new double[][] { ax, ay, Neg(ax), Neg(ay) })
      {
        double[] p3 = Ext(dv[0], dv[1], dv[2]); double[] sp = xf.FromModel(p3[0], p3[1], p3[2]);
        x0 = Math.Min(x0, sp[0]); x1 = Math.Max(x1, sp[0]); y0 = Math.Min(y0, sp[1]); y1 = Math.Max(y1, sp[1]);
      }
      b.Append(tag + " flat box (sketch frame) " + N(x0) + ", " + N(y0) + " .. " + N(x1) + ", " + N(y1) + " = " + N(x1 - x0) + " x " + N(y1 - y0) + " mm\n");
    }
  }
  finally
  {
    if (was) { fp.SetSuppression2(0, 1, null); doc.EditRebuild3(); }
    b.Append(tag + " after: '" + fp.Name + "' suppressed " + fp.IsSuppressed() + " (was " + was + "), GetSaveFlag " + doc.GetSaveFlag() + " (was " + dirty0 + "), volume " + Vol() + " (was " + v0 + "), GetBendState " + Show(PartCall("GetBendState")) + "\n");
  }
  return b.ToString();
}
// IPartDoc.SetBendState(flattened) and back to the state it read.
static string BendStateTrial(string tag)
{
  StringBuilder b = new StringBuilder(); IFeature fp = AllOf("FlatPattern").FirstOrDefault();
  int flat = EnumVal("swSMBendState_e", "swSMBendStateFlattened"); object s0 = PartCall("GetBendState");
  b.Append(tag + " " + EnumList("swSMBendState_e") + "; GetBendState " + Show(s0) + ", flat suppressed " + (fp == null ? "?" : fp.IsSuppressed().ToString()) + "\n");
  if (flat == int.MinValue || Bad(s0)) return b.ToString() + tag + " skipped: no swSMBendStateFlattened or no GetBendState\n";
  try
  {
    object r = PartCall("SetBendState", flat); doc.EditRebuild3();
    b.Append(tag + " SetBendState(" + flat + " flattened) -> " + Show(r) + "; GetBendState " + Show(PartCall("GetBendState")) + ", flat suppressed " + (fp == null ? "?" : fp.IsSuppressed().ToString()) + ", " + Box() + "\n");
  }
  finally
  {
    object r2 = PartCall("SetBendState", s0); doc.EditRebuild3();
    b.Append(tag + " SetBendState(" + Show(s0) + ", as read) -> " + Show(r2) + "; GetBendState " + Show(PartCall("GetBendState")) + ", flat suppressed " + (fp == null ? "?" : fp.IsSuppressed().ToString()) + ", " + Box() + "\n");
  }
  return b.ToString();
}
'''

# Three bends: a 50 mm flange up at x = +100, a 40 mm flange down at x = -100, a 30 degree sketched bend along x = -60; a 20 mm hole.
BUILD = r'''
Par.Set("sm_t", 6.35, note: "P41 thickness"); Par.Expr("sm_r", "\"sm_t\"", note: "P41 radius"); Par.Expr("sm_k", "0.44", note: "P41 K");
SkSketch s = Sk.Begin("Top Plane", "Plate profile");
SkRect r = s.CenterRect(0, 0, 200, 120); s.Coincident(r.Center, s.Origin); s.Length(r.Bottom, "plate_w", 200); s.Length(r.Left, "plate_d", 120); s.Close();
Ft.BaseFlange("Plate", "Plate profile");
SkSketch h = Sk.Begin(Pick.FaceAt(0, SheetY(1), 30), "Hole sketch").For(Sk.Use.Cut);
SkCircle c = h.Circle(0, 0, 20); h.Coincident(c.Center, h.Origin); h.Dia(c, "hole_d", 20); h.Close();
Ft.Cut("Hole", "Hole sketch", Ft.ThroughAllBoth());
Par.Set("up_h", 50, note: "P41 flange up, from the outer virtual sharp"); Par.Set("down_h", 40, note: "P41 flange down, from the outer virtual sharp");
Ft.EdgeFlange("Flange up", Pick.EdgeAt(100, SheetY(1), 0), "up_h");
Ft.EdgeFlange("Flange down", Pick.EdgeAt(-100, SheetY(-1), 0), "down_h");
double yT = SheetY(1);   // the line runs edge to edge (t19a); p39's BendLine stops 10 mm short and CreateFeature returned null (P41 run 1)
SkSketch b = Sk.Begin(Pick.FaceAt(0, yT, 30), "Bend line");
double[] a1 = b.FromModel(-60, yT, -60), a2 = b.FromModel(-60, yT, 60);
SkLine l = b.Line(a1[0], a1[1], a2[0], a2[1]);
b.Coincident(l.Start, b.Ref(Pick.EdgeAt(-60, yT, -60))); b.Coincident(l.End, b.Ref(Pick.EdgeAt(-60, yT, 60)));
if (l.IsVertical) { b.Vertical(l); b.DistH(b.Origin, l.Start, "bend_x"); } else { b.Horizontal(l); b.DistV(b.Origin, l.Start, "bend_x"); }
b.Close();
Ft.SketchedBend("Bend 30", Pick.FaceAt(0, SheetY(1), 30), "Bend line", 30, fixedFace: new double[] { 0, SheetY(1), 30 });
print("P41 built: " + Box());
print("P41 tree:\n" + Tree());
'''

MEMBERS = SM_MEMBERS + P40_MEMBERS + P41_MEMBERS


def read(tag):
    code = 'try { print(Read41("%s")); } catch (Exception x) { print("%s threw " + Msg(x)); }' % (tag, tag)
    return ("sw_exec", {"code": code, "members": MEMBERS, "render": False, "rebuild": False})


STEPS = [
    DOCS,
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("sw_exec", {"code": BUILD, "members": MEMBERS + SM_SKETCH, "render": False}), ("expect", "P41 built"),
    ("sw_session", {"action": "save"}),
    read("P41 in-process"), ("expect_re", r"P41 in-process after: '[^']*' suppressed True \(was True\)"),
    ("sw_exec", {"code": 'try { print(BendStateTrial("P41 bend state")); } catch (Exception x) { print("P41 bend state threw " + Msg(x)); }',
                 "members": MEMBERS, "render": False, "rebuild": False}),
    ("sw_session", {"action": "save"}),
    ("note", "P41: the same read out of process (the host unloaded), then the host loaded again."),
    ("sw_session", {"action": "unload_host"}),
    read("P41 out of process"),
    ("sw_session", {"action": "load_host"}),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    RESTORE_STEP,
]
