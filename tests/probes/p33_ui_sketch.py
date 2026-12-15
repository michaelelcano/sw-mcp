# P33 (docs/DESIGN.md section 6, Phase 3; D8, A9): a sketch drawn the way the SOLIDWORKS UI draws it, read back.
# Decides
#   - which relations SOLIDWORKS adds while drawing in UI mode (AddToDB off, AutoInference on, part zoomed to fit) on t18's outline:
#     horizontal / vertical, coincident to model edges (external relations, GetRelations(3)), and whether the 1.2 mm gap or the ends
#     0.8 mm below the top edge get snapped. D8 marks relation types 4, 5, 9, 25 and 26 "(inferred while drawing?)"; t18 and T5
#     plant their sketch with AddToDB on so the gap and the tilt stay exact: if UI mode keeps them too, the fixture may switch to it;
#   - ISketch.GetReferenceEntity(ref type) for a sketch on a plane (type 4) and on a face (type 2), and for the face sketch after a
#     later cut removes that face from the final body (the face as it was at the sketch's place in the tree, or null: when null,
#     D8's (a) falls back to IFeature.GetParents and the sketch transform); D8 (a) reads the face sketch before and after the cut;
#   - IFeature.GetChildren on an unused sketch (null or empty: D8 "not used" and Rough.Keep's M6 check);
#   - what ISketchSpline.GetPoints2 returns (fit points or control points) and what the ellipse getters return, which D8 (f) and
#     Trace read, and how D8 reads a spline and an ellipse;
#   - IModelDoc2.ClosestDistance between a sketch line and a model edge: a 3D distance, not D8's distance seen along the normal.
# sw_inspect sketch detail adopt runs on the UI outline, the face sketch, 'P33 vertex sketch' (a line coincident with a model vertex:
# D8 (d)'s external entity) and the curves sketch, to compare D8's reading with what the probe printed.
# Scratch part <work_dir>\probes\p33_part.SLDPRT (tests/host.py), new, never the user's; closed at the end discarding changes.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, MEMBERS, RECORD_STEP, RESTORE_STEP
from t18_rough import BUILD  # the bracket: L profile, Bracket, Bend fillet, End chamfer

PART = WORK + r"\p33_part.SLDPRT"

# t18's outline drawn in UI mode: consecutive lines, a tangent arc, the last line stopping 1.2 mm short of the first point.
UI_DRAW = r'''
doc.ViewZoomtofit2();
ISketchManager sm = doc.SketchManager; print("mode before: AddToDB " + sm.AddToDB + ", AutoInference " + sm.AutoInference);
ISketch sk = OpenOn("Front Plane");
sm.AddToDB = false; sm.AutoInference = true;
double k = 0.001, yb = 1.2 + 38 * Math.Tan(deg(2.5));
sm.CreateLine(2 * k, 39.2 * k, 0, 2 * k, 1.2 * k, 0);
sm.CreateLine(2 * k, 1.2 * k, 0, 40 * k, yb * k, 0);
sm.CreateLine(40 * k, yb * k, 0, 40 * k, 8 * k, 0);
sm.CreateLine(40 * k, 8 * k, 0, 20 * k, 18 * k, 0);
ISketchSegment ta = sm.CreateTangentArc(20 * k, 18 * k, 0, 10 * k, 30 * k, 0, 1) as ISketchSegment;
print("tangent arc: " + (ta == null ? "null" : "made"));
sm.CreateLine(10 * k, 30 * k, 0, 3.2 * k, 39.2 * k, 0);
print(Pts(sk)); print(Segs(sk)); print(St(sk));
object[] ext = sk.RelationManager.GetRelations(3) as object[];
print("external relations (GetRelations(3)): " + (ext == null ? 0 : ext.Length));
if (ext != null) foreach (object o in ext) { ISketchRelation r = (ISketchRelation)o; int[] et = r.GetEntitiesType() as int[]; print("  type " + r.GetRelationType() + " " + SkRead.RelName(r.GetRelationType()) + " entities " + (et == null ? "?" : string.Join("/", et.Select(x => x.ToString()).ToArray()))); }
sm.AddToDB = false; sm.AutoInference = true;
IFeature f = CloseSk(); f.Name = "P33 UI outline";
ISketch s2 = (ISketch)f.GetSpecificFeature2();
int[] oc = SkRough.Contours(s2);
print("graph contours: " + oc[0] + " open, " + oc[1] + " closed; status " + SkRead.StatusName(s2.GetConstrainedStatus()));
// the first point and the last end: did the UI close the gap or move the ends onto the top edge? GetSketchSegments lists arcs
// before lines (P33, p01), the lines in drawing order: take the first and the last line
ISketchLine[] lines = ((object[])s2.GetSketchSegments()).OfType<ISketchLine>().ToArray();
ISketchLine first = lines.Length > 0 ? lines[0] : null, last = lines.Length > 0 ? lines[lines.Length - 1] : null;
if (first != null && last != null)
{
  ISketchPoint a = (ISketchPoint)first.GetStartPoint2(), b = (ISketchPoint)last.GetEndPoint2();
  print("first start " + SkRead.PtId(a) + " (" + Ctx.N(a.X * 1000) + ", " + Ctx.N(a.Y * 1000) + "), last end " + SkRead.PtId(b) + " (" + Ctx.N(b.X * 1000) + ", " + Ctx.N(b.Y * 1000) + "), gap " + Ctx.N(Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) * 1000) + " mm");
}
else print("no line in the sketch: " + Segs(s2));
'''

# GetReferenceEntity, GetChildren and GetParents on the plane sketch.
REFS = r'''
foreach (string n in new string[] { "P33 UI outline", "L profile" })
{
  IFeature f = Feat(n); if (f == null) { print(n + ": not found"); continue; }
  ISketch s = (ISketch)f.GetSpecificFeature2();
  int t = -1; object e = null; try { e = s.GetReferenceEntity(ref t); } catch (Exception x) { print(n + ": GetReferenceEntity threw " + x.Message); }
  string what = e == null ? "null" : e is IRefPlane ? "IRefPlane" : e is IFace2 ? "IFace2" : e is IFeature ? "IFeature '" + ((IFeature)e).Name + "' " + ((IFeature)e).GetTypeName2() : e.GetType().Name;
  object[] ch = f.GetChildren() as object[], par = f.GetParents() as object[];
  print(n + ": GetReferenceEntity type " + t + ", " + what + "; GetChildren " + (ch == null ? "null" : ch.Length + " (" + string.Join(", ", ch.Select(c => ((IFeature)c).Name).ToArray()) + ")") +
    "; GetParents " + (par == null ? "null" : string.Join(", ", par.Select(c => ((IFeature)c).Name + " [" + ((IFeature)c).GetTypeName2() + "]").ToArray())));
}
'''

# A sketch on the chamfered end face (x = 60): a 2 mm circle at the face's middle, drawn raw (D8 reads it; nothing builds from it).
FACE_SKETCH = r'''
IFace2 end = Pick.FaceAt(60, 2, 0);
doc.ClearSelection2(true); if (!((IEntity)end).Select4(false, null)) Fail("end face not selected");
doc.SketchManager.InsertSketch(true); ISketch sk = doc.SketchManager.ActiveSketch; if (sk == null) Fail("no sketch on the end face");
SkXf xf = new SkXf(sk); double[] c = xf.FromModel(60, 2, 0);
doc.SketchManager.AddToDB = true; doc.SketchManager.AutoInference = false;
doc.SketchManager.CreateCircleByRadius(c[0] / 1000, c[1] / 1000, 0, 0.001);
doc.SketchManager.AddToDB = false; doc.SketchManager.AutoInference = true;
IFeature f = CloseSk(); f.Name = "P33 face sketch";
ISketch s = (ISketch)f.GetSpecificFeature2(); int t = -1; object e = s.GetReferenceEntity(ref t);
print("P33 face sketch: centre sketch (" + Ctx.N(c[0]) + ", " + Ctx.N(c[1]) + "), off plane " + Ctx.N(c[2]) + "; GetReferenceEntity type " + t + ", " + (e == null ? "null" : e is IFace2 ? "IFace2" : e.GetType().Name));
'''

# A cut through the end of the base leg (x 55..65): the end face the face sketch sits on is gone from the final body.
# A second sketch on the same end face, read before the cut: a 10 mm line along the face's top edge from its corner vertex
# (60, 3.5, 24.5) (the 0.5 mm chamfer trims the face to y 0.5..3.5, z -24.5..24.5), its start made coincident with that vertex by
# selection (P14: type 9 with an external point). Prints the external point's X, Y, Z: sketch coordinates would read -24.5, 3.5, 0.
EXTERNAL = r'''
IFace2 end = Pick.FaceAt(60, 2, 0);
doc.ClearSelection2(true); if (!((IEntity)end).Select4(false, null)) Fail("end face not selected");
doc.SketchManager.InsertSketch(true); ISketch sk = doc.SketchManager.ActiveSketch; if (sk == null) Fail("no sketch on the end face");
SkXf xf = new SkXf(sk); double[] v = xf.FromModel(60, 3.5, 24.5);
doc.SketchManager.AddToDB = true; doc.SketchManager.AutoInference = false;
ISketchLine ln = doc.SketchManager.CreateLine(v[0] / 1000, v[1] / 1000, 0, (v[0] + 10) / 1000, v[1] / 1000, 0) as ISketchLine;
doc.SketchManager.AddToDB = false; doc.SketchManager.AutoInference = true;
if (ln == null) Fail("no line made on the end face");
doc.ClearSelection2(true);
if (!((ISketchPoint)ln.GetStartPoint2()).Select4(false, null) || !((IEntity)Pick.Vertex(60, 3.5, 24.5)).Select4(true, null)) Fail("the line's start or the corner vertex was not selected");
doc.SketchAddConstraints("sgCOINCIDENT"); doc.ClearSelection2(true);
object[] ext = sk.RelationManager.GetRelations(3) as object[];
print("external relations (GetRelations(3)): " + (ext == null ? 0 : ext.Length) + "; the corner is sketch (" + Ctx.N(v[0]) + ", " + Ctx.N(v[1]) + "), model (60, 3.5, 24.5)");
if (ext != null) foreach (object ro in ext)
{
  ISketchRelation rel = (ISketchRelation)ro; object[] es = rel.GetEntities() as object[];
  if (es != null) foreach (object eo in es) { ISketchPoint q = eo as ISketchPoint; print("  type " + rel.GetRelationType() + ": " + (q == null ? eo.GetType().Name : SkRead.PtId(q) + " X, Y, Z " + Ctx.N(q.X * 1000) + ", " + Ctx.N(q.Y * 1000) + ", " + Ctx.N(q.Z * 1000))); }
}
IFeature f = CloseSk(); f.Name = "P33 vertex sketch";
object[] par = f.GetParents() as object[];
print("P33 vertex sketch: GetParents " + (par == null ? "null" : string.Join(", ", par.Select(c => ((IFeature)c).Name + " [" + ((IFeature)c).GetTypeName2() + "]").ToArray())));
'''

CUT = r'''
SkSketch q = Sk.Begin("Front Plane", "P33 cut profile").For(Sk.Use.Cut);
SkRect b = q.CornerRect(55, -1, 65, 5);
q.Length(b.Bottom, "p33_cut_len"); q.Length(b.Left, "p33_cut_h"); q.DistH(q.Origin, b.BL, "p33_cut_x"); q.DistV(q.Origin, b.BL, "p33_cut_y");
q.Close();
Ft.Cut("P33 end cut", "P33 cut profile", Ft.MidPlane(60));
'''

REFS_AFTER = r'''
IFeature f = Feat("P33 face sketch"); ISketch s = (ISketch)f.GetSpecificFeature2();
int t = -1; object e = null; try { e = s.GetReferenceEntity(ref t); } catch (Exception x) { print("GetReferenceEntity threw " + x.Message); }
object[] par = f.GetParents() as object[];
int code = 0; bool warn = false; try { code = f.GetErrorCode2(out warn); } catch { }
print("P33 face sketch after the cut: GetReferenceEntity type " + t + ", " + (e == null ? "null" : e is IFace2 ? "IFace2" : e.GetType().Name) + "; GetParents " +
  (par == null ? "null" : string.Join(", ", par.Select(c => ((IFeature)c).Name + " [" + ((IFeature)c).GetTypeName2() + "]").ToArray())) + "; error code " + code + (warn ? " (warning)" : ""));
try { SkXf xf = new SkXf(s); print("  its transform still reads: sketch x = model " + SkXf.AxisName(xf.Axis(0)) + ", normal " + SkXf.AxisName(xf.Axis(2))); } catch (Exception x) { print("  transform: " + x.Message); }
'''

# A spline through four points and an ellipse, off to the side of the bracket.
CURVES = r'''
ISketchManager sm = doc.SketchManager; ISketch sk = OpenOn("Front Plane");
sm.AddToDB = true; sm.AutoInference = false; double k = 0.001;
double[] sp = { 70 * k, 0, 0, 80 * k, 10 * k, 0, 90 * k, 5 * k, 0, 100 * k, 15 * k, 0 };
ISketchSegment spl = sm.CreateSpline2(sp, true) as ISketchSegment;
ISketchSegment ell = sm.CreateEllipse(85 * k, 30 * k, 0, 95 * k, 30 * k, 0, 85 * k, 35 * k, 0) as ISketchSegment;
sm.AddToDB = false; sm.AutoInference = true;
print("spline " + (spl == null ? "null" : "made") + ", ellipse " + (ell == null ? "null" : "made"));
if (spl != null)
  foreach (string m in new string[] { "GetPoints2", "GetPointCount", "GetFitPointCount" })
  {
    try { object v = ((object)spl).GetType().InvokeMember(m, System.Reflection.BindingFlags.InvokeMethod, null, spl, null); double[] d = v as double[]; object[] o = v as object[];
      print("  spline " + m + ": " + (v == null ? "null" : d != null ? d.Length + " doubles: " + string.Join(", ", d.Select(x => Ctx.N(x * 1000)).ToArray()) : o != null ? o.Length + " objects: " + string.Join(" ", o.Select(q => q is ISketchPoint ? SkRead.PtId((ISketchPoint)q) + " (" + Ctx.N(((ISketchPoint)q).X * 1000) + ", " + Ctx.N(((ISketchPoint)q).Y * 1000) + ")" : "?").ToArray()) : v.ToString())); }
    catch (Exception x) { print("  spline " + m + ": " + (x.InnerException != null ? x.InnerException.Message : x.Message)); }
  }
ISketchEllipse se = ell as ISketchEllipse;
if (se != null)
{
  foreach (string m in new string[] { "GetCenterPoint2", "GetMajorPoint2", "GetMinorPoint2", "GetStartPoint2", "GetEndPoint2" })
  {
    try { ISketchPoint p = ((object)se).GetType().InvokeMember(m, System.Reflection.BindingFlags.InvokeMethod, null, se, null) as ISketchPoint;
      print("  ellipse " + m + ": " + (p == null ? "null" : SkRead.PtId(p) + " (" + Ctx.N(p.X * 1000) + ", " + Ctx.N(p.Y * 1000) + ")")); }
    catch (Exception x) { print("  ellipse " + m + ": " + (x.InnerException != null ? x.InnerException.Message : x.Message)); }
  }
}
IFeature f = CloseSk(); f.Name = "P33 curves";
print(Segs((ISketch)f.GetSpecificFeature2()));
'''

# ClosestDistance between the UI outline's first line and the upright's top edge at z = +25 (25.0128 mm in 3D; 0.8 seen along Z).
CLOSEST = r'''
IEdge top = Pick.EdgesBetween(Pick.FaceAt(2, 40, 0), Pick.Face(0, 0, 1), 1)[0];
ISketch s = (ISketch)Feat("P33 UI outline").GetSpecificFeature2(); object seg0 = ((object[])s.GetSketchSegments()).OfType<ISketchLine>().First();   // arcs come first (P33)
System.Reflection.MethodInfo mi = typeof(IModelDoc2).GetMethod("ClosestDistance");
if (mi == null) print("IModelDoc2 has no ClosestDistance in this interop");
else
{
  object[] args = { seg0, top, null, null };
  try { object d = mi.Invoke(doc, args); print("ClosestDistance(first line, top edge) = " + (d is double ? Ctx.N((double)d * 1000) + " mm" : Convert.ToString(d)) + "; points " + Convert.ToString(args[2] is double[] ? string.Join(", ", ((double[])args[2]).Select(x => Ctx.N(x * 1000)).ToArray()) : "?") + " / " + Convert.ToString(args[3] is double[] ? string.Join(", ", ((double[])args[3]).Select(x => Ctx.N(x * 1000)).ToArray()) : "?")); }
  catch (Exception x) { print("ClosestDistance threw " + (x.InnerException != null ? x.InnerException.Message : x.Message)); }
}
'''

STEPS = [
    # leftovers from an earlier run, if any (not checked: usually none is open)
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    RECORD_STEP,
    ("expect_error", False),
    ("note", "UI mode: which relations were inferred, and did the 1.2 mm gap or the 0.8 mm ends move?"),
    ("sw_exec", {"code": UI_DRAW, "members": MEMBERS}),
    ("expect_error", False),
    ("expect", "gap 1.2 mm"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "P33 UI outline", "detail": "adopt"}),
    ("expect_error", False),
    ("expect", "open chain of 6 segments"),
    ("note", "GetReferenceEntity, GetChildren, GetParents on plane sketches"),
    ("sw_exec", {"code": REFS, "members": MEMBERS, "rebuild": False}),
    ("expect_error", False),
    ("note", "sketches on a face: D8 (a) while the face is there, an external vertex in D8 (d), then a cut that removes the face"),
    ("sw_exec", {"code": FACE_SKETCH, "members": MEMBERS}),
    ("expect_error", False),
    ("sw_inspect", {"sections": ["sketch"], "feature": "P33 face sketch", "detail": "adopt"}),
    ("expect_error", False),
    ("expect", ", normal model +X, through (60, 0, 0), Pick.Faces(1, 0, 0)[0]; "),
    ("sw_exec", {"code": EXTERNAL, "members": MEMBERS}),
    ("expect_error", False),
    ("expect", "external relations (GetRelations(3)): 1"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "P33 vertex sketch", "detail": "adopt"}),
    ("expect_error", False),
    ("expect", "vertex (60, 3.5, 24.5), Pick.Vertex(60, 3.5, 24.5)"),
    ("sw_exec", {"code": CUT}),
    ("expect_error", False),
    ("sw_exec", {"code": REFS_AFTER, "members": MEMBERS, "rebuild": False}),
    ("expect_error", False),
    ("sw_inspect", {"sections": ["sketch"], "feature": "P33 face sketch", "detail": "adopt"}),
    ("expect_error", False),
    ("expect", "(a) on a face of Bracket that SOLIDWORKS no longer returns"),
    ("note", "spline and ellipse read-back"),
    ("sw_exec", {"code": CURVES, "members": MEMBERS}),
    ("expect_error", False),
    ("expect", "spline made, ellipse made"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "P33 curves", "detail": "adopt"}),
    ("expect_error", False),
    ("expect_re", r"spline \S+, \d+ fit points: "),
    ("expect_re", r"ellipse \S+: centre P\S+ \(85, 30\)"),
    ("note", "ClosestDistance is 3D"),
    ("sw_exec", {"code": CLOSEST, "members": MEMBERS, "rebuild": False}),
    ("expect_error", False),
    ("expect", "ClosestDistance(first line, top edge) = 25.0128 mm"),
    RESTORE_STEP,
    ("expect_error", False),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("expect_error", False),
]
