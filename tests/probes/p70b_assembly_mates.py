# P70b (round two of P70 to P75, docs/DESIGN.md X, Phase 10, 2026-12-12). Round one (p70_assembly.py) found:
#   AddComponent5 returns null while the part is closed and works once it is open, and places the component's box centre (not its
#   origin) at the point; AddComponents3 works with the part closed and places the origin by the transform; IComponent2.Name2 = x
#   changes nothing; FixComponent works; CreateMate returned null for every mate whose entities came from IComponent2.FeatureByName;
#   saving the assembly left both part files untouched; Pack and Go wrote the assembly and both parts (statuses 0).
# This round, on round one's saved assembly <work_dir>\probes\p70_asm.SLDASM (plate fixed, pin free; run p70_assembly.py first):
#   P70 renaming with swExtRefUpdateCompNames off (the user preference is put back at once);
#   P71 mate entities three ways (the part's feature through IComponent2.GetCorresponding, SelectByID2 "<plane>@<comp>@<asm>",
#       IComponent2.FeatureByName again), the first that works used for Right/Right, Front/Front and a 2 mm Top/Top distance
#       "Pin lift"; a conflicting Top/Top coincident through CreateMate and through AddMate5 (its ErrorStatus); the distance bound to
#       an assembly global variable "lift" = 3;
#   P72 IComponent2.GetConstrainedStatus (swConstrainedStatus_e: 2 under, 3 fully, 4 over) before and after the mates;
#   P73 a second plate by transform at (30, -1, 0) mm overlapping the first (expected about 4679 mm3) and the pin (about 71 mm3);
#       IMeasure between pin and plate (expected 0.1 mm radial);
#   P75 a linked equation file <work_dir>\probes\p75.equations.txt ("pin_h" = 25) linked into the pin part; then the file changed to
#       30 and the assembly rebuilt: does the pin follow without UpdateValuesFromExternalEquationFile, and with it.
# Every script catches its own exceptions. Everything is closed with discard; the part files are not saved.
import ntpath

from host import work

D = work("probes")
ASM = ntpath.join(D, "p70_asm.SLDASM")
PLATE = ntpath.join(D, "p70_plate.SLDPRT")
EQ = ntpath.join(D, "p75.equations.txt")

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
  md.EntitiesToMate = new object[] { ea, eb }; md.MateAlignment = (int)swMateAlign_e.swMateAlignALIGNED;
  IFeature f = (IFeature)asm.CreateMate(md);
  if (f != null) f.Name = name;
  return f;
}
"""

R1 = r"""
int t = (int)swUserPreferenceToggle_e.swExtRefUpdateCompNames;
bool was = app.GetUserPreferenceToggle(t);
IComponent2 plate = Comp("p70_plate"), pin = Comp("p70_pin");
print("P70b swExtRefUpdateCompNames was " + was + "; components " + (plate == null ? "?" : plate.Name2) + ", " + (pin == null ? "?" : pin.Name2));
app.SetUserPreferenceToggle(t, false);
print("P70b rename with it off: " + Safe(() => { plate.Name2 = "Base plate"; return plate.Name2; }) + ", " + Safe(() => { pin.Name2 = "Pin"; return pin.Name2; }));
app.SetUserPreferenceToggle(t, was);
print("P70b after putting the preference back (" + app.GetUserPreferenceToggle(t) + "): " + plate.Name2 + ", " + pin.Name2);
doc.EditRebuild3();
print("P72 before mates: " + Where(Comp("Base plate", "p70_plate")) + "; " + Where(Comp("Pin", "p70_pin")));
"""

R2 = r"""
IAssemblyDoc asm = (IAssemblyDoc)doc;
IComponent2 plate = Comp("Base plate", "p70_plate"), pin = Comp("Pin", "p70_pin");
int way = -1; IFeature m1 = null;
for (int w = 0; w < 3 && m1 == null; w++) {
  string r = Safe(() => { m1 = Coincident(w, "Pin on plate centre X", pin, "Right Plane", plate, "Right Plane"); return m1 == null ? "CreateMate returned null" : m1.Name; });
  print("P71 Right/Right by " + Ways[w] + ": " + r);
  if (m1 != null) way = w;
}
if (way < 0) { print("P71 no way made a mate"); return null; }
print("P71 Front/Front: " + Safe(() => { IFeature f = Coincident(way, "Pin on plate centre Z", pin, "Front Plane", plate, "Front Plane"); return f == null ? "null" : f.Name; }));
print("P71 distance: " + Safe(() => {
  IDistanceMateFeatureData dm = (IDistanceMateFeatureData)asm.CreateMateData((int)swMateType_e.swMateDISTANCE);
  dm.EntitiesToMate = new object[] { Entity(way, pin, "Top Plane"), Entity(way, plate, "Top Plane") };
  dm.MateAlignment = (int)swMateAlign_e.swMateAlignALIGNED; dm.Distance = 0.002; dm.FlipDimension = false;
  IFeature f = (IFeature)asm.CreateMate(dm); if (f == null) return "CreateMate returned null"; f.Name = "Pin lift"; return f.Name;
}));
doc.EditRebuild3();
print("P72 after three mates: " + Where(pin) + "; plate " + Safe(() => plate.GetConstrainedStatus()) + Mates());
print("P71 conflict by CreateMate: " + Safe(() => { IFeature f = Coincident(way, "Conflict", pin, "Top Plane", plate, "Top Plane"); return f == null ? "null" : f.Name; }));
doc.EditRebuild3();
print("P71 with it:" + Mates() + "\nP72 pin " + Safe(() => pin.GetConstrainedStatus()));
IFeature c = MateFeature("Conflict");
if (c != null) { doc.ClearSelection2(true); c.Select2(false, 0); print("P71 delete conflict: " + doc.Extension.DeleteSelection2((int)swDeleteSelectionOptions_e.swDelete_Absorbed)); doc.EditRebuild3(); }
print("P71 conflict by AddMate5: " + Safe(() => {
  doc.ClearSelection2(true);
  bool a = doc.Extension.SelectByID2("Top Plane@" + pin.Name2 + "@" + AsmName(), "PLANE", 0, 0, 0, true, 1, null, 0);
  bool b = doc.Extension.SelectByID2("Top Plane@" + plate.Name2 + "@" + AsmName(), "PLANE", 0, 0, 0, true, 1, null, 0);
  int err; object m = asm.AddMate5((int)swMateType_e.swMateCOINCIDENT, (int)swMateAlign_e.swMateAlignALIGNED, false, 0, 0, 0, 1, 1, 0, 0, 0, false, false, 0, out err);
  doc.ClearSelection2(true);
  return "selected " + a + "/" + b + ", mate " + (m == null ? "null" : "made") + ", ErrorStatus " + err;
}));
doc.EditRebuild3();
foreach (string n in new string[] { "Conflict", "Coincident1", "Coincident2", "Coincident3", "Coincident4" }) {
  IFeature x = MateFeature(n); if (x == null) continue;
  doc.ClearSelection2(true); x.Select2(false, 0); print("P71 deleted " + n + ": " + doc.Extension.DeleteSelection2((int)swDeleteSelectionOptions_e.swDelete_Absorbed));
}
doc.EditRebuild3();
print("P71 after cleanup:" + Mates());
IFeature lift = MateFeature("Pin lift");
string viaDisplay = null;
if (lift != null) { IDisplayDimension dd = lift.GetFirstDisplayDimension() as IDisplayDimension; if (dd != null) viaDisplay = ((IDimension)dd.GetDimension2(0)).FullName; }
print("P71 Pin lift dimension: display dimension " + (viaDisplay ?? "none") + "; Parameter(D1@Pin lift) " + Safe(() => { IDimension d = (IDimension)doc.Parameter("D1@Pin lift"); return d == null ? "null" : d.FullName + " = " + Math.Round(((double[])d.GetSystemValue3(1, null))[0] * 1000, 3); }));
IEquationMgr em = doc.GetEquationMgr();
print("P71 add lift = 3: " + Safe(() => em.Add2(-1, "\"lift\" = 3", true)));
print("P71 bind: " + Safe(() => em.Add2(-1, "\"D1@Pin lift\" = \"lift\"", true)));
doc.EditRebuild3();
print("P71 after binding: " + Where(pin));
"""

R3 = r"""
IAssemblyDoc asm = (IAssemblyDoc)doc;
IComponent2 plate = Comp("Base plate", "p70_plate"), pin = Comp("Pin", "p70_pin");
Func<string> interfere = () => {
  IInterferenceDetectionMgr m = asm.InterferenceDetectionManager;
  m.TreatCoincidenceAsInterference = false; m.IncludeMultibodyPartInterferences = true; m.TreatSubAssembliesAsComponents = false;
  object[] all = (object[])m.GetInterferences(); string s = (all == null ? 0 : all.Length) + " interferences";
  if (all != null) foreach (object o in all) {
    IInterference i = (IInterference)o; object[] cs = (object[])i.Components; string who = "";
    if (cs != null) foreach (object c in cs) who += ((IComponent2)c).Name2 + " ";
    s += "\n  " + who + "volume " + Math.Round(i.Volume * 1e9, 1) + " mm3";
  }
  m.Done(); return s;
};
print("P73 mated: " + Safe(() => interfere()));
print("P73 IMeasure pin to plate: " + Safe(() => {
  doc.ClearSelection2(true); bool a = pin.Select4(false, null, false); bool b = plate.Select4(true, null, false);
  IMeasure ms = doc.Extension.CreateMeasure(); if (ms == null) return "CreateMeasure null";
  ms.ArcOption = 1; bool ok = ms.Calculate(null); doc.ClearSelection2(true);
  return "selected " + a + "/" + b + ", calculated " + ok + ", distance " + Math.Round(ms.Distance * 1000, 4) + " mm";
}));
double[] xf = new double[16]; xf[0] = 1; xf[4] = 1; xf[8] = 1; xf[9] = 0.030; xf[10] = -0.001; xf[12] = 1;
print("P73 second plate: " + Safe(() => { object[] r = (object[])asm.AddComponents3(new string[] { @"PLATE" }, xf, new string[] { "" }); return r == null ? "null" : Where((IComponent2)r[0]); }));
doc.EditRebuild3();
DateTime t0 = DateTime.Now;
print("P73 overlapping: " + Safe(() => interfere()) + " (" + (int)(DateTime.Now - t0).TotalMilliseconds + " ms)");
"""

R4 = r"""
IComponent2 pin = Comp("Pin", "p70_pin");
IModelDoc2 pd = (IModelDoc2)pin.GetModelDoc2();
Func<string> pinH = () => { IMassProperty2 mp = (IMassProperty2)pd.Extension.CreateMassProperty2(); mp.UseSystemUnits = true; return "pin volume " + Math.Round(mp.Volume * 1e9, 1) + " mm3 (20 mm = 565.5, 25 = 706.9, 30 = 848.2)"; };
System.IO.File.WriteAllText(@"EQ", "\"pin_h\" = 25\r\n");
IEquationMgr em = pd.GetEquationMgr();
print("P75 before: " + pinH() + "; equations " + em.GetCount() + ", LinkToFile " + em.LinkToFile + ", FilePath '" + em.FilePath + "'");
print("P75 link: " + Safe(() => { em.FilePath = @"EQ"; em.LinkToFile = true; return "LinkToFile " + em.LinkToFile + ", FilePath " + em.FilePath; }));
print("P75 update from file: " + Safe(() => em.UpdateValuesFromExternalEquationFile()));
pd.EditRebuild3(); doc.EditRebuild3();
string eqs = ""; for (int i = 0; i < em.GetCount(); i++) eqs += " [" + em.get_Equation(i) + "]";
print("P75 after linking: " + pinH() + "; equations" + eqs);
System.IO.File.WriteAllText(@"EQ", "\"pin_h\" = 30\r\n");
doc.ForceRebuild3(false);
print("P75 file says 30, assembly ForceRebuild3 only: " + pinH());
print("P75 then UpdateValuesFromExternalEquationFile on the pin: " + Safe(() => em.UpdateValuesFromExternalEquationFile()));
pd.EditRebuild3(); doc.EditRebuild3();
print("P75 after update and rebuild: " + pinH());
print("P75 assembly's own manager: LinkToFile " + Safe(() => doc.GetEquationMgr().LinkToFile));
"""


def fill(code):
    return code.replace('@"PLATE"', '@"' + PLATE + '"').replace('@"EQ"', '@"' + EQ + '"')


STEPS = [
    ("sw_session", {"action": "open", "path": ASM}),
    ("expect_error", False),
    ("sw_exec", {"code": R1, "members": HELPERS, "timeout_s": 120}),
    ("sw_exec", {"code": R2, "members": HELPERS, "timeout_s": 240}),
    ("sw_exec", {"code": fill(R3), "members": HELPERS, "timeout_s": 300}),
    ("sw_render", {}),
    ("sw_exec", {"code": fill(R4), "members": HELPERS, "timeout_s": 240}),
    ("sw_inspect", {}),
    ("sw_session", {"action": "close", "name": "p70_asm", "discard": True}),
    ("sw_session", {"action": "close", "name": "p70_pin", "discard": True}),
    ("sw_session", {"action": "close", "name": "p70_plate", "discard": True}),
    ("sw_status", {}),
]
