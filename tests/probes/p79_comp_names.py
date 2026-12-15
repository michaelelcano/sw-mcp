# P79 (docs/DESIGN.md X, Phase 10, 2026-12-12): why a component's name does not last. t28 and t29 on 2026-12-12: a component named on
# its FeatureManager node (IFeature.Name, PROBES P70) read its new name at once and through EditRebuild3, and lost it the next time
# a component was inserted into the assembly ('Base plate' -> 't28_plate-2', 'Pin' -> 't29_pin-2'); components inserted together
# and named afterwards kept their names until the next insert. The suspect is swUserPreferenceToggle_e.swExtRefUpdateCompNames (18,
# 'Update component names when documents are replaced'). The P78 parts (probes\p78_plate, p78_pin; run P78 first) go into a new
# assembly; each call prints every component's name and its node's name:
#   N1 insert the plate (AddComponents3), name it Alpha, rebuild; insert a pin: does Alpha last?
#   N2 a new call: the names again (does a name change between calls?)
#   N3 name the plate Alpha and the pin Bravo again; insert a pin with AddComponent5: does AddComponent5 do the same?
#   N4 option 18 off: name Alpha and Bravo, insert a pin (AddComponents3); option back as it was, insert a pin: does a name given
#      with the option off last through an insert with it on? Then IComponent2.Name2 = "Charlie" on the third with the option on and
#      off (P70 read that Name2 = x changes nothing; with which value of 18 was not noted).
#   then save, sw_inspect, close with discard. Option 18 is put back in a finally and the value printed.
#   N6 (a second assembly) three components named, one deleted (DeleteSelection2): do the others keep their names?
#   N7 AddComponent5 of a pin: placed where, and AddComponents3 after it (the plate is in memory as a component, so this does not
#      show whether AddComponent5 loads a file that is not).
import ntpath
import sys

from host import work

D = work("probes")
PLATE = ntpath.join(D, "p78_plate.SLDPRT")
PIN = ntpath.join(D, "p78_pin.SLDPRT")
ASM = ntpath.join(D, "p79_asm.SLDASM")
ASM2 = ntpath.join(D, "p79_asm2.SLDASM")

HELPERS = r"""
static string Msg(Exception e) { return e.GetType().Name + ": " + (e.InnerException != null ? e.InnerException.Message : e.Message); }
static string Safe(Func<object> f) { try { object o = f(); return o == null ? "null" : o.ToString(); } catch (Exception e) { return "EXC " + Msg(e); } }
static IComponent2 Add(string p, double x, double y, double z) {
  double[] xf = new double[16]; xf[0] = 1; xf[4] = 1; xf[8] = 1; xf[9] = x / 1000; xf[10] = y / 1000; xf[11] = z / 1000; xf[12] = 1;
  object[] got = ((IAssemblyDoc)doc).AddComponents3(new string[] { p }, xf, new string[] { "" }) as object[];
  doc.ClearSelection2(true); return got != null && got.Length > 0 ? got[0] as IComponent2 : null;
}
static List<IFeature> Nodes() {
  List<IFeature> r = new List<IFeature>(); IFeature f = doc.FirstFeature() as IFeature; int g = 0;
  while (f != null && g++ < 5000) { if (f.GetTypeName2() == "Reference") r.Add(f); f = f.GetNextFeature() as IFeature; }
  return r;
}
static IFeature NodeOf(IComponent2 c) {
  foreach (IFeature f in Nodes()) { object sp = null; try { sp = f.GetSpecificFeature2(); } catch { } if (sp != null && app.IsSame(sp, c) == 1) return f; }
  return null;
}
static string Ren(IComponent2 c, string name) {
  IFeature f = NodeOf(c); if (f == null) return "no node";
  try { f.Name = name; } catch (Exception e) { return "EXC " + Msg(e); }
  return "node now '" + f.Name + "', Name2 '" + Safe(() => c.Name2) + "'";
}
static string Names() {
  List<string> s = new List<string>();
  foreach (IFeature f in Nodes()) { object sp = null; try { sp = f.GetSpecificFeature2(); } catch { } IComponent2 c = sp as IComponent2; s.Add("'" + f.Name + "'" + (c == null ? " (no component)" : " = Name2 '" + c.Name2 + "' " + System.IO.Path.GetFileName(c.GetPathName()))); }
  return string.Join("; ", s.ToArray()) + "  [option 18 " + app.GetUserPreferenceToggle(18) + "]";
}
static IComponent2 ByName(string n) {
  foreach (IFeature f in Nodes()) if (f.Name == n) { object sp = null; try { sp = f.GetSpecificFeature2(); } catch { } return sp as IComponent2; }
  return null;
}
static IComponent2 ByFile(string stem, int k) {
  int i = 0;
  foreach (IFeature f in Nodes()) { object sp = null; try { sp = f.GetSpecificFeature2(); } catch { } IComponent2 c = sp as IComponent2; if (c != null && System.IO.Path.GetFileNameWithoutExtension(c.GetPathName()).Equals(stem, StringComparison.OrdinalIgnoreCase) && i++ == k) return c; }
  return null;
}
"""

N1 = r"""
print("P79 options: swExtRefUpdateCompNames (18) " + app.GetUserPreferenceToggle(18) + ", swExtRefAutoGenNames (17) " + app.GetUserPreferenceToggle(17) + ", 633 " + app.GetUserPreferenceToggle(633));
IComponent2 a = Add(@"__PLATE__", 0, 0, 0);
print("P79 N1 plate inserted: " + Names());
a.Select4(false, null, false); ((IAssemblyDoc)doc).FixComponent(); doc.ClearSelection2(true);
print("P79 N1 rename plate to Alpha: " + Ren(a, "Alpha"));
doc.EditRebuild3(); print("P79 N1 after EditRebuild3: " + Names());
IComponent2 b = Add(@"__PIN__", 0, 30, 0);
print("P79 N1 after inserting a pin (AddComponents3): " + Names() + "; plate Name2 by its object: " + Safe(() => a.Name2));
"""

N2 = r"""
print("P79 N2 a new call: " + Names());
"""

N3 = r"""
IComponent2 a = ByFile("p78_plate", 0), b = ByFile("p78_pin", 0);
print("P79 N3 rename plate to Alpha: " + Ren(a, "Alpha") + "; pin to Bravo: " + Ren(b, "Bravo"));
doc.EditRebuild3(); print("P79 N3 after EditRebuild3: " + Names());
IComponent2 c = ((IAssemblyDoc)doc).AddComponent5(@"__PIN__", 0, "", false, "", 0.04, 0.03, 0) as IComponent2; doc.ClearSelection2(true);
print("P79 N3 after inserting a pin (AddComponent5, " + (c == null ? "null" : c.Name2) + "): " + Names());
"""

N4 = r"""
bool was = app.GetUserPreferenceToggle(18);
try
{
  app.SetUserPreferenceToggle(18, false);
  IComponent2 a = ByFile("p78_plate", 0), b = ByFile("p78_pin", 0);
  print("P79 N4 option 18 off (" + app.GetUserPreferenceToggle(18) + "); rename plate to Alpha: " + Ren(a, "Alpha") + "; pin to Bravo: " + Ren(b, "Bravo"));
  doc.EditRebuild3(); print("P79 N4 after EditRebuild3: " + Names());
  Add(@"__PIN__", -40, 30, 0);
  print("P79 N4 after inserting a pin with option 18 off: " + Names());
  IComponent2 c = ByFile("p78_pin", 1);
  if (c != null) { string n0 = c.Name2; print("P79 N4 IComponent2.Name2 = 'Charlie' on " + n0 + " with option 18 off: " + Safe(() => { c.Name2 = "Charlie"; return "set"; }) + ", reads '" + c.Name2 + "'"); }
}
finally { app.SetUserPreferenceToggle(18, was); }
print("P79 N4 option 18 put back to " + app.GetUserPreferenceToggle(18) + ": " + Names());
Add(@"__PIN__", 0, 30, 60);
print("P79 N4 after inserting a pin with option 18 as it was: " + Names());
IComponent2 d = ByFile("p78_pin", 3);
if (d != null) { string n0 = d.Name2; print("P79 N4 IComponent2.Name2 = 'Delta' on " + n0 + " with option 18 as it was: " + Safe(() => { d.Name2 = "Delta"; return "set"; }) + ", reads '" + d.Name2 + "'"); }
doc.EditRebuild3(); print("P79 N4 after EditRebuild3: " + Names());
"""

N6 = r"""
// A second assembly, after the first was closed (so the part files are not in memory): delete and insert by AddComponent5.
IComponent2 a = Add(@"__PLATE__", 0, 0, 0), b = Add(@"__PIN__", 0, 30, 0), c = Add(@"__PIN__", 40, 30, 0);
print("P79 N6 rename: " + Ren(a, "Alpha") + "; " + Ren(b, "Bravo") + "; " + Ren(c, "Charlie"));
doc.EditRebuild3(); print("P79 N6 after EditRebuild3: " + Names());
doc.ClearSelection2(true); bool sel = c.Select4(false, null, false); bool del = doc.Extension.DeleteSelection2(1); doc.ClearSelection2(true);
print("P79 N6 after deleting Charlie (Select4 " + sel + ", DeleteSelection2 " + del + "): " + Names());
doc.EditRebuild3(); print("P79 N6 after EditRebuild3: " + Names());
"""

N7 = r"""
IModelDoc2 open1 = app.GetOpenDocumentByName(@"__PLATE__") as IModelDoc2;
print("P79 N7 the plate in memory: " + (open1 != null));
IComponent2 d = ((IAssemblyDoc)doc).AddComponent5(@"__PIN__", 0, "", false, "", 0, 0.05, 0) as IComponent2; doc.ClearSelection2(true);
print("P79 N7 AddComponent5 of the pin: " + (d == null ? "null" : d.Name2) + "; " + Names());
if (d != null) { MathTransform t = d.Transform2; double[] v = (double[])t.ArrayData; print("P79 N7 its origin at (" + Math.Round(v[9] * 1000, 3) + ", " + Math.Round(v[10] * 1000, 3) + ", " + Math.Round(v[11] * 1000, 3) + ") mm for AddComponent5 (0, 50, 0) mm"); }
IComponent2 e = Add(@"__PIN__", 0, 80, 0);
print("P79 N7 after AddComponents3 again: " + Names());
"""

N5 = r"""
print("P79 N5 after the save, a new call: " + Names() + "; option 18 " + app.GetUserPreferenceToggle(18));
"""


def fill(code):
    return code.replace("__PLATE__", PLATE).replace("__PIN__", PIN)


STEPS = [
    ("run", {"argv": [sys.executable, "-c", "import os, sys; sys.exit(0 if all(os.path.exists(p) for p in sys.argv[1:]) else 1)", PLATE, PIN], "timeout_s": 30}),
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": ASM, "overwrite": True}),
    ("sw_exec", {"code": fill(N1), "members": HELPERS, "timeout_s": 120, "render": False}),
    ("sw_exec", {"code": N2, "members": HELPERS, "timeout_s": 60, "render": False}),
    ("sw_exec", {"code": fill(N3), "members": HELPERS, "timeout_s": 120, "render": False}),
    ("sw_exec", {"code": fill(N4), "members": HELPERS, "timeout_s": 120, "render": False}),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": N5, "members": HELPERS, "timeout_s": 60, "render": False}),
    ("sw_inspect", {"sections": ["components"]}),
    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": ASM2, "overwrite": True}),
    ("sw_exec", {"code": fill(N6), "members": HELPERS, "timeout_s": 120, "render": False}),
    ("sw_exec", {"code": fill(N7), "members": HELPERS, "timeout_s": 120, "render": False}),
    ("sw_session", {"action": "close", "name": ASM2, "discard": True}),
    ("sw_status", {}),
]
