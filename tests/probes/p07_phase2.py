# Phase 2 probes (docs/DESIGN.md section 6): P14 sketch on a face with references to model edges, P21 cuts from face sketches and the
# end conditions 9 / 11, P23 leaving an edited sketch without keeping the edits, and the A2 primitives (arcs, tangent arc, polygon,
# offset, automatic definition). Scratch part p07_phase2.SLDPRT (new, never the user's).
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, MEMBERS, RESTORE_STEP

PART = WORK + r"\p07_phase2.SLDPRT"
if os.path.exists(PART) and not os.environ.get("P07_KEEP"):
    os.remove(PART)

M = MEMBERS + r'''
static double Vol() { double v = 0; object[] bs = ((IPartDoc)doc).GetBodies2(0, true) as object[]; if (bs != null) foreach (object b in bs) { double[] p = ((IBody2)b).GetMassProperties(1.0) as double[]; v += p[3] * 1e9; } return v; }
static IFace2 FaceN(int axis, double sign) { foreach (object bo in (object[])((IPartDoc)doc).GetBodies2(0, true)) foreach (object fo in (object[])((IBody2)bo).GetFaces()) { IFace2 f = (IFace2)fo; double[] n = f.Normal as double[]; if (n != null && n[axis] * sign > 0.99) return f; } return null; }
static double[] P(IVertex v) { return v.GetPoint() as double[]; }
static bool At(double[] p, double x, double y, double z) { return Math.Abs(p[0] * 1000 - x) < 1e-6 && Math.Abs(p[1] * 1000 - y) < 1e-6 && Math.Abs(p[2] * 1000 - z) < 1e-6; }
static string Cut(string what, bool sd, bool flip, bool dir, int t1, int t2, double d1) {
  double v0 = Vol(); IFeature f = doc.FeatureManager.FeatureCut4(sd, flip, dir, t1, t2, d1, d1, false, false, false, false, 0, 0, false, false, false, false, false, true, true, false, false, false, 0, 0, false, false) as IFeature;
  doc.ClearSelection2(true); if (f == null) return what + ": null";
  bool w; int code = f.GetErrorCode2(out w); return what + ": " + f.Name + " [" + f.GetTypeName2() + "] error " + code + " volume " + v0.ToString("0.###") + " -> " + Vol().ToString("0.###");
}
'''

BLOCK = r'''
SkSketch s = Sk.Begin("Top Plane", "Base");
SkRect r = s.CenterRect(0, 0, 60, 40); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "w"); s.Length(r.Left, "d"); s.For(Sk.Use.Boss).Close();
Ft.Extrude("Block", "Base", Ft.Blind(10));
'''

# P14: a sketch on the top face, dimensions and relations to model edges and a vertex, Convert Entities.
FACE = r'''
IFace2 top = FaceN(1, 1); if (top == null) Fail("no top face");
IEdge front = null, right = null; IVertex corner = null;
foreach (object eo in (object[])top.GetEdges()) {
  IEdge e = (IEdge)eo; double[] a = P((IVertex)e.GetStartVertex()), b = P((IVertex)e.GetEndVertex());
  if (Math.Abs(a[2] - 0.02) < 1e-9 && Math.Abs(b[2] - 0.02) < 1e-9) front = e;
  if (Math.Abs(a[0] - 0.03) < 1e-9 && Math.Abs(b[0] - 0.03) < 1e-9) right = e;
  if (At(a, -30, 10, 20)) corner = (IVertex)e.GetStartVertex(); if (At(b, -30, 10, 20)) corner = (IVertex)e.GetEndVertex();
}
print("front " + (front != null) + " right " + (right != null) + " corner " + (corner != null));
SkSketch s = Sk.Begin(top, "On top");
ISketchManager sm = doc.SketchManager;
double[] hc = s.FromModel(20, 10, 10); print("hole centre in sketch " + Ctx.N(hc[0]) + ", " + Ctx.N(hc[1]));
SkCircle c = s.Circle(hc[0], hc[1], 6);
sm.AddToDB = false;
doc.ClearSelection2(true); print("select centre " + c.Center.P.Select4(true, null) + ", right edge " + ((IEntity)right).Select4(true, null));
double[] at = s.ToModel(hc[0] + 8, hc[1] + 8); IDisplayDimension d1 = doc.AddDimension2(at[0] / 1000, at[1] / 1000, at[2] / 1000) as IDisplayDimension;
print("dim to right edge: " + (d1 == null ? "null" : d1.GetDimension2(0).FullName + " = " + Ctx.N(d1.GetDimension2(0).Value) + " driven " + d1.GetDimension2(0).DrivenState));
doc.ClearSelection2(true); print("select centre " + c.Center.P.Select4(true, null) + ", front edge " + ((IEntity)front).Select4(true, null));
at = s.ToModel(hc[0] - 8, hc[1] - 8); IDisplayDimension d2 = doc.AddDimension2(at[0] / 1000, at[1] / 1000, at[2] / 1000) as IDisplayDimension;
print("dim to front edge: " + (d2 == null ? "null" : d2.GetDimension2(0).FullName + " = " + Ctx.N(d2.GetDimension2(0).Value) + " driven " + d2.GetDimension2(0).DrivenState));
doc.ClearSelection2(true); sm.AddToDB = true;
s.Dia(c, "hole_d");
print("after dims: " + St(s.S));
double[] cp = s.FromModel(-30, 10, 20); SkPoint p = s.Point(cp[0] + 3, cp[1] + 2);
doc.ClearSelection2(true); print("select point " + p.P.Select4(true, null) + ", vertex " + ((IEntity)corner).Select4(true, null)); doc.SketchAddConstraints("sgCOINCIDENT"); doc.ClearSelection2(true);
print("point now (" + Ctx.N(p.P.X * 1000) + ", " + Ctx.N(p.P.Y * 1000) + ") want (" + Ctx.N(cp[0]) + ", " + Ctx.N(cp[1]) + "); " + St(s.S));
doc.ClearSelection2(true); print("select right edge " + ((IEntity)right).Select4(false, null)); print("SketchUseEdge3 " + sm.SketchUseEdge3(false, false)); doc.ClearSelection2(true);
print(Segs(s.S)); print(St(s.S));
object[] rels = s.S.RelationManager.GetRelations(0) as object[];
foreach (object o in rels) { ISketchRelation rr = (ISketchRelation)o; object[] ents = rr.GetEntities() as object[]; int[] et = rr.GetEntitiesType() as int[];
  string es = ""; if (ents != null) for (int i = 0; i < ents.Length; i++) es += " " + (ents[i] == null ? "null" : ents[i].GetType().Name) + "/" + (et != null && i < et.Length ? et[i].ToString() : "?") + (ents[i] is IEdge ? "(IEdge)" : "") + (ents[i] is IVertex ? "(IVertex)" : "") + (ents[i] is ISketchPoint ? "(pt)" : "") + (ents[i] is ISketchSegment ? "(seg)" : "");
  print("  rel " + rr.GetRelationType() + " dd " + (rr.GetDisplayDimension() != null) + ":" + es); }
foreach (int k in new int[] { 1, 2, 3, 4 }) { try { print("GetRelationsCount(" + k + ") = " + s.S.RelationManager.GetRelationsCount(k)); } catch (Exception e) { print("GetRelationsCount(" + k + "): " + e.GetType().Name); } }
s.Report();
s.Close();
'''

# P21: cuts from face sketches with and against the plane normal, and raw end conditions 9 (ThroughAllBoth) and 11 (UpToNext).
CUTS = r'''
IFace2 top = FaceN(1, 1);
SkSketch s = Sk.Begin(top, "Pocket sk"); double[] q = s.FromModel(-15, 10, -10); SkCircle c = s.Circle(q[0], q[1], 8);
s.DistH(s.Origin, c.Center, "x"); s.DistV(s.Origin, c.Center, "z"); s.Dia(c, "d"); s.For(Sk.Use.Cut).Close();
try { Ft.Cut("Pocket", "Pocket sk", Ft.Blind(4)); } catch (__ScriptFail e) { print("pocket: " + e.Message); }
IFace2 bot = FaceN(1, -1);
SkSketch b = Sk.Begin(bot, "Bottom sk"); double[] qb = b.FromModel(10, 0, 10); print("bottom sketch: " + b.Xf.AxesText() + "; (10,0,10) is sketch " + Ctx.N(qb[0]) + ", " + Ctx.N(qb[1]));
SkCircle cb = b.Circle(qb[0], qb[1], 5); b.DistH(b.Origin, cb.Center, "x"); b.DistV(b.Origin, cb.Center, "z"); b.Dia(cb, "d"); b.For(Sk.Use.Cut).Close();
try { Ft.Cut("Bottom blind", "Bottom sk", Ft.Blind(3)); } catch (__ScriptFail e) { print("bottom blind: " + e.Message); }
// raw: Top Plane sketch (the bottom face's plane), ThroughAllBoth = 9 single-ended, and UpToNext = 11 flipped up into the block
ISketch k1 = OpenOn("Top Plane"); doc.SketchManager.AddToDB = true; doc.SketchManager.CreateCircleByRadius(0.02, -0.012, 0, 0.002); doc.SketchManager.AddToDB = false; IFeature f1 = CloseSk(); f1.Name = "Raw nine";
doc.ClearSelection2(true); f1.Select2(false, 0); print(Cut("T1=9 sd", true, false, false, 9, 0, 0.01));
ISketch k2 = OpenOn("Top Plane"); doc.SketchManager.AddToDB = true; doc.SketchManager.CreateCircleByRadius(-0.02, 0.012, 0, 0.002); doc.SketchManager.AddToDB = false; IFeature f2 = CloseSk(); f2.Name = "Raw eleven";
doc.ClearSelection2(true); f2.Select2(false, 0); print(Cut("T1=11 dir", true, false, true, 11, 0, 0.01));
ISketch k3 = OpenOn("Top Plane"); doc.SketchManager.AddToDB = true; doc.SketchManager.CreateCircleByRadius(0.0, 0.015, 0, 0.002); doc.SketchManager.AddToDB = false; IFeature f3 = CloseSk(); f3.Name = "Raw eleven nodir";
doc.ClearSelection2(true); f3.Select2(false, 0); print(Cut("T1=11 no dir", true, false, false, 11, 0, 0.01));
'''

# P23: edit a consumed sketch, then leave it with swCommands_Edit_Exit_No_Save (1787).
DISCARD = r'''
IFeature bf = Sk.Feature(doc, "Base"); ISketch before = (ISketch)bf.GetSpecificFeature2(); print("before: " + St(before) + "; " + Segs(before));
doc.ClearSelection2(true); bf.Select2(false, 0); doc.EditSketch(); ISketch a = doc.SketchManager.ActiveSketch; print("editing " + (a == null ? "none" : ((IFeature)a).Name));
ISketchRelation hr = null; foreach (object o in (object[])a.RelationManager.GetRelations(0)) if (((ISketchRelation)o).GetRelationType() == 4) { hr = (ISketchRelation)o; break; }
print("delete a horizontal relation: " + a.RelationManager.DeleteRelation((SketchRelation)hr));
doc.SketchManager.AddToDB = true; doc.SketchManager.CreateLine(0.04, 0, 0, 0.05, 0.01, 0); doc.SketchManager.AddToDB = false;
print("edited: " + St(a) + "; " + Segs(a));
doc.ClearSelection2(true);
bool rc = app.RunCommand(1787, ""); ISketch still = doc.SketchManager.ActiveSketch;
print("RunCommand(1787) " + rc + ", open sketch now " + (still == null ? "none" : ((IFeature)still).Name));
ISketch after = (ISketch)Sk.Feature(doc, "Base").GetSpecificFeature2(); print("after: " + St(after) + "; " + Segs(after));
print("volume " + Vol().ToString("0.###"));
'''

# A2: arcs, tangent arc, polygon, offset; and the enum names automatic definition needs.
PRIMS = r'''
foreach (Type t in typeof(ISldWorks).Assembly.GetTypes()) if (t.IsEnum && (t.Name.IndexOf("Autodim", StringComparison.OrdinalIgnoreCase) >= 0 || t.Name.IndexOf("FullyDefine", StringComparison.OrdinalIgnoreCase) >= 0)) {
  List<string> v = new List<string>(); foreach (string n in Enum.GetNames(t)) v.Add(n + "=" + Convert.ToInt32(Enum.Parse(t, n))); print(t.Name + ": " + string.Join(", ", v.ToArray())); }
ISketch k = OpenOn("Front Plane"); ISketchManager sm = doc.SketchManager; sm.AddToDB = true; sm.AutoInference = false;
ISketchArc a1 = (ISketchArc)sm.CreateArc(0, 0.1, 0, 0.01, 0.1, 0, 0, 0.11, 0, 1);
print("arc ccw: start (" + Ctx.N(((ISketchPoint)a1.GetStartPoint2()).X * 1000) + "," + Ctx.N(((ISketchPoint)a1.GetStartPoint2()).Y * 1000) + ") end (" + Ctx.N(((ISketchPoint)a1.GetEndPoint2()).X * 1000) + "," + Ctx.N(((ISketchPoint)a1.GetEndPoint2()).Y * 1000) + ") dir " + a1.GetRotationDir() + " radius " + Ctx.N(a1.GetRadius() * 1000) + " length " + Ctx.N(((ISketchSegment)a1).GetLength() * 1000));
ISketchArc a2 = (ISketchArc)sm.CreateArc(0.03, 0.1, 0, 0.04, 0.1, 0, 0.03, 0.11, 0, -1);
print("arc cw: dir " + a2.GetRotationDir() + " length " + Ctx.N(((ISketchSegment)a2).GetLength() * 1000) + " start (" + Ctx.N(((ISketchPoint)a2.GetStartPoint2()).X * 1000) + "," + Ctx.N(((ISketchPoint)a2.GetStartPoint2()).Y * 1000) + ")");
print("after arcs: " + St(k));
ISketchLine ln = (ISketchLine)sm.CreateLine(0.05, 0.1, 0, 0.07, 0.1, 0);
ISketchSegment ta = sm.CreateTangentArc(0.07, 0.1, 0, 0.08, 0.11, 0, 1);
print("tangent arc " + (ta != null) + "; " + St(k) + "; " + Pts(k));
ISketchArc a3 = (ISketchArc)sm.Create3PointArc(0.1, 0.1, 0, 0.12, 0.1, 0, 0.11, 0.105, 0);
print("3-point arc: centre (" + Ctx.N(((ISketchPoint)a3.GetCenterPoint2()).X * 1000) + "," + Ctx.N(((ISketchPoint)a3.GetCenterPoint2()).Y * 1000) + ") dir " + a3.GetRotationDir() + "; " + St(k));
object po = sm.CreatePolygon(0, 0.15, 0, 0.01, 0.15, 0, 6, true); object[] pa = po as object[];
print("polygon: " + (pa == null ? "null " + (po == null ? "" : po.GetType().Name) : pa.Length + " objects")); if (pa != null) foreach (object o in pa) print("   " + (o == null ? "null" : (o is ISketchSegment ? "seg type " + ((ISketchSegment)o).GetType() + " c" + (((ISketchSegment)o).ConstructionGeometry ? 1 : 0) : o.GetType().Name)));
print("after polygon: " + St(k));
ISketchLine t1 = (ISketchLine)sm.CreateLine(0.05, 0.15, 0, 0.07, 0.15, 0), t2 = (ISketchLine)sm.CreateLine(0.07, 0.15, 0, 0.06, 0.165, 0), t3 = (ISketchLine)sm.CreateLine(0.06, 0.165, 0, 0.05, 0.15, 0);
int segsBefore = ((object[])k.GetSketchSegments()).Length;
doc.ClearSelection2(true); ((ISketchSegment)t1).Select4(false, null); bool off = sm.SketchOffset2(0.002, false, true, 0, 0, true); doc.ClearSelection2(true);
print("SketchOffset2 " + off + ", segments " + segsBefore + " -> " + ((object[])k.GetSketchSegments()).Length + "; " + St(k));
IDisplayDimension di = ((IFeature)k).GetFirstDisplayDimension() as IDisplayDimension;
while (di != null) { print("   dim " + di.GetDimension2(0).FullName + " = " + Ctx.N(di.GetDimension2(0).Value)); di = ((IFeature)k).GetNextDisplayDimension(di) as IDisplayDimension; }
sm.AddToDB = false; sm.AutoInference = true; IFeature fk = CloseSk(); fk.Name = "Prims";
// automatic definition of a lone line from the origin
ISketch k2 = OpenOn("Right Plane"); sm.AddToDB = true; sm.AutoInference = false; sm.CreateLine(0.01, 0.01, 0, 0.03, 0.02, 0); sm.AddToDB = false;
int r = sm.FullyDefineSketch(true, true, 1023, true, 1, null, 1, null, 1, 1);
print("FullyDefineSketch " + r + "; " + St(k2));
IDisplayDimension dj = ((IFeature)k2).GetFirstDisplayDimension() as IDisplayDimension; int nd = 0; while (dj != null) { nd++; print("   auto dim " + dj.GetDimension2(0).FullName + " = " + Ctx.N(dj.GetDimension2(0).Value)); dj = ((IFeature)k2).GetNextDisplayDimension(dj) as IDisplayDimension; }
sm.AutoInference = true; IFeature fk2 = CloseSk(); fk2.Name = "Auto"; print("auto sketch status " + ((ISketch)fk2.GetSpecificFeature2()).GetConstrainedStatus());
'''

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART}),
    ("sw_exec", {"code": BLOCK, "members": M, "timeout_s": 60}),
    ("sw_exec", {"code": FACE, "members": M, "timeout_s": 60}),
    ("sw_exec", {"code": CUTS, "members": M, "timeout_s": 60}),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": DISCARD, "members": M, "timeout_s": 60}),
    ("sw_exec", {"code": PRIMS, "members": M, "timeout_s": 60}),
    RESTORE_STEP,
    ("sw_inspect", {"sections": ["features"]}),
    ("sw_session", {"action": "save"}),
]
