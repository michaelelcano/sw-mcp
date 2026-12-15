# Phase 3 of docs/DESIGN.md, the two-way loop: K1 checkpoints, K2 the light result, K3 a dimension by its own name, D5a's Changed:
# lines (lib/Track.cs TrackDiff), and the sw_guide topics iterate, outline and adopt. t12's bracket is built once and then changed in
# place three ways (sw_parameters set, a two-line sw_exec that edits a feature, sw_set_dimensions by a bare name); each result shows
# the checkpoint it took, its Changed: lines, the measured change and one 800 x 600 image in at most 30 lines. A read-only script
# keeps no checkpoint. A change that breaks the rebuild is put back, keeps no checkpoint and opens no What's Wrong dialog. K3: a global
# variable wins over a dimension of the same name, a name two dimensions share is refused with both full names, sw_parameters set on a
# dimension's own name sets the dimension. A second server started as the user (SWMCP_TRACK=read) changes the part; restore is then
# refused until discard_user_changes is given, and the restore gives back the checkpointed state exactly (feature ids and names, every
# dimension, every equation, the volume). A restore is undone by restoring the checkpoint it took; a manual checkpoint is restored by
# its label. A file this server did not create (a raw copy save) gets no checkpoint and no restore. The server's instructions carry
# the 4.10 and A9 sentences.
# Scratch parts in <work_dir>\tests (tests/host.py), created by this test and closed at the end.
import ntpath

from host import work  # work_dir from tests/host.py; the folder is made on Windows only

OUT = work("tests")
PART = ntpath.join(OUT, "t17_bracket.SLDPRT")
USER = ntpath.join(OUT, "t17_user_copy.SLDPRT")  # written by a raw SaveAs3 copy, so this server does not count it as its own

# t12's bracket (docs/DESIGN.md section 8).
BUILD = r"""
Par.Set("leg_a", 60, note: "base leg length, along X");
Par.Set("leg_b", 40, note: "upright height, along Y");
Par.Set("width", 50, note: "bracket width, along Z");
Par.Set("thick", 4, note: "plate thickness");
Par.Set("fillet_r", 3, note: "inside bend radius");
Par.Set("hole_d", 4.5, note: "base leg hole diameter");
Par.Set("hole_inset", 10, note: "hole centre from the leg's end and side edges");
Par.Set("hole_px", 30, note: "hole pitch along the leg");
Par.Expr("hole_pz", "\"width\" - 2 * \"hole_inset\"", note: "hole pitch across the leg");
Par.Set("slot_w", 5); Par.Set("slot_len", 15, note: "slot end centre to end centre");
Par.Set("slot_y", 25, note: "slot centre height"); Par.Set("slot_edge", 15, note: "first slot centre from the front edge");
Par.SetCount("slot_n", 2); Par.Set("slot_pitch", 20);
Par.Set("edge_c", 0.5, note: "chamfer on the base leg's end");

SkSketch p = Sk.Begin("Front Plane", "L profile").For(Sk.Use.Boss);
SkPath l = p.Polyline(true, 0, 0, 60, 0, 60, 4, 4, 4, 4, 40, 0, 40);
p.Coincident(l.First, p.Origin);
p.Length(l.Lines[0], "leg_a", 60).Bind("leg_a");
p.Length(l.Lines[1], "base_t", 4).Bind("thick");
p.Length(l.Lines[4], "upright_t", 4).Bind("thick");
p.Length(l.Lines[5], "leg_b", 40).Bind("leg_b");
p.Close();
Ft.Extrude("Bracket", "L profile", Ft.MidPlane("width"));

Ft.Fillet("Bend fillet", Pick.EdgesBetween(Pick.FaceAt(30, 4, 0), Pick.FaceAt(4, 20, 0), 1), "fillet_r");

IFace2 top = Pick.FaceAt(30, 4, 0);
IEdge endEdge = Pick.EdgesBetween(top, Pick.FaceAt(60, 2, 0), 1)[0], sideEdge = Pick.EdgesBetween(top, Pick.Face(0, 0, 1), 1)[0];
SkSketch h = Sk.Begin(top, "Hole profile").For(Sk.Use.Cut);
double[] at = h.FromModel(50, 4, 15);
SkCircle c = h.Circle(at[0], at[1], 4.5);
h.Dia(c, "hole_d", 4.5).Bind("hole_d");
h.Dist(c.Center, h.Ref(endEdge), "hole_inset_x", 10).Bind("hole_inset");
h.Dist(c.Center, h.Ref(sideEdge), "hole_inset_z", 10).Bind("hole_inset");
h.Close();
Ft.Cut("Hole", "Hole profile", Ft.ThroughAll());
Ft.LinearPattern("Holes", "Hole", "-X", 2, "hole_px", 2, "hole_pz", "-Z");

IFace2 outer = Pick.Face(-1, 0, 0);
IEdge bottomEdge = Pick.EdgesBetween(outer, Pick.Face(0, -1, 0), 1)[0], frontEdge = Pick.EdgesBetween(outer, Pick.Face(0, 0, 1), 1)[0];
SkSketch q = Sk.Begin(outer, "Slot profile").For(Sk.Use.Cut);
double[] a1 = q.FromModel(0, 17.5, 10), a2 = q.FromModel(0, 32.5, 10);
SkSlot sl = q.Slot(a1[0], a1[1], a2[0], a2[1], 5);
q.Length(sl.Axis, "slot_len", 15).Bind("slot_len");
q.Dist(sl.Side1, sl.Side2, "slot_w", 5).Bind("slot_w");
q.Dist(sl.Axis.Mid, q.Ref(bottomEdge), "slot_y", 25).Bind("slot_y");
q.Dist(sl.Axis.Mid, q.Ref(frontEdge), "slot_edge", 15).Bind("slot_edge");
q.Close();
Ft.Cut("Slot", "Slot profile", Ft.ThroughAll());
Ft.LinearPattern("Slots", "Slot", "-Z", "slot_n", "slot_pitch");

Ft.Chamfer("End chamfer", Pick.OuterEdges(Pick.FaceAt(60, 2, 0), 4), "edge_c");
"""

# Read only: every feature's id and name, every dimension's value, every equation and its value, one line each.
STATE = r"""
StringBuilder t17ids = new StringBuilder(), t17dims = new StringBuilder(), t17eqs = new StringBuilder();
for (IFeature t17f = doc.FirstFeature() as IFeature; t17f != null; t17f = t17f.GetNextFeature() as IFeature)
{
    t17ids.Append(t17f.GetID() + ":" + t17f.Name + "; ");
    for (IDisplayDimension t17dd = t17f.GetFirstDisplayDimension() as IDisplayDimension; t17dd != null; t17dd = t17f.GetNextDisplayDimension(t17dd) as IDisplayDimension)
    {
        IDimension t17dm = t17dd.GetDimension2(0) as IDimension;
        if (t17dm != null) t17dims.Append(t17dm.FullName + " = " + t17dm.SystemValue.ToString("0.#########", CultureInfo.InvariantCulture) + "; ");
    }
}
IEquationMgr t17em = doc.GetEquationMgr() as IEquationMgr;
for (int t17i = 0; t17i < t17em.GetCount(); t17i++) t17eqs.Append(System.Text.RegularExpressions.Regex.Replace(t17em.get_Equation(t17i), "\"\\s*=\\s*", "\" = ") + " -> " + t17em.get_Value(t17i).ToString("0.######", CultureInfo.InvariantCulture) + "; ");
print("IDS: " + t17ids.ToString().TrimEnd());
print("DIMS: " + t17dims.ToString().TrimEnd());
print("EQS: " + t17eqs.ToString().TrimEnd());
"""

# A change no value can make: the hole's end condition, through all -> blind 3 mm (an edit of an existing feature, so sw_exec saves
# the part first, after checkpointing the file it overwrites: M17).
EDIT2 = r"""
Par.Set("hole_depth", 3, note: "hole depth into the base leg");
Ft.Edit("Hole", end: Ft.Blind("hole_depth"));
"""

# The stand-in for a user's file: a copy save of the bracket that this server never records as its own.
USER_COPY = r"""
int e1 = 0, w1 = 0;
bool ok = doc.Extension.SaveAs3(@"%s", 0, 3, null, null, ref e1, ref w1); // Silent | Copy: the open part keeps its name
print("user copy " + (ok ? "written" : "NOT WRITTEN") + " (error " + e1 + ", warning " + w1 + ")");
if (!ok) Fail("the copy save failed");
""" % USER


def light(changed_re):
    """What every edit's result shows (K2): problems first, the checkpoint, Changed: lines, the measured change, one image."""
    return [
        ("expect_error", False),
        ("expect_re", r"^Rebuild problems: none\.$"),
        ("expect_re", r"^Checkpoint \d+ \(.*\); sw_session restore name \d+ goes back to it\.$"),
        ("expect_re", r"^Changed: " + changed_re),
        ("expect_re", r"^Measured change: (?!none)"),
        ("expect_re", r"^Now: 1 solid bodies, volume "),
        ("expect_re", r"^Image: .*800 x 600; the user's view is put back\."),
        ("expect_not", "Rendering marked the document as changed"),
        ("expect_lines_at_most", 30),
        ("expect_images", 1),
        ("expect_not", "HEALTH:"),
        ("expect_not", "FLEX:"),
    ]


STEPS = [
    ("server", "A"),
    # leftovers from an earlier run that stopped part way, if any (not checked: usually none is open)
    ("sw_session", {"action": "close", "name": "t17_bracket", "discard": True}),
    ("sw_session", {"action": "close", "name": "t17_user_copy"}),

    # ---------------------------------------------------------------- the first and only build: a new part gets no checkpoint
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("stop_on_error", True),
    ("sw_exec", {"code": BUILD}),
    ("expect", "Feature 'End chamfer' [Chamfer]"),
    ("stop_on_error", False),
    ("expect_not", "Checkpoint "),
    ("expect_re", r"^Rebuild problems: none\.$"),

    # A read-only script: the checkpoint it took is taken back, and there is nothing to show.
    ("sw_exec", {"code": STATE, "rebuild": False}),
    ("expect_error", False),
    ("expect", "No checkpoint kept: nothing changed."),
    ("expect", "Changed: nothing"),
    ("expect", "No image: nothing in the model changed."),
    ("expect_images", 0),

    # ---------------------------------------------------------------- edit 1: a parameter
    ("sw_parameters", {"action": "set", "name": "fillet_r", "value": 2}),
] + light(r"(?=.*fillet_r)(?=.*\b3\b)(?=.*\b2\b)") + [
    ("expect", "Set fillet_r: was fillet_r = 3 mm (length)"),
    ("expect_re", r"^Measured change: [^\n]*\nNow: 1 solid bodies"),  # t11 relies on these two lines being adjacent
    ("capture", ("cp1", r"^Checkpoint (\d+) \(before sw_parameters set fillet_r = 2\)")),
    ("capture", ("vol1", r"^Now: 1 solid bodies, volume ([0-9.]+) mm3")),
    ("sw_exec", {"code": STATE, "rebuild": False}),
    ("expect_error", False),
    ("expect", "No checkpoint kept: nothing changed."),
    ("capture", ("ids1", r"^IDS: (.*)$")),
    ("capture", ("dims1", r"^DIMS: (.*)$")),
    ("capture", ("eqs1", r"^EQS: (.*)$")),

    # ---------------------------------------------------------------- edit 2: a feature, by a two-line script (4.9 b, M17)
    ("sw_exec", {"code": EDIT2}),
] + light(r".*hole_depth") + [
    ("expect_re", r"^Changed: .*\bHole\b"),
    ("capture", ("cp2", r"^Checkpoint (\d+) \(before sw_exec\)")),
    ("expect_re", r"^Checkpoint \d+ \(file before save by sw_exec\): the saved file as it was before the open changes were saved into it"),
    ("expect_re", r"^Saved .*t17_bracket\.SLDPRT first"),

    # ---------------------------------------------------------------- edit 3: a dimension by its own name (K3)
    ("sw_set_dimensions", {"values": {"angle": 30}}),
] + light(r"(?=.*angle@End chamfer)(?=.*\b45\b)(?=.*\b30\b)") + [
    ("expect", "'angle' is the dimension angle@End chamfer, the only one with that name."),
    ("expect_re", r"^Checkpoint \d+ \(before sw_set_dimensions angle = 30\)"),
    ("expect", "Image: iso view, zoomed to 'End chamfer'"),

    # K3: a global variable wins over the dimension of the same name, and the answer says so
    ("sw_set_dimensions", {"values": {"hole_d": 5}}),
    ("expect_error", False),
    ("expect", "'hole_d' is a global variable, which wins over the dimension of the same name (hole_d@Hole profile): the variable is set."),
    ("expect_re", r"^Changed: (?=.*hole_d)(?=.*4\.5)(?=.*\b5\b)"),
    # K3: two dimensions share the name: refused before anything (no checkpoint), with both full names
    ("sw_set_dimensions", {"values": {"count": 3}}),
    ("expect_error", True),
    ("expect", "'count' is the name of 2 dimensions: count@Holes, count@Slots. Give the full name (Name@Feature). Nothing was changed."),
    ("expect_not", "Checkpoint "),
    ("sw_parameters", {"action": "set", "name": "count", "value": 3}),
    ("expect_error", True),
    ("expect", "There is no parameter 'count', and 'count' is the name of 2 dimensions: count@Holes, count@Slots."),
    ("expect_not", "Checkpoint "),
    # K3: sw_parameters set on a dimension's own name sets the dimension, as sw_set_dimensions does
    ("sw_parameters", {"action": "set", "name": "angle", "value": 40}),
] + light(r"(?=.*angle@End chamfer)(?=.*\b30\b)(?=.*\b40\b)") + [
    ("expect", "No parameter is named 'angle'; it is the dimension angle@End chamfer (the only one with that name), and sw_set_dimensions did the rest:"),

    # K2: a change that breaks the rebuild is put back, keeps no checkpoint, and no What's Wrong dialog is left open
    # hole_inset 200 puts the hole off the part (CutNotIntersectModel, as t14); fillet_r 50 was tried first and SOLIDWORKS built it.
    ("sw_parameters", {"action": "set", "name": "hole_inset", "value": 200}),
    ("expect_error", True),
    ("expect", "REVERTED. The change made the rebuild fail: ERROR"),
    ("expect", "After putting the equations back: no rebuild problems"),
    ("expect_not", "Checkpoint "),
    ("sw_dialog", {"action": "list"}),
    ("expect_not", "What's Wrong"),
    ("expect_not", "OPEN DIALOG"),

    # K1: the list, oldest first, with labels and volumes and no times
    ("sw_session", {"action": "checkpoints"}),
    ("expect_error", False),
    ("expect", "Checkpoints of t17_bracket"),
    ("expect", "  {cp1}  before sw_parameters set fillet_r = 2, volume "),
    ("expect", "  {cp2}  before sw_exec, volume {vol1} mm3"),
    ("expect", "the saved file before open changes were saved into it"),
    ("expect_re", r"before sw_set_dimensions angle = 30, volume"),
    ("expect_not", " pm "),
    ("expect_not", " am "),

    # ---------------------------------------------------------------- the user changes the part in SOLIDWORKS (D5b)
    ("server", "B", {"as_user": True}),
    ("sw_set_dimensions", {"values": {"angle@End chamfer": 35}, "checkpoint": False, "render": False}),
    ("expect_error", False),
    ("expect_not", "Checkpoint "),
    ("expect_images", 0),
    ("capture", ("volB", r"^Now: 1 solid bodies, volume ([0-9.]+) mm3")),
    ("server", "A"),
    # the first call after the user's change: restore refuses to throw the user's work away
    ("sw_session", {"action": "restore", "name": "{cp2}"}),
    ("expect_error", True),
    ("expect", "REFUSED: t17_bracket"),
    ("expect", "CHANGED IN SOLIDWORKS SINCE"),
    ("expect", "angle@End chamfer"),
    ("expect", "discard_user_changes"),
    ("expect", "Nothing was restored."),
    # asked for anyway: back to the state after edit 1, exactly
    ("sw_session", {"action": "restore", "name": "{cp2}", "discard_user_changes": True}),
    ("expect_error", False),
    ("expect", "Restored checkpoint {cp2} (before sw_exec) of t17_bracket"),
    ("expect", "It matches checkpoint {cp2}'s snapshot exactly"),
    ("expect", "Volume {vol1} mm3, as at checkpoint {cp2}."),
    ("expect", "The changes made in SOLIDWORKS were discarded on request (discard_user_changes)"),
    ("expect_re", r"^Checkpoint \d+ \(before restore of {cp2}\)"),
    ("capture", ("cpR", r"^Checkpoint (\d+) \(before restore of \d+\)")),
    ("expect_re", r"^Changed: "),
    ("expect_lines_at_most", 30),
    ("expect_images", 1),
    ("expect_not", "Rendering marked the document as changed"),
    ("sw_session", {"action": "list"}),
    ("capture", ("clean", r"(t17_bracket(?:\.SLDPRT)? \(part\))")),  # reopened clean, and the image did not dirty it
    ("sw_exec", {"code": STATE, "rebuild": False}),
    ("expect_error", False),
    ("expect", "IDS: {ids1}"),
    ("expect", "DIMS: {dims1}"),
    ("expect", "EQS: {eqs1}"),
    ("expect", "No checkpoint kept: nothing changed."),

    # a restore is undone by restoring the checkpoint it took
    ("sw_session", {"action": "restore", "name": "{cpR}"}),
    ("expect_error", False),
    ("expect", "Restored checkpoint {cpR} (before restore of {cp2})"),
    ("expect", "It matches checkpoint {cpR}'s snapshot exactly"),
    ("expect", "Volume {volB} mm3, as at checkpoint {cpR}."),
    ("expect_not", "discarded on request"),

    # a manual checkpoint, refused with a number for a label, restored by its label; nothing changed in between, so the checkpoint
    # the restore takes first is not kept
    ("sw_session", {"action": "checkpoint", "label": "12"}),
    ("expect_error", True),
    ("expect", "label must not be a number"),
    ("sw_session", {"action": "checkpoint", "label": "t17 manual"}),
    ("expect_error", False),
    ("capture", ("cpM", r"^Checkpoint (\d+) \(t17 manual\); sw_session restore name \d+ goes back to it\.")),
    ("sw_session", {"action": "restore", "name": "t17 manual"}),
    ("expect_error", False),
    ("expect", "Restored checkpoint {cpM} (t17 manual)"),
    ("expect", "It matches checkpoint {cpM}'s snapshot exactly"),
    ("expect", "No checkpoint kept: nothing changed."),
    ("expect", "No image: nothing in the model changed."),

    # ---------------------------------------------------------------- a file this server did not create
    ("sw_exec", {"code": USER_COPY, "checkpoint": False, "render": False}),
    ("expect_error", False),
    ("expect", "user copy written"),
    ("sw_session", {"action": "open", "path": USER}),
    ("expect_error", False),
    ("expect", "read-only"),
    ("sw_session", {"action": "restore"}),
    ("expect_error", True),
    ("expect", "is the user's own file, so nothing was restored"),
    ("sw_session", {"action": "checkpoint"}),
    ("expect_error", True),
    ("expect", "is the user's own file, so nothing was written"),
    ("sw_session", {"action": "checkpoints"}),
    ("expect", "No checkpoints of t17_user_copy"),
    ("sw_session", {"action": "close", "name": "t17_user_copy"}),
    ("expect_error", False),

    # ---------------------------------------------------------------- Tools.Instructions: the 4.10 (K1) and A9 sentences
    ("instructions", None),
    ("expect", "never re-run the build script"),
    ("expect", "Every edit checkpoints first; sw_session restore undoes one."),
    ("expect", "sw_inspect sketch detail adopt"),

    # ---------------------------------------------------------------- sw_guide (H1): the topics the loop leans on
    ("sw_guide", {"topic": "iterate"}),
    ("expect_error", False),
    ("expect", "sw_guide iterate:"),
    ("expect", "discard_user_changes"),
    ("expect", "sw_session {\"action\": \"restore\"}"),
    ("sw_guide", {"topic": "outline"}),
    ("expect_error", False),
    ("expect", "sw_guide outline:"),
    ("sw_guide", {"topic": "adopt"}),
    ("expect_error", False),
    ("expect", "sw_guide adopt:"),

    ("sw_session", {"action": "close", "name": "t17_bracket", "discard": True}),
    ("expect_error", False),
]
