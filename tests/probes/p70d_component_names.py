# P70d (round four, docs/DESIGN.md X1, 2026-12-12): naming component instances. IComponent2.Name2 = x changed nothing in rounds two and
# three, with swExtRefUpdateCompNames off and with swFeatureManagerEnableRenamingComponent (633) on. This tries the component's own
# FeatureManager node (an IFeature of type "Reference") renamed through IFeature.Name, with 633 off and on (put back afterwards), and
# whether a name holds after a rebuild. On round one's saved p70_asm.SLDASM, closed with discard.
import ntpath

from host import work

ASM = ntpath.join(work("probes"), "p70_asm.SLDASM")

CODE = r"""
int t = (int)swUserPreferenceToggle_e.swFeatureManagerEnableRenamingComponent;
bool was = app.GetUserPreferenceToggle(t);
Func<string> names = () => { string s = ""; object[] cs = (object[])((IAssemblyDoc)doc).GetComponents(true); foreach (object o in cs) s += " " + ((IComponent2)o).Name2; return s; };
Func<string, IFeature> node = (start) => { IFeature f = (IFeature)doc.FirstFeature(); while (f != null) { if (f.GetTypeName2() == "Reference" && f.Name.StartsWith(start)) return f; f = (IFeature)f.GetNextFeature(); } return null; };
print("P70d components:" + names());
for (int pass = 0; pass < 2; pass++) {
  app.SetUserPreferenceToggle(t, pass == 1);
  IFeature f = node(pass == 0 ? "p70_plate" : "p70_pin");
  string want = pass == 0 ? "Base plate" : "Pin";
  string r;
  try { if (f == null) r = "no node"; else { string before = f.Name; f.Name = want; r = before + " -> IFeature.Name now " + f.Name; } } catch (Exception e) { r = "EXC " + e.Message; }
  print("P70d 633 " + (pass == 1) + ": " + r + "; components:" + names());
}
app.SetUserPreferenceToggle(t, was);
doc.EditRebuild3();
print("P70d after rebuild, 633 back to " + app.GetUserPreferenceToggle(t) + ":" + names());
"""

STEPS = [
    ("sw_session", {"action": "open", "path": ASM}),
    ("expect_error", False),
    ("sw_exec", {"code": CODE, "timeout_s": 120}),
    ("sw_session", {"action": "close", "name": "p70_asm", "discard": True}),
]
