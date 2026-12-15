# P39d (Phase 5, after P39c 2026-12-11): the edge flange with its profile drawn, and the K-factor proven on the flat.
# P39c found IModelDoc2.InsertSketchForEdgeFlange makes an empty profile sketch on the edge (0 segments) and every flange call then
# returned null. Decides
#   - the edge flange: the profile sketch opened with Sk.Edit, a rectangle drawn from the edge out to the flange length, closed, then
#     IFeatureManager.InsertSheetMetalEdgeFlange2(edges, sketches, ...) or the definition route with AddEdges(edges, sketches);
#   - the K-factor on the geometry: part A made with K 0.5 and part B with K 0.33, both through the typed Initialize that P39c
#     proved; their flat lengths differ by (pi/2) * 0.17 * 6.35 = 1.6957 mm when the flange uses the part's K;
#   - the K-factor after creation, three more routes: Initialize again on the base flange's definition, Sheet-Metal1 with a NEW
#     allowance from CreateCustomBendAllowance, and the flange's own allowance (UseDefaultBendAllowance false).
# Scratch parts <work_dir>\probes\p39d_a.SLDPRT and p39d_b.SLDPRT, new, closed at the end discarding changes.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402
from p39c_flange_kfactor import MEMBERS as P39C_MEMBERS  # noqa: E402

PART_A = WORK + r"\p39d_a.SLDPRT"
PART_B = WORK + r"\p39d_b.SLDPRT"

MEMBERS = P39C_MEMBERS + r"""
static IFeature MakePlate(double k)
{
    IModelDoc2 doc = Ctx.Model(); IFeatureManager fm = doc.FeatureManager;
    Profile();
    doc.ClearSelection2(true); F("Plate profile").Select2(false, 0);
    CustomBendAllowance c = fm.CreateCustomBendAllowance(); c.Type = 2; c.KFactor = k;
    IBaseFlangeFeatureData bd = (IBaseFlangeFeatureData)fm.CreateDefinition(34);
    bd.Initialize(false, true, c, false, 1, true, 0.5, 0.0001, 0.0001);
    bd.OverrideDefaultSheetMetalParameters = true; bd.Thickness = 0.00635; bd.BendRadius = 0.00635;
    IFeature bf = (IFeature)fm.CreateFeature(bd); doc.ClearSelection2(true);
    if (bf != null) bf.Name = "Plate";
    return bf;
}
static bool KIs(double k) { IFeature sm = FirstOf("SheetMetal"); return sm != null && Math.Abs(((ISheetMetalFeatureData)sm.GetDefinition()).KFactor - k) < 1e-6; }
static string KWrite2(double k)
{
    IModelDoc2 doc = Ctx.Model(); IFeatureManager fm = doc.FeatureManager; List<string> o = new List<string>();
    try
    {
        IFeature bf = F("Plate"); IBaseFlangeFeatureData bd = (IBaseFlangeFeatureData)bf.GetDefinition(); bool acc = bd.AccessSelections(doc, null);
        CustomBendAllowance c = fm.CreateCustomBendAllowance(); c.Type = 2; c.KFactor = k;
        bd.Initialize(false, true, c, false, 1, true, 0.5, 0.0001, 0.0001);
        bd.OverrideDefaultSheetMetalParameters = true; bd.Thickness = 0.00635; bd.BendRadius = 0.00635;
        bool ok = bf.ModifyDefinition(bd, doc, null); doc.EditRebuild3();
        o.Add("route a (Initialize on the base flange's definition): acc " + acc + ", Modify " + ok + " -> " + SmRead() + "; " + BaseK() + (KIs(k) ? "  TOOK" : ""));
    }
    catch (Exception ex) { o.Add("route a threw " + ex.GetType().Name + ": " + ex.Message); }
    if (!KIs(k))
    {
        try
        {
            IFeature sm = FirstOf("SheetMetal"); ISheetMetalFeatureData d = (ISheetMetalFeatureData)sm.GetDefinition(); bool acc = d.AccessSelections(doc, null);
            CustomBendAllowance c = fm.CreateCustomBendAllowance(); c.Type = 2; c.KFactor = k; d.SetCustomBendAllowance(c); d.KFactor = k;
            bool ok = sm.ModifyDefinition(d, doc, null); doc.EditRebuild3();
            o.Add("route b (Sheet-Metal1 with a new allowance): acc " + acc + ", Modify " + ok + " -> " + SmRead() + (KIs(k) ? "  TOOK" : ""));
        }
        catch (Exception ex) { o.Add("route b threw " + ex.GetType().Name + ": " + ex.Message); }
    }
    IFeature fl = F("Flange");
    if (fl != null)
    {
        try
        {
            IEdgeFlangeFeatureData d = (IEdgeFlangeFeatureData)fl.GetDefinition(); bool acc = d.AccessSelections(doc, null);
            CustomBendAllowance c = fm.CreateCustomBendAllowance(); c.Type = 2; c.KFactor = k;
            d.UseDefaultBendAllowance = false; d.SetCustomBendAllowance(c);
            bool ok = fl.ModifyDefinition(d, doc, null); doc.EditRebuild3();
            IEdgeFlangeFeatureData r = (IEdgeFlangeFeatureData)fl.GetDefinition(); CustomBendAllowance rc = r.GetCustomBendAllowance();
            o.Add("route c (the flange's own allowance): acc " + acc + ", Modify " + ok + " -> flange default allowance " + r.UseDefaultBendAllowance + ", its K " + (rc == null ? "null" : rc.KFactor.ToString()));
        }
        catch (Exception ex) { o.Add("route c threw " + ex.GetType().Name + ": " + ex.Message); }
    }
    return string.Join("\n  ", o.ToArray());
}
"""

FLANGE = r"""
IFeatureManager fm = doc.FeatureManager; IFeature made = null;
IEdge e = Pick.EdgeAt(100, 0, 0); doc.ClearSelection2(true);
IFeature sk = (IFeature)doc.InsertSketchForEdgeFlange(e, Math.PI / 2, false);
if (doc.SketchManager.ActiveSketch != null) { doc.SketchManager.InsertSketch(true); print("P39d closed the profile sketch it left open"); }
sk.Name = "Flange profile";
SkSketch p = Sk.Edit("Flange profile");
double[] a = p.FromModel(100, 0, -60), b = p.FromModel(100, 50, 60);
print("P39d profile plane: model (100, 0, -60) -> sketch (" + string.Join(", ", Array.ConvertAll(a, v => Math.Round(v, 4).ToString())) + "), (100, 50, 60) -> (" + string.Join(", ", Array.ConvertAll(b, v => Math.Round(v, 4).ToString())) + ")");
p.CornerRect(a[0], a[1], b[0], b[1]);
p.Close("P39d flange profile, drawn on the edge, not dimensioned");
for (int t = 0; t < 2 && made == null; t++)
{
    e = Pick.EdgeAt(100, 0, 0); doc.ClearSelection2(true);
    if (t == 1) ((IEntity)e).Select4(false, null);
    try
    {
        IFeature f = (IFeature)fm.InsertSheetMetalEdgeFlange2(new object[] { e }, new object[] { sk }, 129, Math.PI / 2, 0, 1, 0.05, 0, 0.5, 0.0001, 0.0001, 1, null);
        print("P39d flange route 0 (InsertSheetMetalEdgeFlange2" + (t == 1 ? ", edge selected" : ", nothing selected") + "): " + (f == null ? "null" : f.Name + " [" + f.GetTypeName2() + "]; " + Box()));
        made = f;
    }
    catch (Exception ex) { print("P39d flange route 0 threw " + ex.GetType().Name + ": " + ex.Message); }
    doc.ClearSelection2(true);
}
if (made == null)
{
    e = Pick.EdgeAt(100, 0, 0); doc.ClearSelection2(true);
    IEdgeFlangeFeatureData d = (IEdgeFlangeFeatureData)fm.CreateDefinition(37);
    int added = d.AddEdges(new object[] { e }, new object[] { sk });
    d.BendAngle = Math.PI / 2; d.UseDefaultBendRadius = true; d.OffsetType = 1; d.OffsetDistance = 0.05; d.PositionType = 1; d.OffsetDimType = 1;
    IFeature f = (IFeature)fm.CreateFeature(d); doc.ClearSelection2(true);
    print("P39d flange route 1 (definition): AddEdges " + added + ", edge count " + d.GetEdgeCount() + ", CreateFeature -> " + (f == null ? "null" : f.Name + " [" + f.GetTypeName2() + "]; " + Box()));
    made = f;
}
if (made != null)
{
    made.Name = "Flange";
    IEdgeFlangeFeatureData fd = (IEdgeFlangeFeatureData)made.GetDefinition();
    print("P39d flange made: angle " + Math.Round(fd.BendAngle * 180 / Math.PI, 3) + " deg, offset type " + fd.OffsetType + ", distance " + Math.Round(fd.OffsetDistance * 1000, 4) + " mm, position " + fd.PositionType + ", dim type " + fd.OffsetDimType + ", default allowance " + fd.UseDefaultBendAllowance);
    List<string> dims = new List<string>(); IDisplayDimension dd = (IDisplayDimension)made.GetFirstDisplayDimension();
    while (dd != null) { IDimension dm = (IDimension)dd.GetDimension2(0); dims.Add(dm.FullName + " = " + Math.Round(((double[])dm.GetSystemValue3(1, null))[0] * 1000, 4)); dd = (IDisplayDimension)made.GetNextDisplayDimension(dd); }
    print("P39d flange dims: " + (dims.Count == 0 ? "none" : string.Join(", ", dims.ToArray())));
    print("P39d " + SmRead() + ": " + FlatBox());
}
print("P39d tree: " + Short());
"""

BUILD = r"""
IFeature bf = MakePlate(%s);
print("P39d %s made: " + (bf == null ? "null" : bf.Name) + "; " + Box() + "; " + SmRead());
"""

KAFTER = r"""
if (F("Flange") == null) print("P39d no flange: K after creation not checked on the flat");
print("P39d A K write 0.33 after creation:\n  " + KWrite2(0.33));
print("P39d A after the write, " + SmRead() + ": " + FlatBox());
"""


def ex(code):
    return ("sw_exec", {"code": code, "members": MEMBERS, "render": False})


STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART_A, "overwrite": True}),
    ex(BUILD % ("0.5", "A (K 0.5)")), ("expect", "P39d A (K 0.5) made: Plate"),
    ex(FLANGE),
    ("sw_render", {"views": ["iso"]}),
    ex(KAFTER),
    ("sw_session", {"action": "close", "name": PART_A, "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART_B, "overwrite": True}),
    ex(BUILD % ("0.33", "B (K 0.33)")),
    ex(FLANGE),
    ("sw_session", {"action": "close", "name": PART_B, "discard": True}),
    RESTORE_STEP,
]
