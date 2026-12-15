# P47 (2026-12-11): what IEquationMgr.get_Disabled(i) reports. sw_check health (E1) read it as "9 of 10 equations disabled" on a freshly
# built plate whose parameters demonstrably drive it, the same "every equation but the first" pattern PROBES P8 recorded after a delete.
# This reads Disabled, Suppression and Status on a clean part, changes the value of a parameter that reads "disabled" and checks the
# geometry follows, then disables one equation explicitly and checks that it stops following. Scratch part, closed at the end.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK

PART = WORK + r"\p47_eq.SLDPRT"

MEMBERS = r"""
static string Row(IEquationMgr em, int i)
{
    string d = "?", s = "?";
    try { d = em.get_Disabled(i).ToString(); } catch (Exception e) { d = "throws " + e.GetType().Name; }
    try { s = em.get_Suppression(i).ToString(); } catch (Exception e) { s = "throws " + e.GetType().Name; }
    return "  " + i + ": " + em.get_Equation(i) + "  Disabled(" + i + ") = " + d + ", Suppression(" + i + ") = " + s;
}
static void Table(IModelDoc2 doc, string tag)
{
    IEquationMgr em = doc.GetEquationMgr() as IEquationMgr;
    print(tag + ": GetCount " + em.GetCount() + ", Status " + em.Status);
    for (int i = 0; i < em.GetCount(); i++) print(Row(em, i));
}
static double Vol(IModelDoc2 doc)
{
    IMassProperty2 m = doc.Extension.CreateMassProperty2() as IMassProperty2; m.UseSystemUnits = true; return m.Volume * 1e9;
}
static int Index(IEquationMgr em, string lhs)
{
    for (int i = 0; i < em.GetCount(); i++) if (em.get_Equation(i).Replace(" ", "").StartsWith("\"" + lhs + "\"=")) return i;
    throw new Exception("no equation for " + lhs);
}
"""

BUILD = r"""
Par.Set("pw", 100, note: "plate width"); Par.Set("pd", 50, note: "plate depth"); Par.Set("pt", 10, note: "plate thickness");
SkSketch p = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = p.CornerRect(0, 0, 100, 50);
p.Coincident(r.BL, p.Origin);
p.Length(r.Bottom, "pw", 100).Bind("pw");
p.Length(r.Left, "pd", 50).Bind("pd");
p.Close();
Ft.Extrude("Plate", "Plate sketch", Ft.Blind("pt"));
"""

PROBE = r"""
Table(doc, "after the build");
print("volume " + Ctx.N(Vol(doc)));
IEquationMgr em = doc.GetEquationMgr() as IEquationMgr;
int ipd = Index(em, "pd");
print("pd is equation " + ipd + "; Disabled reads " + em.get_Disabled(ipd));
em.set_Equation(ipd, "\"pd\" = 60mm"); int ev = em.EvaluateAll(); doc.EditRebuild3();
print("pd -> 60 through the equation (EvaluateAll " + ev + "): volume " + Ctx.N(Vol(doc)) + " (follows if 60000)");
Table(doc, "after the pd change");
int ipt = Index(em, "pt");
em.set_Disabled(ipt, true); print("set_Disabled(" + ipt + ", true); reads " + em.get_Disabled(ipt));
em.set_Equation(ipt, "\"pt\" = 20mm"); ev = em.EvaluateAll(); doc.EditRebuild3();
print("pt -> 20 while explicitly disabled (EvaluateAll " + ev + "): volume " + Ctx.N(Vol(doc)) + " (120000 if it still follows, 60000 if not)");
Table(doc, "after disabling pt");
em.set_Disabled(ipt, false); ev = em.EvaluateAll(); doc.EditRebuild3();
print("set_Disabled(" + ipt + ", false) (EvaluateAll " + ev + "): volume " + Ctx.N(Vol(doc)));
Table(doc, "at the end");
"""

STEPS = [
    ("sw_api_docs", {"query": "IEquationMgr.Disabled;IEquationMgr.Suppression;IEquationMgr.Status"}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("sw_exec", {"code": PROBE, "members": MEMBERS}),
    ("sw_session", {"action": "close", "name": "p47_eq", "discard": True}),
]
