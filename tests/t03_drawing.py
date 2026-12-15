# Make a drawing of the scratch plate: three standard views plus an isometric, model dimensions, PDF.
# J1 (DESIGN Phase 7): the model's dimensions come into the drawing (InsertModelAnnotations3, dimensions marked for drawing); the
# drawing's own display dimensions are then read back per view with their full model names and counted.
import os
from host import work, require  # work_dir from tests/host.py; the folder is made on Windows only
# Needs t01 first: it draws sw-mcp-work\t01_plate.SLDPRT, which t01 saves. The plate is opened here before the drawing is
# made: Create3rdAngleViews2 returns False for a model that is not open in its own window (PROBES P101).
OUT = work()
MODEL = require(os.path.join(OUT, "t01_plate.SLDPRT"), "tests/t01_build_part.py")
VIEWS = r'''
IDrawingDoc dr = (IDrawingDoc)doc;
string model = @"MODELPATH";
bool ok = dr.Create3rdAngleViews2(model);
print("Create3rdAngleViews2: " + ok);
IView iso = dr.CreateDrawViewFromModelView3(model, "*Isometric", 0.32, 0.22, 0);
print("iso view: " + (iso != null ? iso.Name : "null"));
object annos = dr.InsertModelAnnotations3((int)swImportModelItemsSource_e.swImportModelItemsFromEntireModel, (int)swInsertAnnotation_e.swInsertDimensionsMarkedForDrawing, true, false, false, true);
object[] arr = annos as object[];
print("annotations inserted: " + (arr == null ? 0 : arr.Length));
doc.ForceRebuild3(false);
List<string> names = new List<string>(); IView vw = dr.GetFirstView() as IView;
while (vw != null)
{
  IDisplayDimension dd = vw.GetFirstDisplayDimension5() as IDisplayDimension;
  while (dd != null) { IDimension dm = dd.GetDimension2(0); names.Add(vw.Name + ": " + (dm == null ? "?" : dm.FullName)); dd = dd.GetNext5() as IDisplayDimension; }
  vw = vw.GetNextView() as IView;
}
if (names.Count == 0) Fail("J1: the drawing shows no model dimensions after InsertModelAnnotations3");
print("J1 drawing dimensions: " + names.Count + " (" + string.Join("; ", names.ToArray()) + ")");
'''.replace("MODELPATH", MODEL)
STEPS = [
    ("sw_session", {"action": "close", "name": "t03_plate_drawing", "discard": True}),
    ("sw_api_docs", {"query": "enum:swImportModelItemsSource_e;enum:swInsertAnnotation_e;enum:swDwgPaperSizes_e"}),
    ("sw_session", {"action": "open", "path": MODEL}),
    ("expect_error", False),
    ("sw_session", {"action": "new", "kind": "drawing", "paper": "A3"}),
    ("expect_error", False),
    ("sw_exec", {"code": VIEWS}),
    ("expect", "views 0 -> 4"),
    ("expect", "J1 drawing dimensions: "),
    ("sw_inspect", {"sections": ["summary", "drawing"]}),
    ("sw_render", {}),
    ("sw_session", {"action": "save_as", "path": os.path.join(OUT, "t03_plate_drawing.SLDDRW"), "overwrite": True}),
    ("sw_export", {"path": os.path.join(OUT, "t03_plate_drawing.pdf"), "overwrite": True}),
    ("sw_export", {"path": os.path.join(OUT, "t03_plate_drawing.dxf"), "overwrite": True}),
    ("sw_status", {}),
]
