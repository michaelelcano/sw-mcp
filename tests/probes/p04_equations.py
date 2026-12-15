# Phase 0 probe P8 again (docs/DESIGN.md section 6): IEquationMgr.Add3(-1, text, true, 2, null) returned -1 and added nothing in p03.
# Try the other ways of adding a global variable and a dimension link, read units and comments back, evaluate an expression through a
# temporary variable, and see what a linked dimension and a broken equation report. Works on p03_params.SLDPRT (scratch).
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, MEMBERS as BASE, RESTORE_STEP

PART = WORK + r"\p03_params.SLDPRT"
MEMBERS = BASE + r'''
static IEquationMgr EM() { return (IEquationMgr)doc.GetEquationMgr(); }
static string Eqs() { IEquationMgr em = EM(); StringBuilder b = new StringBuilder("equations " + em.GetCount() + ", status " + em.Status + ", angular units " + em.AngularEquationUnits + ", auto solve order " + em.AutomaticSolveOrder + ", auto rebuild " + em.AutomaticRebuild + ":");
  for (int i = 0; i < em.GetCount(); i++) b.AppendFormat(CultureInfo.InvariantCulture, "\n     [{0}] {1}   value {2}  global {3}  config option {4}", i, em.get_Equation(i), em.get_Value(i), em.get_GlobalVariable(i), em.GetConfigurationOption(i)); return b.ToString(); }
static void Try(string label, Func<int> f) { int r; try { r = f(); } catch (Exception e) { print(label + " threw " + e.GetType().Name + ": " + e.Message); return; } print(label + " = " + r + "  (count now " + EM().GetCount() + ", status " + EM().Status + ")"); }
static double Dv(string n) { IDimension d = doc.Parameter(n) as IDimension; if (d == null) return double.NaN; return ((double[])d.GetSystemValue3(1, null))[0] * 1000; }
'''

ADD = r'''
IEquationMgr em = EM(); print(Eqs());
Try("Add3(GetCount(), plate_w = 130mm, all configs)", () => em.Add3(em.GetCount(), "\"plate_w\" = 130mm", true, 2, null));
Try("Add3(-1, plate_h = 80mm, this config)", () => em.Add3(-1, "\"plate_h\" = 80mm", true, 1, null));
Try("Add3(GetCount(), plate_t = 6, this config)", () => em.Add3(em.GetCount(), "\"plate_t\" = 6", true, 1, null));
Try("Add2(GetCount(), hole_dia = 10mm)", () => em.Add2(em.GetCount(), "\"hole_dia\" = 10mm", true));
Try("Add2(-1, bore = 20mm 'bore for the bearing)", () => em.Add2(-1, "\"bore\" = 20mm 'bore for the bearing", true));
Try("Add(GetCount(), hx = 60)", () => em.Add(em.GetCount(), "\"hx\" = 60"));
Try("Add2(GetCount(), tilt = 30deg)", () => em.Add2(em.GetCount(), "\"tilt\" = 30deg", true));
Try("Add2(GetCount(), n_holes = 4)", () => em.Add2(em.GetCount(), "\"n_holes\" = 4", true));
Try("Add2(GetCount(), half_w = plate_w / 2)", () => em.Add2(em.GetCount(), "\"half_w\" = \"plate_w\" / 2", true));
print(Eqs());
'''

LINK = r'''
IEquationMgr em = EM();
print("before: plate_width " + Dv("plate_width@Plate profile") + ", depth " + Dv("depth@Plate") + ", hole_d " + Dv("hole_d@Plate profile"));
Try("link plate_width@Plate profile = plate_w", () => em.Add2(em.GetCount(), "\"plate_width@Plate profile\" = \"plate_w\"", true));
Try("link depth@Plate = plate_t", () => em.Add2(em.GetCount(), "\"depth@Plate\" = \"plate_t\"", true));
Try("link hole_d@Plate profile = hole_dia", () => em.Add2(em.GetCount(), "\"hole_d@Plate profile\" = \"hole_dia\"", true));
Try("link D1@Lid plane = plate_t * 4", () => em.Add2(em.GetCount(), "\"D1@Lid plane\" = \"plate_t\" * 4", true));
doc.EditRebuild3();
print("after: plate_width " + Dv("plate_width@Plate profile") + ", depth " + Dv("depth@Plate") + ", hole_d " + Dv("hole_d@Plate profile") + ", lid " + Dv("D1@Lid plane"));
print(Eqs());
IDimension w = (IDimension)doc.Parameter("plate_width@Plate profile");
print("linked dimension: driven state " + w.DrivenState + ", ReadOnly " + w.ReadOnly);
int sv = w.SetSystemValue3(mm(150), 1, null); doc.EditRebuild3(); print("SetSystemValue3(150) on the linked dimension: return " + sv + ", value now " + Dv("plate_width@Plate profile"));
// change the variable through set_Equation, keeping the unit and comment style
for (int i = 0; i < em.GetCount(); i++) if (em.get_Equation(i).StartsWith("\"plate_w\"")) em.set_Equation(i, "\"plate_w\" = 140mm");
em.EvaluateAll(); doc.EditRebuild3(); print("plate_w -> 140mm: plate_width " + Dv("plate_width@Plate profile"));
// evaluate an expression with a temporary variable
int k = em.Add2(em.GetCount(), "\"__eval\" = \"plate_w\" / 2 + 1", true); print("__eval added at " + k + ": value " + em.get_Value(em.GetCount() - 1) + " (index " + (em.GetCount() - 1) + ")");
for (int i = em.GetCount() - 1; i >= 0; i--) if (em.get_Equation(i).StartsWith("\"__eval\"")) print("delete __eval: " + em.Delete(i));
// a broken equation
Try("broken = nothere * 2", () => em.Add2(em.GetCount(), "\"broken\" = \"nothere\" * 2", true));
print(Eqs());
for (int i = em.GetCount() - 1; i >= 0; i--) if (em.get_Equation(i).StartsWith("\"broken\"")) print("delete broken: " + em.Delete(i));
// renames: does the equation text follow?
w.Name = "plate_wd"; print("dimension renamed to plate_wd: " + w.FullName); print(Eqs());
Feat("Plate profile").Name = "Base profile"; print("sketch renamed back to Base profile: " + w.FullName); doc.EditRebuild3(); print(Eqs());
'''

# Deleting a feature whose dimension is linked: prompt? what is left in the table?
DELETE = r'''
IEquationMgr em = EM(); print(Eqs());
IFeature pl = Feat("Lid plane"); doc.ClearSelection2(true); pl.Select2(false, 0);
bool ok = doc.Extension.DeleteSelection2(0); print("DeleteSelection2 Lid plane: " + ok + "; feature still there: " + (Feat("Lid plane") != null));
doc.EditRebuild3(); print(Eqs());
'''

STEPS = [
    ("sw_session", {"action": "open", "path": PART}),
    ("sw_exec", {"code": ADD, "members": MEMBERS, "timeout_s": 60}),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": LINK, "members": MEMBERS, "timeout_s": 60}),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": DELETE, "members": MEMBERS, "timeout_s": 60}),
    RESTORE_STEP,
    ("sw_session", {"action": "save"}),
    ("sw_inspect", {"sections": ["equations", "dimensions"]}),
]
