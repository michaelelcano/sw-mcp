# Phase 0 probes P1, P2, P4, P6, P13 (docs/DESIGN.md section 6): relations through ISketchRelationManager.AddRelation, dimensions
# with the value dialog off, which coordinates the dimension text position takes, per-entity status, over-definition, and
# ISketch.CheckFeatureUse. Scratch part only; preference toggles are restored in finally blocks.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import P01_PART, MEMBERS as BASE, RECORD_STEP, RESTORE_STEP

MEMBERS = BASE + r'''
static string PSt(ISketchPoint p) { return string.Format(CultureInfo.InvariantCulture, "({0:0.###},{1:0.###} s{2})", p.X * 1000, p.Y * 1000, p.Status); }
static string All(ISketch sk) { object[] ss = sk.GetSketchSegments() as object[]; StringBuilder b = new StringBuilder("status " + sk.GetConstrainedStatus() + " |");
  if (ss != null) foreach (object o in ss) { ISketchSegment s = (ISketchSegment)o; ISketchLine l = s as ISketchLine;
    if (l != null) b.Append(" L" + Ids(s.GetID()) + " s" + s.Status + " " + PSt((ISketchPoint)l.GetStartPoint2()) + "->" + PSt((ISketchPoint)l.GetEndPoint2()));
    else { ISketchArc a = s as ISketchArc; b.Append(" A" + Ids(s.GetID()) + " s" + s.Status + (a != null ? " c" + PSt((ISketchPoint)a.GetCenterPoint2()) : "")); } }
  object[] ps = sk.GetSketchPoints2() as object[]; if (ps != null) foreach (object o in ps) { ISketchPoint p = (ISketchPoint)o; if (p.Type == 1) b.Append(" P" + PSt(p)); }
  return b.ToString(); }
static string DimText(object o) {
  IDisplayDimension dd = o as IDisplayDimension; if (dd == null) return o == null ? "NULL" : "not a display dimension: " + o.GetType().Name;
  IDimension d = dd.GetDimension2(0) as IDimension; double v = ((double[])d.GetSystemValue3(1, null))[0];
  string pos = "?"; try { double[] q = (double[])((IAnnotation)dd.GetAnnotation()).GetPosition(); pos = string.Format(CultureInfo.InvariantCulture, "({0:0.###},{1:0.###},{2:0.###})", q[0] * 1000, q[1] * 1000, q[2] * 1000); } catch (Exception e) { pos = e.Message; }
  string ty = "?"; try { ty = Convert.ToString(((dynamic)dd).Type2); } catch (Exception e) { ty = e.Message; }
  return string.Format(CultureInfo.InvariantCulture, "{0} = {1:0.######} (x1000; driven state {2}, type2 {3}, dim type {4}, text at {5})", d.FullName, v * 1000, d.DrivenState, ty, d.GetType(), pos); }
static ISketchPoint Origin() { doc.ClearSelection2(true); if (!doc.Extension.SelectByID2("Point1@Origin", "EXTSKETCHPOINT", 0, 0, 0, false, 0, null, 0)) Fail("cannot select the origin");
  ISketchPoint p = ((ISelectionMgr)doc.SelectionManager).GetSelectedObject6(1, -1) as ISketchPoint; doc.ClearSelection2(true); if (p == null) Fail("origin is not an ISketchPoint"); return p; }
static void Sel(params object[] es) { doc.ClearSelection2(true); foreach (object e in es) { bool ok = e is string ? doc.Extension.SelectByID2((string)e, "EXTSKETCHPOINT", 0, 0, 0, true, 0, null, 0) : e is ISketchPoint ? ((ISketchPoint)e).Select4(true, null) : ((ISketchSegment)e).Select4(true, null); if (!ok) Fail("select failed: " + e); } }
static int[] SavedT = new int[0]; static bool[] SavedV = new bool[0];
static void Toggles(int[] ids, bool[] vals) { SavedT = ids; SavedV = new bool[ids.Length]; for (int i = 0; i < ids.Length; i++) { SavedV[i] = app.GetUserPreferenceToggle(ids[i]); app.SetUserPreferenceToggle(ids[i], vals[i]); }
  print("toggles " + string.Join(", ", ids.Select((x, i) => x + ": " + SavedV[i] + " -> " + vals[i]).ToArray())); }
static List<ISketchRelation> RelList(ISketch sk) { List<ISketchRelation> l = new List<ISketchRelation>(); object[] rs = sk.RelationManager.GetRelations(0) as object[]; if (rs != null) foreach (object o in rs) l.Add((ISketchRelation)o); return l; }
static ISketchRelation Rel(ISketch sk, string id, params object[] es) { List<ISketchRelation> before = RelList(sk); Sel(es); doc.SketchAddConstraints(id); doc.ClearSelection2(true);
  List<ISketchRelation> after = RelList(sk); ISketchRelation n = null; int added = 0; foreach (ISketchRelation r in after) { bool old = false; foreach (ISketchRelation q in before) if (Marshal.GetIUnknownForObject(q) == Marshal.GetIUnknownForObject(r)) old = true; if (!old) { n = r; added++; } }
  print("   " + id + ": " + added + " relation(s) added" + (n != null ? ", type " + n.GetRelationType() : "") + "; relations " + before.Count + " -> " + after.Count); return n; }
static void Restore() { for (int i = 0; i < SavedT.Length; i++) app.SetUserPreferenceToggle(SavedT[i], SavedV[i]); }
'''

# One horizontal line, located and sized by relations and dimensions until fully defined, then over-defined on purpose.
REL_DIMS = r'''
Toggles(new int[] { 10, 100, 101 }, new bool[] { false, false, false });   // value dialog off, over-defining prompt off, driven-by-default off
ISketchManager sm = doc.SketchManager; bool db0 = sm.AddToDB, inf0 = sm.AutoInference, as0 = sm.AutoSolve;
ISketchPoint org0 = Origin(); print("origin object outside the sketch: " + PSt(org0)); string org = "Point1@Origin";
ISketch sk = OpenOn("Top Plane");
try {
  sm.AddToDB = true; sm.AutoInference = false;
  ISketchSegment L = sm.CreateLine(mm(10), mm(10), 0, mm(50), mm(10), 0); ISketchPoint a = (ISketchPoint)((ISketchLine)L).GetStartPoint2(), b = (ISketchPoint)((ISketchLine)L).GetEndPoint2();
  print("1 line: " + All(sk));
  ISketchRelationManager rm = sk.RelationManager;
  ISketchRelation r1 = Rel(sk, "sgHORIZONTAL2D", L); print("2 horizontal: " + All(sk));
  ISketchPoint m = sm.CreatePoint(mm(30), mm(10), 0); ISketchRelation r2 = Rel(sk, "sgATMIDDLE", m, L); print("3 point at middle: " + All(sk));
  sm.AddToDB = false;   // dimensions are created with AddToDB off (the solver runs)
  Sel(L); object d1 = doc.AddDimension2(mm(30), 0, mm(5)); print("4 length, text at MODEL (30,0,5) = sketch (30,-5): " + DimText(d1));
  print("   " + All(sk));
  Sel(org, a); object d2 = doc.AddHorizontalDimension2(mm(5), 0, mm(-20)); print("5 origin->start horizontal, text at MODEL (5,0,-20): " + DimText(d2));
  Sel(org, a); object d3 = doc.AddVerticalDimension2(mm(-10), 0, mm(-5)); print("6 origin->start vertical, text at MODEL (-10,0,-5): " + DimText(d3));
  print("   " + All(sk));
  IDimension dim1 = ((IDisplayDimension)d1).GetDimension2(0) as IDimension; dim1.Name = "len"; print("7 renamed: " + dim1.FullName + " / name " + dim1.Name);
  // over-define on purpose: a vertical relation on the horizontal line, then a second length dimension
  ISketchRelation bad = Rel(sk, "sgVERTICAL2D", L); print("8 vertical on the horizontal line: " + All(sk));
  if (bad != null) { bool del = rm.DeleteRelation((SketchRelation)bad); print("   deleted: " + del + "; " + All(sk)); }
  Sel(L); object d4 = doc.AddDimension2(mm(30), 0, mm(12)); print("9 second length dimension: " + DimText(d4)); print("   " + All(sk));
  if (d4 is IDisplayDimension) { IDimension dd4 = ((IDisplayDimension)d4).GetDimension2(0) as IDimension; print("   driven state " + dd4.DrivenState + ", IsReference " + dd4.IsReference());
    ((IAnnotation)((IDisplayDimension)d4).GetAnnotation()).Select3(false, null); doc.EditDelete(); print("   deleted the second dimension: " + All(sk)); }
  // a conflicting dimension value: set len to 60 (moves geometry) and report
  int rs = dim1.SetSystemValue3(mm(60), 1, null); doc.EditRebuild3(); print("10 len -> 60: return " + rs + "; " + All(sk));
  Sel(L); object d5 = doc.AddDimension2(mm(30), 0, mm(18)); print("11 AddToDB off, second length dimension again: " + DimText(d5)); print("   " + All(sk));
} finally { sm.AddToDB = db0; sm.AutoInference = inf0; Restore(); }
IFeature f = CloseSk(); f.Name = "P2 one line"; ISketch ks = (ISketch)f.GetSpecificFeature2(); print("closed: " + All(ks));
print("relations after close: " + Rels(ks));
'''

# P13: CheckFeatureUse on a closed profile, an open one and a self-intersecting one; P6 diameter/radius dimensions.
CHECK = r'''
Toggles(new int[] { 10, 100 }, new bool[] { false, false });
ISketchManager sm = doc.SketchManager; bool db0 = sm.AddToDB, inf0 = sm.AutoInference;
string[] names = { "closed", "open", "self-intersecting" };
try {
  for (int k = 0; k < 3; k++) {
    ISketch sk = OpenOn("Front Plane"); sm.AddToDB = true; sm.AutoInference = false;
    if (k == 0) { sm.CreateCornerRectangle(0, 0, 0, mm(30), mm(20), 0); ISketchSegment c = sm.CreateCircleByRadius(mm(15), mm(10), 0, mm(4)); sm.AddToDB = false;
      Sel(c); print("diameter: " + DimText(doc.AddDiameterDimension2(mm(25), mm(25), 0))); Sel(c); print("radial: " + DimText(doc.AddRadialDimension2(mm(25), mm(-5), 0))); Sel(c); print("AddDimension2 on a circle: " + DimText(doc.AddDimension2(mm(5), mm(25), 0))); }
    if (k == 1) { sm.CreateLine(0, 0, 0, mm(30), 0, 0); sm.CreateLine(mm(30), 0, 0, mm(30), mm(20), 0); }
    if (k == 2) { sm.CreateLine(0, 0, 0, mm(30), mm(20), 0); sm.CreateLine(mm(30), mm(20), 0, mm(30), 0, 0); sm.CreateLine(mm(30), 0, 0, 0, mm(20), 0); sm.CreateLine(0, mm(20), 0, 0, 0, 0); }
    foreach (int use in new int[] { 3, 11, 6 }) { int open = 0, closed = 0; int st = sk.CheckFeatureUse(use, ref open, ref closed); print("{0}: CheckFeatureUse({1}) = {2}, open {3}, closed {4}", names[k], use, st, open, closed); }
    sm.AddToDB = db0; IFeature f = CloseSk(); f.Name = "P13 " + names[k];
  }
} finally { sm.AddToDB = db0; sm.AutoInference = inf0; Restore(); }
'''

STEPS = [
    ("sw_session", {"action": "open", "path": P01_PART}),
    RECORD_STEP,  # kept if p01's record is still there
    ("sw_exec", {"code": REL_DIMS, "members": MEMBERS, "timeout_s": 60}),
    RESTORE_STEP,
    ("sw_session", {"action": "save"}),
    RECORD_STEP,
    ("sw_exec", {"code": CHECK, "members": MEMBERS, "timeout_s": 60}),
    ("sw_session", {"action": "save"}),
    RESTORE_STEP,
    ("sw_status", {}),
]
