# P41d (2026-12-12): t19 found Sm.Bends pairing the flat's bend lines with the flat pattern's UiBend sub-features by order, and the
# orders differ (t19: 'Right flange' got the left lip's line), and the angle read from the UiBend's definition is empty. Decides:
#   - what IOneBendFeatureData (the UiBend's parent: EdgeBend1, SketchBend1 [OneBend]) gives: angle, radius, K, anything that locates
#     the bend; and which top-level feature owns each OneBend;
#   - while flattened, which feature owns the face under each bend line (IFace2.GetFeature), and what the UiBend's own faces are,
#     so a bend line can be paired with its bend by geometry instead of by order.
# P41's part (plate, 20 mm hole, flange up 50, flange down 40, 30 deg sketched bend at x = -60). Scratch part <work_dir>\probes\p41d.SLDPRT.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402
from p41_bend_data import MEMBERS as P41M, BUILD  # noqa: E402
from p39_sheet_metal import SM_SKETCH  # noqa: E402

PART = WORK + r"\p41d.SLDPRT"

MEMBERS = P41M + r"""
static string Fbox(IFace2 f) { double[] b = (double[])f.GetBox(); return "(" + N(b[0] * 1000) + ", " + N(b[1] * 1000) + ", " + N(b[2] * 1000) + ")..(" + N(b[3] * 1000) + ", " + N(b[4] * 1000) + ", " + N(b[5] * 1000) + ")"; }
static string FaceText(IFace2 f)
{
    ISurface s = f.GetSurface() as ISurface; string k = s == null ? "?" : s.IsPlane() ? "plane" : s.IsCylinder() ? "cylinder" : "other";
    if (s != null && s.IsCylinder()) { double[] c = (double[])s.CylinderParams; k += " axis through (" + N(c[0] * 1000) + ", " + N(c[1] * 1000) + ", " + N(c[2] * 1000) + ") dir (" + N(c[3]) + ", " + N(c[4]) + ", " + N(c[5]) + ") r " + N(c[6] * 1000); }
    IFeature o = null; try { o = f.GetFeature() as IFeature; } catch { }
    return k + " " + Fbox(f) + " by " + (o == null ? "?" : "'" + o.Name + "' [" + o.GetTypeName2() + "]");
}
static string Owner(IFeature sub)
{
    for (IFeature f = (IFeature)doc.FirstFeature(); f != null; f = (IFeature)f.GetNextFeature())
        for (IFeature s = f.GetFirstSubFeature() as IFeature; s != null; s = s.GetNextSubFeature() as IFeature)
            if (s.Name == sub.Name && s.GetTypeName2() == sub.GetTypeName2() && f.GetTypeName2() != "FlatPattern") return "'" + f.Name + "' [" + f.GetTypeName2() + "]";
    return "none";
}
"""

PAIR = r"""
foreach (IFeature ob in AllOf("OneBend"))
{
    object d = ob.GetDefinition();
    print("P41d folded " + ob.Name + " owner " + Owner(ob) + "; IOneBendFeatureData " + Dump(d, "IOneBendFeatureData"));
    object[] fs = ob.GetFaces() as object[];
    print("P41d folded " + ob.Name + " faces " + (fs == null ? 0 : fs.Length) + (fs == null ? "" : ": " + string.Join("; ", fs.Select(o => FaceText((IFace2)o)).ToArray())));
}
IFeature fp = AllOf("FlatPattern").First(); fp.SetSuppression2(1, 1, null); doc.EditRebuild3();
try
{
    for (IFeature s = fp.GetFirstSubFeature() as IFeature; s != null; s = s.GetNextSubFeature() as IFeature)
    {
        if (s.GetTypeName2() != "UiBend") continue;
        object[] fs = s.GetFaces() as object[]; object[] ps = s.GetParents() as object[];
        print("P41d flat " + s.Name + " parents " + (ps == null ? "none" : string.Join(", ", ps.Select(o => ((IFeature)o).Name).ToArray())) + "; faces " + (fs == null ? 0 : fs.Length) + (fs == null ? "" : ": " + string.Join("; ", fs.Select(o => FaceText((IFace2)o)).ToArray())));
    }
    IFeature blf = BendLinesOf(fp); ISketch bl = (ISketch)blf.GetSpecificFeature2(); SkXf xf = new SkXf(bl);
    object[] bodies = (object[])((IPartDoc)doc).GetBodies2(0, true);
    foreach (object o in (object[])bl.GetSketchSegments())
    {
        ISketchSegment g = (ISketchSegment)o; if (g.GetType() != 0 || !g.IsBendLine()) continue;
        ISketchLine l = (ISketchLine)g; ISketchPoint a = (ISketchPoint)l.GetStartPoint2(), b = (ISketchPoint)l.GetEndPoint2();
        double mx = (a.X + b.X) * 500, my = (a.Y + b.Y) * 500; double[] m = xf.ToModel(mx, my);
        List<string> on = new List<string>();
        foreach (object bo in bodies) foreach (object fo in (object[])((IBody2)bo).GetFaces())
        {
            IFace2 f = (IFace2)fo; double[] c = f.GetClosestPointOn(m[0] / 1000, m[1] / 1000, m[2] / 1000) as double[];
            if (c == null) continue; double dd = Math.Sqrt(Math.Pow(c[0] * 1000 - m[0], 2) + Math.Pow(c[1] * 1000 - m[1], 2) + Math.Pow(c[2] * 1000 - m[2], 2));
            if (dd < 0.01) on.Add(FaceText(f));
        }
        print("P41d flat bend line dir " + l.GetBendLineDirection() + " sketch (" + N(mx) + ", " + N(my) + ") model " + V3(m) + " on " + on.Count + " faces: " + string.Join("; ", on.ToArray()));
    }
}
finally { fp.SetSuppression2(0, 1, null); doc.EditRebuild3(); }
print("P41d folded again: " + fp.IsSuppressed());
"""

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("sw_exec", {"code": BUILD, "members": MEMBERS + SM_SKETCH, "render": False}), ("expect", "P41 built"),
    ("sw_exec", {"code": PAIR, "members": MEMBERS, "render": False, "rebuild": False}),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    RESTORE_STEP,
]
