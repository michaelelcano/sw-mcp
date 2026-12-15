# P70c (round three, docs/DESIGN.md X, Phase 10, 2026-12-12). Round two (p70b_assembly_mates.py) found: GetConstrainedStatus 3 for the
# fixed plate, 2 for the free pin; IMeasure between two selected components gives their smallest distance; InterferenceDetectionManager
# found the plate overlap at 4679.2 mm3 (as calculated); a linked equation file is picked up by a plain assembly rebuild; but
# CreateMate still returned null with entities from GetCorresponding, SelectByID2 and FeatureByName, and Name2 = x changed nothing
# with swExtRefUpdateCompNames off (it was already off). This round, on round one's saved p70_asm.SLDASM:
#   P70 renaming with swFeatureManagerEnableRenamingComponent (633) on (put back afterwards);
#   P71 CreateMate with the entities wrapped in DispatchWrapper; if still null, AddMate5 on SelectByID2 selections (mark 1) with
#       its ErrorStatus; then Front/Front, the 2 mm "Pin lift" distance, a conflicting Top/Top and what it reports, the distance
#       bound to "lift" = 3;
#   P72 constrained status after each step; P73 IMeasure pin to plate once mated (expected 0.1 mm) and interference (none).
import ntpath

from host import work

ASM = ntpath.join(work("probes"), "p70_asm.SLDASM")

HELPERS = r"""
static string Safe(Func<object> f) { try { object o = f(); return o == null ? "null" : o.ToString(); } catch (Exception e) { return "EXC " + e.GetType().Name + ": " + e.Message; } }
static IComponent2 Comp(params string[] starts) {
  object[] cs = (object[])((IAssemblyDoc)doc).GetComponents(true);
  foreach (string start in starts) if (cs != null) foreach (object o in cs) { IComponent2 c = (IComponent2)o; if (c.Name2.StartsWith(start)) return c; }
  return null;
}
static string Where(IComponent2 c) {
  if (c == null) return "no component";
  double[] t = (double[])((IMathTransform)c.Transform2).ArrayData;
  return c.Name2 + " at (" + Math.Round(t[9] * 1000, 3) + ", " + Math.Round(t[10] * 1000, 3) + ", " + Math.Round(t[11] * 1000, 3) + ") mm, fixed " + c.IsFixed() + ", constrained status " + Safe(() => c.GetConstrainedStatus());
}
static IFeature MateFeature(string name) {
  IFeature f = (IFeature)doc.FirstFeature();
  while (f != null) { if (f.GetTypeName2() == "MateGroup") { IFeature m = (IFeature)f.GetFirstSubFeature(); while (m != null) { if (m.Name == name) return m; m = (IFeature)m.GetNextSubFeature(); } } f = (IFeature)f.GetNextFeature(); }
  return null;
}
static string Mates() {
  string s = "";
  IFeature f = (IFeature)doc.FirstFeature();
  while (f != null) {
    if (f.GetTypeName2() == "MateGroup") {
      IFeature m = (IFeature)f.GetFirstSubFeature();
      while (m != null) { bool w; int ec = m.GetErrorCode2(out w); s += "\n  mate '" + m.Name + "' " + m.GetTypeName2() + ", error " + ec + (w ? " (warning)" : ""); m = (IFeature)m.GetNextSubFeature(); }
    }
    f = (IFeature)f.GetNextFeature();
  }
  return s.Length == 0 ? " none" : s;
}
static string AsmName() { return System.IO.Path.GetFileNameWithoutExtension(doc.GetPathName()); }
static object ViaCorresponding(IComponent2 c, string n) { IModelDoc2 md = (IModelDoc2)c.GetModelDoc2(); if (md == null) return null; IFeature f = (IFeature)((IPartDoc)md).FeatureByName(n); return f == null ? null : c.GetCorresponding(f); }
static object ViaSelect(IComponent2 c, string n) {
  doc.ClearSelection2(true);
  bool ok = doc.Extension.SelectByID2(n + "@" + c.Name2 + "@" + AsmName(), "PLANE", 0, 0, 0, false, 0, null, 0);
  object o = ok ? ((ISelectionMgr)doc.SelectionManager).GetSelectedObject6(1, -1) : null;
  doc.ClearSelection2(true); return o;
}
static object ViaFeatureByName(IComponent2 c, string n) { return c.FeatureByName(n); }
static object Entity(int way, IComponent2 c, string n) { return way == 0 ? ViaCorresponding(c, n) : way == 1 ? ViaSelect(c, n) : ViaFeatureByName(c, n); }
static string[] Ways = { "GetCorresponding", "SelectByID2", "FeatureByName" };
static IFeature Coincident(int way, string name, IComponent2 a, string pa, IComponent2 b, string pb) {
  object ea = Entity(way, a, pa), eb = Entity(way, b, pb);
  print("P71   " + Ways[way] + " entities: " + (ea == null ? "null" : ea.GetType().Name + (ea is IFeature ? " IFeature" : "") + (ea is IRefPlane ? " IRefPlane" : "")) + ", " + (eb == null ? "null" : eb.GetType().Name));
  if (ea == null || eb == null) return null;
  IAssemblyDoc asm = (IAssemblyDoc)doc;
  ICoincidentMateFeatureData md = (ICoincidentMateFeatureData)asm.CreateMateData((int)swMateType_e.swMateCOINCIDENT);
  md.EntitiesToMate = Wrap(ea, eb); md.MateAlignment = (int)swMateAlign_e.swMateAlignALIGNED;
  IFeature f = (IFeature)asm.CreateMate(md);
  if (f != null) f.Name = name;
  return f;
}

static object Wrap(object a, object b) { return new System.Runtime.InteropServices.DispatchWrapper[] { new System.Runtime.InteropServices.DispatchWrapper(a), new System.Runtime.InteropServices.DispatchWrapper(b) }; }
static IFeature AddMate5(int type, IComponent2 a, string pa, IComponent2 b, string pb, double dist, string name, out int err) {
  doc.ClearSelection2(true);
  doc.Extension.SelectByID2(pa + "@" + a.Name2 + "@" + AsmName(), "PLANE", 0, 0, 0, true, 1, null, 0);
  doc.Extension.SelectByID2(pb + "@" + b.Name2 + "@" + AsmName(), "PLANE", 0, 0, 0, true, 1, null, 0);
  object m = ((IAssemblyDoc)doc).AddMate5(type, (int)swMateAlign_e.swMateAlignALIGNED, false, dist, dist, dist, 1, 1, 0, 0, 0, false, false, 0, out err);
  doc.ClearSelection2(true);
  IFeature f = m as IFeature; if (f != null && name != null) f.Name = name; return f;
}
"""

R1 = r"""
int t = (int)swUserPreferenceToggle_e.swFeatureManagerEnableRenamingComponent;
bool was = app.GetUserPreferenceToggle(t);
IComponent2 plate = Comp("p70_plate"), pin = Comp("p70_pin");
app.SetUserPreferenceToggle(t, true);
print("P70c rename with 633 on (was " + was + "): " + Safe(() => { plate.Name2 = "Base plate"; return plate.Name2; }) + ", " + Safe(() => { pin.Name2 = "Pin"; return pin.Name2; }) + "; IsNameOverridden " + Safe(() => pin.IsNameOverridden()));
app.SetUserPreferenceToggle(t, was);
print("P70c after putting 633 back (" + app.GetUserPreferenceToggle(t) + "): " + plate.Name2 + ", " + pin.Name2);
"""

R2 = r"""
IAssemblyDoc asm = (IAssemblyDoc)doc;
IComponent2 plate = Comp("Base plate", "p70_plate"), pin = Comp("Pin", "p70_pin");
int way = -1; IFeature m1 = null;
for (int w = 0; w < 3 && m1 == null; w++) {
  string r = Safe(() => { m1 = Coincident(w, "Pin on plate centre X", pin, "Right Plane", plate, "Right Plane"); return m1 == null ? "CreateMate returned null" : m1.Name; });
  print("P71 CreateMate, DispatchWrapper, entities by " + Ways[w] + ": " + r);
  if (m1 != null) way = w;
}
bool legacy = way < 0; int err = 0;
if (legacy) {
  m1 = AddMate5((int)swMateType_e.swMateCOINCIDENT, pin, "Right Plane", plate, "Right Plane", 0, "Pin on plate centre X", out err);
  print("P71 AddMate5 Right/Right: " + (m1 == null ? "null" : m1.Name) + ", ErrorStatus " + err);
  if (m1 == null) return null;
}
IFeature m2 = legacy ? AddMate5((int)swMateType_e.swMateCOINCIDENT, pin, "Front Plane", plate, "Front Plane", 0, "Pin on plate centre Z", out err) : Coincident(way, "Pin on plate centre Z", pin, "Front Plane", plate, "Front Plane");
print("P71 Front/Front: " + (m2 == null ? "null" : m2.Name) + (legacy ? ", ErrorStatus " + err : "") + "; pin status " + pin.GetConstrainedStatus());
IFeature m3 = null;
if (legacy) m3 = AddMate5((int)swMateType_e.swMateDISTANCE, pin, "Top Plane", plate, "Top Plane", 0.002, "Pin lift", out err);
else {
  IDistanceMateFeatureData dm = (IDistanceMateFeatureData)asm.CreateMateData((int)swMateType_e.swMateDISTANCE);
  dm.EntitiesToMate = Wrap(Entity(way, pin, "Top Plane"), Entity(way, plate, "Top Plane"));
  dm.MateAlignment = (int)swMateAlign_e.swMateAlignALIGNED; dm.Distance = 0.002; dm.FlipDimension = false;
  m3 = (IFeature)asm.CreateMate(dm); if (m3 != null) m3.Name = "Pin lift";
}
print("P71 distance: " + (m3 == null ? "null" : m3.Name) + (legacy ? ", ErrorStatus " + err : ""));
doc.EditRebuild3();
print("P72 after three mates: " + Where(pin) + Mates());
IFeature c = legacy ? AddMate5((int)swMateType_e.swMateCOINCIDENT, pin, "Top Plane", plate, "Top Plane", 0, "Conflict", out err) : Coincident(way, "Conflict", pin, "Top Plane", plate, "Top Plane");
print("P71 conflicting Top/Top: " + (c == null ? "null" : c.Name) + (legacy ? ", ErrorStatus " + err : ""));
doc.EditRebuild3();
print("P71 with the conflict:" + Mates() + "\nP72 pin " + Safe(() => pin.GetConstrainedStatus()));
foreach (string n in new string[] { "Conflict", "Coincident1", "Coincident2", "Coincident3", "Coincident4", "Coincident5" }) {
  IFeature x = MateFeature(n); if (x == null || n == "Pin on plate centre X") continue;
  doc.ClearSelection2(true); x.Select2(false, 0); print("P71 deleted " + n + ": " + doc.Extension.DeleteSelection2((int)swDeleteSelectionOptions_e.swDelete_Absorbed));
}
doc.EditRebuild3();
print("P71 after cleanup:" + Mates() + "\nP72 pin " + Safe(() => pin.GetConstrainedStatus()));
IFeature lift = MateFeature("Pin lift");
string viaDisplay = null;
if (lift != null) { IDisplayDimension dd = lift.GetFirstDisplayDimension() as IDisplayDimension; if (dd != null) viaDisplay = ((IDimension)dd.GetDimension2(0)).FullName; }
print("P71 Pin lift dimension: display " + (viaDisplay ?? "none") + "; Parameter(D1@Pin lift) " + Safe(() => { IDimension d = (IDimension)doc.Parameter("D1@Pin lift"); return d == null ? "null" : d.FullName + " = " + Math.Round(((double[])d.GetSystemValue3(1, null))[0] * 1000, 3); }));
IEquationMgr em = doc.GetEquationMgr();
print("P71 add lift = 3: " + Safe(() => em.Add2(-1, "\"lift\" = 3", true)));
print("P71 bind: " + Safe(() => em.Add2(-1, "\"" + (viaDisplay ?? "D1@Pin lift") + "\" = \"lift\"", true)));
doc.EditRebuild3();
print("P71 after binding: " + Where(pin));
print("P73 IMeasure pin to plate: " + Safe(() => {
  doc.ClearSelection2(true); pin.Select4(false, null, false); plate.Select4(true, null, false);
  IMeasure ms = doc.Extension.CreateMeasure(); ms.ArcOption = 1; bool ok = ms.Calculate(null); doc.ClearSelection2(true);
  return "calculated " + ok + ", distance " + Math.Round(ms.Distance * 1000, 4) + " mm";
}));
IInterferenceDetectionMgr idm = asm.InterferenceDetectionManager; idm.TreatCoincidenceAsInterference = false;
object[] all = (object[])idm.GetInterferences(); idm.Done();
print("P73 interferences once mated: " + (all == null ? 0 : all.Length));
"""

STEPS = [
    ("sw_session", {"action": "open", "path": ASM}),
    ("expect_error", False),
    ("sw_exec", {"code": R1, "members": HELPERS, "timeout_s": 120}),
    ("sw_exec", {"code": R2, "members": HELPERS, "timeout_s": 240}),
    ("sw_render", {}),
    ("sw_inspect", {}),
    ("sw_session", {"action": "close", "name": "p70_asm", "discard": True}),
    ("sw_status", {}),
]
