# Build a plate with a hole from dimensions on a scratch part, change a dimension, break it on purpose, export.
import os
from host import work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work()

PLATE = r'''
if (!doc.Extension.SelectByID2("Front Plane", "PLANE", 0, 0, 0, false, 0, null, 0)) Fail("could not select Front Plane");
doc.SketchManager.InsertSketch(true);
doc.SketchManager.AddToDB = true;
object[] rect = doc.SketchManager.CreateCenterRectangle(0, 0, 0, mm(60), mm(40), 0) as object[];
doc.SketchManager.AddToDB = false;
if (rect == null) Fail("rectangle not created");
print("rectangle segments: " + rect.Length);
// dimension width and height
doc.ClearSelection2(true);
ISketchSegment top = null, right = null;
foreach (object o in rect) { ISketchLine l = o as ISketchLine; if (l == null) continue; ISketchPoint a = l.GetStartPoint2() as ISketchPoint, b = l.GetEndPoint2() as ISketchPoint;
  if (Math.Abs(a.Y - b.Y) < 1e-9 && a.Y > 0) top = (ISketchSegment)o; if (Math.Abs(a.X - b.X) < 1e-9 && a.X > 0) right = (ISketchSegment)o; }
if (top == null || right == null) Fail("edges not found");
bool oldInput = app.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swInputDimValOnCreate);
app.SetUserPreferenceToggle((int)swUserPreferenceToggle_e.swInputDimValOnCreate, false);
try {
  top.Select4(false, null); object d1 = doc.AddDimension2(0, mm(55), 0);
  doc.ClearSelection2(true); right.Select4(false, null); object d2 = doc.AddDimension2(mm(75), 0, 0);
  print("dims: " + (d1 != null) + " " + (d2 != null));
} finally { app.SetUserPreferenceToggle((int)swUserPreferenceToggle_e.swInputDimValOnCreate, oldInput); }
doc.ClearSelection2(true);
ISketch sk = doc.SketchManager.ActiveSketch as ISketch;
print("sketch status: " + sk.GetConstrainedStatus());
doc.SketchManager.InsertSketch(true);
IFeature f = doc.FeatureManager.FeatureExtrusion3(true, false, false, 0, 0, mm(6), 0, false, false, false, false, 0, 0, false, false, false, false, true, true, true, 0, 0, false) as IFeature;
if (f == null) Fail("extrude returned null");
f.Name = "Plate";
return f;
'''

HOLE = r'''
IFace2 face = PlanarFace(0, 0, 1);
if (face == null) Fail("no +Z face");
Select(face);
doc.SketchManager.InsertSketch(true);
ISketchSegment c = doc.SketchManager.CreateCircleByRadius(mm(30), mm(20), 0, mm(5));
if (c == null) Fail("circle not created");
doc.SketchManager.InsertSketch(true);
IFeature cut = doc.FeatureManager.FeatureCut4(true, false, false, 1, 0, 0, 0, false, false, false, false, 0, 0, false, false, false, false, false, true, true, true, true, false, 0, 0, false, false) as IFeature;
if (cut == null) Fail("cut returned null");
cut.Name = "Hole";
return cut;
'''

STEPS = [
    ("sw_session", {"action": "close", "name": "t01_plate", "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("expect_error", False),
    ("sw_exec", {"code": PLATE}),
    ("expect", "features added"),
    ("expect", "solid bodies 0 -> 1"),
    ("sw_inspect", {"sections": ["summary", "features", "dimensions"]}),
    ("sw_exec", {"code": HOLE}),
    ("expect", "Hole [ICE]"),
    ("sw_inspect", {"sections": ["features", "dimensions", "faces"]}),
    ("sw_render", {"views": ["iso", "front", "top", "right"]}),
    # compile error must not run anything
    ("sw_exec", {"code": "doc.NoSuchMethod(1);"}),
    ("expect_error", True),
    ("expect", "nothing was run"),
    # runtime failure reports the line
    ("sw_exec", {"code": "print(\"before\");\nIFeature f = Feat(\"Nope\");\nprint(f.Name);"}),
    ("expect_error", True),
    ("expect", "line 3"),
    ("sw_session", {"action": "save_as", "path": os.path.join(OUT, "t01_plate.SLDPRT"), "overwrite": True}),
    ("sw_export", {"path": os.path.join(OUT, "t01_plate.step"), "overwrite": True, "verify_reimport": True}),
    ("sw_export", {"path": os.path.join(OUT, "t01_plate.dxf"), "overwrite": True}),
    ("sw_export", {"path": os.path.join(OUT, "t01_plate.stl"), "overwrite": True}),
    ("sw_render", {"views": ["iso"], "zoom_feature": "Hole"}),
    ("sw_render", {"views": ["current"]}),
    ("sw_status", {}),
]
