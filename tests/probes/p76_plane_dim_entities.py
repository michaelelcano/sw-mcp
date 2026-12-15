# P76 (issue 13 of the food camera report, 2026-12-12): how a sketch dimension to a reference plane, to the origin and to a model edge
# arrive through ISketchRelation.GetEntities / GetEntitiesType and the annotation's GetAttachedEntities3 / GetAttachedEntityTypes,
# and how sw_check health labels them today (it called Right Plane dimensions "to model edge"). On a new scratch part: a 40 x 30 x 20
# box from the lib, then a sketch on the Front Plane drawn with the plain API (as a UI sketch is): a circle at (10, 5) mm, its centre
# dimensioned to the Right Plane, the Top Plane, the origin and the box's top front edge. Read-only after that; closed with discard.

BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Box profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 40, 30);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "w", 40); s.Length(r.Left, "d", 30);
s.Close();
Ft.Extrude("Box", "Box profile", Ft.Blind(20));
"""

DIMS = r"""
int tog = (int)swUserPreferenceToggle_e.swInputDimValOnCreate; bool was = app.GetUserPreferenceToggle(tog); app.SetUserPreferenceToggle(tog, false);
try {
  IModelDoc2 d = doc; ISketchManager sm = d.SketchManager;
  d.ClearSelection2(true); d.Extension.SelectByID2("Front Plane", "PLANE", 0, 0, 0, false, 0, null, 0);
  sm.InsertSketch(true);
  IFeature skf = (IFeature)((ISketch)sm.ActiveSketch); skf.Name = "Hole sketch";
  sm.AddToDB = true;
  ISketchSegment c = (ISketchSegment)sm.CreateCircleByRadius(0.010, 0.005, 0, 0.002);
  sm.AddToDB = false;
  ISketchPoint ctr = (ISketchPoint)((ISketchArc)c).GetCenterPoint2();
  Func<string, Func<bool>, double, double, string> dim = (what, sel, x, y) => {
    d.ClearSelection2(true); bool a = ctr.Select4(false, null); bool b = sel();
    object dd = d.AddDimension2(x, y, 0); d.ClearSelection2(true);
    IDisplayDimension di = dd as IDisplayDimension;
    return what + ": selected " + a + "/" + b + ", " + (di == null ? "no dimension" : ((IDimension)di.GetDimension2(0)).FullName + " = " + Math.Round(((IDimension)di.GetDimension2(0)).SystemValue * 1000, 3) + " mm");
  };
  print(dim("to Right Plane", () => ((IFeature)((IPartDoc)d).FeatureByName("Right Plane")).Select2(true, 0), 0.005, 0.015));
  print(dim("to Top Plane", () => ((IFeature)((IPartDoc)d).FeatureByName("Top Plane")).Select2(true, 0), 0.020, 0.002));
  print(dim("to the origin", () => d.Extension.SelectByID2("Point1@Origin", "EXTSKETCHPOINT", 0, 0, 0, true, 0, null, 0), -0.010, 0.010));
  print(dim("to the box's top front edge", () => d.Extension.SelectByID2("", "EDGE", 0.0, 0.020, 0.015, true, 0, null, 0), 0.025, 0.012));
  sm.InsertSketch(true);
  d.EditRebuild3();
} finally { app.SetUserPreferenceToggle(tog, was); }
"""

READ = r"""IFeature f = doc.FirstFeature() as IFeature;
while (f != null)
{
  if (f.GetTypeName2() == "ProfileFeature")
  {
    ISketch sk = f.GetSpecificFeature2() as ISketch;
    object[] rels = sk == null ? null : sk.RelationManager.GetRelations(0) as object[];
    if (rels != null) foreach (object ro in rels)
    {
      ISketchRelation rl = ro as ISketchRelation; if (rl == null) continue;
      IDisplayDimension dd = rl.GetDisplayDimension() as IDisplayDimension; if (dd == null) continue;
      string line = f.Name + " " + ((IDimension)dd.GetDimension2(0)).FullName + ":";
      object[] es = rl.GetEntities() as object[]; int[] ts = null;
      try { ts = rl.GetEntitiesType() as int[]; } catch (Exception x) { line += " GetEntitiesType threw " + x.Message; }
      for (int i = 0; es != null && i < es.Length; i++)
      {
        object e = es[i]; string k = e == null ? "null" : "other";
        ISketchSegment sg = e as ISketchSegment; ISketchPoint sp = e as ISketchPoint; IFeature ef = e as IFeature;
        if (sg != null) { IFeature own = sg.GetSketch() as IFeature; k = "segment type " + sg.GetType() + ", construction " + sg.ConstructionGeometry + ", of '" + (own == null ? "?" : own.Name) + "'"; }
        else if (sp != null) { IFeature own = sp.GetSketch() as IFeature; k = "point type " + sp.Type + ", of '" + (own == null ? "?" : own.Name) + "'"; }
        else if (ef != null) k = "feature '" + ef.Name + "' " + ef.GetTypeName2();
        else if (e is IEdge) k = "edge"; else if (e is IFace2) k = "face"; else if (e is IVertex) k = "vertex";
        line += " [" + k + "; entity type " + (ts != null && i < ts.Length ? (Enum.GetName(typeof(swSketchRelationEntityTypes_e), ts[i]) ?? ts[i].ToString()) : "?") + "]";
      }
      IAnnotation an = dd.GetAnnotation() as IAnnotation;
      object[] ae = an == null ? null : an.GetAttachedEntities3() as object[]; int[] at = an == null ? null : an.GetAttachedEntityTypes() as int[];
      line += " | annotation:";
      for (int i = 0; ae != null && i < ae.Length; i++) { IFeature af = ae[i] as IFeature; line += " " + (af != null ? "feature '" + af.Name + "' " + af.GetTypeName2() : ae[i] == null ? "null" : (ae[i] is ISketchSegment ? "ISketchSegment" : ae[i] is ISketchPoint ? "ISketchPoint" : ae[i] is IEdge ? "IEdge" : "other")) + " (" + (at != null && i < at.Length ? (Enum.GetName(typeof(swSelectType_e), at[i]) ?? at[i].ToString()) : "?") + ")"; }
      print(line);
    }
  }
  f = f.GetNextFeature() as IFeature;
}"""

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("sw_exec", {"code": DIMS}),
    ("expect_error", False),
    ("sw_check", {"action": "health"}),
    ("sw_exec", {"code": READ}),
    ("expect_error", False),
    ("sw_render", {"views": ["front"]}),
    ("sw_session", {"action": "close", "discard": True}),
]
