# Phase 0 probe P8, second pass: links on dimensions that are really linked (p04's links failed because plate_w never existed:
# IEquationMgr.Add3 returns -1 in-process, Add2 works). Works on p03_params.SLDPRT (scratch).
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP
import p04_equations as P4

CODE = r'''
IEquationMgr em = EM();
print("add plate_w: " + em.Add2(-1, "\"plate_w\" = 140mm", true) + ", plate_t: " + em.Add2(-1, "\"plate_t\" = 6mm", true));
print("link plate_wd: " + em.Add2(-1, "\"plate_wd@Base profile\" = \"plate_w\"", true) + ", depth: " + em.Add2(-1, "\"depth@Plate\" = \"plate_t\"", true));
print("link with expression: " + em.Add2(-1, "\"hole_x@Base profile\" = \"plate_w\" / 2 - 10", true));
doc.EditRebuild3(); print("values: plate_wd " + Dv("plate_wd@Base profile") + ", depth " + Dv("depth@Plate") + ", hole_x " + Dv("hole_x@Base profile"));
IDimension w = (IDimension)doc.Parameter("plate_wd@Base profile"); print("linked: driven state " + w.DrivenState + ", ReadOnly " + w.ReadOnly);
int sv = w.SetSystemValue3(mm(160), 1, null); print("SetSystemValue3(160) on linked: return " + sv + ", value before rebuild " + Dv("plate_wd@Base profile")); doc.EditRebuild3(); print("   after rebuild " + Dv("plate_wd@Base profile")); print(Eqs());
w.Name = "plate_width"; print("renamed linked dimension: " + w.FullName); print(Eqs());
int k = em.Add2(-1, "\"__eval\" = \"plate_w\" / 2 + 1", true); print("__eval at " + k + " = " + em.get_Value(k)); print("delete __eval: " + em.Delete(k));
int a = em.Add2(-1, "\"half_angle\" = \"tilt\" / 2", true); print("angle expression at " + a + " = " + em.get_Value(a));
// delete the feature that owns a linked dimension: what is left?
IFeature ex = Feat("Plate"); doc.ClearSelection2(true); ex.Select2(false, 0); print("delete Plate: " + doc.Extension.DeleteSelection2(0)); doc.EditRebuild3(); print(Eqs());
for (int i = 0; i < em.GetCount(); i++) print("   [" + i + "] value " + em.get_Value(i) + ", disabled " + em.get_Disabled(i) + ", suppressed " + em.get_Suppression(i));
print("EvaluateAll: " + em.EvaluateAll() + ", status " + em.Status);
'''
STEPS = [
    ("sw_session", {"action": "open", "path": P4.PART}),
    ("sw_exec", {"code": CODE, "members": P4.MEMBERS, "timeout_s": 60}),
    RESTORE_STEP,
    ("sw_session", {"action": "save"}),
    ("sw_status", {}),
]
