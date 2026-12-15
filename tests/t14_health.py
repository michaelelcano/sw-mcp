# Phase 2 of docs/DESIGN.md, E1 sw_check health (src/CheckHealth.cs, lib/Rules.cs): a plate built by the rules reads clean, with the
# verbose list, the feature filter and bad arguments; then one variant per ERROR class, each on a fresh reopen of the saved clean plate:
# an automatic-dimension name (R17), a parameter that breaks the rebuild, an under-defined sketch with its waiver and without (R1), a
# Fixed relation without and with a waiver (R2), a relation left dangling (R3) and a deleted feature that leaves a broken
# equation (no "disabled" check: IEquationMgr.Disabled reads true for all but the first equation, PROBES P47); and one INFO (a suppressed feature). R5 (references to another document) needs a second document and is not built here.
# Scratch part in <work_dir>\tests, created by this test and closed at the end.
import os

from host import work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work("tests")
PLATE = os.path.join(OUT, "t14_plate.SLDPRT")

# sw_check picks the check with this argument (src/Check.cs).
CHECK_ARG = "action"


def health(**kw):
    d = {CHECK_ARG: "health"}
    d.update(kw)
    return ("sw_check", d)


# 120 x 80 x 6 plate, two 10 mm holes 70 apart held centred on the origin; every size a parameter, every sketch fully defined, no
# dimension equal to an unbound value.
BUILD = r"""
Par.Set("plate_w", 120, note: "plate width, along X");
Par.Set("plate_d", 80, note: "plate depth, along Z");
Par.Set("plate_t", 6, note: "plate thickness, along Y");
Par.Set("hole_d", 10, note: "hole diameter");
Par.Set("hole_pitch", 70, note: "hole centre to centre, along X");

SkSketch s = Sk.Begin("Top Plane", "Base profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 120, 80);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 120).Bind("plate_w");
s.Length(r.Left, "plate_d", 80).Bind("plate_d");
s.Close();
Ft.Extrude("Plate", "Base profile", Ft.Blind("plate_t"));

SkSketch h = Sk.Begin("Top Plane", "Hole profile").For(Sk.Use.Cut);
SkCircle a = h.Circle(-35, 0, 10), b = h.Circle(35, 0, 10);
SkLine axis = h.CLine(a.Center, b.Center);
h.Horizontal(axis);
h.Midpoint(h.Origin, axis);
h.Equal(a, b);
h.Dia(a, "hole_d", 10).Bind("hole_d");
h.DistH(a.Center, b.Center, "hole_pitch", 70).Bind("hole_pitch");
h.Close();
Ft.Cut("Holes", "Hole profile", Ft.ThroughAllBoth());
"""

# R17: a dimension renamed as automatic dimensioning names them (its equation follows the rename, PROBES P8).
AUTO_NAME = r"""
((IDimension)doc.Parameter("hole_d@Hole profile")).Name = "auto_1";
print("renamed: " + ((IDimension)doc.Parameter("auto_1@Hole profile")).FullName);
"""

# R1: a free rectangle that overlaps the plate's edge (so it merges into the one body), closed with a waiver.
TAB = r"""
SkSketch t = Sk.Begin("Top Plane", "Tab profile").For(Sk.Use.Boss);
t.CornerRect(50, -10, 80, 10);
t.Close(allowUnderDefined: "t14: a free tab, to check the waiver");
Ft.Extrude("Tab", "Tab profile", Ft.Blind(6));
"""

# R2: a pin held by a Fixed relation, allowed by allowFix (off the origin, so nothing else ties its centre).
PIN = r"""
SkSketch p = Sk.Begin("Top Plane", "Pin profile", allowFix: "t14: a fixed pin, to check the waiver").For(Sk.Use.Boss);
SkCircle c = p.Circle(0, 25, 8);
p.Fix(c.Center);
p.Dia(c, "pin_d", 8);
p.Close();
Ft.Extrude("Pin", "Pin profile", Ft.Blind(10));
"""


# Writes the waiver property of a sketch as Sk.Close writes it (Add3, delete and add). Text without "under-defined" or "fixed accepted"
# takes the waiver away.
def waiver(sketch, text):
    return ("sw_exec", {"code": r"""
ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager("");
pm.Add3("swmcp_waiver:%s", 30, "%s", 1);
print("waiver now: " + SkRead.Waiver(doc, "%s"));
""" % (sketch, text, sketch)})


# R3: a circle on the top face held concentric with a hole's rim (a model edge); deleting the cut then leaves the relation dangling.
MARK = r"""
IFace2 top = Pick.FaceAt(0, 6, 20);
IEdge rim = Pick.Rim(Pick.CylFaces("Holes")[0], top, 1)[0];
double[] cp = ((ICurve)rim.GetCurve()).CircleParams as double[];
SkSketch m = Sk.Begin(top, "Mark profile");
double[] at = m.FromModel(cp[0] * 1000, cp[1] * 1000, cp[2] * 1000);
SkCircle c = m.Circle(at[0], at[1], 16);
m.Concentric(c, m.Ref(rim));
m.Dia(c, "mark_d", 16);
m.Close();
"""

# Raw delete of one feature, its children left in place (no prompt through the API, PROBES P8).
def delete_raw(feature):
    return ("sw_exec", {"code": r"""
IFeature f = Feat("%s");
doc.ClearSelection2(true);
print("selected: " + f.Select2(false, 0));
print("deleted: " + doc.Extension.DeleteSelection2(0));
doc.ClearSelection2(true);
""" % feature})


SUPPRESS = r"""
Ft.Suppress("Holes");
"""

REOPEN = [
    ("sw_session", {"action": "close", "name": PLATE, "discard": True}),
    ("expect_error", False),
    ("sw_session", {"action": "open", "path": PLATE, "read_only": False}),
    ("expect_error", False),
]

STEPS = [
    ("sw_session", {"action": "close", "name": "t14_plate", "discard": True}),   # a leftover from an earlier run, if any
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("expect", "Sketch 'Base profile': fully defined"),
    ("expect", "Sketch 'Hole profile': fully defined"),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    # 1. clean: no finding at all
    health(),
    ("expect_error", False),
    ("expect", "Health of 't14_plate"),
    ("expect", ": 2 sketches, "),
    ("expect", " features, 1 solid body, "),
    ("expect", "HEALTH: clean (0 notes, 0 info)"),
    ("expect_not", "ERROR "),
    ("expect_not", "NOTE "),
    ("expect_not", "INFO "),
    health(verbose=True),
    ("expect_error", False),
    ("expect", "Checked:"),
    ("expect", "sketch 'Base profile' on Top Plane: FULLY DEFINED, "),
    ("expect", "; used by 'Plate'"),
    ("expect", "sketch 'Hole profile' on Top Plane: FULLY DEFINED, "),
    ("expect", "; used by 'Holes'"),
    ("expect", "feature 'Plate' [Extrusion]: depth = 6 mm"),
    ("expect", "Not checked by sw_check health: R8, R11, R13, R15, R16"),
    ("expect", "HEALTH: clean (0 notes, 0 info)"),
    health(feature="hole"),
    ("expect_error", False),
    ("expect", "only findings on names containing 'hole' (2 match)"),
    ("expect", "HEALTH: clean (0 notes, 0 info)"),
    health(feature="no such feature"),
    ("expect_error", False),
    ("expect", "(no sketch or feature name contains it)"),

    # bad arguments: refused before anything runs
    ("sw_check", {CHECK_ARG: "bogus"}),
    ("expect_error", True),
    ("expect", "sw_check needs action: health, flex, suppress, compare, interference or bends, not 'bogus'. Nothing was done."),
    ("sw_check", {}),
    ("expect_error", True),
    ("expect", "sw_check needs action: health, flex, suppress, compare, interference or bends. Nothing was done."),
    ("sw_check", {CHECK_ARG: "health", "path": PLATE}),
    ("expect_error", True),
    ("expect", "sw_check health does not take path (compare or interference), so nothing was done."),
    ("sw_check", {CHECK_ARG: "health", "detail": True}),
    ("expect_error", True),
    ("expect", "sw_check has no argument detail"),

    # 2. R17: a dimension named auto_N
    ("sw_exec", {"code": AUTO_NAME}),
    ("expect_error", False),
    ("expect", "renamed: auto_1@Hole profile"),
    health(),
    ("expect_error", False),
    ("expect", "ERROR R17 dimension auto_1@Hole profile: carries an automatic-dimension name (auto_1 = 10 mm"),
    ("expect", "Fix: in an sw_exec script open the sketch (Sk.Edit(\"Hole profile\")), delete it (s.DeleteDim(\"auto_1\"))"),
    ("expect", "HEALTH: 1 errors"),
] + REOPEN + [

    # 3. a rebuild error: the holes pushed off the plate, kept (revert_on_error false)
    ("sw_parameters", {"action": "set", "name": "hole_pitch", "value": 200, "revert_on_error": False}),
    ("expect_error", False),
    health(),
    ("expect_error", False),
    # Since the Phase 3 build (2026-12-11) What's Wrong and IFeature.GetErrorCode2 both give Unknown here after the edit's own read
    # said CutNotIntersectModel; the finding itself is what this checks. Open question in PROBES (Other observations).
    ("expect_re", r"ERROR rebuild feature 'Holes': has a rebuild error: (CutNotIntersectModel|Unknown)\."),
    ("expect", "HEALTH: 1 errors"),
] + REOPEN + [

    # 4. R1: under defined with a waiver (NOTE), then the waiver taken away (ERROR); the feature filter leaves it out
    ("sw_exec", {"code": TAB}),
    ("expect_error", False),
    ("expect", "Sketch 'Tab profile': under defined (WAIVED: t14: a free tab, to check the waiver)"),
    health(),
    ("expect_error", False),
    ("expect", "NOTE R1 sketch 'Tab profile': is UNDER DEFINED: free "),
    ("expect", "Waived: under-defined accepted: t14: a free tab, to check the waiver"),
    ("expect", "NOTE R33 feature 'Tab': has a Blind depth of 6 mm, exactly the distance from its sketch plane to a face of 'Plate'"),   # the tab is as thick as the plate
    ("expect", "HEALTH: clean (2 notes, 0 info)"),
    health(feature="Hole"),
    ("expect_error", False),
    ("expect_not", "Tab profile"),
    ("expect", "HEALTH: clean (0 notes, 0 info)"),
    waiver("Tab profile", "t14: waiver taken away"),
    ("expect_error", False),
    ("expect", "waiver now: t14: waiver taken away"),
    health(),
    ("expect_error", False),
    ("expect", "ERROR R1 sketch 'Tab profile': is UNDER DEFINED: free "),
    ("expect", "Fix: in an sw_exec script open it (Sk.Edit(\"Tab profile\")) and run s.Missing()"),
    ("expect", "HEALTH: 1 errors"),
] + REOPEN + [

    # 5. R2: a Fixed relation with no waiver stored (ERROR), then with one (NOTE)
    ("sw_exec", {"code": PIN}),
    ("expect_error", False),
    ("expect", "Sketch 'Pin profile': fully defined"),
    waiver("Pin profile", "t14: no waiver"),
    ("expect_error", False),
    health(),
    ("expect_error", False),
    ("expect", "ERROR R2 sketch 'Pin profile': has 1 Fixed relation(s) on "),
    ("expect", "s.DeleteRelation(\"fixed\", s.Find(\""),
    ("expect", "HEALTH: 1 errors"),
    waiver("Pin profile", "fixed accepted: t14, a pin held in place"),
    ("expect_error", False),
    health(),
    ("expect_error", False),
    ("expect", "NOTE R2 sketch 'Pin profile': has 1 Fixed relation(s) on "),
    ("expect", "Waived: fixed accepted: t14, a pin held in place."),
    ("expect", "HEALTH: clean (1 notes, 0 info)"),
] + REOPEN + [

    # 6. INFO: a suppressed feature (its sketch and dimensions are not reported again)
    ("sw_exec", {"code": SUPPRESS}),
    ("expect_error", False),
    health(),
    ("expect_error", False),
    ("expect", "INFO suppressed feature 'Holes': is suppressed"),
    ("expect_not", "Hole profile"),
    ("expect", "HEALTH: clean (0 notes, 1 info)"),
] + REOPEN + [

    # 7. R3: a relation left dangling when the edge it was tied to goes away
    ("sw_exec", {"code": MARK}),
    ("expect_error", False),
    ("expect", "Sketch 'Mark profile': fully defined"),
    delete_raw("Holes"),
    ("expect_error", False),
    ("expect", "deleted: True"),
    health(),
    ("expect_error", False),
    ("expect", "ERROR R3 sketch 'Mark profile': "),
    ("expect", "dangling relation(s)"),
    ("expect", " errors"),
    ("expect_not", "HEALTH: clean"),
] + REOPEN + [

    # 8. equations: deleting the extrude that owns a linked dimension leaves its equation broken (PROBES P8) and an Equations rebuild error
    delete_raw("Plate"),
    ("expect_error", False),
    ("expect", "deleted: True"),
    health(),
    ("expect_error", False),
    ("expect", "ERROR equations part: equation "),
    ("expect", "names depth@Plate, which no longer exists"),
    ("expect", "ERROR rebuild feature 'Equations': has a rebuild error"),
    ("expect_not", "are disabled"),
    ("expect_not", "HEALTH: clean"),

    ("sw_session", {"action": "close", "name": PLATE, "discard": True}),
    ("expect_error", False),
    ("sw_status", {}),
    ("expect_not", "t14_"),
    ("expect_not", "CommandInProgress was found ON"),
]

# 9. Dimensions to reference planes (issue 13 of a camera module review; PROBES P76): a sketch drawn with the plain API, its circle's
#    centre dimensioned to the Right Plane, the Top Plane, the origin and a model edge. The two redundant ones (origin, edge) come
#    out driven. Health calls the planes planes, keeps the edge a model edge, and counts no driven dimension as over-defining.
PLANE_BOX = r"""
SkSketch s = Sk.Begin("Top Plane", "Box profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 40, 30);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "w", 40); s.Length(r.Left, "d", 30);
s.Close();
Ft.Extrude("Box", "Box profile", Ft.Blind(20));
"""

PLANE_DIMS = r"""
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

STEPS += [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("planepart", r"New part from [^:]+: (.+?) \(part")),
    ("expect_error", False),
    ("sw_exec", {"code": PLANE_BOX}),
    ("expect_error", False),
    ("sw_exec", {"code": PLANE_DIMS}),
    ("expect_error", False),
    ("expect", "to Right Plane: selected True/True, D1@Hole sketch"),
    ("expect", "to the box's top front edge: selected True/True, D4@Hole sketch"),
    health(),
    ("expect_error", False),
    ("expect", "distance P0.2 to plane 'Right Plane'"),
    ("expect", "distance P0.2 to plane 'Top Plane'"),
    ("expect", "INFO R5 sketch 'Hole sketch': is located from other geometry of this part: D4 to model edge"),
    ("expect_not", "D1 to model edge"),
    ("expect_not", "D2 to model edge"),
    ("expect_not", "over-defining"),
    ("expect", "INFO R12 sketch 'Hole sketch': has driven (reference) dimensions"),
    ("sw_session", {"action": "close", "name": "{planepart}", "discard": True}),
    ("expect_error", False),
    ("sw_status", {}),
    ("expect_error", False),
]
