# Phase 0 probes P2 (every sgXXX relation id), P7, P8, P9, P10, P11 (docs/DESIGN.md section 6): a fully defined plate profile, global
# variables and equation links, renaming a dimension and its sketch, feature dimensions, editing a consumed sketch, segment ids.
# Relations are added by selection + IModelDoc2.SketchAddConstraints: ISketchRelationManager.AddRelation(object[], type) raised an
# access violation inside SOLIDWORKS in p02 (11:59 am PST 2026-12-11). Scratch part only.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, MEMBERS as BASE, RESTORE_STEP

PART = WORK + r"\p03_params.SLDPRT"
if os.path.exists(PART):
    os.remove(PART)

MEMBERS = BASE + r'''
static IMathUtility MU() { return (IMathUtility)app.GetMathUtility(); }
static double[] ToModel(ISketch sk, double x, double y) { MathTransform inv = (MathTransform)((MathTransform)sk.ModelToSketchTransform).Inverse();
  MathPoint p = (MathPoint)((MathPoint)MU().CreatePoint(new double[] { mm(x), mm(y), 0 })).MultiplyTransform(inv); return (double[])p.ArrayData; }
static void Sel(params object[] es) { doc.ClearSelection2(true); foreach (object e in es) { bool ok = e is string ? doc.Extension.SelectByID2((string)e, "EXTSKETCHPOINT", 0, 0, 0, true, 0, null, 0)
  : e is ISketchPoint ? ((ISketchPoint)e).Select4(true, null) : ((ISketchSegment)e).Select4(true, null); if (!ok) Fail("select failed: " + e); } }
static string Key(ISketchRelation r) { object[] es = r.GetEntities() as object[]; List<string> k = new List<string>(); if (es != null) foreach (object e in es) { ISketchSegment s = e as ISketchSegment; ISketchPoint p = e as ISketchPoint;
  k.Add(s != null ? "S" + Ids(s.GetID()) : p != null ? "P" + Ids(p.GetID()) : e == null ? "null" : "X"); } return r.GetRelationType() + ":" + string.Join(",", k.ToArray()); }
static List<string> Keys(ISketch sk) { List<string> l = new List<string>(); object[] rs = sk.RelationManager.GetRelations(0) as object[]; if (rs != null) foreach (object o in rs) l.Add(Key((ISketchRelation)o)); return l; }
static string Rel(ISketch sk, string id, params object[] es) { List<string> before = Keys(sk); Sel(es); doc.SketchAddConstraints(id); doc.ClearSelection2(true); List<string> after = Keys(sk);
  List<string> added = after.Where(k => !before.Contains(k)).ToList(); string r = id + " -> " + (added.Count == 0 ? "NOTHING ADDED" : string.Join(" ", added.ToArray())) + ", sketch status " + sk.GetConstrainedStatus(); print("   " + r); return r; }
static IDimension Dim(ISketch sk, string name, int kind, double tx, double ty, params object[] es) {
  Sel(es); double[] q = ToModel(sk, tx, ty); object o = kind == 0 ? doc.AddDimension2(q[0], q[1], q[2]) : kind == 1 ? doc.AddHorizontalDimension2(q[0], q[1], q[2]) : kind == 2 ? doc.AddVerticalDimension2(q[0], q[1], q[2]) : doc.AddDiameterDimension2(q[0], q[1], q[2]);
  doc.ClearSelection2(true); IDisplayDimension dd = o as IDisplayDimension; if (dd == null) Fail("dimension " + name + " not created");
  IDimension d = dd.GetDimension2(0) as IDimension; d.Name = name; print("   dim {0} = {1:0.####} mm, driven state {2}, sketch status {3}", d.FullName, ((double[])d.GetSystemValue3(1, null))[0] * 1000, d.DrivenState, sk.GetConstrainedStatus()); return d; }
static void Toggles() { app.SetUserPreferenceToggle(10, false); app.SetUserPreferenceToggle(100, false); app.SetUserPreferenceToggle(101, true); }
static string Eqs() { IEquationMgr em = (IEquationMgr)doc.GetEquationMgr(); StringBuilder b = new StringBuilder("equations " + em.GetCount() + ", status " + em.Status + ":");
  for (int i = 0; i < em.GetCount(); i++) b.AppendFormat(CultureInfo.InvariantCulture, "\n     [{0}] {1}   value {2}  global {3}", i, em.get_Equation(i), em.get_Value(i), em.get_GlobalVariable(i)); return b.ToString(); }
static string SegIds(ISketch sk) { object[] ss = sk.GetSketchSegments() as object[]; List<string> l = new List<string>(); if (ss != null) foreach (object o in ss) { ISketchSegment s = (ISketchSegment)o; l.Add((s.ConstructionGeometry ? "c" : "") + Ids(s.GetID())); } return string.Join(" ", l.ToArray()); }
'''

# A 120 x 80 plate profile centred on the origin with two 10 mm holes symmetric about a vertical centerline. Fully defined by
# relations and named dimensions; nothing moves because everything is drawn at size.
PROFILE = r'''
Toggles(); ISketchManager sm = doc.SketchManager;
ISketch sk = OpenOn("Top Plane"); sm.AddToDB = true; sm.AutoInference = false;
object[] rect = sm.CreateCenterRectangle(0, 0, 0, mm(60), mm(40), 0) as object[]; if (rect == null) Fail("center rectangle");
print("center rectangle: " + rect.Length + " segments, " + Rels(sk));
ISketchLine top = null, right = null, bottom = null; ISketchPoint ctr = null;
foreach (object o in rect) { ISketchSegment s = (ISketchSegment)o; ISketchLine l = s as ISketchLine; if (l == null || s.ConstructionGeometry) continue; ISketchPoint a = (ISketchPoint)l.GetStartPoint2(), b = (ISketchPoint)l.GetEndPoint2();
  if (Math.Abs(a.Y - b.Y) < 1e-9 && a.Y > 0) top = l; if (Math.Abs(a.Y - b.Y) < 1e-9 && a.Y < 0) bottom = l; if (Math.Abs(a.X - b.X) < 1e-9 && a.X > 0) right = l; }
foreach (object o in (object[])sk.GetSketchPoints2()) { ISketchPoint p = (ISketchPoint)o; if (Math.Abs(p.X) < 1e-9 && Math.Abs(p.Y) < 1e-9) ctr = p; }
if (top == null || right == null || bottom == null || ctr == null) Fail("rectangle parts not found");
Rel(sk, "sgCOINCIDENT", ctr, "Point1@Origin");
ISketchSegment cl = sm.CreateCenterLine(0, mm(-40), 0, 0, mm(40), 0); Rel(sk, "sgATMIDDLE", (ISketchPoint)((ISketchLine)cl).GetStartPoint2(), (ISketchSegment)bottom); Rel(sk, "sgATMIDDLE", (ISketchPoint)((ISketchLine)cl).GetEndPoint2(), (ISketchSegment)top);
ISketchSegment h1 = sm.CreateCircleByRadius(mm(30), mm(20), 0, mm(5)), h2 = sm.CreateCircleByRadius(mm(-30), mm(20), 0, mm(5));
ISketchPoint c1 = (ISketchPoint)((ISketchArc)h1).GetCenterPoint2(), c2 = (ISketchPoint)((ISketchArc)h2).GetCenterPoint2();
Rel(sk, "sgSYMMETRIC", c1, c2, cl); Rel(sk, "sgSAMELENGTH", h1, h2);
sm.AddToDB = false;
Dim(sk, "width", 0, 0, 50, (ISketchSegment)top); Dim(sk, "height", 0, 70, 0, (ISketchSegment)right);
Dim(sk, "hole_d", 3, 40, 30, h1); Dim(sk, "hole_x", 1, 15, 32, c2, c1); Dim(sk, "hole_y", 2, 45, 10, "Point1@Origin", c1);
print("profile: status " + sk.GetConstrainedStatus() + ", " + Rels(sk));
print("segment ids: " + SegIds(sk));
IFeature f = CloseSk(); f.Name = "Base profile"; print("closed " + f.Name + ": status " + ((ISketch)f.GetSpecificFeature2()).GetConstrainedStatus());
'''

# Every SketchAddConstraints id on geometry drawn so that the relation already holds.
ZOO = r'''
Toggles(); ISketchManager sm = doc.SketchManager;
ISketch sk = OpenOn("Front Plane"); sm.AddToDB = true; sm.AutoInference = false;
ISketchSegment a = sm.CreateLine(0, 0, 0, mm(20), 0, 0), b = sm.CreateLine(mm(30), 0, 0, mm(50), 0, 0);       // collinear pair
ISketchSegment c = sm.CreateLine(0, mm(10), 0, mm(20), mm(10), 0);                                          // parallel to a
ISketchSegment d = sm.CreateLine(mm(60), 0, 0, mm(60), mm(20), 0);                                          // perpendicular to a
ISketchSegment e = sm.CreateCircleByRadius(mm(100), mm(10), 0, mm(10)), t = sm.CreateLine(mm(80), mm(20), 0, mm(120), mm(20), 0);  // tangent
ISketchSegment e2 = sm.CreateCircleByRadius(mm(100), mm(10), 0, mm(4));                                     // concentric with e
ISketchSegment arc = sm.CreateArc(mm(100), mm(10), 0, mm(110), mm(10), 0, mm(90), mm(10), 0, 1);           // coradial with e
ISketchPoint p1 = sm.CreatePoint(mm(0), mm(40), 0), p2 = sm.CreatePoint(mm(30), mm(40), 0), p3 = sm.CreatePoint(mm(30), mm(60), 0);
ISketchSegment x1 = sm.CreateLine(mm(140), 0, 0, mm(160), mm(20), 0), x2 = sm.CreateLine(mm(140), mm(20), 0, mm(160), 0, 0); ISketchPoint px = sm.CreatePoint(mm(150), mm(10), 0);
ISketchPoint q1 = sm.CreatePoint(mm(200), 0, 0), q2 = sm.CreatePoint(mm(200), 0, 0);
ISketchSegment f1 = sm.CreateLine(mm(0), mm(80), 0, mm(10), mm(80), 0);
print("drawn: " + Rels(sk));
Rel(sk, "sgCOLINEAR", a, b); Rel(sk, "sgPARALLEL", a, c); Rel(sk, "sgPERPENDICULAR", a, d); Rel(sk, "sgTANGENT", e, t); Rel(sk, "sgCONCENTRIC", e, e2);
Rel(sk, "sgCORADIAL", e, arc); Rel(sk, "sgHORIZONTALPOINTS2D", p1, p2); Rel(sk, "sgVERTICALPOINTS2D", p2, p3); Rel(sk, "sgATINTERSECT", px, x1, x2);
Rel(sk, "sgMERGEPOINTS", q1, q2); Rel(sk, "sgFIXED", f1); Rel(sk, "sgSAMELENGTH", a, b); Rel(sk, "sgCOINCIDENT", (ISketchPoint)((ISketchLine)a).GetStartPoint2(), "Point1@Origin");
ISketchPoint p4 = sm.CreatePoint(mm(10), mm(10), 0); Rel(sk, "sgHORIZONTAL2D", c); Rel(sk, "sgVERTICAL2D", d); Rel(sk, "sgATMIDDLE", p4, c);
Rel(sk, "sgNOSUCHTHING", a);
sm.AddToDB = false; IFeature f = CloseSk(); f.Name = "Relation zoo";
'''

# Global variables and equation links (P8), renames (P7).
EQUATIONS = r'''
IEquationMgr em = (IEquationMgr)doc.GetEquationMgr(); print(Eqs());
foreach (string q in new string[] { "\"plate_w\" = 120mm", "\"plate_h\" = 80", "\"plate_t\" = 6mm 'plate thickness", "\"hole_dia\" = 10mm", "\"half_w\" = \"plate_w\" / 2" }) {
  int r = em.Add3(-1, q, true, 2, null); print("Add3(-1, " + q + ") = " + r); }
foreach (string q in new string[] { "\"width@Base profile\" = \"plate_w\"", "\"height@Base profile\" = \"plate_h\"", "\"hole_d@Base profile\" = \"hole_dia\"" }) {
  int r = em.Add3(-1, q, true, 2, null); print("Add3(-1, " + q + ") = " + r); }
print(Eqs()); doc.EditRebuild3();
IDimension w = (IDimension)doc.Parameter("width@Base profile"); print("width driven state " + w.DrivenState + ", value " + ((double[])w.GetSystemValue3(1, null))[0] * 1000);
int sv = w.SetSystemValue3(mm(130), 1, null); doc.EditRebuild3(); print("SetSystemValue3(130) on the linked dimension: return " + sv + ", value now " + ((double[])w.GetSystemValue3(1, null))[0] * 1000);
int bad = em.Add3(-1, "\"broken\" = \"nothere\" * 2", true, 2, null); print("broken equation Add3 = " + bad); print(Eqs());
// change a global variable through its equation text
for (int i = 0; i < em.GetCount(); i++) if (em.get_Equation(i).StartsWith("\"plate_w\"")) { em.set_Equation(i, "\"plate_w\" = 140mm"); print("set_Equation plate_w = 140mm"); }
em.EvaluateAll(); doc.EditRebuild3(); print("width now " + ((double[])w.GetSystemValue3(1, null))[0] * 1000); print(Eqs());
// renames: the dimension, then the sketch
w.Name = "plate_width"; print("dimension renamed: " + w.FullName); print(Eqs());
Feat("Base profile").Name = "Plate profile"; print("sketch renamed: " + w.FullName); print(Eqs());
doc.EditRebuild3(); print("after rebuild: " + Eqs());
'''

# Feature dimensions (P9), editing a consumed sketch (P10), ids (P11).
FEATURES = r'''
IFeature sk = Feat("Plate profile"); doc.ClearSelection2(true); sk.Select2(false, 0);
IFeature ex = doc.FeatureManager.FeatureExtrusion3(true, false, false, 0, 0, mm(6), 0, false, false, false, false, 0, 0, false, false, false, false, true, true, true, 0, 0, false) as IFeature;
if (ex == null) Fail("extrude"); ex.Name = "Plate";
IDisplayDimension dd = ex.GetFirstDisplayDimension() as IDisplayDimension; int n = 0;
while (dd != null) { IDimension d = (IDimension)dd.GetDimension2(0); print("extrude dim {0}: {1} = {2:0.###} (type {3})", n++, d.FullName, ((double[])d.GetSystemValue3(1, null))[0] * 1000, d.GetType()); if (n == 1) d.Name = "depth"; dd = ex.GetNextDisplayDimension(dd) as IDisplayDimension; }
print("first extrude dimension renamed: " + ((IDimension)((IDisplayDimension)ex.GetFirstDisplayDimension()).GetDimension2(0)).FullName);
IEquationMgr em = (IEquationMgr)doc.GetEquationMgr(); print("link depth: " + em.Add3(-1, "\"depth@Plate\" = \"plate_t\"", true, 2, null)); doc.EditRebuild3(); print(Eqs());
doc.ClearSelection2(true); doc.Extension.SelectByID2("Top Plane", "PLANE", 0, 0, 0, false, 0, null, 0);
IFeature pl = doc.FeatureManager.InsertRefPlane(8, mm(25), 0, 0, 0, 0) as IFeature; if (pl == null) Fail("plane"); pl.Name = "Lid plane";
dd = pl.GetFirstDisplayDimension() as IDisplayDimension; while (dd != null) { IDimension d = (IDimension)dd.GetDimension2(0); print("plane dim: {0} = {1:0.###}", d.FullName, ((double[])d.GetSystemValue3(1, null))[0] * 1000); dd = pl.GetNextDisplayDimension(dd) as IDisplayDimension; }
// P11 ids before editing
ISketch s = (ISketch)sk.GetSpecificFeature2(); print("profile segment ids: " + SegIds(s));
// P10: reopen the consumed sketch, add a centred 20 mm circle, close
doc.ClearSelection2(true); sk.Select2(false, 0); doc.EditSketch(); ISketch act = doc.SketchManager.ActiveSketch; print("EditSketch: active sketch " + (act != null) + ", status " + (act == null ? -1 : act.GetConstrainedStatus()));
if (act != null) { Toggles(); doc.SketchManager.AddToDB = true; ISketchSegment c = doc.SketchManager.CreateCircleByRadius(0, 0, 0, mm(10)); ISketchPoint cc = (ISketchPoint)((ISketchArc)c).GetCenterPoint2();
  print(Rel(act, "sgCOINCIDENT", cc, "Point1@Origin")); doc.SketchManager.AddToDB = false; Dim(act, "bore_d", 3, 15, 15, c);
  print("edited: status " + act.GetConstrainedStatus() + ", ids " + SegIds(act)); doc.SketchManager.InsertSketch(true); }
print("after edit: rebuild " + doc.EditRebuild3() + ", profile status " + ((ISketch)sk.GetSpecificFeature2()).GetConstrainedStatus());
'''

IDS_AGAIN = r'''
print("after reopen, profile segment ids: " + SegIds((ISketch)Feat("Plate profile").GetSpecificFeature2())); print(Eqs());
'''

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART}),
    ("sw_exec", {"code": PROFILE, "members": MEMBERS, "timeout_s": 60}),
    RESTORE_STEP,
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": ZOO, "members": MEMBERS, "timeout_s": 60}),
    RESTORE_STEP,
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": EQUATIONS, "members": MEMBERS, "timeout_s": 60}),
    RESTORE_STEP,
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": FEATURES, "members": MEMBERS, "timeout_s": 60}),
    RESTORE_STEP,
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "close", "name": "p03_params"}),
    ("sw_session", {"action": "open", "path": PART}),
    ("sw_exec", {"code": IDS_AGAIN, "members": MEMBERS}),
    ("sw_inspect", {"sections": ["features", "dimensions", "equations"]}),
]
