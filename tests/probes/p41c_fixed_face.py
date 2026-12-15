# P41c (2026-12-12): P41b found that any cut made before a sketched bend makes IFeatureManager.CreateFeature return null (the same
# bend made first, then the hole, works). Does handing the fixed face itself to ISketchedBendFeatureData.SetFixedFace (its last
# argument, null in Ft.SketchedBend) or selecting it with mark 1 make the bend on a plate with a hole?
# Scratch part <work_dir>\probes\p41c.SLDPRT, closed discarding.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402
from p41b_sketched_bend_null import MEMBERS as P41B  # noqa: E402

PART = WORK + r"\p41c.SLDPRT"

MEMBERS = P41B + r"""
static string Attempt(string tag, Func<ISketchedBendFeatureData, IModelDoc2, IFace2, bool> setup)
{
    IModelDoc2 doc = Ctx.Model(); IFeatureManager fm = doc.FeatureManager; IFace2 face = Pick.FaceAt(0, 0, 30);
    IFeature skf = null; for (IFeature f = (IFeature)doc.FirstFeature(); f != null; f = (IFeature)f.GetNextFeature()) if (f.Name == "Bend line") skf = f;
    doc.ClearSelection2(true);
    try
    {
        bool sel = skf.Select2(false, 0);
        ISketchedBendFeatureData d = fm.CreateDefinition(35) as ISketchedBendFeatureData;
        if (d == null) return "P41c " + tag + ": CreateDefinition null";
        bool ok = setup(d, doc, face);
        d.BendAngle = 30 * Math.PI / 180.0; d.PositionType = 4; d.UseDefaultBendRadius = true;
        IFeature r = fm.CreateFeature(d) as IFeature; doc.ClearSelection2(true);
        if (r == null) return "P41c " + tag + ": sketch selected " + sel + ", setup " + ok + ", CreateFeature null";
        string n = r.Name + " [" + r.GetTypeName2() + "]"; doc.EditRebuild3();
        return "P41c " + tag + ": MADE " + n + ", " + Box();
    }
    catch (Exception x) { doc.ClearSelection2(true); return "P41c " + tag + ": threw " + x.GetType().Name + ": " + x.Message; }
}
"""

CODE = r"""
Plate(true, false, false); Line();
string[] tries = {
    Attempt("I1 point (0, 0, 30) + the face as SetFixedFace's last argument", (d, doc, f) => { ((dynamic)d).SetFixedFace(0.0, 0.0, 0.03, f); return true; }),
    Attempt("I2 point only, then the face selected with mark 1 before CreateFeature", (d, doc, f) => { d.SetFixedFace(0.0, 0.0, 0.03, null); return ((IEntity)f).Select4(true, null); }),
    Attempt("I3 point on the bottom face (0, -6.35, 30)", (d, doc, f) => { d.SetFixedFace(0.0, -0.00635, 0.03, null); return true; }),
    Attempt("I4 face selected with mark 1 and no SetFixedFace", (d, doc, f) => { SelectData sd = ((ISelectionMgr)doc.SelectionManager).CreateSelectData(); sd.Mark = 1; return ((IEntity)f).Select4(true, sd); }),
};
foreach (string t in tries) { print(t); if (t.Contains("MADE")) break; }
"""

STEPS = [
    ("sw_api_docs", {"query": "ISketchedBendFeatureData.SetFixedFace;ISketchedBendFeatureData.GetFixedFace;ISketchedBendFeatureData.AccessSelections", "max_lines": 60}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("sw_exec", {"code": CODE, "members": MEMBERS, "render": False}),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    RESTORE_STEP,
]
