# P39e (Phase 5, after P39d 2026-12-11): which edge-flange call this seat accepts. P39d drew the profile (a 120 x 50 rectangle on
# the edge, in the sketch InsertSketchForEdgeFlange made) and InsertSheetMetalEdgeFlange2 with object[] arrays and the definition
# route still returned null. Tries, each until one makes a feature: IFeatureManager.InsertSheetMetalEdgeFlange (one typed edge, one
# sketch feature), IModelDoc2.IInsertSheetMetalEdgeFlange (typed), InsertSheetMetalEdgeFlange2 with IEdge[] / IFeature[] arrays,
# then with DispatchWrapper[] arrays; each with nothing selected and then with the edge and the sketch selected. When one works, the
# K-factor is proven on the flat (P39d's plan): part A K 0.5 vs part B K 0.33 differ by 1.6957 mm, and the after-creation routes are
# tried with the flat measured.
# Scratch parts <work_dir>\probes\p39e_a.SLDPRT and p39e_b.SLDPRT, new, closed at the end discarding changes.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402
from p39d_flange_profile import MEMBERS as P39D_MEMBERS, BUILD, KAFTER  # noqa: E402

PART_A = WORK + r"\p39e_a.SLDPRT"
PART_B = WORK + r"\p39e_b.SLDPRT"

FLANGE = r"""
IFeatureManager fm = doc.FeatureManager; IFeature made = null;
IEdge e0 = Pick.EdgeAt(100, 0, 0); doc.ClearSelection2(true);
IFeature sk = (IFeature)doc.InsertSketchForEdgeFlange(e0, Math.PI / 2, false);
if (doc.SketchManager.ActiveSketch != null) doc.SketchManager.InsertSketch(true);
sk.Name = "Flange profile";
SkSketch p = Sk.Edit("Flange profile");
double[] a = p.FromModel(100, 0, -60), b = p.FromModel(100, 50, 60);
p.CornerRect(a[0], a[1], b[0], b[1]);
p.Close("P39e flange profile, drawn on the edge, not dimensioned");
string[] names = { "fm.InsertSheetMetalEdgeFlange (typed edge, sketch)", "doc.IInsertSheetMetalEdgeFlange (typed)", "fm.InsertSheetMetalEdgeFlange2 (IEdge[], IFeature[])", "fm.InsertSheetMetalEdgeFlange2 (DispatchWrapper[])" };
for (int r = 0; r < 4 && made == null; r++)
{
    for (int t = 0; t < 2 && made == null; t++)
    {
        IEdge e = Pick.EdgeAt(100, 0, 0); doc.ClearSelection2(true);
        if (t == 1) { ((IEntity)e).Select4(false, null); sk.Select2(true, 0); }
        IFeature f = null;
        try
        {
            if (r == 0) f = (IFeature)fm.InsertSheetMetalEdgeFlange((Edge)e, (Feature)sk, 129, Math.PI / 2, 0, 1, 0.05, 0, 0.5, 0.0001, 0.0001, 1, null);
            else if (r == 1) f = (IFeature)doc.IInsertSheetMetalEdgeFlange((Edge)e, (Feature)sk, 129, Math.PI / 2, 0, 1, 0.05, 0, 0.5, 0.0001, 0.0001);
            else if (r == 2) f = (IFeature)fm.InsertSheetMetalEdgeFlange2(new IEdge[] { e }, new IFeature[] { sk }, 129, Math.PI / 2, 0, 1, 0.05, 0, 0.5, 0.0001, 0.0001, 1, null);
            else f = (IFeature)fm.InsertSheetMetalEdgeFlange2(new System.Runtime.InteropServices.DispatchWrapper[] { new System.Runtime.InteropServices.DispatchWrapper(e) }, new System.Runtime.InteropServices.DispatchWrapper[] { new System.Runtime.InteropServices.DispatchWrapper(sk) }, 129, Math.PI / 2, 0, 1, 0.05, 0, 0.5, 0.0001, 0.0001, 1, null);
            print("P39e " + names[r] + (t == 1 ? ", edge and sketch selected" : ", nothing selected") + ": " + (f == null ? "null" : f.Name + " [" + f.GetTypeName2() + "]; " + Box()));
        }
        catch (Exception ex) { print("P39e " + names[r] + (t == 1 ? ", selected" : "") + " threw " + ex.GetType().Name + ": " + ex.Message); }
        doc.ClearSelection2(true);
        made = f;
    }
}
if (made != null)
{
    made.Name = "Flange";
    IEdgeFlangeFeatureData fd = (IEdgeFlangeFeatureData)made.GetDefinition();
    print("P39e flange made: angle " + Math.Round(fd.BendAngle * 180 / Math.PI, 3) + " deg, offset type " + fd.OffsetType + ", distance " + Math.Round(fd.OffsetDistance * 1000, 4) + " mm, position " + fd.PositionType + ", dim type " + fd.OffsetDimType + ", default allowance " + fd.UseDefaultBendAllowance);
    List<string> dims = new List<string>(); IDisplayDimension dd = (IDisplayDimension)made.GetFirstDisplayDimension();
    while (dd != null) { IDimension dm = (IDimension)dd.GetDimension2(0); dims.Add(dm.FullName + " = " + Math.Round(((double[])dm.GetSystemValue3(1, null))[0] * 1000, 4)); dd = (IDisplayDimension)made.GetNextDisplayDimension(dd); }
    print("P39e flange dims: " + (dims.Count == 0 ? "none" : string.Join(", ", dims.ToArray())));
    print("P39e " + SmRead() + ": " + FlatBox());
}
else
{
    print("P39e no edge flange by any call");
}
print("P39e tree: " + Short());
"""


def ex(code):
    return ("sw_exec", {"code": code, "members": P39D_MEMBERS, "render": False})


STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART_A, "overwrite": True}),
    ex(BUILD % ("0.5", "A (K 0.5)")),
    ex(FLANGE),
    ("sw_render", {"views": ["iso"]}),
    ex(KAFTER.replace("P39d", "P39e")),
    ("sw_session", {"action": "close", "name": PART_A, "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART_B, "overwrite": True}),
    ex(BUILD % ("0.33", "B (K 0.33)")),
    ex(FLANGE),
    ("sw_session", {"action": "close", "name": PART_B, "discard": True}),
    RESTORE_STEP,
]
