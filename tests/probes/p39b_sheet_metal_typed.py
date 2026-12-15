# P39b (Phase 5, after P39 2026-12-11): the same questions P39 left open, with typed interop calls instead of late binding (the T4
# lesson: a typed IWizardHoleFeatureData2.AccessSelections(doc, null) worked where a late-bound one throws DISP_E_TYPEMISMATCH).
# Decides
#   - thickness, bend radius and K written after the base flange exists: through the base flange's own IBaseFlangeFeatureData
#     (it overrides the defaults) and through the Sheet-Metal feature's ISheetMetalFeatureData, each with AccessSelections first;
#   - the edge flange through IFeatureManager.CreateDefinition(swFmEdgeFlange 37) + IEdgeFlangeFeatureData.AddEdges(edges, null)
#     (P39 set a property "Edges" that the interface does not have), then with the edge also selected;
#   - the sketched bend through CreateDefinition(swFmSketchBend 35) with the bend sketch selected (marks 0 and 4) and the fixed face
#     given by ISketchedBendFeatureData.SetFixedFace(x, y, z, null).
# Scratch part <work_dir>\probes\p39b_plate.SLDPRT, new, closed at the end discarding changes.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402

PLATE = WORK + r"\p39b_plate.SLDPRT"

MEMBERS = r"""
static IFeature F(string n) { return (IFeature)((IPartDoc)Ctx.Model()).FeatureByName(n); }
static IFeature FirstOf(string type) { IFeature f = (IFeature)Ctx.Model().FirstFeature(); while (f != null) { if (f.GetTypeName2() == type) return f; f = (IFeature)f.GetNextFeature(); } return null; }
static string Box()
{
    IModelDoc2 d = Ctx.Model(); object[] bs = (object[])((IPartDoc)d).GetBodies2(0, true); if (bs == null) return "no body";
    double[] b = (double[])((IBody2)bs[0]).GetBodyBox();
    return "box " + Math.Round((b[3] - b[0]) * 1000, 4) + " x " + Math.Round((b[4] - b[1]) * 1000, 4) + " x " + Math.Round((b[5] - b[2]) * 1000, 4) + " mm, " + bs.Length + " bodies";
}
static string SmRead()
{
    IFeature sm = FirstOf("SheetMetal"); if (sm == null) return "no SheetMetal feature";
    ISheetMetalFeatureData d = (ISheetMetalFeatureData)sm.GetDefinition(); CustomBendAllowance c = d.GetCustomBendAllowance();
    return "'" + sm.Name + "' t " + Math.Round(d.Thickness * 1000, 4) + " r " + Math.Round(d.BendRadius * 1000, 4) + " K " + d.KFactor + " cba type " + (c == null ? "null" : c.Type + " K " + c.KFactor);
}
static string Tree() { List<string> l = new List<string>(); IFeature f = (IFeature)Ctx.Model().FirstFeature(); while (f != null) { l.Add(f.Name + " [" + f.GetTypeName2() + "]" + (f.IsSuppressed() ? " suppressed" : "")); f = (IFeature)f.GetNextFeature(); } return string.Join(", ", l.ToArray()); }
"""

BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Plate profile");
SkRect r = s.CenterRect(0, 0, 200, 120); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 200); s.Length(r.Left, "plate_d", 120);
s.Close();
IFeatureManager fm = doc.FeatureManager;
doc.ClearSelection2(true); F("Plate profile").Select2(false, 0);
IBaseFlangeFeatureData bd = (IBaseFlangeFeatureData)fm.CreateDefinition(34);
bd.OverrideDefaultSheetMetalParameters = true; bd.Thickness = 0.00635; bd.BendRadius = 0.00635;
IFeature bf = (IFeature)fm.CreateFeature(bd); doc.ClearSelection2(true);
print("P39b base flange: " + (bf == null ? "null" : bf.Name + " [" + bf.GetTypeName2() + "]") + "; " + Box() + "; " + SmRead());
if (bf != null) bf.Name = "Plate";
"""

WRITE = r"""
IFeature bf = F("Plate");
// 1. the base flange's own definition
try
{
    IBaseFlangeFeatureData bd = (IBaseFlangeFeatureData)bf.GetDefinition();
    bool acc = bd.AccessSelections(doc, null);
    bd.Thickness = 0.0047625; bd.BendRadius = 0.004;
    object co = bd.GetCustomBendAllowance(); CustomBendAllowance c = co as CustomBendAllowance;
    if (c != null) { c.Type = 2; c.KFactor = 0.42; }
    bool ok = bf.ModifyDefinition(bd, doc, null); doc.EditRebuild3();
    print("P39b base flange write: AccessSelections " + acc + ", cba " + (c == null ? "null (" + (co == null ? "null" : co.GetType().Name) + ")" : "K set 0.42") + ", ModifyDefinition " + ok + "; " + Box() + "; " + SmRead());
}
catch (Exception ex) { print("P39b base flange write threw " + ex.GetType().Name + ": " + ex.Message); }
// 2. the Sheet-Metal feature's definition
try
{
    IFeature sm = FirstOf("SheetMetal"); ISheetMetalFeatureData d = (ISheetMetalFeatureData)sm.GetDefinition();
    bool acc = d.AccessSelections(doc, null);
    d.Thickness = 0.003; d.BendRadius = 0.003; d.KFactor = 0.4;
    CustomBendAllowance c = d.GetCustomBendAllowance(); if (c != null) { c.Type = 2; c.KFactor = 0.4; d.SetCustomBendAllowance(c); }
    bool ok = sm.ModifyDefinition(d, doc, null); doc.EditRebuild3();
    print("P39b Sheet-Metal write: AccessSelections " + acc + ", ModifyDefinition " + ok + "; " + Box() + "; " + SmRead());
}
catch (Exception ex) { print("P39b Sheet-Metal write threw " + ex.GetType().Name + ": " + ex.Message); }
// 3. back to 6.35 / 6.35 / 0.44 through whichever took
try
{
    IBaseFlangeFeatureData bd = (IBaseFlangeFeatureData)bf.GetDefinition(); bd.AccessSelections(doc, null);
    bd.Thickness = 0.00635; bd.BendRadius = 0.00635; bool ok = bf.ModifyDefinition(bd, doc, null);
    IFeature sm = FirstOf("SheetMetal"); ISheetMetalFeatureData d = (ISheetMetalFeatureData)sm.GetDefinition(); d.AccessSelections(doc, null);
    d.Thickness = 0.00635; d.BendRadius = 0.00635; d.KFactor = 0.44; CustomBendAllowance c = d.GetCustomBendAllowance(); if (c != null) { c.Type = 2; c.KFactor = 0.44; d.SetCustomBendAllowance(c); }
    bool ok2 = sm.ModifyDefinition(d, doc, null); doc.EditRebuild3();
    print("P39b back: base flange " + ok + ", Sheet-Metal " + ok2 + "; " + Box() + "; " + SmRead());
}
catch (Exception ex) { print("P39b back threw " + ex.GetType().Name + ": " + ex.Message); }
"""

FLANGE = r"""
IFeatureManager fm = doc.FeatureManager;
IEdge e = Pick.EdgeAt(100, 0, 0);
print("P39b flange edge: " + Pick.Describe(e));
for (int t = 0; t < 3; t++)
{
    try
    {
        doc.ClearSelection2(true);
        if (t >= 1) ((IEntity)e).Select4(false, null);
        IEdgeFlangeFeatureData d = (IEdgeFlangeFeatureData)fm.CreateDefinition(37);
        int added = t == 2 ? -99 : d.AddEdges(new object[] { e }, null);
        d.BendAngle = Math.PI / 2; d.UseDefaultBendRadius = true; d.OffsetType = 1; d.OffsetDistance = 0.05; d.PositionType = 1; d.OffsetDimType = 1;
        IFeature f = (IFeature)fm.CreateFeature(d); doc.ClearSelection2(true);
        print("P39b flange try " + t + (t == 0 ? " (AddEdges, nothing selected)" : t == 1 ? " (AddEdges + edge selected)" : " (edge selected only)") + ": AddEdges " + added + ", edge count " + d.GetEdgeCount() + ", CreateFeature -> " + (f == null ? "null" : f.Name + " [" + f.GetTypeName2() + "]; " + Box()));
        if (f != null) { f.Name = "Flange"; break; }
    }
    catch (Exception ex) { print("P39b flange try " + t + " threw " + ex.GetType().Name + ": " + ex.Message); }
}
print("P39b tree: " + Tree());
"""

BEND = r"""
IFeatureManager fm = doc.FeatureManager;
IFace2 top = Pick.FaceAt(0, 0, 0);
print("P39b top face at y 0: " + (top == null ? "none" : Pick.Describe(top)));
SkSketch b = Sk.Begin(top, "Bend line");
double[] a1 = b.FromModel(-60, 0, -60), a2 = b.FromModel(-60, 0, 60);
SkLine l = b.Line(a1[0], a1[1], a2[0], a2[1]);
b.Coincident(l.Start, b.Ref(Pick.EdgeAt(0, 0, -60))); b.Coincident(l.End, b.Ref(Pick.EdgeAt(0, 0, 60)));
b.Parallel(l, b.Ref(Pick.EdgeAt(-100, 0, 0)));
b.Dist(l.Start, b.Ref(Pick.EdgeAt(-100, 0, 0)), "bend_x", 40);
b.Close();
int[] marks = { 0, 4 };
foreach (int m in marks)
{
    try
    {
        doc.ClearSelection2(true);
        bool sel = F("Bend line").Select2(false, m);
        ISketchedBendFeatureData d = (ISketchedBendFeatureData)fm.CreateDefinition(35);
        d.SetFixedFace(0.05, 0, 0, null);
        d.BendAngle = Math.PI / 2; d.UseDefaultBendRadius = true; d.PositionType = 1;
        IFeature f = (IFeature)fm.CreateFeature(d); doc.ClearSelection2(true);
        print("P39b sketched bend mark " + m + ": selected " + sel + ", CreateFeature -> " + (f == null ? "null" : f.Name + " [" + f.GetTypeName2() + "]; " + Box()));
        if (f != null) { f.Name = "Bend"; break; }
    }
    catch (Exception ex) { print("P39b sketched bend mark " + m + " threw " + ex.GetType().Name + ": " + ex.Message); }
}
print("P39b tree: " + Tree());
"""


def ex(code):
    return ("sw_exec", {"code": code, "members": MEMBERS, "render": False})


STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ex(BUILD), ("expect", "P39b base flange: Base-Flange"),
    ex(WRITE),
    ex(FLANGE),
    ex(BEND),
    ("sw_render", {"views": ["iso"]}),
    ("sw_session", {"action": "close", "name": PLATE, "discard": True}),
    RESTORE_STEP,
]
