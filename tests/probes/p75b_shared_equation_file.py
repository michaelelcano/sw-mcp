# P75b (docs/DESIGN.md X5, M26, 2026-12-12): one linked equation file shared by two parts, which the SOLIDWORKS help warns against.
# On round one's scratch parts <work_dir>\probes\p70_plate.SLDPRT and p70_pin.SLDPRT: write p75b.equations.txt with two shared
# values, link it into both parts (FilePath, LinkToFile, UpdateValuesFromExternalEquationFile), then change one shared value in the
# plate's own equation manager, save the plate, and print the file and the pin's equations after each step: does linking or the
# plate's save write the plate's other equations into the file, and does the pin follow. Both parts are closed with discard
# afterwards; the plate's file is a scratch file that round one made.
import ntpath

from host import work

D = work("probes")
PLATE = ntpath.join(D, "p70_plate.SLDPRT")
PIN = ntpath.join(D, "p70_pin.SLDPRT")
EQ = ntpath.join(D, "p75b.equations.txt")

CODE = r"""
string eq = @"EQ";
System.IO.File.WriteAllText(eq, "\"shared_t\" = 6\r\n\"shared_h\" = 20\r\n");
Func<string> file = () => System.IO.File.ReadAllText(eq).Replace("\r\n", " | ");
Func<IModelDoc2, string> eqs = (d) => { IEquationMgr m = d.GetEquationMgr(); string s = ""; for (int i = 0; i < m.GetCount(); i++) s += " [" + m.get_Equation(i) + "]"; return s; };
IModelDoc2 plate = doc; string plateTitle = plate.GetTitle();
int e = 0, w = 0; IModelDoc2 pin = app.OpenDoc6(@"PIN", 1, 1, "", ref e, ref w);
int ae = 0; app.ActivateDoc3(plateTitle, false, 0, ref ae);
print("P75b opened pin: " + (pin == null ? "null, error " + e : pin.GetTitle()));
foreach (IModelDoc2 d in new IModelDoc2[] { plate, pin }) {
  IEquationMgr m = d.GetEquationMgr(); m.FilePath = eq; m.LinkToFile = true; bool u = m.UpdateValuesFromExternalEquationFile(); d.EditRebuild3();
  print("P75b linked " + d.GetTitle() + ": update " + u + ", equations" + eqs(d) + "\nP75b   file now: " + file());
}
IEquationMgr pm = plate.GetEquationMgr(); int idx = -1;
for (int i = 0; i < pm.GetCount(); i++) if (pm.get_Equation(i).Replace(" ", "").StartsWith("\"shared_t\"=")) idx = i;
print("P75b plate's shared_t at index " + idx);
if (idx >= 0) { try { pm.set_Equation(idx, "\"shared_t\" = 8"); } catch (Exception x) { print("P75b set_Equation EXC " + x.Message); } }
plate.EditRebuild3();
print("P75b after the plate's own edit: plate" + eqs(plate) + "\nP75b   file: " + file());
int se = 0, sw = 0; bool saved = plate.Save3(1, ref se, ref sw);
print("P75b plate Save3: " + saved + " (" + se + "/" + sw + ")\nP75b   file after save: " + file());
pin.ForceRebuild3(false);
print("P75b pin after a rebuild:" + eqs(pin));
IEquationMgr nm = pin.GetEquationMgr(); bool u2 = nm.UpdateValuesFromExternalEquationFile(); pin.EditRebuild3();
print("P75b pin after UpdateValuesFromExternalEquationFile (" + u2 + "):" + eqs(pin));
"""

STEPS = [
    ("sw_session", {"action": "open", "path": PLATE}),
    ("expect_error", False),
    ("sw_exec", {"code": CODE.replace('@"EQ"', '@"' + EQ + '"').replace('@"PIN"', '@"' + PIN + '"'), "timeout_s": 180}),
    ("sw_session", {"action": "close", "name": "p70_pin", "discard": True}),
    ("sw_session", {"action": "close", "name": "p70_plate", "discard": True}),
]
