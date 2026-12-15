# t18 rough sketch takeover (docs/DESIGN.md A9, D8, R24 and C11's Phase 3 calls; FR1). On the bracket brief's L, fillet and chamfer
# (holes and slots left out: the rib is clear of them), a "rough" sketch is planted as the user would draw it on the Front Plane: six
# segments joined end to end, the last end 1.2 mm short of the first, both of those ends 0.8 mm below the upright's top edge, the
# rib's foot line 2.5 deg off horizontal, a curve tangent to the line before it. Then:
#   D9   sw_inspect sketches lists it as "<name> (default name) on Front Plane, not used, UNDER DEFINED, 6 segments, 1 open chain";
#   D8   sw_inspect sketch detail adopt reads it in model terms: one open chain, the 1.2 mm gap, the 2.5 deg line, the ends near the
#        top edge with the Pick.EdgeAt call that selects it (run here: it must select the 0..4 mm top edge at y 40);
#   A9   one script reads it (Rough.Read), heals a copy (gap closed at its midpoint, the merged end snapped 0.8 mm onto the top edge;
#        every move listed), traces it into 'Rib profile' (Trace), defines it with 4 relations and 9 dimensions bound to parameters,
#        builds 'Rib' and keeps the user's sketch as 'Rough rib' (Rough.Keep): hidden, in folder 'Rough sketches', swmcp_rough recorded
#        with the fingerprint D8 printed before the script;
#   D7   sw_render sketch ["Rough rib", "Rib profile"] shows both (the rough one hidden) and leaves the document unchanged;
#   R24  sw_check health is clean with one INFO, the R24 line, saying the rough sketch is unchanged since it was kept; a Ft creator
#        refuses 'Rough rib'; D8 reads 'Rough rib' exactly as drawn afterwards (same fingerprint, the gap still there);
#   C11  Ft.RollTo("End chamfer", work) builds a stop block above the chamfer and rolls back to the end; Ft.MoveAfter moves it below
#        'Rib'; a script that leaves the bar up (Ft.RollTo alone) gets "ROLLED TO THE END" from sw_exec and nothing stays rolled back;
#        Ft.Folder files the stop block, and filing it again says it is already there;
#   K1   restoring the checkpoint taken before the adopt script brings back the rough-only state (the user's sketch under its own name, the
#        same fingerprint, no rib, no stop block, the bracket's volume). sw_session checkpoint is called by name here: the automatic
#        checkpoint of sw_exec is T5's. The fixture draws exactly (AddToDB on) rather than in UI mode, so the gap, the tilt and the
#        distances are the ones planted; P33 (2026-12-11): UI mode keeps them too and only adds Vertical on the two vertical
#        lines and the tangent arc's Tangent, but its inference was seen at one zoom only.
# The volumes are exact for these shapes (rib: the region of the profile outside the bracket, 6 thick; stop block: the 10 x 8 x 4
# above the base leg). Scratch part in <work_dir>\tests (tests/host.py), created here and closed at the end discarding changes.
# Needs Pick.EdgeAt (lib/Pick.cs) and the in-process host.
import math
import ntpath
from decimal import Decimal, ROUND_HALF_UP

from host import work  # work_dir from tests/host.py; the folder is made on Windows only

OUT = work("tests")
PART = ntpath.join(OUT, "t18_rough.SLDPRT")


def N(v):
    """Measure.N: 2 decimals from 100 up, else 4; no trailing zeros; halves away from zero, as .NET's custom formats round."""
    q = Decimal(repr(v)).quantize(Decimal("0.01") if abs(v) >= 100 else Decimal("0.0001"), rounding=ROUND_HALF_UP)
    s = format(q, "f").rstrip("0").rstrip(".")
    return "0" if s in ("", "-0") else s


# ---------------------------------------------------------------- the numbers
FILLET = 9 * (1 - math.pi / 4)                                 # inside bend r 3, per mm of width
V0 = (384 * 50 + FILLET * 50                                   # L profile 60 x 4 + 4 x 36, 50 wide, with the bend fillet
      - ((4 + 50) * 0.5 ** 2 - 4 * 0.5 ** 3 / 3))              # 0.5 mm chamfer on the four edges of the 4 x 50 end face


def rib_area():
    """'Rib profile' once its parameters drive it: (2, 40) down to (2, 2), along to (40, 2), up to (40, 8), a line to the tangent
    point T on the circle about (28.7, 35.4) through (10, 30), the arc (clockwise) to (10, 30), a line back to (2, 40)."""
    cx, cy, ex, ey, px, py = 28.7, 35.4, 10.0, 30.0, 40.0, 8.0
    r = math.hypot(ex - cx, ey - cy)
    a0, al = math.atan2(py - cy, px - cx), math.acos(r / math.hypot(px - cx, py - cy))
    at = a0 - al                                               # the tangent point below the centre, where the line was drawn
    t = (cx + r * math.cos(at), cy + r * math.sin(at))
    poly = [(2, 40), (2, 2), (40, 2), (40, 8), t, (ex, ey)]
    a = sum(poly[i][0] * poly[(i + 1) % 6][1] - poly[(i + 1) % 6][0] * poly[i][1] for i in range(6)) / 2
    th = abs(at - math.atan2(ey - cy, ex - cx))
    return a - r * r / 2 * (th - math.sin(th))                 # the arc bulges into the polygon: take its segment off


# inside the bracket already: the upright strip x 2..4 under the top line (73.5), the base strip y 2..4 from x 4 to 40 (72), the fillet
OVERLAP = 73.5 + 72 + FILLET
V1 = V0 + 6 * (rib_area() - OVERLAP)                           # with 'Rib' (6 thick, mid plane)
V2 = V1 + 8 * 10 * 4                                           # with 'Stop': 8 x 10 on the Top Plane, 8 up, 4 of it above the base

# ---------------------------------------------------------------- the scripts
BUILD = r"""
Par.Set("leg_a", 60, note: "base leg length, along X");
Par.Set("leg_b", 40, note: "upright height, along Y");
Par.Set("width", 50, note: "bracket width, along Z");
Par.Set("thick", 4, note: "plate thickness");
Par.Set("fillet_r", 3, note: "inside bend radius");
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
Ft.Chamfer("End chamfer", Pick.OuterEdges(Pick.FaceAt(60, 2, 0), 4), "edge_c");
"""

# The user's drawing, as the UI leaves it: segments at exact coordinates (AddToDB on, inference off, so no relation is added) and
# joined end to end (the arc's ends merged onto the lines', as drawing in the UI joins them); the last end stops 1.2 mm short of the
# first. Prints ROUGH: <name> <segments> segments <points> points.
HIS_SKETCH = r"""
ISketchManager sm = doc.SketchManager;
bool oldDb = sm.AddToDB, oldInf = sm.AutoInference;
doc.ClearSelection2(true);
if (!doc.Extension.SelectByID2("Front Plane", "PLANE", 0, 0, 0, false, 0, null, 0)) Fail("the Front Plane was not selected");
sm.InsertSketch(true);
ISketch sk = sm.ActiveSketch; if (sk == null) Fail("no sketch opened on the Front Plane");
try
{
  sm.AddToDB = true; sm.AutoInference = false;
  double k = 0.001, yb = 1.2 + 38 * Math.Tan(deg(2.5));
  // the arc leaves (20, 18) tangent to the line from (40, 8) and ends at (10, 30): its centre is on the line's right-hand normal
  double ux = -20 / Math.Sqrt(500), uy = 10 / Math.Sqrt(500), nx = uy, ny = -ux, wx = 20 - 10, wy = 18 - 30;
  double rr = -(wx * wx + wy * wy) / (2 * (nx * wx + ny * wy)), cx = 20 + rr * nx, cy = 18 + rr * ny;
  sm.CreateLine(2 * k, 39.2 * k, 0, 2 * k, 1.2 * k, 0);
  sm.CreateLine(2 * k, 1.2 * k, 0, 40 * k, yb * k, 0);
  sm.CreateLine(40 * k, yb * k, 0, 40 * k, 8 * k, 0);
  sm.CreateLine(40 * k, 8 * k, 0, 20 * k, 18 * k, 0);
  if (sm.CreateArc(cx * k, cy * k, 0, 20 * k, 18 * k, 0, 10 * k, 30 * k, 0, -1) == null) Fail("CreateArc made nothing");
  sm.CreateLine(10 * k, 30 * k, 0, 3.2 * k, 39.2 * k, 0);
  for (int pass = 0; pass < 10; pass++)
  {
    List<ISketchPoint> ends = new List<ISketchPoint>();
    foreach (object o in (object[])sk.GetSketchSegments())
    {
      ISketchLine sl = o as ISketchLine; ISketchArc sa = o as ISketchArc;
      if (sl != null) { ends.Add((ISketchPoint)sl.GetStartPoint2()); ends.Add((ISketchPoint)sl.GetEndPoint2()); }
      else if (sa != null) { ends.Add((ISketchPoint)sa.GetStartPoint2()); ends.Add((ISketchPoint)sa.GetEndPoint2()); }
    }
    ISketchPoint ma = null, mb = null;
    for (int i = 0; i < ends.Count && ma == null; i++)
      for (int j = i + 1; j < ends.Count; j++)
        if (SkRead.PtId(ends[i]) != SkRead.PtId(ends[j]) && Math.Abs(ends[i].X - ends[j].X) < 1e-9 && Math.Abs(ends[i].Y - ends[j].Y) < 1e-9) { ma = ends[i]; mb = ends[j]; break; }
    if (ma == null) break;
    doc.ClearSelection2(true); ma.Select4(true, null); mb.Select4(true, null); doc.SketchAddConstraints("sgMERGEPOINTS"); doc.ClearSelection2(true);
  }
}
finally { sm.AddToDB = oldDb; sm.AutoInference = oldInf; }
sm.InsertSketch(true);
IFeature hf = doc.FeatureByPositionReverse(0) as IFeature;
if (hf == null || hf.GetTypeName2() != "ProfileFeature") Fail("the new sketch is not the last feature");
ISketch hs = (ISketch)hf.GetSpecificFeature2();
print("ROUGH: " + hf.Name + " " + ((object[])hs.GetSketchSegments()).Length + " segments " + ((object[])hs.GetSketchPoints2()).Length + " points");
"""

# The edge D8 named for the ends near the top edge: its two end points.
EDGE = r"""
IEdge e = {t18_edge};
double[] ea = (double[])((IVertex)e.GetStartVertex()).GetPoint(), eb = (double[])((IVertex)e.GetEndVertex()).GetPoint();
print("EDGE x " + Ctx.N(Math.Min(ea[0], eb[0]) * 1000) + " to " + Ctx.N(Math.Max(ea[0], eb[0]) * 1000) + ", y " + Ctx.N(ea[1] * 1000) + " and " + Ctx.N(eb[1] * 1000));
"""

# The adoption, as a session would write it after stating its reading: a rib, its top on the upright's top face, 2 in from the
# upright's outer face and from the base's underside, its curve and neck where the user drew them. {rough} is the user's sketch's name.
ADOPT = r"""
Par.Set("rib_inset", 2, note: "rib edge in from the upright's outer face and from the base's underside");
Par.Set("rib_len", 40, note: "rib foot length along X");
Par.Set("rib_foot", 6, note: "rib height at its outer end");
Par.Set("rib_neck_x", 10, note: "where the rib's curve meets its top edge, X");
Par.Set("rib_neck_y", 30, note: "where the rib's curve meets its top edge, Y");
Par.Set("rib_arc_x", 28.7, note: "centre of the rib's curve, X");
Par.Set("rib_arc_y", 35.4, note: "centre of the rib's curve, Y");
Par.Set("rib_t", 6, note: "rib thickness, centred on the Front Plane");

RoughSketch r = Rough.Read("{rough}");
RoughSketch h = r.Healed(snap: 1.0);
foreach (string mv in h.Moves) print("HEALED " + mv);
SkSketch s = Sk.Begin(h.Plane, "Rib profile").For(Sk.Use.Boss);
RoughMap m = s.Trace(h.Contour);
double yb = 1.2 + 38 * Math.Tan(deg(2.5));
SkPoint top = m.PointAt(2.6, 40), foot = m.PointAt(2, 1.2), heel = m.PointAt(40, yb), neck = m.PointAt(10, 30);
SkLine l1 = m.LineAt(2.6, 40, 2, 1.2), l2 = m.LineAt(2, 1.2, 40, yb), l3 = m.LineAt(40, yb, 40, 8), l4 = m.LineAt(40, 8, 20, 18);
SkArc arc = m.ArcAt(20, 18, 10, 30);
s.Vertical(l1); s.Horizontal(l2); s.Vertical(l3); s.Tangent(l4, arc);
s.DistH(s.Origin, top, "rib_top_x").Bind("rib_inset");
s.DistV(s.Origin, top, "rib_top_y").Bind("leg_b");
s.DistV(s.Origin, foot, "rib_base_y").Bind("rib_inset");
s.DistH(s.Origin, heel, "rib_len").Bind("rib_len");
s.Length(l3, "rib_foot").Bind("rib_foot");
s.DistH(s.Origin, neck, "rib_neck_x").Bind("rib_neck_x");
s.DistV(s.Origin, neck, "rib_neck_y").Bind("rib_neck_y");
s.DistH(s.Origin, arc.Center, "rib_arc_x").Bind("rib_arc_x");
s.DistV(s.Origin, arc.Center, "rib_arc_y").Bind("rib_arc_y");
s.Close();
Ft.Extrude("Rib", "Rib profile", Ft.MidPlane("rib_t"));
Rough.Keep("{rough}", "rib");
"""

# C11: a stop block on the base leg, built above 'End chamfer' and rolled back to the end in the same call.
STOP = r"""
Ft.RollTo("End chamfer", delegate
{
  SkSketch q = Sk.Begin("Top Plane", "Stop profile").For(Sk.Use.Boss);
  double[] qa = q.FromModel(50, 0, 5), qb = q.FromModel(58, 0, 15);
  SkRect b = q.CornerRect(qa[0], qa[1], qb[0], qb[1]);
  q.Length(b.Bottom, "stop_len");
  q.Length(b.Left, "stop_w");
  q.DistH(q.Origin, b.BL, "stop_x");
  q.DistV(q.Origin, b.BL, "stop_z");
  q.Close();
  Ft.Extrude("Stop", "Stop profile", Ft.Blind(8));
});
"""

# Top-level order of the features this test moves (sketches left out), and how many features read as rolled back.
ORDER = r"""
List<string> seen = new List<string>(); int up = 0;
HashSet<string> watch = new HashSet<string> { "Bend fillet", "Stop", "End chamfer", "Rib" };
for (IFeature f = doc.FirstFeature() as IFeature; f != null; f = f.GetNextFeature() as IFeature)
{
  if (watch.Contains(f.Name)) seen.Add(f.Name);
  object rb = null; try { rb = f.GetType().InvokeMember("IsRolledBack", System.Reflection.BindingFlags.InvokeMethod, null, f, null); } catch { }
  if (rb is bool && (bool)rb) up++;
}
print("ORDER " + string.Join(", ", seen.ToArray()));
print("ROLLED BACK " + up);
"""


def adopt_checks(fp_var):
    """What the adopt script's result shows (t18 and T5)."""
    return [
        ("expect_error", False),
        ("expect", "Read sketch '{rough}' on Front Plane: 6 segments, 1 open chain, 0 closed loops, 1 gap (1.2 mm)"),
        ("expect", "Nothing in it changed."),
        ("expect_re", r"^HEALED P\S+ \(2, 39\.2\) -> \(2\.6, 39\.2\), moved 0\.6 mm \(gap 1\.2 mm closed with P"),
        ("expect_re", r"^HEALED P\S+ \(3\.2, 39\.2\) -> \(2\.6, 39\.2\), moved 0\.6 mm \(gap 1\.2 mm closed with P"),
        ("expect_re", r"^HEALED P\S+\+P\S+ \(2\.6, 39\.2\) -> \(2\.6, 40\), moved 0\.8 mm \(onto line edge .*Pick\.EdgeAt\("),
        ("expect", "Traced the closed loop "),
        ("expect", "; ends shared, no other relation added."),
        ("expect", "Sketch 'Rib profile': fully defined, 6 segments, 4 relations, 9 dimensions"),
        ("expect_not", "auto_"),
        ("expect_not", "SKETCH NOTE"),
        ("expect", "Kept sketch '{rough}' as drawn: renamed 'Rough rib', hidden, in folder 'Rough sketches', recorded as swmcp_rough:Rough rib = purpose rib; kept "),
        ("expect", "; was {rough}; fingerprint {" + fp_var + "}. No feature may be built from it; R1, R6 and R14 skip it (R24)."),
    ]


def health_checks(fp_var):
    """sw_check health once the rough sketch is kept and the rib built (t18 and T5)."""
    return [
        ("expect_error", False),
        ("expect", "HEALTH: clean (0 notes, 1 info)"),
        ("expect", "R24"),
        ("expect", "is a rough sketch kept as drawn (purpose rib; kept "),
        ("expect", "; was {rough}; fingerprint {" + fp_var + "}); R1, R6, R14 and the sketch notes do not apply to it. Unchanged since it was kept."),
    ]


def read_checks():
    """sw_inspect sketch detail adopt on the user's sketch as drawn (t18 and T5); captures nothing."""
    return [
        ("expect_error", False),
        ("expect", "adopt (D8, read only: nothing below is applied to the sketch); fingerprint "),
        ("expect", "(a) on Front Plane"),
        ("expect", "1 open chain, 0 closed loops"),
        ("expect", "open chain of 6 segments"),
        ("expect_re", r"gap 1\.2 mm: P\S+ \.\. P\S+"),
        ("expect", "2.5 deg off horizontal (sketch x, model +X): horizontal?"),
        ("expect", "0.8 mm from line edge"),
        ("expect", "Pick.EdgeAt("),
    ]


STEPS = [
    # leftovers from an earlier run that stopped part way, if any (not checked: usually none is open)
    ("sw_session", {"action": "close", "name": PART, "discard": True}),

    # ---------------------------------------------------------------- the bracket, then the user's sketch on it
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("stop_on_error", True),
    ("sw_exec", {"code": BUILD}),
    ("sw_session", {"action": "save"}),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume %s mm3" % N(V0)),
    ("sw_exec", {"code": HIS_SKETCH}),
    ("expect_re", r"^ROUGH: \S+ 6 segments 8 points$"),
    ("capture", ("rough", r"^ROUGH: (\S+) ")),
    ("sw_session", {"action": "save"}),
    ("stop_on_error", False),

    # ---------------------------------------------------------------- D9: the sketches list names it
    ("sw_inspect", {"sections": ["sketches"]}),
    ("expect_error", False),
    ("expect", "{rough} (default name) on Front Plane, not used, UNDER DEFINED, 6 segments, 1 open chain"),

    # ---------------------------------------------------------------- D8: the reading, in model terms
    ("sw_inspect", {"sections": ["sketch"], "feature": "{rough}", "detail": "adopt"}),
] + read_checks() + [
    ("capture", ("t18_fp", r"fingerprint ([0-9a-f]{16})\.")),
    ("capture", ("t18_edge", r"(Pick\.EdgeAt\([-0-9., ]+\))")),
    ("sw_exec", {"code": EDGE, "rebuild": False}),
    ("expect_error", False),
    ("expect", "EDGE x 0 to 4, y 40 and 40"),

    # ---------------------------------------------------------------- A9: read, heal, trace, define, build, keep
    ("sw_session", {"action": "checkpoint", "label": "before adopt"}),
    ("expect_error", False),
    ("capture", ("t18_cp", r"^Checkpoint (\d+) \(before adopt\)")),
    ("sw_exec", {"code": ADOPT}),
] + adopt_checks("t18_fp") + [
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume %s mm3" % N(V1)),

    # ---------------------------------------------------------------- D7: the user's sketch and the clean one together, document unchanged
    ("sw_session", {"action": "save"}),
    ("sw_render", {"sketch": ["Rough rib", "Rib profile"]}),
    ("expect_error", False),
    ("sw_exec", {"code": 'print("UNSAVED " + doc.GetSaveFlag());', "rebuild": False}),
    ("expect", "UNSAVED False"),

    # ---------------------------------------------------------------- R24
    ("sw_check", {"action": "health"}),
] + health_checks("t18_fp") + [
    # every Ft creator refuses the kept sketch
    ("sw_exec", {"code": 'Ft.Extrude("Rough boss", "Rough rib", Ft.Blind(2));'}),
    ("expect_error", True),
    ("expect", "'Rough rib' is a rough sketch kept as drawn (R24: purpose rib; kept "),
    ("expect", "no feature is built from it"),
    # the user's sketch as drawn: the same fingerprint, the gap and the tilt still there, now hidden in its folder
    ("sw_inspect", {"sections": ["sketch"], "feature": "Rough rib", "detail": "adopt"}),
] + read_checks() + [
    ("expect", "fingerprint {t18_fp}."),
    ("sw_inspect", {"sections": ["features"]}),
    ("expect", "Rough sketches"),
    ("expect", "Rough rib"),

    # ---------------------------------------------------------------- C11: roll back, move, roll back left up, folder
    ("sw_exec", {"code": STOP}),
    ("expect_error", False),
    ("expect", "Rolled back to above 'End chamfer': "),
    ("expect", "Rolled to the end: "),
    ("expect_not", "ROLLED TO THE END"),
    ("sw_exec", {"code": ORDER, "rebuild": False}),
    ("expect", "ORDER Bend fillet, Stop, End chamfer, Rib"),
    ("expect", "ROLLED BACK 0"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume %s mm3" % N(V2)),
    ("sw_exec", {"code": 'Ft.MoveAfter("Stop", "Rib");'}),
    ("expect_error", False),
    ("expect", "Moved 'Stop' to after 'Rib' (tree position "),
    ("expect_re", r"; volume ([0-9.]+) -> \1 mm3\."),  # 4 decimals (Ctx.N): the same number both sides, not the exact one
    ("sw_exec", {"code": ORDER, "rebuild": False}),
    ("expect", "ORDER Bend fillet, End chamfer, Rib, Stop"),
    # a script that leaves the rollback bar up: sw_exec moves it to the end and says so
    ("sw_exec", {"code": 'Ft.RollTo("Bend fillet");'}),
    ("expect_error", False),
    ("expect", "Rolled back to above 'Bend fillet': "),
    ("expect", "ROLLED TO THE END: the script left the rollback bar above 'Bend fillet' and "),
    ("expect", "it was moved to the end of the tree, so every feature is in play again."),
    ("sw_exec", {"code": ORDER, "rebuild": False}),
    ("expect", "ROLLED BACK 0"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume %s mm3" % N(V2)),
    ("sw_exec", {"code": 'Ft.Folder("Stop block", "Stop");'}),
    ("expect_error", False),
    ("expect", "Made folder 'Stop block' and filed 'Stop'."),
    ("sw_exec", {"code": 'Ft.Folder("Stop block", "Stop");'}),
    ("expect_error", False),
    ("expect", "Filed nothing new in folder 'Stop block'; already there: 'Stop'."),
    ("sw_check", {"action": "health"}),
    ("expect", "HEALTH: clean ("),
    ("expect", "Unchanged since it was kept."),

    # ---------------------------------------------------------------- K1: back to the rough-only state
    ("sw_session", {"action": "restore", "name": "{t18_cp}"}),
    ("expect_error", False),
    ("sw_inspect", {"sections": ["features"]}),
    ("expect", "{rough}"),
    ("expect_not", "Rib profile"),
    ("expect_not", "Rough sketches"),
    ("expect_not", "Stop"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "{rough}", "detail": "adopt"}),
] + read_checks() + [
    ("expect", "fingerprint {t18_fp}."),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume %s mm3" % N(V0)),

    # ---------------------------------------------------------------- done: close what this test made
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("expect_error", False),
]
