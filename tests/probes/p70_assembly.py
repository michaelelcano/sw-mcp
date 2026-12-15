# P70 to P74 (docs/DESIGN.md X, Phase 10, 2026-12-12): what the assembly API does on this install, before X1 to X6 are built.
# Two scratch parts (a 60 x 40 x 6 plate with a 6.2 hole at its centre, a 6 x 20 pin) saved to <work_dir>\probes, a new assembly
# saved beside them; then:
#   P70 AddComponent5 with the part closed and open, AddComponents3 with a transform, renaming an instance, fixing the first;
#   P71 mates through CreateMateData + CreateMate to the parts' planes (Right, Front coincident; Top by a 2 mm distance named
#       "Pin lift"), a conflicting fourth mate and what it reports, a mate distance bound to an assembly global variable;
#   P72 each component's placement status (what IComponent2 offers, by reflection) and IsFixed;
#   P73 InterferenceDetectionManager on the mated pair, then with a second plate placed by transform to overlap (expected overlap
#       about 3509 mm3 plate on plate plus 85 mm3 pin in plate), and IMeasure's distance between pin and plate;
#   P74 sw_session save of the assembly leaves the parts' files unchanged, and Pack and Go to <work_dir>\probes\p74_pack.
# Every script catches its own exceptions and prints them, so one failure does not hide the rest. Everything is closed with discard.
import ntpath

from host import work

D = work("probes")
PLATE = ntpath.join(D, "p70_plate.SLDPRT")
PIN = ntpath.join(D, "p70_pin.SLDPRT")
ASM = ntpath.join(D, "p70_asm.SLDASM")
PACK = ntpath.join(D, "p74_pack")

PLATE_BUILD = r"""
Par.Set("plate_w", 60); Par.Set("plate_d", 40); Par.Set("plate_t", 6); Par.Set("hole_d", 6.2);
SkSketch s = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 60, 40); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 60).Bind("plate_w"); s.Length(r.Left, "plate_d", 40).Bind("plate_d");
SkCircle h = s.Circle(0, 0, 6.2); s.Coincident(h.Center, s.Origin); s.Dia(h, "hole_d", 6.2).Bind("hole_d");
s.Close();
Ft.Extrude("Plate", "Plate sketch", Ft.Blind("plate_t"));
"""

PIN_BUILD = r"""
Par.Set("pin_d", 6); Par.Set("pin_h", 20);
SkSketch s = Sk.Begin("Top Plane", "Pin sketch").For(Sk.Use.Boss);
SkCircle c = s.Circle(0, 0, 6); s.Coincident(c.Center, s.Origin); s.Dia(c, "pin_d", 6).Bind("pin_d");
s.Close();
Ft.Extrude("Pin", "Pin sketch", Ft.Blind("pin_h"));
"""

HELPERS = r"""
static string Safe(Func<object> f) { try { object o = f(); return o == null ? "null" : o.ToString(); } catch (Exception e) { return "EXC " + e.GetType().Name + ": " + e.Message; } }
static IComponent2 Comp(string start) {
  object[] cs = (object[])((IAssemblyDoc)doc).GetComponents(true);
  if (cs != null) foreach (object o in cs) { IComponent2 c = (IComponent2)o; if (c.Name2.StartsWith(start)) return c; }
  return null;
}
static string Where(IComponent2 c) {
  if (c == null) return "no component";
  double[] t = (double[])((IMathTransform)c.Transform2).ArrayData;
  return c.Name2 + " at (" + Math.Round(t[9] * 1000, 3) + ", " + Math.Round(t[10] * 1000, 3) + ", " + Math.Round(t[11] * 1000, 3) + ") mm, fixed " + c.IsFixed();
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
"""

P70 = r"""
IAssemblyDoc asm = (IAssemblyDoc)doc; string asmTitle = doc.GetTitle();
int cfg = (int)swAddComponentConfigOptions_e.swAddComponentConfigOptions_CurrentSelectedConfig;
IComponent2 c1 = null;
print("P70 AddComponent5 plate, part closed: " + Safe(() => { c1 = asm.AddComponent5(@"PLATE", cfg, "", false, "", 0, 0, 0); return c1 == null ? "null" : c1.Name2; }));
if (c1 == null) {
  int e = 0, w = 0; IModelDoc2 pd = app.OpenDoc6(@"PLATE", 1, 1, "", ref e, ref w);
  int ae = 0; app.ActivateDoc3(asmTitle, false, 0, ref ae);
  print("P70 opened plate (error " + e + "), reactivated assembly (" + ae + ")");
  print("P70 AddComponent5 plate, part open: " + Safe(() => { c1 = asm.AddComponent5(@"PLATE", cfg, "", false, "", 0, 0, 0); return c1 == null ? "null" : c1.Name2; }));
}
double[] xf = new double[16]; xf[0] = 1; xf[4] = 1; xf[8] = 1; xf[10] = 0.030; xf[12] = 1;
print("P70 AddComponents3 pin at y 30 mm: " + Safe(() => { object[] r = (object[])asm.AddComponents3(new string[] { @"PIN" }, xf, new string[] { "" }); return r == null ? "null" : r.Length + " added: " + ((IComponent2)r[0]).Name2; }));
IComponent2 pin = Comp("p70_pin");
print("P70 rename plate to 'Base plate': " + Safe(() => { c1.Name2 = "Base plate"; return c1.Name2; }));
print("P70 rename pin to 'Pin': " + Safe(() => { pin.Name2 = "Pin"; return pin.Name2; }));
doc.ClearSelection2(true);
print("P70 fix plate: select " + Safe(() => c1.Select4(false, null, false)) + "; " + Safe(() => { asm.FixComponent(); return c1.IsFixed(); }));
doc.ClearSelection2(true);
doc.EditRebuild3();
print("P70 " + Where(c1)); print("P70 " + Where(pin));
"""

P71 = r"""
IAssemblyDoc asm = (IAssemblyDoc)doc;
IComponent2 plate = Comp("Base plate") ?? Comp("p70_plate"), pin = Comp("Pin") ?? Comp("p70_pin");
Func<IComponent2, string, object> plane = (c, n) => c.FeatureByName(n);
Func<string, int, object, object, int, IFeature> mate = (name, type, a, b, align) => {
  ICoincidentMateFeatureData md = (ICoincidentMateFeatureData)asm.CreateMateData(type); // the base IMateFeatureData has no entity setters
  if (md == null) { print("P71 CreateMateData(" + type + ") null"); return null; }
  md.EntitiesToMate = new object[] { a, b };
  md.MateAlignment = align;
  IFeature f = (IFeature)asm.CreateMate(md);
  if (f != null) f.Name = name;
  print("P71 mate " + name + ": " + (f == null ? "CreateMate returned null" : f.Name + " " + f.GetTypeName2()));
  return f;
};
int coinc = (int)swMateType_e.swMateCOINCIDENT, aligned = (int)swMateAlign_e.swMateAlignALIGNED;
print("P71 " + Safe(() => mate("Pin on plate centre X", coinc, plane(pin, "Right Plane"), plane(plate, "Right Plane"), aligned)));
print("P71 " + Safe(() => mate("Pin on plate centre Z", coinc, plane(pin, "Front Plane"), plane(plate, "Front Plane"), aligned)));
print("P71 distance: " + Safe(() => {
  IDistanceMateFeatureData dm = (IDistanceMateFeatureData)asm.CreateMateData((int)swMateType_e.swMateDISTANCE);
  dm.EntitiesToMate = new object[] { plane(pin, "Top Plane"), plane(plate, "Top Plane") };
  dm.MateAlignment = aligned; dm.Distance = 0.002; dm.FlipDimension = false;
  IFeature f = (IFeature)asm.CreateMate(dm); if (f == null) return "CreateMate returned null"; f.Name = "Pin lift"; return f.Name + " " + f.GetTypeName2();
}));
doc.EditRebuild3();
print("P71 after three mates: " + Where(pin) + Mates());
print("P71 conflicting coincident Top/Top: " + Safe(() => mate("Conflict", coinc, plane(pin, "Top Plane"), plane(plate, "Top Plane"), aligned)));
doc.EditRebuild3();
print("P71 with the conflict:" + Mates());
print("P71 delete conflict: " + Safe(() => { IFeature f = MateFeature("Conflict"); if (f == null) return "not found"; doc.ClearSelection2(true); f.Select2(false, 0); return doc.Extension.DeleteSelection2((int)swDeleteSelectionOptions_e.swDelete_Absorbed); }));
doc.EditRebuild3();
print("P71 after delete:" + Mates());
// Bind the distance to an assembly global variable.
IFeature lift = MateFeature("Pin lift"); string dimName = null;
if (lift != null) { IDisplayDimension dd = lift.GetFirstDisplayDimension() as IDisplayDimension; if (dd != null) dimName = ((IDimension)dd.GetDimension2(0)).FullName; }
print("P71 Pin lift dimension: " + (dimName ?? "none"));
IEquationMgr em = doc.GetEquationMgr();
print("P71 add lift = 3: " + Safe(() => em.Add2(-1, "\"lift\" = 3", true)));
if (dimName != null) print("P71 bind: " + Safe(() => em.Add2(-1, "\"" + dimName + "\" = \"lift\"", true)));
doc.EditRebuild3();
print("P71 after binding: " + Where(pin));
"""

P72 = r"""
string names = "";
foreach (System.Reflection.MethodInfo m in typeof(IComponent2).GetMethods()) { string n = m.Name; if (n.Contains("Constrain") || n.Contains("DOF") || n.Contains("Mate") || n.Contains("Fix")) names += " " + n; }
print("P72 IComponent2 members:" + names);
foreach (string n in new string[] { "Base plate", "Pin" }) {
  IComponent2 c = Comp(n); if (c == null) { print("P72 no " + n); continue; }
  System.Reflection.MethodInfo g = typeof(IComponent2).GetMethod("GetConstrainedStatus", Type.EmptyTypes);
  print("P72 " + n + ": GetConstrainedStatus " + (g == null ? "absent" : Safe(() => g.Invoke(c, null))) + ", IsFixed " + c.IsFixed() + ", GetMates " + Safe(() => { object[] ms = (object[])c.GetMates(); return ms == null ? 0 : ms.Length; }));
}
"""

P73 = r"""
IAssemblyDoc asm = (IAssemblyDoc)doc;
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
DateTime t0 = DateTime.Now;
print("P73 mated pin and plate: " + Safe(() => interfere()) + " (" + (int)(DateTime.Now - t0).TotalMilliseconds + " ms)");
IComponent2 plate = Comp("Base plate"), pin = Comp("Pin");
print("P73 IMeasure pin to plate: " + Safe(() => {
  doc.ClearSelection2(true); pin.Select4(false, null, false); plate.Select4(true, null, false);
  IMeasure ms = doc.Extension.CreateMeasure(); ms.ArcOption = 1; bool ok = ms.Calculate(null);
  doc.ClearSelection2(true);
  return "calculated " + ok + ", distance " + Math.Round(ms.Distance * 1000, 4) + " mm, normal distance " + Math.Round(ms.NormalDistance * 1000, 4);
}));
double[] xf = new double[16]; xf[0] = 1; xf[4] = 1; xf[8] = 1; xf[9] = 0.030; xf[10] = 0.003; xf[12] = 1;
print("P73 second plate by transform: " + Safe(() => { object[] r = (object[])asm.AddComponents3(new string[] { @"PLATE" }, xf, new string[] { "" }); return r == null ? "null" : ((IComponent2)r[0]).Name2; }));
doc.EditRebuild3();
t0 = DateTime.Now;
print("P73 with the overlapping plate: " + Safe(() => interfere()) + " (" + (int)(DateTime.Now - t0).TotalMilliseconds + " ms)");
"""

P74_BEFORE = r"""
print("P74 part files before: plate " + System.IO.File.GetLastWriteTime(@"PLATE").ToString("HH:mm:ss.fff") + ", pin " + System.IO.File.GetLastWriteTime(@"PIN").ToString("HH:mm:ss.fff"));
"""

P74_PACK = r"""
print("P74 part files after save: plate " + System.IO.File.GetLastWriteTime(@"PLATE").ToString("HH:mm:ss.fff") + ", pin " + System.IO.File.GetLastWriteTime(@"PIN").ToString("HH:mm:ss.fff"));
System.IO.Directory.CreateDirectory(@"PACK");
print("P74 pack and go: " + Safe(() => {
  PackAndGo pg = doc.Extension.GetPackAndGo(); // SavePackAndGo takes the class type
  pg.IncludeDrawings = false; pg.IncludeSimulationResults = false; pg.IncludeToolboxComponents = false; pg.FlattenToSingleFolder = true;
  bool set = pg.SetSaveToName(true, @"PACK");
  object names; pg.GetDocumentNames(out names);
  string list = names == null ? "" : string.Join("; ", ((object[])names).Select(o => System.IO.Path.GetFileName((string)o)).ToArray());
  int[] st = (int[])doc.Extension.SavePackAndGo(pg);
  return "SetSaveToName " + set + ", documents [" + list + "], statuses [" + (st == null ? "null" : string.Join(",", st.Select(x => x.ToString()).ToArray())) + "], files now [" + string.Join("; ", System.IO.Directory.GetFiles(@"PACK").Select(System.IO.Path.GetFileName).ToArray()) + "]";
}));
"""


def fill(code):
    return code.replace("@\"PLATE\"", '@"' + PLATE + '"').replace("@\"PIN\"", '@"' + PIN + '"').replace("@\"PACK\"", '@"' + PACK + '"')


STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_exec", {"code": PLATE_BUILD}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ("sw_session", {"action": "close", "name": "p70_plate"}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_exec", {"code": PIN_BUILD}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": PIN, "overwrite": True}),
    ("sw_session", {"action": "close", "name": "p70_pin"}),
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": ASM, "overwrite": True}),
    ("sw_exec", {"code": fill(P70), "members": HELPERS, "timeout_s": 180}),
    ("sw_exec", {"code": fill(P71), "members": HELPERS, "timeout_s": 180}),
    ("sw_exec", {"code": P72, "members": HELPERS}),
    ("sw_inspect", {}),
    ("sw_render", {}),
    ("sw_exec", {"code": fill(P74_BEFORE), "members": HELPERS}),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": fill(P74_PACK), "members": HELPERS, "timeout_s": 180}),
    ("sw_exec", {"code": fill(P73), "members": HELPERS, "timeout_s": 300}),
    ("sw_render", {}),
    ("sw_session", {"action": "close", "name": "p70_asm", "discard": True}),
    ("sw_session", {"action": "close", "name": "p70_plate", "discard": True}),
    ("sw_session", {"action": "close", "name": "p70_pin", "discard": True}),
    ("sw_status", {}),
]
