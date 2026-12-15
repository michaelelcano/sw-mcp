# P78 (docs/DESIGN.md X, Phase 10, 2026-12-12): the assembly API members lib/Asm.cs and lib/AsmRead.cs use that P70 to P75 did not
# confirm. Two scratch parts as in P70 (a 60 x 40 x 6 plate with a 6.2 hole, its wall named "Hole wall"; a 6 x 20 pin, its side named
# "Pin side") saved to <work_dir>\probes, a new assembly beside them with the plate fixed and four pins; then:
#   - swMateType_e CONCENTRIC, PARALLEL, ANGLE, LOCK and swMateAlign_e ANTI_ALIGNED by name;
#   - IFeature.GetSpecificFeature2 on a component's "Reference" node (is it the IComponent2?);
#   - IComponent2.GetCorresponding on a face named in the part, IEntity.GetComponent on the result; the part's Origin feature, its
#     specific feature and sketch point, and GetCorresponding on each;
#   - CreateMateData for concentric, parallel, angle and lock: which interop interface the object is, with its properties (lib/Asm.cs
#     casts to it since 2026-12-12);
#   - a concentric (named faces), a parallel (Front planes) and a 2 mm distance on pin 1, set through the interface properties by
#     reflection else IDispatch ("ok (interface)" = the typed cast works), and the pin's constrained status (3 expected); a
#     coincident (Top planes) and a 30 deg angle (Front planes) on pin 2, and D1@<angle mate> (its system value and dimension type);
#     a lock of pin 3 to the plate;
#   - each mate's type name (GetTypeName2) and its IMate2 read late, with whether the objects are IMate2 and IMateEntity2 (lib/AsmRead.cs
#     casts to them since 2026-12-12): Type, GetMateEntityCount, MateEntity(i).ReferenceComponent and ReferenceType2;
#   - Select4 + DeleteSelection2 on a component (pin 4); ICustomPropertyManager.Delete2 late; EditRebuild3 on a part document that is
#     loaded as a component and not active;
#   - R2 (review 2026-12-12): pin 2's FeatureManager node renamed with 'Allow component files to be renamed from FeatureManager tree'
#     (swUserPreferenceToggle_e.swFeatureManagerEnableRenamingComponent, 633 in lib/Asm.cs) turned on: the component's and its
#     document's GetPathName, the title and the two file names on disk before, after, and after a rebuild; then renamed back and the
#     option put back. P70d renamed with the option on but read Name2 only; Asm.Insert now holds it off and refuses a path change.
#   then sw_inspect and sw_check health read the mates, none of which has an Asm record. Nothing is saved after the empty assembly:
#   everything is closed with discard.
import ntpath

from host import work

D = work("probes")
PLATE = ntpath.join(D, "p78_plate.SLDPRT")
PIN = ntpath.join(D, "p78_pin.SLDPRT")
ASM = ntpath.join(D, "p78_asm.SLDASM")

PLATE_BUILD = r"""
Par.Set("plate_w", 60); Par.Set("plate_d", 40); Par.Set("plate_t", 6); Par.Set("hole_d", 6.2);
SkSketch s = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 60, 40); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 60).Bind("plate_w"); s.Length(r.Left, "plate_d", 40).Bind("plate_d");
SkCircle h = s.Circle(0, 0, 6.2); s.Coincident(h.Center, s.Origin); s.Dia(h, "hole_d", 6.2).Bind("hole_d");
s.Close();
Ft.Extrude("Plate", "Plate sketch", Ft.Blind("plate_t"));
Pick.Name(Pick.CylFaces("Plate", 1)[0], "Hole wall");
"""

PIN_BUILD = r"""
Par.Set("pin_d", 6); Par.Set("pin_h", 20);
SkSketch s = Sk.Begin("Top Plane", "Pin sketch").For(Sk.Use.Boss);
SkCircle c = s.Circle(0, 0, 6); s.Coincident(c.Center, s.Origin); s.Dia(c, "pin_d", 6).Bind("pin_d");
s.Close();
Ft.Extrude("Pin", "Pin sketch", Ft.Blind("pin_h"));
Pick.Name(Pick.CylFaces("Pin", 1)[0], "Pin side");
"""

HELPERS = r"""
static string Msg(Exception e) { return e.GetType().Name + ": " + (e.InnerException != null ? e.InnerException.Message : e.Message); }
static string Safe(Func<object> f) { try { object o = f(); return o == null ? "null" : o.ToString(); } catch (Exception e) { return "EXC " + Msg(e); } }
static object Try(Func<object> f) { try { return f(); } catch { return null; } }
static object L(object o, string m, params object[] a) { return o.GetType().InvokeMember(m, System.Reflection.BindingFlags.InvokeMethod | System.Reflection.BindingFlags.GetProperty, null, o, a); }
static string Kind(object o) {
  if (o == null) return "null";
  if (o is IFace2) return "IFace2"; if (o is IFeature) return "IFeature [" + ((IFeature)o).GetTypeName2() + "]"; if (o is ISketchPoint) return "ISketchPoint";
  if (o is IComponent2) return "IComponent2 " + ((IComponent2)o).Name2; if (o is ISketch) return "ISketch"; if (o is IRefPlane) return "IRefPlane";
  return o.GetType().Name;
}
static IComponent2 Add(string p, double x, double y, double z) {
  double[] xf = new double[16]; xf[0] = 1; xf[4] = 1; xf[8] = 1; xf[9] = x / 1000.0; xf[10] = y / 1000.0; xf[11] = z / 1000.0; xf[12] = 1;
  object[] r = ((IAssemblyDoc)doc).AddComponents3(new string[] { p }, xf, new string[] { "" }) as object[];
  return r == null || r.Length == 0 ? null : r[0] as IComponent2;
}
static object Wrap(params object[] xs) {
  System.Runtime.InteropServices.DispatchWrapper[] w = new System.Runtime.InteropServices.DispatchWrapper[xs.Length];
  for (int i = 0; i < xs.Length; i++) w[i] = new System.Runtime.InteropServices.DispatchWrapper(xs[i]);
  return w;
}
// As lib/Asm.cs LateSet did before 2026-12-12: the interop interface's property by reflection, else IDispatch.
static string Set(object md, string iface, string prop, object v) {
  string how = "";
  try {
    Type t = typeof(IModelDoc2).Assembly.GetType("SolidWorks.Interop.sldworks." + iface);
    System.Reflection.PropertyInfo pi = t == null ? null : t.GetProperty(prop);
    if (t == null) how = "no type " + iface + "; "; else if (pi == null) how = "no property " + iface + "." + prop + "; "; else { pi.SetValue(md, v, null); return "ok (interface)"; }
  } catch (Exception e) { how = "interface " + Msg(e) + "; "; }
  try { md.GetType().InvokeMember(prop, System.Reflection.BindingFlags.SetProperty, null, md, new object[] { v }); return how + "ok (IDispatch)"; }
  catch (Exception e) { return how + "IDispatch " + Msg(e); }
}
static string Ifaces(object md) {
  if (md == null) return "";
  List<string> r = new List<string>();
  foreach (string n in new string[] { "ICoincidentMateFeatureData", "IConcentricMateFeatureData", "IDistanceMateFeatureData", "IParallelMateFeatureData", "IAngleMateFeatureData", "ILockMateFeatureData" }) {
    Type t = typeof(IModelDoc2).Assembly.GetType("SolidWorks.Interop.sldworks." + n);
    if (t == null) { r.Add(n + " (no such type)"); continue; }
    bool isIt = false; try { isIt = t.IsInstanceOfType(md); } catch { }
    if (isIt) r.Add(n + " {" + string.Join(", ", t.GetProperties().Select(p => p.Name + ":" + p.PropertyType.Name).ToArray()) + "}");
  }
  return r.Count == 0 ? ", none of the mate data interfaces" : ", " + string.Join("; ", r.ToArray());
}
static string Err(IFeature f) { if (f == null) return "-"; bool w; int c = f.GetErrorCode2(out w); return c + (w ? " (warning)" : ""); }
static string Where(IComponent2 c) {
  if (c == null) return "no component";
  double[] t = (double[])((IMathTransform)c.Transform2).ArrayData;
  return c.Name2 + " at (" + Math.Round(t[9] * 1000, 3) + ", " + Math.Round(t[10] * 1000, 3) + ", " + Math.Round(t[11] * 1000, 3) + ") mm, x axis (" + Math.Round(t[0], 4) + ", " + Math.Round(t[1], 4) + ", " + Math.Round(t[2], 4) +
    "), fixed " + c.IsFixed() + ", constrained status " + Safe(() => c.GetConstrainedStatus());
}
static IFeature FirstOfType(IModelDoc2 d, string type) { IFeature f = (IFeature)d.FirstFeature(); while (f != null) { if (f.GetTypeName2() == type) return f; f = (IFeature)f.GetNextFeature(); } return null; }
static object Datum(IComponent2 c, string name) { IModelDoc2 d = (IModelDoc2)c.GetModelDoc2(); return c.GetCorresponding(((IPartDoc)d).FeatureByName(name)); }
// IMate2 read late; lib/AsmRead.cs MateEnds reads a mate it has no record of through IMate2 and IMateEntity2 typed (2026-12-12).
static string MateRead(IFeature m) {
  if (m == null) return "no mate";
  object sp = Try(() => m.GetSpecificFeature2());
  string s = "'" + m.Name + "' [" + m.GetTypeName2() + "] specific " + Kind(sp) + (sp is IMate2 ? " (is IMate2)" : " (not IMate2)");
  if (sp == null) return s;
  s += ", Type " + Safe(() => L(sp, "Type"));
  int n = -1; try { n = Convert.ToInt32(L(sp, "GetMateEntityCount")); } catch (Exception e) { return s + ", GetMateEntityCount EXC " + Msg(e); }
  s += ", " + n + " entities:";
  for (int i = 0; i < n; i++) {
    int k = i; object me = Try(() => L(sp, "MateEntity", k));
    if (me == null) { s += " [MateEntity(" + k + ") null]"; continue; }
    object rc = Try(() => L(me, "ReferenceComponent"));
    s += " [" + (me is IMateEntity2 ? "IMateEntity2" : "not IMateEntity2") + ", component " + (rc is IComponent2 ? ((IComponent2)rc).Name2 : Kind(rc)) + ", ReferenceType2 " + Safe(() => L(me, "ReferenceType2")) + "]";
  }
  return s;
}
static IFeature Name(IFeature f, string name) { if (f != null) { try { f.Name = name; } catch { } } return f; }
"""

R1 = r"""
IAssemblyDoc asm = (IAssemblyDoc)doc;
Type mt = typeof(swMateType_e);
foreach (string en in new string[] { "swMateCOINCIDENT", "swMateCONCENTRIC", "swMateDISTANCE", "swMateANGLE", "swMatePARALLEL", "swMateLOCK" })
  print("P78 swMateType_e." + en + " = " + Safe(() => Convert.ToInt32(Enum.Parse(mt, en))));
print("P78 swMateAlign_e.swMateAlignANTI_ALIGNED = " + Safe(() => Convert.ToInt32(Enum.Parse(typeof(swMateAlign_e), "swMateAlignANTI_ALIGNED"))));

IComponent2 plate = Add(@"__PLATE__", 0, 0, 0), pin = Add(@"__PIN__", 0, 30, 0), pin2 = Add(@"__PIN__", 40, 30, 0), pin3 = Add(@"__PIN__", -40, 30, 0), pin4 = Add(@"__PIN__", 0, 30, 60);
plate.Select4(false, null, false); asm.FixComponent(); doc.ClearSelection2(true); doc.EditRebuild3();
print(Where(plate)); print(Where(pin)); print(Where(pin2)); print(Where(pin3)); print(Where(pin4));
IModelDoc2 pinDoc = (IModelDoc2)pin.GetModelDoc2(), plateDoc = (IModelDoc2)plate.GetModelDoc2();

// Reference nodes
try {
  IFeature node = (IFeature)doc.FirstFeature();
  while (node != null) {
    if (node.GetTypeName2() == "Reference") {
      IFeature nd = node; object spec = Try(() => nd.GetSpecificFeature2()); IComponent2 sc = spec as IComponent2;
      print("P78 Reference node '" + nd.Name + "': GetSpecificFeature2 " + Kind(spec) + (sc != null ? ", IsSame as pin 1: " + Safe(() => app.IsSame(sc, pin)) : ""));
    }
    node = (IFeature)node.GetNextFeature();
  }
} catch (Exception ex1) { print("P78 Reference nodes: EXC " + Msg(ex1)); }

// named faces and the origin
object pinSide = null, hole = null, pinSideA = null, holeA = null;
try {
  pinSide = ((IPartDoc)pinDoc).GetEntityByName("Pin side", 2); hole = ((IPartDoc)plateDoc).GetEntityByName("Hole wall", 2);
  print("P78 named faces in the parts: Pin side " + Kind(pinSide) + ", Hole wall " + Kind(hole));
  object ps = pinSide, hw = hole;
  pinSideA = Try(() => pin.GetCorresponding(ps)); holeA = Try(() => plate.GetCorresponding(hw));
  print("P78 GetCorresponding on a face: pin 1 " + Kind(pinSideA) + ", plate " + Kind(holeA));
  object psa = pinSideA;
  print("P78 IEntity.GetComponent on it: " + Safe(() => { object gc = L(psa, "GetComponent"); return gc is IComponent2 ? ((IComponent2)gc).Name2 : Kind(gc); }) +
    "; typed (lib/Asm.cs End): " + (psa is IEntity ? Safe(() => { object gc = ((IEntity)psa).GetComponent(); return gc is IComponent2 ? ((IComponent2)gc).Name2 : Kind(gc); }) : "not an IEntity"));
} catch (Exception ex2) { print("P78 faces: EXC " + Msg(ex2)); }
try {
  IFeature of = FirstOfType(pinDoc, "OriginProfileFeature");
  object ospec = of == null ? null : Try(() => of.GetSpecificFeature2());
  ISketch osk = ospec as ISketch; object[] ops = osk == null ? null : Try(() => osk.GetSketchPoints2()) as object[];
  print("P78 origin: feature " + (of == null ? "none" : of.Name) + ", specific " + Kind(ospec) + ", sketch points " + (ops == null ? "null" : ops.Length.ToString()));
  object opA = ops != null && ops.Length > 0 ? Try(() => pin.GetCorresponding(ops[0])) : null;
  object ofA = of == null ? null : Try(() => pin.GetCorresponding(of));
  print("P78 GetCorresponding on the origin sketch point: " + Kind(opA) + "; on the Origin feature: " + Kind(ofA) + " (lib/Asm.cs takes only an ISketchPoint since 2026-12-12)");
} catch (Exception ex3) { print("P78 origin: EXC " + Msg(ex3)); }

// what CreateMateData gives
foreach (string mn in new string[] { "swMateCONCENTRIC", "swMatePARALLEL", "swMateANGLE", "swMateLOCK" }) {
  int mtv = -1; try { mtv = Convert.ToInt32(Enum.Parse(mt, mn)); } catch { }
  object probe = mtv < 0 ? null : Try(() => asm.CreateMateData(mtv));
  print("P78 CreateMateData(" + mn + " = " + mtv + "): " + Kind(probe) + Ifaces(probe));
}

// pin 1: concentric (named faces), parallel (Front planes), 2 mm distance (Top planes)
object plateFront = null, plateTop = null;
try {
  plateFront = Datum(plate, "Front Plane"); plateTop = Datum(plate, "Top Plane");
  object cData = asm.CreateMateData(Convert.ToInt32(Enum.Parse(mt, "swMateCONCENTRIC")));
  print("P78 concentric data: EntitiesToMate " + Set(cData, "IConcentricMateFeatureData", "EntitiesToMate", Wrap(pinSideA, holeA)) + "; MateAlignment " + Set(cData, "IConcentricMateFeatureData", "MateAlignment", 0));
  IFeature mC = Name(Try(() => asm.CreateMate(cData)) as IFeature, "P78 concentric"); doc.EditRebuild3();
  print("P78 concentric mate: " + MateRead(mC) + ", error " + Err(mC) + "; " + Where(pin));
  object pData = asm.CreateMateData(Convert.ToInt32(Enum.Parse(mt, "swMatePARALLEL")));
  print("P78 parallel data: EntitiesToMate " + Set(pData, "IParallelMateFeatureData", "EntitiesToMate", Wrap(Datum(pin, "Front Plane"), plateFront)) + "; MateAlignment " + Set(pData, "IParallelMateFeatureData", "MateAlignment", 0));
  IFeature mP = Name(Try(() => asm.CreateMate(pData)) as IFeature, "P78 parallel"); doc.EditRebuild3();
  print("P78 parallel mate: " + MateRead(mP) + ", error " + Err(mP) + "; " + Where(pin));
  IDistanceMateFeatureData dd = (IDistanceMateFeatureData)asm.CreateMateData((int)swMateType_e.swMateDISTANCE);
  dd.EntitiesToMate = Wrap(Datum(pin, "Top Plane"), plateTop); dd.MateAlignment = 0; dd.Distance = 0.002; dd.FlipDimension = false;
  IFeature mD = Name(Try(() => asm.CreateMate(dd)) as IFeature, "P78 lift"); doc.EditRebuild3();
  print("P78 distance mate: " + MateRead(mD) + ", error " + Err(mD) + "; pin 1 after concentric + parallel + distance: " + Where(pin) + " (3 = fully placed)");
} catch (Exception ex4) { print("P78 pin 1 mates: EXC " + Msg(ex4)); }

// pin 2: coincident Top/Top, then a 30 deg angle Front/Front
try {
  ICoincidentMateFeatureData cc = (ICoincidentMateFeatureData)asm.CreateMateData((int)swMateType_e.swMateCOINCIDENT);
  cc.EntitiesToMate = Wrap(Datum(pin2, "Top Plane"), plateTop); cc.MateAlignment = 0;
  IFeature mCc = Name(Try(() => asm.CreateMate(cc)) as IFeature, "P78 pin 2 on top"); doc.EditRebuild3();
  print("P78 coincident mate: " + MateRead(mCc) + ", error " + Err(mCc));
  object aData = asm.CreateMateData(Convert.ToInt32(Enum.Parse(mt, "swMateANGLE")));
  print("P78 angle data: EntitiesToMate " + Set(aData, "IAngleMateFeatureData", "EntitiesToMate", Wrap(Datum(pin2, "Front Plane"), plateFront)) + "; MateAlignment " + Set(aData, "IAngleMateFeatureData", "MateAlignment", 0) +
    "; Angle " + Set(aData, "IAngleMateFeatureData", "Angle", 30 * Math.PI / 180) + "; FlipDimension " + Set(aData, "IAngleMateFeatureData", "FlipDimension", false));
  IFeature mA = Name(Try(() => asm.CreateMate(aData)) as IFeature, "P78 angle"); doc.EditRebuild3();
  print("P78 angle mate: " + MateRead(mA) + ", error " + Err(mA) + "; " + Where(pin2) + " (x axis at 30 deg about Y expected)");
  print("P78 D1@P78 angle: " + Safe(() => { IDimension dim = doc.Parameter("D1@P78 angle") as IDimension; return dim == null ? "no such dimension" : ((double[])dim.GetSystemValue3(1, null))[0] + " (system value), dimension type " + dim.GetType(); }));
} catch (Exception ex5) { print("P78 pin 2 mates: EXC " + Msg(ex5)); }

// pin 3: lock to the plate
try {
  object lData = asm.CreateMateData(Convert.ToInt32(Enum.Parse(mt, "swMateLOCK")));
  print("P78 lock data: EntitiesToMate " + Set(lData, "ILockMateFeatureData", "EntitiesToMate", Wrap(pin3, plate)));
  IFeature mL = Name(Try(() => asm.CreateMate(lData)) as IFeature, "P78 lock"); doc.EditRebuild3();
  print("P78 lock mate: " + MateRead(mL) + ", error " + Err(mL) + "; " + Where(pin3));
} catch (Exception ex6) { print("P78 lock: EXC " + Msg(ex6)); }

// every mate's type name
try {
  IFeature g = FirstOfType(doc, "MateGroup"); IFeature sub = g == null ? null : (IFeature)g.GetFirstSubFeature();
  while (sub != null) { print("P78 mate '" + sub.Name + "' type " + sub.GetTypeName2() + ", error " + Err(sub)); sub = (IFeature)sub.GetNextSubFeature(); }
} catch (Exception ex7) { print("P78 mate list: EXC " + Msg(ex7)); }

// deleting a component, a custom property, rebuilding a component's document
try {
  int nBefore = asm.GetComponentCount(false);
  bool sel = pin4.Select4(false, null, false);
  bool del = doc.Extension.DeleteSelection2((int)swDeleteSelectionOptions_e.swDelete_Absorbed);
  doc.ClearSelection2(true); doc.EditRebuild3();
  print("P78 deleting pin 4: Select4 " + sel + ", DeleteSelection2 " + del + ", components " + nBefore + " -> " + asm.GetComponentCount(false));
} catch (Exception ex8) { print("P78 component delete: EXC " + Msg(ex8)); }
try {
  ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager("");
  pm.Add3("swmcp_mate:P78 probe", 30, "v1|probe", 1);
  string was = Rules.Prop(doc, "swmcp_mate:P78 probe");
  object gone = Try(() => pm.GetType().InvokeMember("Delete2", System.Reflection.BindingFlags.InvokeMethod, null, pm, new object[] { "swmcp_mate:P78 probe" }));
  print("P78 custom property 'swmcp_mate:P78 probe': written '" + was + "', Delete2 returned " + Kind(gone) + " " + gone + ", now reads " + (Rules.Prop(doc, "swmcp_mate:P78 probe") ?? "nothing"));
} catch (Exception ex9) { print("P78 custom property: EXC " + Msg(ex9)); }
print("P78 EditRebuild3 on the pin's document (loaded as a component, not active): " + Safe(() => pinDoc.EditRebuild3()));
doc.ClearSelection2(true);
"""


# R2: a rename of a component's node with the FeatureManager file-rename option on (lib/Asm.cs Rename holds it off). Saves nothing.
R2 = r"""
int opt = 633;
try { opt = Convert.ToInt32(Enum.Parse(typeof(swUserPreferenceToggle_e), "swFeatureManagerEnableRenamingComponent")); print("P78 swUserPreferenceToggle_e.swFeatureManagerEnableRenamingComponent = " + opt); }
catch (Exception e0) { print("P78 swFeatureManagerEnableRenamingComponent not in this interop (" + Msg(e0) + "); using 633"); }
bool was = app.GetUserPreferenceToggle(opt);
IComponent2 c = AsmRead.FindComp(doc, "p78_pin-2");
IFeature node = null;
if (c != null) { IFeature f = (IFeature)doc.FirstFeature(); while (f != null) { if (f.GetTypeName2() == "Reference" && string.Equals(f.Name, c.Name2, StringComparison.OrdinalIgnoreCase)) { node = f; break; } f = (IFeature)f.GetNextFeature(); } }
if (c == null || node == null) print("P78 rename: " + (c == null ? "no component p78_pin-2" : "no Reference node named " + c.Name2));
else {
  string n0 = c.Name2, p0 = c.GetPathName(), moved = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(p0), "P78 renamed pin.SLDPRT");
  Func<string, string> state = (at) => {
    IModelDoc2 cd = Try(() => c.GetModelDoc2()) as IModelDoc2;
    return "P78 rename, " + at + ": Name2 '" + Safe(() => c.Name2) + "', node '" + Safe(() => node.Name) + "', component GetPathName " + Safe(() => c.GetPathName()) +
      ", its document " + (cd == null ? "none" : Safe(() => cd.GetPathName()) + " (title " + Safe(() => cd.GetTitle()) + ", dirty " + Safe(() => cd.GetSaveFlag()) + ")") +
      ", on disk: " + System.IO.Path.GetFileName(p0) + " " + System.IO.File.Exists(p0) + ", " + System.IO.Path.GetFileName(moved) + " " + System.IO.File.Exists(moved) + "; option " + opt + " " + app.GetUserPreferenceToggle(opt);
  };
  print("P78 rename: option " + opt + " was " + was);
  print(state("before"));
  try {
    app.SetUserPreferenceToggle(opt, true);
    print("P78 rename: IFeature.Name = 'P78 renamed pin' with the option on: " + Safe(() => { node.Name = "P78 renamed pin"; return "set"; }));
    print(state("after"));
    doc.EditRebuild3();
    print(state("after EditRebuild3"));
    print("P78 rename back to '" + n0 + "' (option still on): " + Safe(() => { node.Name = n0; return "set"; }));
    doc.EditRebuild3();
    print(state("renamed back"));
  } catch (Exception e1) { print("P78 rename: EXC " + Msg(e1)); }
  finally { app.SetUserPreferenceToggle(opt, was); print("P78 rename: option " + opt + " put back to " + app.GetUserPreferenceToggle(opt)); }
}
doc.ClearSelection2(true);
"""


def fill(code):
    return code.replace("__PLATE__", PLATE).replace("__PIN__", PIN)


STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_exec", {"code": PLATE_BUILD, "render": False}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ("sw_session", {"action": "close", "name": PLATE, "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_exec", {"code": PIN_BUILD, "render": False}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": PIN, "overwrite": True}),
    ("sw_session", {"action": "close", "name": PIN, "discard": True}),
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": ASM, "overwrite": True}),
    ("sw_exec", {"code": fill(R1), "members": HELPERS, "timeout_s": 300, "render": False}),
    ("sw_exec", {"code": R2, "members": HELPERS, "timeout_s": 120, "render": False}),
    ("sw_inspect", {"sections": ["components"]}),
    ("sw_check", {"action": "health"}),
    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
    ("sw_status", {}),
]
