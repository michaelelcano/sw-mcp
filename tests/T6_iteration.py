# T6 iteration loop (docs/DESIGN.md section 8, Phase 3; FR2 and FR3; 4.10, K1, K2, K3, D4, D5a). The bracket brief is built once,
# delivered to projects\_sw-mcp-tests on the engineering share (G3), and then changed three times in place, as the user would ask:
#   "upright 15 mm taller"  sw_parameters set leg_b 55; the outline line carrying leg_b is tagged [Y], the up axis, before the change;
#   "bigger inside fillet"  sw_parameters set fillet_r 5; radius@Bend fillet is bound to fillet_r, so no Ft.Edit;
#   "three slots"           a two-line script: slot_pitch 20 -> 10, then slot_n 2 -> 3. slot_n 3 alone would put the third slot at
#                           z = -30, outside the 50 mm width (the first slot sits 15 from the front edge at z = 10, the pattern runs
#                           along -Z at slot_pitch), so it would cut nothing; with pitch 10 the three sit at z = 10, 0 and -10.
# Pass when: each change is one call or a script under 15 lines; each result has at most 30 lines of text and one image, names the
# checkpoint it took and has its Changed: lines; sw_check health and flex do not run; every feature id and name is the same after all
# three (edited, not regenerated); restoring the checkpoint taken before the first change gives back the original exactly (volume,
# feature ids and names, every dimension value, every equation); the three take under 60 s of wall time (a target, printed and not
# counted, to be reset from P37 and P38).
# The volumes are exact for these shapes. Scratch part in <work_dir>\tests, delivered copy on the share (tests/host.py); both are
# closed at the end, the delivered file is left on the share as restored.
import math
import os
from decimal import Decimal, ROUND_HALF_UP

import host  # tests/host.py: work_dir and the share root on this host
from host import work

OUT = work("tests")
SCRATCH = os.path.join(OUT, "T6_bracket.SLDPRT")
DELIVERED = host.SHARE + r"projects\_sw-mcp-tests\T6_bracket.SLDPRT"


def N(v):
    """Measure.N: 2 decimals from 100 up, else 4; no trailing zeros; halves away from zero, as .NET's custom formats round."""
    q = Decimal(repr(v)).quantize(Decimal("0.01") if abs(v) >= 100 else Decimal("0.0001"), rounding=ROUND_HALF_UP)
    s = format(q, "f").rstrip("0").rstrip(".")
    return "0" if s in ("", "-0") else s


def D(v):
    """Measure.Ch's change in brackets: (+3000), (-378.54)."""
    return "(" + ("+" if v >= 0 else "") + N(v) + ")"


SLOT = (15 * 5 + math.pi * 2.5 ** 2) * 4                  # one slot through the 4 mm upright: 15 centre to centre, 5 wide
V0 = (384 * 50                                            # L profile 60 x 4 + 4 x 36, 50 wide
      + 9 * (1 - math.pi / 4) * 50                        # inside fillet r 3
      - 4 * math.pi * 2.25 ** 2 * 4                       # four holes d 4.5 through the 4 mm base leg
      - 2 * SLOT                                          # two slots
      - ((4 + 50) * 0.5 ** 2 - 4 * 0.5 ** 3 / 3))         # 0.5 mm chamfer on the four edges of the 4 x 50 end face
DV_LEG = 4 * 15 * 50                                      # the upright 15 mm taller
DV_FILLET = (25 - 9) * (1 - math.pi / 4) * 50             # inside fillet r 3 -> 5
DV_SLOT = -SLOT                                           # a third slot
V1, V2 = V0 + DV_LEG, V0 + DV_LEG + DV_FILLET
V3 = V2 + DV_SLOT

# t12's bracket (docs/DESIGN.md section 8), started with Part.Start like a part made for delivery.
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
Part.Start();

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

# Read only: every feature's id and name, every dimension's value, every equation and its value, one line each, compared before
# and after. sw_exec takes a checkpoint first and drops it again when nothing changed.
STATE = r"""
StringBuilder t6ids = new StringBuilder(), t6dims = new StringBuilder(), t6eqs = new StringBuilder();
for (IFeature t6f = doc.FirstFeature() as IFeature; t6f != null; t6f = t6f.GetNextFeature() as IFeature)
{
    t6ids.Append(t6f.GetID() + ":" + t6f.Name + "; ");
    for (IDisplayDimension t6dd = t6f.GetFirstDisplayDimension() as IDisplayDimension; t6dd != null; t6dd = t6f.GetNextDisplayDimension(t6dd) as IDisplayDimension)
    {
        IDimension t6dm = t6dd.GetDimension2(0) as IDimension;
        if (t6dm != null) t6dims.Append(t6dm.FullName + " = " + t6dm.SystemValue.ToString("0.#########", CultureInfo.InvariantCulture) + "; ");
    }
}
IEquationMgr t6em = doc.GetEquationMgr() as IEquationMgr;
for (int t6i = 0; t6i < t6em.GetCount(); t6i++) t6eqs.Append(t6em.get_Equation(t6i) + " -> " + t6em.get_Value(t6i).ToString("0.######", CultureInfo.InvariantCulture) + "; ");
print("IDS: " + t6ids.ToString().TrimEnd());
print("DIMS: " + t6dims.ToString().TrimEnd());
print("EQS: " + t6eqs.ToString().TrimEnd());
"""

# "three slots": a third slot inside the same margins, so the pitch closes up first.
SLOTS = r"""
Par.Set("slot_pitch", 10);
Par.SetCount("slot_n", 3);
"""
assert len(SLOTS.strip().splitlines()) < 15

# What every edit's result must show (K2, 4.10).
def light(changed_re, delta):
    return [
        ("expect_error", False),
        ("expect", "Rebuild problems: none."),
        ("expect_re", r"^Checkpoint \d+ \("),
        ("expect_re", r"^Changed: " + changed_re),  # the names and both values, in any order
        ("expect", "mm3 " + D(delta)),
        ("expect_lines_at_most", 30),
        ("expect_images", 1),
        ("expect_not", "HEALTH:"),
        ("expect_not", "FLEX:"),
        ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),
    ]


STEPS = [
    # leftovers from an earlier run that stopped part way, if any (not checked: usually none is open)
    ("sw_session", {"action": "close", "name": DELIVERED, "discard": True}),
    ("sw_session", {"action": "close", "name": SCRATCH, "discard": True}),

    # ---------------------------------------------------------------- the first (and only) build, delivered
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": SCRATCH, "overwrite": True}),
    ("expect_error", False),
    ("stop_on_error", True),
    ("sw_exec", {"code": BUILD}),
    ("expect", "Sketch 'L profile': fully defined"),
    ("expect", "Feature 'Bend fillet' [Fillet]"),
    ("expect", "Feature 'Slots' [LPattern] of 'Slot': 2 x 20 mm along model -Z"),
    ("expect", "Feature 'End chamfer' [Chamfer]"),
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "deliver", "path": DELIVERED, "overwrite": True}),
    ("expect", "Delivered T6_bracket"),
    ("stop_on_error", False),

    # ---------------------------------------------------------------- the original, read
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume %s mm3" % N(V0)),
    ("expect", "rebuild problems: none"),
    ("capture", ("t6_vol0", r"volume ([0-9.]+) mm3")),
    ("sw_exec", {"code": STATE, "rebuild": False}),
    ("expect_error", False),
    ("capture", ("t6_ids", r"^IDS: (.*)$")),
    ("capture", ("t6_dims", r"^DIMS: (.*)$")),
    ("capture", ("t6_eqs", r"^EQS: (.*)$")),
    ("sw_inspect", {"sections": ["outline"]}),
    ("expect_error", False),
    ("expect", "up = +Y"),
    ("expect_re", r"^\s*leg_b = 40 mm -> .*leg_b@L profile.*\[Y\]"),
    ("expect_re", r"^\s*fillet_r = 3 mm -> .*radius@Bend fillet"),
    ("expect_re", r"^\s*slot_n = 2\b.*\[n\]"),

    # ---------------------------------------------------------------- three changes in place
    ("mark", "edits"),
    # "upright 15 mm taller"
    ("sw_parameters", {"action": "set", "name": "leg_b", "value": 55}),
] + light(r"(?=.*leg_b)(?=.*\b40\b)(?=.*\b55\b)", DV_LEG) + [
    ("capture", ("t6_cp1", r"^Checkpoint (\d+) \(")),
    ("expect", "60 x 55 x 50 mm"),
    # "bigger inside fillet"
    ("sw_parameters", {"action": "set", "name": "fillet_r", "value": 5}),
] + light(r"(?=.*fillet_r)(?=.*\b3\b)(?=.*\b5\b)", DV_FILLET) + [
    # "three slots"
    ("sw_exec", {"code": SLOTS}),
] + light(r"(?=.*slot_n)(?=.*\b2\b)(?=.*\b3\b)", DV_SLOT) + [
    ("expect_re", r"^Changed: (?=.*slot_pitch)(?=.*\b20\b)(?=.*\b10\b)"),
    ("target_within", ("edits", 60)),

    # ---------------------------------------------------------------- edited, not regenerated
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume %s mm3" % N(V3)),
    ("expect", "rebuild problems: none"),
    ("sw_exec", {"code": STATE, "rebuild": False}),
    ("expect_error", False),
    ("expect", "IDS: {t6_ids}"),
    ("expect_not", "EQS: {t6_eqs}"),

    # ---------------------------------------------------------------- back to the original
    ("sw_session", {"action": "restore", "name": "{t6_cp1}"}),
    ("expect_error", False),
    ("expect", "Restored checkpoint {t6_cp1} "),
    ("expect", "It matches checkpoint {t6_cp1}'s snapshot exactly"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume {t6_vol0} mm3"),
    ("expect", "volume %s mm3" % N(V0)),
    ("expect", "60 x 40 x 50 mm"),
    ("sw_exec", {"code": STATE, "rebuild": False}),
    ("expect_error", False),
    ("expect", "IDS: {t6_ids}"),
    ("expect", "DIMS: {t6_dims}"),
    ("expect", "EQS: {t6_eqs}"),

    ("sw_session", {"action": "close", "name": DELIVERED, "discard": True}),
    ("expect_error", False),
]

# Without an engineering share (share_root) this test has nothing to run: it skips, and says so.
if not host.need_share("T6 (it iterates on a part delivered to the engineering share)"):
    STEPS = []
