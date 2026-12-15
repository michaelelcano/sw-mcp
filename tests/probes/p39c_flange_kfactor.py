# P39c (Phase 5, after P39b 2026-12-11): the two sheet-metal questions P39b left open, typed calls only.
# Decides
#   - the K-factor: set at creation on IBaseFlangeFeatureData (KFactor + its CustomBendAllowance), set after creation through the
#     base flange and through Sheet-Metal1, and set at creation through a typed Initialize with fm.CreateCustomBendAllowance();
#     proven on the geometry: the flat length of a part with one 90 deg bend moves by (pi/2) * dK * t when K takes;
#   - the edge flange: IModelDoc2.InsertSketchForEdgeFlange(edge, angle, flip) makes the profile sketch P39 never made, then
#     IFeatureManager.InsertSheetMetalEdgeFlange2(edges, sketches, ...) (nothing selected, then the edge selected), then the
#     definition route with IEdgeFlangeFeatureData.AddEdges(edges, sketches).
# Scratch parts <work_dir>\probes\p39c_a.SLDPRT and p39c_b.SLDPRT, new, closed at the end discarding changes.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402
from p39b_sheet_metal_typed import MEMBERS as P39B_MEMBERS  # noqa: E402

PART_A = WORK + r"\p39c_a.SLDPRT"
PART_B = WORK + r"\p39c_b.SLDPRT"

MEMBERS = P39B_MEMBERS + r"""
static string Short()
{
    List<string> l = new List<string>(); IFeature f = (IFeature)Ctx.Model().FirstFeature();
    while (f != null) { string t = f.GetTypeName2(); if (!t.Contains("Folder") && t != "DetailCabinet" && t != "RefPlane" && t != "OriginProfileFeature" && t != "MaterialFolder") l.Add(f.Name + " [" + t + "]" + (f.IsSuppressed() ? " suppressed" : "")); f = (IFeature)f.GetNextFeature(); }
    return string.Join(", ", l.ToArray());
}
static string BaseK() { IFeature bf = F("Plate"); if (bf == null) return "no Plate"; IBaseFlangeFeatureData b = (IBaseFlangeFeatureData)bf.GetDefinition(); object co = b.GetCustomBendAllowance(); CustomBendAllowance c = co as CustomBendAllowance; return "base flange KFactor " + b.KFactor + (c == null ? "" : ", its cba type " + c.Type + " K " + c.KFactor); }
static void Profile()
{
    SkSketch s = Sk.Begin("Top Plane", "Plate profile");
    SkRect r = s.CenterRect(0, 0, 200, 120); s.Coincident(r.Center, s.Origin);
    s.Length(r.Bottom, "plate_w", 200); s.Length(r.Left, "plate_d", 120);
    s.Close();
}
static string KWrite(double k)
{
    IModelDoc2 doc = Ctx.Model(); List<string> o = new List<string>();
    try
    {
        IFeature bf = F("Plate"); IBaseFlangeFeatureData bd = (IBaseFlangeFeatureData)bf.GetDefinition(); bool acc = bd.AccessSelections(doc, null);
        bd.KFactor = k; CustomBendAllowance c = bd.GetCustomBendAllowance() as CustomBendAllowance; if (c != null) { c.Type = 2; c.KFactor = k; }
        bool ok = bf.ModifyDefinition(bd, doc, null); doc.EditRebuild3();
        o.Add("base flange route: acc " + acc + ", Modify " + ok + " -> " + SmRead() + "; " + BaseK());
    }
    catch (Exception ex) { o.Add("base flange route threw " + ex.GetType().Name + ": " + ex.Message); }
    try
    {
        IFeature sm = FirstOf("SheetMetal"); ISheetMetalFeatureData d = (ISheetMetalFeatureData)sm.GetDefinition(); bool acc = d.AccessSelections(doc, null);
        d.KFactor = k; CustomBendAllowance c = d.GetCustomBendAllowance(); if (c != null) { c.Type = 2; c.KFactor = k; d.SetCustomBendAllowance(c); }
        bool ok = sm.ModifyDefinition(d, doc, null); doc.EditRebuild3();
        o.Add("Sheet-Metal route: acc " + acc + ", Modify " + ok + " -> " + SmRead());
    }
    catch (Exception ex) { o.Add("Sheet-Metal route threw " + ex.GetType().Name + ": " + ex.Message); }
    return string.Join("\n  ", o.ToArray());
}
static string FlatBox()
{
    IModelDoc2 doc = Ctx.Model(); IFeature fp = FirstOf("FlatPattern"); if (fp == null) return "no FlatPattern";
    fp.SetSuppression2(1, 1, null); doc.EditRebuild3(); string b = Box();
    fp.SetSuppression2(0, 1, null); doc.EditRebuild3();
    return "flat " + b + " (folded again: " + Box() + ")";
}
"""

BUILD_A = r"""
Profile();
IFeatureManager fm = doc.FeatureManager;
doc.ClearSelection2(true); F("Plate profile").Select2(false, 0);
IBaseFlangeFeatureData bd = (IBaseFlangeFeatureData)fm.CreateDefinition(34);
bd.OverrideDefaultSheetMetalParameters = true; bd.Thickness = 0.00635; bd.BendRadius = 0.00635; bd.KFactor = 0.44;
object co = bd.GetCustomBendAllowance(); CustomBendAllowance c = co as CustomBendAllowance; if (c != null) { c.Type = 2; c.KFactor = 0.44; }
IFeature bf = (IFeature)fm.CreateFeature(bd); doc.ClearSelection2(true);
if (bf != null) bf.Name = "Plate";
print("P39c A made with K 0.44 set at creation (cba " + (co == null ? "null" : c == null ? co.GetType().Name : "typed") + "): " + (bf == null ? "null" : bf.Name) + "; " + Box() + "; " + SmRead() + "; " + BaseK());
"""

KAFTER_A = r"""
print("P39c A K write 0.42 after creation:\n  " + KWrite(0.42));
"""

FLANGE_A = r"""
IFeatureManager fm = doc.FeatureManager; IFeature made = null;
try
{
    doc.ClearSelection2(true);
    IEdge e = Pick.EdgeAt(100, 0, 0);
    print("P39c flange edge: " + Pick.Describe(e));
    object so = doc.InsertSketchForEdgeFlange(e, Math.PI / 2, false);
    IFeature sk = so as IFeature; ISketch act = doc.SketchManager.ActiveSketch;
    print("P39c InsertSketchForEdgeFlange -> " + (so == null ? "null" : sk == null ? so.GetType().Name : sk.Name + " [" + sk.GetTypeName2() + "]") + "; sketch open after it: " + (act != null));
    if (act != null) { doc.SketchManager.InsertSketch(true); print("P39c closed the profile sketch"); }
    if (sk != null)
    {
        ISketch ps = (ISketch)sk.GetSpecificFeature2(); object[] segs = (object[])ps.GetSketchSegments();
        print("P39c profile sketch: " + (segs == null ? 0 : segs.Length) + " segments; " + Short());
        for (int t = 0; t < 2 && made == null; t++)
        {
            e = Pick.EdgeAt(100, 0, 0); doc.ClearSelection2(true);
            if (t == 1) ((IEntity)e).Select4(false, null);
            IFeature f = (IFeature)fm.InsertSheetMetalEdgeFlange2(new object[] { e }, new object[] { sk }, 129, Math.PI / 2, 0, 1, 0.05, 0, 0.5, 0.0001, 0.0001, 1, null);
            doc.ClearSelection2(true);
            print("P39c flange route 0 (InsertSheetMetalEdgeFlange2 with the profile" + (t == 1 ? ", edge selected" : ", nothing selected") + "): " + (f == null ? "null" : f.Name + " [" + f.GetTypeName2() + "]; " + Box()));
            made = f;
        }
        if (made == null)
        {
            e = Pick.EdgeAt(100, 0, 0); doc.ClearSelection2(true);
            IEdgeFlangeFeatureData d = (IEdgeFlangeFeatureData)fm.CreateDefinition(37);
            int added = d.AddEdges(new object[] { e }, new object[] { sk });
            d.BendAngle = Math.PI / 2; d.UseDefaultBendRadius = true; d.OffsetType = 1; d.OffsetDistance = 0.05; d.PositionType = 1; d.OffsetDimType = 1;
            IFeature f = (IFeature)fm.CreateFeature(d); doc.ClearSelection2(true);
            print("P39c flange route 1 (definition, AddEdges with the profile): AddEdges " + added + ", edge count " + d.GetEdgeCount() + ", CreateFeature -> " + (f == null ? "null" : f.Name + " [" + f.GetTypeName2() + "]; " + Box()));
            made = f;
        }
    }
}
catch (Exception ex) { print("P39c flange threw " + ex.GetType().Name + ": " + ex.Message); }
if (made != null)
{
    made.Name = "Flange";
    IEdgeFlangeFeatureData fd = (IEdgeFlangeFeatureData)made.GetDefinition();
    print("P39c flange made: angle " + Math.Round(fd.BendAngle * 180 / Math.PI, 3) + " deg, offset type " + fd.OffsetType + ", distance " + Math.Round(fd.OffsetDistance * 1000, 4) + " mm, position " + fd.PositionType + ", dim type " + fd.OffsetDimType + ", default radius " + fd.UseDefaultBendRadius + ", default allowance " + fd.UseDefaultBendAllowance);
    List<string> dims = new List<string>(); IDisplayDimension dd = (IDisplayDimension)made.GetFirstDisplayDimension();
    while (dd != null) { IDimension dm = (IDimension)dd.GetDimension2(0); dims.Add(dm.FullName + " = " + Math.Round(((double[])dm.GetSystemValue3(1, null))[0] * 1000, 4)); dd = (IDisplayDimension)made.GetNextDisplayDimension(dd); }
    print("P39c flange dims: " + (dims.Count == 0 ? "none" : string.Join(", ", dims.ToArray())));
}
print("P39c A tree: " + Short());
"""

FLAT_A = r"""
if (F("Flange") == null) print("P39c no flange: the K-factor geometry check is skipped");
else
{
    print("P39c " + SmRead() + "; " + BaseK() + ": " + FlatBox());
    print("P39c K write 0.30:\n  " + KWrite(0.30));
    print("P39c " + SmRead() + ": " + FlatBox() + "  (the flat length moves by 1.5708 * dK * 6.35 mm when K takes: 0.44 -> 0.30 is -1.3963)");
}
"""

BUILD_B = r"""
Profile();
IFeatureManager fm = doc.FeatureManager;
doc.ClearSelection2(true); F("Plate profile").Select2(false, 0);
CustomBendAllowance c = fm.CreateCustomBendAllowance(); c.Type = 2; c.KFactor = 0.33;
IBaseFlangeFeatureData bd = (IBaseFlangeFeatureData)fm.CreateDefinition(34);
try { bd.Initialize(false, true, c, false, 1, true, 0.5, 0.0001, 0.0001); print("P39c B typed Initialize with a K 0.33 allowance: ok"); }
catch (Exception ex) { print("P39c B typed Initialize threw " + ex.GetType().Name + ": " + ex.Message); }
bd.OverrideDefaultSheetMetalParameters = true; bd.Thickness = 0.00635; bd.BendRadius = 0.00635;
IFeature bf = (IFeature)fm.CreateFeature(bd); doc.ClearSelection2(true);
if (bf != null) bf.Name = "Plate";
print("P39c B made: " + (bf == null ? "null" : bf.Name) + "; " + Box() + "; " + SmRead() + "; " + BaseK());
"""


def ex(code):
    return ("sw_exec", {"code": code, "members": MEMBERS, "render": False})


STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART_A, "overwrite": True}),
    ex(BUILD_A), ("expect", "P39c A made"),
    ex(KAFTER_A),
    ex(FLANGE_A),
    ex(FLAT_A),
    ("sw_render", {"views": ["iso"]}),
    ("sw_session", {"action": "close", "name": PART_A, "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART_B, "overwrite": True}),
    ex(BUILD_B),
    ("sw_session", {"action": "close", "name": PART_B, "discard": True}),
    RESTORE_STEP,
]
