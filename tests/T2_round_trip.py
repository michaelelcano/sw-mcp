# T2 round trip (docs/DESIGN.md section 8, Phase 3; FR1; D5a lib/Track.cs, D5b src/Changes.cs, P24). Server A builds the bracket and
# saves it; A is stopped and started again, so what it reads back comes from the snapshot on disk (%LOCALAPPDATA%\sw-mcp\snapshots),
# not from its memory. Server B, started as the user (SWMCP_TRACK=read: it writes no snapshot), plays the user with raw API calls in
# one sw_exec script through the in-process host (no library calls, never an out-of-process sketch): a dimension value (hole_x
# 22 -> 27), a fillet (Fillet1, 2 mm on the inside bend), a rename (Hole -> Mount hole), one deleted relation (the horizontal on the
# base leg's top line, so 'L profile' goes under-defined), a global variable (hole_d 5 -> 6 mm) and a new rough sketch (two lines,
# open, on the Front Plane, default name).
# Pass when: A's next call begins with CHANGED IN SOLIDWORKS SINCE <time> (earlier session) naming all six, the new sketch as
# "new sketch 'Sketch<n>' on Front Plane: UNDER DEFINED, 2 segments, 1 open chain, not used by a feature"; the call after it heads
# with nothing; sw_changes show lists them with old and new values (the last recorded block); sw_inspect sketch marks the free entity
# of 'L profile'; an Sk.Edit script adds the horizontal back and closes fully defined; a named baseline taken before that script
# shows the script's own edit; sw_check health reports exactly one ERROR, R1 on the rough sketch (not adopted), and NOTEs for
# Fillet1 (R14), D1@Fillet1 (R6) and the rough sketch's default name (R14).
# Needs the in-process host (sw_session load_host): B edits a sketch and draws one. Scratch part in <work_dir>\tests
# (tests/host.py), created by this test, closed with its changes discarded at the end.
import ntpath

from host import work  # work_dir from tests/host.py; the folder is made on Windows only

OUT = work("tests")
PART = ntpath.join(OUT, "T2_bracket.SLDPRT")

# The bracket of section 8, one hole. hole_x (the hole from the leg's end) is the one driving dimension left unbound, so a value
# set on it in SOLIDWORKS stays (an equation would put it back); no parameter is 22 or 27, so R10-style notes do not fire on it.
BUILD = r"""
Par.Set("leg_a", 60, note: "base leg length, along X");
Par.Set("leg_b", 40, note: "upright height, along Y");
Par.Set("width", 50, note: "bracket width, along Z");
Par.Set("thick", 4, note: "plate thickness");
Par.Set("hole_d", 5, note: "mount hole diameter");
Par.Set("hole_inset", 25, note: "hole centre from the side edge: centred");

SkSketch p = Sk.Begin("Front Plane", "L profile").For(Sk.Use.Boss);
SkPath l = p.Polyline(true, 0, 0, 60, 0, 60, 4, 4, 4, 4, 40, 0, 40);
p.Coincident(l.First, p.Origin);
p.Length(l.Lines[0], "leg_a", 60).Bind("leg_a");
p.Length(l.Lines[1], "base_t", 4).Bind("thick");
p.Length(l.Lines[4], "upright_t", 4).Bind("thick");
p.Length(l.Lines[5], "leg_b", 40).Bind("leg_b");
p.Close();
Ft.Extrude("Bracket", "L profile", Ft.MidPlane("width"));

IFace2 top = Pick.FaceAt(30, 4, 0);
IEdge endEdge = Pick.EdgesBetween(top, Pick.FaceAt(60, 2, 0), 1)[0], sideEdge = Pick.EdgesBetween(top, Pick.Face(0, 0, 1), 1)[0];
SkSketch h = Sk.Begin(top, "Hole profile").For(Sk.Use.Cut);
double[] at = h.FromModel(38, 4, 0);
SkCircle c = h.Circle(at[0], at[1], 5);
h.Dia(c, "hole_d", 5).Bind("hole_d");
h.Dist(c.Center, h.Ref(endEdge), "hole_x", 22);
h.Dist(c.Center, h.Ref(sideEdge), "hole_inset_z", 25).Bind("hole_inset");
h.Close();
Ft.Cut("Hole", "Hole profile", Ft.ThroughAll());
"""

# What the user would do in SOLIDWORKS, as raw API through the host (no library: the library is the assistant's). Each step prints what it
# did, so the record shows B's view; a step that cannot find its target fails the script (then A has nothing to report and T2 fails
# there, visibly).
AS_USER = r"""
// 1. a dimension value, in this configuration
IDimension t2dim = doc.Parameter("hole_x@Hole profile") as IDimension;
if (t2dim == null) Fail("no dimension hole_x@Hole profile");
int t2set = t2dim.SetSystemValue3(0.027, 1, null);
// 2. a global variable
IEquationMgr t2em = doc.GetEquationMgr() as IEquationMgr;
int t2eq = -1;
for (int t2k = 0; t2k < t2em.GetCount(); t2k++) if (t2em.get_Equation(t2k).Replace(" ", "").StartsWith("\"hole_d\"=")) t2eq = t2k;
if (t2eq < 0) Fail("no hole_d equation");
t2em.set_Equation(t2eq, "\"hole_d\" = 6mm");
bool t2rb1 = doc.EditRebuild3();
print("T2 USER: hole_x -> 27 (SetSystemValue3 " + t2set + "), hole_d equation now " + t2em.get_Equation(t2eq) + ", rebuild " + t2rb1);

// 3. a fillet on the inside bend edge (x = 4, y = 4, along Z), 2 mm, its default name
IEdge t2bend = null;
foreach (object t2b in (object[])((IPartDoc)doc).GetBodies2(0, true))
  foreach (object t2e in (object[])((IBody2)t2b).GetEdges())
  {
    IEdge t2ed = (IEdge)t2e; IVertex t2v1 = t2ed.GetStartVertex() as IVertex, t2v2 = t2ed.GetEndVertex() as IVertex;
    if (t2v1 == null || t2v2 == null) continue;
    double[] t2p1 = (double[])t2v1.GetPoint(), t2p2 = (double[])t2v2.GetPoint();
    if (Math.Abs(t2p1[0] - 0.004) < 1e-7 && Math.Abs(t2p1[1] - 0.004) < 1e-7 && Math.Abs(t2p2[0] - 0.004) < 1e-7 && Math.Abs(t2p2[1] - 0.004) < 1e-7) t2bend = t2ed;
  }
if (t2bend == null) Fail("no inside bend edge at x = 4, y = 4");
doc.ClearSelection2(true);
SelectData t2sd = ((ISelectionMgr)doc.SelectionManager).CreateSelectData(); t2sd.Mark = 1;
bool t2selok = ((IEntity)t2bend).Select4(false, t2sd);
IFeature t2fillet = doc.FeatureManager.FeatureFillet3(3, 0.002, 0, 0, 0, 0, 0, null, null, null, null, null, null, null) as IFeature;
doc.ClearSelection2(true);
if (t2fillet == null) Fail("FeatureFillet3 made nothing (edge selected: " + t2selok + ")");
print("T2 USER: fillet " + t2fillet.Name + " [" + t2fillet.GetTypeName2() + "]");

// 4. a rename
IFeature t2hole = null;
for (IFeature t2f = doc.FirstFeature() as IFeature; t2f != null; t2f = t2f.GetNextFeature() as IFeature) if (t2f.Name == "Hole") t2hole = t2f;
if (t2hole == null) Fail("no feature 'Hole'");
t2hole.Name = "Mount hole";
print("T2 USER: renamed Hole -> " + t2hole.Name);

// 5. one relation deleted: the horizontal on the base leg's top line (60, 4) -> (4, 4), so (4, 4) can slide up the upright
doc.ClearSelection2(true);
if (!doc.Extension.SelectByID2("L profile", "SKETCH", 0, 0, 0, false, 0, null, 0)) Fail("could not select sketch 'L profile'");
doc.EditSketch(); doc.ClearSelection2(true);
ISketch t2sk = doc.SketchManager.ActiveSketch as ISketch;
if (t2sk == null) Fail("EditSketch did not open 'L profile'");
ISketchRelation t2h = null;
foreach (object t2o in (object[])t2sk.RelationManager.GetRelations(0))
{
  ISketchRelation t2r = (ISketchRelation)t2o; if (t2r.GetRelationType() != 4) continue;
  object[] t2es = t2r.GetEntities() as object[]; ISketchLine t2ln = t2es == null || t2es.Length != 1 ? null : t2es[0] as ISketchLine;
  if (t2ln == null) continue;
  ISketchPoint t2a = (ISketchPoint)t2ln.GetStartPoint2(), t2z = (ISketchPoint)t2ln.GetEndPoint2();
  if (Math.Abs(t2a.Y - 0.004) < 1e-7 && Math.Abs(t2z.Y - 0.004) < 1e-7) t2h = t2r;
}
bool t2del = t2h != null && t2sk.RelationManager.DeleteRelation((SketchRelation)t2h);
doc.SketchManager.InsertSketch(true);
if (!t2del) Fail("the horizontal on the line at y = 4 was not found or not deleted");
print("T2 USER: deleted the horizontal on the top line of 'L profile'");

// 6. a new rough sketch on the Front Plane: two lines, open, beside the part, its default name
doc.ClearSelection2(true);
if (!doc.Extension.SelectByID2("Front Plane", "PLANE", 0, 0, 0, false, 0, null, 0)) Fail("could not select the Front Plane");
doc.SketchManager.InsertSketch(true);
doc.SketchManager.AddToDB = true; doc.SketchManager.AutoInference = false;  // as t18's raw sketch: no automatic relations
doc.SketchManager.CreateLine(0.07, 0.0, 0, 0.09, 0.0, 0);
doc.SketchManager.CreateLine(0.09, 0.0, 0, 0.09, 0.02, 0);
doc.SketchManager.InsertSketch(true);
doc.ClearSelection2(true);
IFeature t2new = doc.FeatureByPositionReverse(0) as IFeature;
bool t2rb2 = doc.EditRebuild3();
print("T2 USER: new sketch " + (t2new == null ? "?" : t2new.Name + " [" + t2new.GetTypeName2() + "]") + ", rebuild " + t2rb2);
"""

# The assistant puts the relation back: the top line of the base leg is the one line with both ends at y = 4.
FIX = r"""
SkSketch s = Sk.Edit("L profile");
SkLine topLine = s.Entities.OfType<SkLine>().First(x => Math.Abs(x.Start.Y - 4) < 0.01 && Math.Abs(x.End.Y - 4) < 0.01);
s.Horizontal(topLine);
s.Close();
"""

SINCE = r"CHANGED IN SOLIDWORKS SINCE (?:\d{4}-\d\d-\d\d )?\d\d:\d\d:\d\d"

STEPS = [
    ("server", "A"),
    # leftovers from an earlier run that stopped part way, if any (not checked: usually none is open)
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("sw_session", {"action": "load_host"}),

    # ---------------------------------------------------------------- A builds and saves
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("stop_on_error", True),
    ("sw_exec", {"code": BUILD}),
    ("expect", "Feature 'Hole' ["),
    ("sw_session", {"action": "save"}),
    ("stop_on_error", False),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),
    ("expect_not", "NO SNAPSHOT"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect_error", False),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),

    # ---------------------------------------------------------------- A stops and starts again: the snapshot must come from disk
    ("server", "A", {"restart": True}),
    ("sw_status", {}),

    # ---------------------------------------------------------------- B, as the user, changes six things in SOLIDWORKS
    ("server", "B", {"as_user": True}),
    ("sw_exec", {"code": AS_USER, "checkpoint": False, "render": False}),
    ("expect_error", False),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),  # nothing changed between A's last call and B's script
    ("expect", "T2 USER: fillet Fillet1 [Fillet]"),
    ("expect", "T2 USER: renamed Hole -> Mount hole"),
    ("expect", "T2 USER: deleted the horizontal on the top line of 'L profile'"),
    ("expect_re", r"T2 USER: new sketch Sketch\d+ \[ProfileFeature\]"),

    # ---------------------------------------------------------------- A's next call heads with all six
    ("server", "A"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect_error", False),
    ("expect_re", r"\A" + SINCE + r" \(earlier session\), in T2_bracket"),
    ("expect", "hole_x@Hole profile 22 -> 27 mm"),
    ("expect", "hole_d 5 -> 6 mm"),
    ("expect", "added Fillet1 [Fillet]"),
    ("expect", "renamed Hole -> Mount hole"),
    ("expect_re", r"sketch 'L profile' edited: deleted horizontal L\d+\.\d+; is now UNDER DEFINED \(was FULLY DEFINED\)"),
    ("expect_re", r"new sketch 'Sketch\d+' on Front Plane: UNDER DEFINED, 2 segments, 1 open chain, not used by a feature "
                  r"\(read it with sw_inspect sketch detail adopt\)"),
    ("capture", ("rough", r"new sketch '(Sketch\d+)' on Front Plane")),
    ("expect_not", "sketch 'Hole profile' edited"),  # its points moved with its own dimensions: not an edit of the sketch
    ("expect_not", "redefined"),
    # read once: the next call has nothing new
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),

    # sw_changes: nothing since A's last call, and the list A found, in full, with old and new values
    ("sw_changes", {"action": "show"}),
    ("expect_error", False),
    ("expect", "Nothing changed in T2_bracket"),
    ("expect", "Last changes recorded:"),
    ("expect_re", r"found by sw_inspect: T2_bracket[^\n]* changed in SOLIDWORKS since [^\n]*\(earlier session\), \d+ items"),
    ("expect", "  hole_x@Hole profile 22 -> 27 mm"),
    ("expect", "  hole_d 5 -> 6 mm"),
    ("expect", "  added Fillet1 [Fillet]"),
    ("expect", "  renamed Hole -> Mount hole"),
    ("expect_re", r"^  new sketch '{rough}' on Front Plane: UNDER DEFINED"),
    ("expect_re", r"^  sketch 'L profile' edited: deleted horizontal "),
    ("sw_changes", {"action": "list"}),
    ("expect_error", False),
    ("expect_re", r"(?i)^  T2_bracket[^\n]*T2_bracket\.SLDPRT, taken "),

    # ---------------------------------------------------------------- the under-defined sketch, read and repaired
    ("sw_inspect", {"sections": ["sketch"], "feature": "L profile"}),
    ("expect_error", False),
    ("expect", "UNDER DEFINED"),
    ("expect", "[free]"),
    ("sw_changes", {"action": "baseline", "name": "before-fix"}),
    ("expect_error", False),
    ("expect", "Baseline 'before-fix' of T2_bracket"),
    ("sw_exec", {"code": FIX}),
    ("expect_error", False),
    ("expect", "Sketch 'L profile' (edited): fully defined"),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),  # the assistant's own edit is not the user's
    ("sw_changes", {"action": "show", "name": "before-fix"}),
    ("expect_error", False),
    ("expect_re", r"sketch 'L profile' edited: added horizontal L\d+\.\d+; is now FULLY DEFINED \(was UNDER DEFINED\)"),
    ("expect", "(baseline 'before-fix')"),
    ("sw_changes", {"action": "show"}),
    ("expect", "Nothing changed in T2_bracket"),

    # ---------------------------------------------------------------- health: the rough sketch is the one error
    ("sw_check", {"action": "health"}),
    ("expect", "HEALTH: 1 errors"),
    ("expect", "ERROR R1 sketch '{rough}': is UNDER DEFINED"),
    ("expect", "NOTE R14 feature 'Fillet1': has the SOLIDWORKS default name."),
    ("expect", "NOTE R6 dimension D1@Fillet1: has a default name"),
    ("expect", "NOTE R14 sketch '{rough}': has the SOLIDWORKS default name."),
    ("expect_not", "ERROR R1 sketch 'L profile'"),

    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("expect_error", False),
]
