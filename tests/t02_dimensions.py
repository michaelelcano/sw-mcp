# Dimension edits on the scratch plate: a good change, a change that breaks the rebuild (must revert), global variables.
# Needs t01 first, in the same SOLIDWORKS session: it activates t01_plate, which t01 made and left open.
import os
from host import work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work()
ADD_VAR = r'''
IEquationMgr eq = doc.GetEquationMgr();
int i = eq.Add2(-1, "\"thk\" = 6mm", true);
int j = eq.Add2(-1, "\"D1@Plate\" = \"thk\"", true);
print("added at " + i + ", " + j + "; count " + eq.GetCount());
'''
RESET = r'''
IEquationMgr eq = doc.GetEquationMgr();
for (int i = eq.GetCount() - 1; i >= 0; i--) eq.Delete(i);
((IDimension)doc.Parameter("D1@Sketch1")).SetSystemValue3(mm(120), 1, null);
((IDimension)doc.Parameter("D2@Sketch1")).SetSystemValue3(mm(80), 1, null);
((IDimension)doc.Parameter("D1@Plate")).SetSystemValue3(mm(6), 1, null);
'''
STEPS = [
    ("sw_session", {"action": "activate", "name": "t01_plate"}),
    ("expect_error", False),
    ("sw_exec", {"code": RESET}),
    ("expect", "Rebuild problems: none"),
    ("sw_set_dimensions", {"values": {"D2@Sketch1": 100}}),
    ("expect", "D2@Sketch1: 80 mm -> 100 mm"),
    ("expect", "bounding box 120 x 80 x 6 mm"),
    ("expect", "-> 120 x 100 x 6 mm"),
    ("sw_set_dimensions", {"values": {"D1@Sketch1": 20}}),          # hole now falls outside the plate
    ("expect_error", True),
    ("expect", "REVERTED"),
    ("sw_inspect", {"sections": ["summary", "dimensions"]}),
    ("expect", "D1@Sketch1 = 120 mm"),
    ("expect", "rebuild problems: none"),
    ("sw_set_dimensions", {"values": {"D9@Nope": 5}}),
    ("expect_error", True),
    ("expect", "Nothing was changed"),
    ("sw_api_docs", {"query": "IEquationMgr.Add*"}),
    ("sw_exec", {"code": ADD_VAR}),
    ("sw_inspect", {"sections": ["equations"]}),
    ("sw_set_dimensions", {"values": {"thk": 10}}),
    ("expect", "-> 120 x 100 x 10 mm"),
    ("sw_session", {"action": "undo", "steps": 1}),
    ("sw_exec", {"code": RESET}),
    ("expect", "Rebuild problems: none"),
    ("sw_session", {"action": "save_as", "path": os.path.join(OUT, "t01_plate.SLDPRT"), "overwrite": True}),
    ("sw_session", {"action": "save", }),
    ("expect_error", False),
]
