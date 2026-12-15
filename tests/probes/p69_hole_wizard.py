# P69 (DESIGN C8, Phase 4): what IFeatureManager.HoleWizard5 does with each value for a counterbore, how the near-side countersink is
# switched on afterwards, and whether the Hole Wizard's own dimensions can be bound to parameters.
# T4 live 2026-12-11 found: HoleWizard5 with the position sketch selected returns null, with its points selected it works; a counterbore
# with Value4 = 7.2 mm and Value5 = 90 deg made no countersink. Distinct values below show which Value lands in which hole property.
# Scratch part <work_dir>\probes\p69_part.SLDPRT, closed at the end without saving.
import ntpath

from host import work

PART = ntpath.join(work("probes"), "p69_part.SLDPRT")

BUILD = r"""
Par.Set("p_w", 40); Par.Set("p_d", 30); Par.Set("p_t", 8);
SkSketch s = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 40, 30); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "p_w", 40).Bind("p_w"); s.Length(r.Left, "p_d", 30).Bind("p_d"); s.Close();
Ft.Extrude("Plate", "Plate sketch", Ft.Blind("p_t"));
"""

HOLE = r"""
SkSketch h = Sk.Begin(Pick.Faces(0, 1, 0)[0], "Hole points");
SkPoint a = h.Point(-10, 5), b = h.Point(10, 5);
h.Horizontal(a, b);
h.DistH(h.Origin, a, "a_x", 10); h.DistV(h.Origin, a, "a_y", 5);
h.DistH(a, b, "pitch", 20);
h.Close();
doc.ClearSelection2(true); a.P.Select4(true, null); b.P.Select4(true, null);
int fastener = (int)swWzdHoleStandardFastenerTypes_e.swStandardISOSocketHeadCap;
// The T4 values (-1 for unused): with distinct small values in V3 and V6 to V12 it returned null (first P69 run).
IFeature hw = null;
for (int attempt = 0; attempt < 2 && hw == null; attempt++) {
  if (attempt == 1) { doc.ClearSelection2(true); ((IFeature)((IPartDoc)doc).FeatureByName("Hole points")).Select2(false, 0); doc.ClearSelection2(true); a.P.Select4(true, null); b.P.Select4(true, null); }
  hw = (IFeature)doc.FeatureManager.HoleWizard5((int)swWzdGeneralHoleTypes_e.swWzdCounterBore, (int)swWzdHoleStandards_e.swStandardISO, fastener, "M3",
      (short)swEndConditions_e.swEndCondThroughAll, 0.0034, 0.010, 0, 0.0062, 0.0032, -1, 0.0072, Math.PI / 2, -1, -1, -1, -1, -1, -1, -1,
      "", false, true, true, false, false, false);
  print("P69 attempt " + attempt + ": " + (hw == null ? "null" : hw.Name));
}
if (hw == null) Ctx.Fail("HoleWizard5 returned null both times");
hw.Name = "P69 holes";
IWizardHoleFeatureData2 d = (IWizardHoleFeatureData2)hw.GetDefinition();
Func<double, string> mm = x => Math.Round(x * 1000, 3).ToString();
Func<double, string> dg = x => Math.Round(x * 180 / Math.PI, 2).ToString();
print("P69 values in: Diameter 3.4, V1 6.2, V2 3.2, V3 -1, V4 7.2, V5 90 deg, V6..V12 -1");
print("P69 read: ThruHoleDiameter " + mm(d.ThruHoleDiameter) + ", HoleDiameter " + mm(d.HoleDiameter) + ", CounterBoreDiameter " + mm(d.CounterBoreDiameter) + ", CounterBoreDepth " + mm(d.CounterBoreDepth) +
      ", HeadClearance " + mm(d.HeadClearance) + ", NearSideCounterSink " + d.NearSideCounterSink + " " + mm(d.NearCounterSinkDiameter) + " / " + dg(d.NearCounterSinkAngle) + " deg" +
      ", FarSideCounterSink " + d.FarSideCounterSink + " " + mm(d.FarCounterSinkDiameter) + " / " + dg(d.FarCounterSinkAngle) + " deg" +
      ", UnderHeadCounterSink " + d.UnderHeadCounterSink + " " + mm(d.UnderHeadCounterSinkDiameter) + " / " + dg(d.UnderHeadCounterSinkAngle) + " deg" +
      ", MidCounterSink " + mm(d.MidCounterSinkDiameter) + " / " + dg(d.MidCounterSinkAngle) + " deg, OffsetDistance " + mm(d.OffsetDistance) + ", HeadClearanceType " + d.HeadClearanceType);
Func<string> faces = () => { int cones = 0, cyl = 0; object[] fs = (object[])hw.GetFaces(); if (fs != null) foreach (object o in fs) { ISurface su = (ISurface)((IFace2)o).GetSurface(); if (su.IsCone()) cones++; else if (su.IsCylinder()) cyl++; } return cyl + " cylinders, " + cones + " cones"; };
print("P69 faces as made: " + faces());

// Near-side countersink switched on through the definition.
d = (IWizardHoleFeatureData2)hw.GetDefinition();
bool acc = d.AccessSelections(doc, null);
d.CounterBoreDiameter = 0.0062; d.CounterBoreDepth = 0.0032; d.HeadClearance = 0;
d.NearSideCounterSink = true; d.NearCounterSinkDiameter = 0.0072; d.NearCounterSinkAngle = Math.PI / 2;
d.FarSideCounterSink = false;
bool mod = hw.ModifyDefinition(d, doc, null);
d = (IWizardHoleFeatureData2)hw.GetDefinition();
print("P69 modify: access " + acc + ", ModifyDefinition " + mod + "; now cbore " + mm(d.CounterBoreDiameter) + " x " + mm(d.CounterBoreDepth) + ", near csink " + d.NearSideCounterSink + " " + mm(d.NearCounterSinkDiameter) + " / " + dg(d.NearCounterSinkAngle) + " deg; faces " + faces());

// The Hole Wizard's own dimensions, and whether a parameter can drive one.
IFeature sub = hw.GetFirstSubFeature() as IFeature; string dims = "";
while (sub != null) {
  IDisplayDimension dd = sub.GetFirstDisplayDimension() as IDisplayDimension;
  while (dd != null) { IDimension dm = (IDimension)dd.GetDimension2(0); dims += " [" + dm.FullName + " = " + Math.Round(((double[])dm.GetSystemValue3(1, null))[0] * 1000, 3) + "]"; dd = sub.GetNextDisplayDimension(dd) as IDisplayDimension; }
  sub = sub.GetNextSubFeature() as IFeature;
}
print("P69 sub-feature dimensions:" + dims);
"""

BIND = r"""
IFeature hw = (IFeature)((IPartDoc)doc).FeatureByName("P69 holes");
IFeature sub = hw.GetFirstSubFeature() as IFeature; string target = null;
while (sub != null && target == null) {
  IDisplayDimension dd = sub.GetFirstDisplayDimension() as IDisplayDimension;
  while (dd != null) { IDimension dm = (IDimension)dd.GetDimension2(0); if (dm.FullName.StartsWith("C'Bore Dia.")) { target = dm.FullName; break; } dd = sub.GetNextDisplayDimension(dd) as IDisplayDimension; }
  sub = sub.GetNextSubFeature() as IFeature;
}
print("P69 bind target " + target);
Par.Set("p69_cbore_d", 6.2);
Par.Bind(target, "p69_cbore_d");
Par.Set("p69_cbore_d", 6.5);
doc.ForceRebuild3(false);
IWizardHoleFeatureData2 d = (IWizardHoleFeatureData2)hw.GetDefinition();
double rmax = 0; object[] fs = (object[])hw.GetFaces(); foreach (object o in fs) { ISurface su = (ISurface)((IFace2)o).GetSurface(); if (su.IsCylinder()) rmax = Math.Max(rmax, ((double[])su.CylinderParams)[6] * 2000); }
print("P69 after binding to 6.5: definition cbore " + Math.Round(d.CounterBoreDiameter * 1000, 3) + ", widest cylinder " + Math.Round(rmax, 3));
"""

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("sw_exec", {"code": BUILD, "render": False}),
    ("expect_error", False),
    ("sw_exec", {"code": HOLE, "render": False}),
    ("sw_exec", {"code": BIND, "render": False}),
    ("sw_check", {"action": "health"}),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
]
