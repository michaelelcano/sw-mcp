# P41e (2026-12-12): P41d found IOneBendFeatureData.FlatPatternSketchSegments2 empty while folded. Read while flattened (plain, then
# after AccessSelections) does it give each bend's line in the flat pattern's bend-line sketch, so Sm.Bends can pair by the API?
# Also: ISketchedBendFeatureData.UseDefaultBendAllowance and its K right after Ft.SketchedBend (P41d: SketchBend1 had K 0.5, the
# part 0.44). P41's part. Scratch part <work_dir>\probes\p41e.SLDPRT, closed discarding.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402
from p41_bend_data import MEMBERS, BUILD  # noqa: E402
from p39_sheet_metal import SM_SKETCH  # noqa: E402

PART = WORK + r"\p41e.SLDPRT"

READ = r"""
IFeature sb = AllOf("SM3dBend").First(); ISketchedBendFeatureData sd = (ISketchedBendFeatureData)sb.GetDefinition();
CustomBendAllowance sc = sd.GetCustomBendAllowance();
print("P41e '" + sb.Name + "' ISketchedBendFeatureData UseDefaultBendAllowance " + sd.UseDefaultBendAllowance + ", custom " + (sc == null ? "null" : "type " + sc.Type + " K " + sc.KFactor));
Func<string, string> segs = tag =>
{
    List<string> l = new List<string>();
    foreach (IFeature ob in AllOf("OneBend"))
    {
        IOneBendFeatureData d = (IOneBendFeatureData)ob.GetDefinition(); bool acc = false;
        if (tag.Contains("access")) acc = d.AccessSelections(doc, null);
        string s; try
        {
            int n = d.GetFlatPatternSketchSegmentCount2(); object[] g = d.FlatPatternSketchSegments2 as object[];
            s = "count " + n + ", " + (g == null ? "null" : g.Length + ": " + string.Join("; ", g.Select(o => { ISketchLine q = o as ISketchLine; if (q == null) return o == null ? "null" : o.GetType().Name; ISketchPoint a = (ISketchPoint)q.GetStartPoint2(), b = (ISketchPoint)q.GetEndPoint2(); return "line (" + N(a.X * 1000) + ", " + N(a.Y * 1000) + ")-(" + N(b.X * 1000) + ", " + N(b.Y * 1000) + ") dir " + q.GetBendLineDirection() + " in '" + ((IFeature)((ISketchSegment)q).GetSketch()).Name + "'"; }).ToArray()));
            object g1 = d.FlatPatternSketchSegment; s += "; FlatPatternSketchSegment " + (g1 == null ? "null" : g1.GetType().Name);
        }
        catch (Exception x) { s = "threw " + Msg(x); }
        if (acc) d.ReleaseSelectionAccess();
        l.Add("P41e " + tag + " " + ob.Name + " (order " + d.BendOrder + ", direction " + d.BendDirection + ", K " + d.KFactor + "): " + s);
    }
    return string.Join("\n", l.ToArray());
};
print(segs("folded"));
IFeature fp = AllOf("FlatPattern").First(); fp.SetSuppression2(1, 1, null); doc.EditRebuild3();
try { print(segs("flat")); print(segs("flat access")); }
finally { fp.SetSuppression2(0, 1, null); doc.EditRebuild3(); }
"""

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("sw_exec", {"code": BUILD, "members": MEMBERS + SM_SKETCH, "render": False}), ("expect", "P41 built"),
    ("sw_exec", {"code": READ, "members": MEMBERS, "render": False, "rebuild": False}),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    RESTORE_STEP,
]
