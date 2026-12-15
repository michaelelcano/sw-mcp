# P34 (docs/DESIGN.md section 6, Phase 3; D8): what SOLIDWORKS calls a contour, against D8's end-point graph, and what D8's model read
# costs.
# Decides
#   - what ISketch.GetSketchContours returns and what ISketchContour.IsClosed means (the help's return-value text and its examples
#     disagree), and whether open chains are listed at all; ISketch.GetSketchRegions for the same sketches;
#   - how ISketch.CheckFeatureUse (boss 3, cut 11; 0 OK, 1 crossing, 6 open) counts open and closed contours, case by case;
#   - whether SkRough.Contours (D8's graph, SkRough.Graph; Track.ContourCounts walks the same graph for sw_changes, D5a and D9:
#     {open, closed}) agrees with both on: a closed rectangle, an open chain of three lines, a closed loop plus a separate open chain,
#     a T-junction (a branch point), two crossing lines, a lone circle, a 4-line chain left open by 0.3 mm (DESIGN's case), two lines
#     whose ends are 0.01 mm apart but not merged (a gap), a loop with a tail (a branch point on a loop) and a rectangle with a
#     centerline across it (does SOLIDWORKS list construction geometry?); the last two are printed, not counted;
#   - how long SkRough.Read takes on t18's rough sketch with a plain bracket (29 edges) and with 48 holes in the base leg (96 more
#     edges, two rims each): in-process (sw_exec, TIMING) and out of process (sw_inspect detail adopt, D8's real path, timed by
#     marks); its model read has a 2 s budget, past which D8 lists "not read" lines. With SWMCP_DOCK_BLOCK (or SWMCP_DOCK_REAR) set
#     to the work_dir copy of the dock rear block (300 faces; as P18 and P25), it also times sw_inspect detail adopt on its 'Slab
#     sketch', read only; the block must not be open when the probe starts.
# Scratch parts <work_dir>\probes\p34_cases.SLDPRT and p34_timing.SLDPRT (tests/host.py), new; both closed at the end discarding.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, MEMBERS, RECORD_STEP, RESTORE_STEP
from t18_rough import BUILD, HIS_SKETCH

CASES_PART = WORK + r"\p34_cases.SLDPRT"
TIMING_PART = WORK + r"\p34_timing.SLDPRT"
DOCK = os.environ.get("SWMCP_DOCK_BLOCK") or os.environ.get("SWMCP_DOCK_REAR")
if DOCK and not os.path.exists(DOCK):
    DOCK = None

# Each case is its own sketch on the Front Plane, drawn exactly (AddToDB on, inference off), named "P34 <case>".
CASES = r'''
ISketchManager sm = doc.SketchManager; double k = 0.001;
Action<string, Action> one = delegate(string name, Action draw)
{
  OpenOn("Front Plane"); sm.AddToDB = true; sm.AutoInference = false;
  draw();
  sm.AddToDB = false; sm.AutoInference = true;
  IFeature f = CloseSk(); f.Name = "P34 " + name; print("drew " + f.Name);
};
one("rectangle", delegate { sm.CreateLine(0, 0, 0, 20 * k, 0, 0); sm.CreateLine(20 * k, 0, 0, 20 * k, 10 * k, 0); sm.CreateLine(20 * k, 10 * k, 0, 0, 10 * k, 0); sm.CreateLine(0, 10 * k, 0, 0, 0, 0); });
one("open chain", delegate { sm.CreateLine(0, 0, 0, 20 * k, 0, 0); sm.CreateLine(20 * k, 0, 0, 20 * k, 10 * k, 0); sm.CreateLine(20 * k, 10 * k, 0, 5 * k, 15 * k, 0); });
one("loop and chain", delegate {
  sm.CreateLine(0, 0, 0, 20 * k, 0, 0); sm.CreateLine(20 * k, 0, 0, 20 * k, 10 * k, 0); sm.CreateLine(20 * k, 10 * k, 0, 0, 10 * k, 0); sm.CreateLine(0, 10 * k, 0, 0, 0, 0);
  sm.CreateLine(40 * k, 0, 0, 60 * k, 0, 0); sm.CreateLine(60 * k, 0, 0, 60 * k, 10 * k, 0); });
one("t junction", delegate { sm.CreateLine(0, 0, 0, 20 * k, 0, 0); sm.CreateLine(20 * k, 0, 0, 40 * k, 0, 0); sm.CreateLine(20 * k, 0, 0, 20 * k, 10 * k, 0); });
one("crossing", delegate { sm.CreateLine(0, 0, 0, 20 * k, 20 * k, 0); sm.CreateLine(0, 20 * k, 0, 20 * k, 0, 0); });
one("circle", delegate { sm.CreateCircleByRadius(0, 0, 0, 5 * k); });
one("gap 0.3", delegate { sm.CreateLine(0, 0, 0, 20 * k, 0, 0); sm.CreateLine(20 * k, 0, 0, 20 * k, 10 * k, 0); sm.CreateLine(20 * k, 10 * k, 0, 0, 10 * k, 0); sm.CreateLine(0, 10 * k, 0, 0, 0.3 * k, 0); });
one("near miss", delegate { sm.CreateLine(0, 0, 0, 20 * k, 0, 0); sm.CreateLine(20.01 * k, 0, 0, 20.01 * k, 10 * k, 0); });
one("loop with tail", delegate { sm.CreateLine(0, 0, 0, 20 * k, 0, 0); sm.CreateLine(20 * k, 0, 0, 20 * k, 10 * k, 0); sm.CreateLine(20 * k, 10 * k, 0, 0, 10 * k, 0); sm.CreateLine(0, 10 * k, 0, 0, 0, 0); sm.CreateLine(20 * k, 10 * k, 0, 30 * k, 15 * k, 0); });
one("centerline", delegate { sm.CreateLine(0, 0, 0, 20 * k, 0, 0); sm.CreateLine(20 * k, 0, 0, 20 * k, 10 * k, 0); sm.CreateLine(20 * k, 10 * k, 0, 0, 10 * k, 0); sm.CreateLine(0, 10 * k, 0, 0, 0, 0); sm.CreateCenterLine(-5 * k, 5 * k, 0, 25 * k, 5 * k, 0); });
'''

# For each case: CheckFeatureUse as a boss and as a cut, GetSketchContours with IsClosed, GetSketchRegions, the graph.
READ = r'''
for (IFeature f = doc.FirstFeature() as IFeature; f != null; f = f.GetNextFeature() as IFeature)
{
  if (!f.Name.StartsWith("P34 ")) continue;
  ISketch s = (ISketch)f.GetSpecificFeature2();
  StringBuilder b = new StringBuilder(f.Name + ": " + Pts(s).Split(':')[0] + ", " + Segs(s).Split(':')[0]);
  foreach (int use in new int[] { 3, 11 })
  {
    int open = -1, closed = -1, res = -99;   // -1 in: tells "SOLIDWORKS wrote 0" from "left as passed in"
    try { res = s.CheckFeatureUse(use, ref open, ref closed); } catch (Exception x) { b.Append("; CheckFeatureUse(" + use + ") threw " + x.Message); continue; }
    b.Append("; CheckFeatureUse(" + use + ") = " + res + " open " + open + " closed " + closed);
  }
  object[] cs = null; try { cs = s.GetSketchContours() as object[]; } catch (Exception x) { b.Append("; GetSketchContours threw " + x.Message); }
  b.Append("; GetSketchContours " + (cs == null ? "null" : cs.Length.ToString()));
  if (cs != null)
    foreach (object c in cs)
    {
      object closedNow = null, segsIn = null;
      try { closedNow = c.GetType().InvokeMember("IsClosed", System.Reflection.BindingFlags.InvokeMethod, null, c, null); }
      catch { try { closedNow = c.GetType().InvokeMember("IsClosed", System.Reflection.BindingFlags.GetProperty, null, c, null); } catch (Exception x) { closedNow = "threw " + (x.InnerException != null ? x.InnerException.Message : x.Message); } }
      try { object[] g = c.GetType().InvokeMember("GetSketchSegments", System.Reflection.BindingFlags.InvokeMethod, null, c, null) as object[]; segsIn = g == null ? (object)"null" : g.Length; } catch { segsIn = "?"; }
      b.Append(" [IsClosed " + closedNow + ", " + segsIn + " segments]");
    }
  object regions = null; try { object[] rg = s.GetType().InvokeMember("GetSketchRegions", System.Reflection.BindingFlags.InvokeMethod, null, s, null) as object[]; regions = rg == null ? (object)"null" : rg.Length; } catch (Exception x) { regions = "threw " + (x.InnerException != null ? x.InnerException.Message : x.Message); }
  b.Append("; GetSketchRegions " + regions);
  int[] gr = SkRough.Contours(s);
  b.Append("; graph " + gr[0] + " open, " + gr[1] + " closed");
  print(b.ToString());
}
'''

# 48 holes (2 mm, 8 x 6 at 5 and 6 mm pitch) through the base leg, for the timing part.
HOLES = r'''
SkSketch h = Sk.Begin(Pick.FaceAt(30, 4, 0), "P34 hole profile").For(Sk.Use.Cut);
double[] at = h.FromModel(50, 4, 20);
SkCircle c = h.Circle(at[0], at[1], 2);
h.Dia(c, "p34_hole_d", 2);
h.Close(allowUnderDefined: "P34 timing only: the hole's position does not matter");
Ft.Cut("P34 hole", "P34 hole profile", Ft.ThroughAll());
Ft.LinearPattern("P34 holes", "P34 hole", "-X", 8, 5.0, 6, 6.0, "-Z");
'''

# SkRough.Read three times on the user's sketch; the time, the near-edge count and any "not read" lines.
TIMING = r'''
IFeature f = Feat("{p34_rough}"); if (f == null) Fail("no sketch {p34_rough}");
int edges = 0; foreach (object o in (object[])((IPartDoc)doc).GetBodies2(0, true)) edges += ((object[])((IBody2)o).GetEdges()).Length;
for (int i = 0; i < 3; i++)
{
  System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
  RoughReport r = SkRough.Read(doc, f);
  w.Stop();
  print("read " + (i + 1) + ": " + w.ElapsedMilliseconds + " ms with " + edges + " model edges; " + r.Near.Count + " near-edge lines; " + r.Unread.Count + " not read" + (r.Unread.Count > 0 ? ": " + string.Join(" | ", r.Unread.ToArray()) : ""));
}
'''

# 2026-12-11 (PROBES P34): SOLIDWORKS' contours and D8's graph agree case by case; CheckFeatureUse counts only with result 0.
SEEN = [
    r"^P34 rectangle: .*; GetSketchContours 1 \[IsClosed True, 4 segments\]; GetSketchRegions 1; graph 0 open, 1 closed",
    r"^P34 open chain: .*CheckFeatureUse\(11\) = 0 open 1 closed 0; GetSketchContours 1 \[IsClosed False, 3 segments\]; GetSketchRegions null; graph 1 open, 0 closed",
    r"^P34 loop and chain: .*CheckFeatureUse\(3\) = 11 .*; GetSketchContours 2 \[IsClosed True, 4 segments\] \[IsClosed False, 2 segments\]; GetSketchRegions 1; graph 1 open, 1 closed",
    r"^P34 t junction: .*CheckFeatureUse\(3\) = 4 .*; GetSketchContours 3 \[IsClosed False, 1 segments\] \[IsClosed False, 1 segments\] \[IsClosed False, 1 segments\]; GetSketchRegions null; graph 3 open, 0 closed",
    r"^P34 crossing: .*CheckFeatureUse\(3\) = 9 .*; GetSketchContours 2 \[IsClosed False, 1 segments\] \[IsClosed False, 1 segments\]; GetSketchRegions null; graph 2 open, 0 closed",
    r"^P34 circle: .*; GetSketchContours 1 \[IsClosed True, 1 segments\]; GetSketchRegions 1; graph 0 open, 1 closed",
    r"^P34 gap 0\.3: .*CheckFeatureUse\(11\) = 0 open 1 closed 0; GetSketchContours 1 \[IsClosed False, 4 segments\]; GetSketchRegions null; graph 1 open, 0 closed",
    r"^P34 near miss: .*CheckFeatureUse\(3\) = 9 .*; GetSketchContours 2 \[IsClosed False, 1 segments\] \[IsClosed False, 1 segments\]; GetSketchRegions null; graph 2 open, 0 closed",
]
ADOPT_ROUGH = ("sw_inspect", {"sections": ["sketch"], "feature": "{p34_rough}", "detail": "adopt"})

STEPS = [
    ("sw_session", {"action": "close", "name": CASES_PART, "discard": True}),
    ("sw_session", {"action": "close", "name": TIMING_PART, "discard": True}),

    # ---------------------------------------------------------------- the cases
    ("sw_session", {"action": "new", "kind": "part"}),
    RECORD_STEP,   # on the probe's own new part, not on whatever document was active
    ("sw_session", {"action": "save_as", "path": CASES_PART, "overwrite": True}),
    ("sw_exec", {"code": CASES, "members": MEMBERS}),
    ("expect", "new sketch 'P34 t junction' on Front Plane: UNDER DEFINED, 3 segments, 3 open chains, not used by a feature"),
    ("note", "per case: CheckFeatureUse (boss, cut), GetSketchContours with IsClosed, GetSketchRegions, D8's graph"),
    ("sw_exec", {"code": READ, "members": MEMBERS, "rebuild": False}),
] + [("expect_re", x) for x in SEEN] + [
    ("sw_inspect", {"sections": ["sketch"], "feature": "P34 near miss", "detail": "adopt"}),
    ("expect", "(c) contours from the end-point graph: 2 open chains, 0 closed loops; CheckFeatureUse as a boss: more than one open contour (9)."),
    ("expect", "gap 0.01 mm: P1.2 .. P2.3"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "P34 gap 0.3", "detail": "adopt"}),
    ("expect", "(c) contours from the end-point graph: 1 open chain, 0 closed loops; CheckFeatureUse as a boss: the profile is open (6)."),
    ("expect", "gap 0.3 mm: P4.5 .. P0.1"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "P34 t junction", "detail": "adopt"}),
    ("expect", "(c) contours from the end-point graph: 3 open chains, 0 closed loops; CheckFeatureUse as a boss: three or more segments meet at one point (4)."),
    ("expect", "branch point P1.2: L0.1, L1.2, L2.3 meet there"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "P34 crossing", "detail": "adopt"}),
    ("expect_re", r"crossing: L\S+ and L\S+ at \(10, 10\)"),
    ("note", "printed, not counted: what SOLIDWORKS lists for a loop with a tail and for a centerline (READ above), and D8's reading"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "P34 loop with tail", "detail": "adopt"}),
    ("sw_inspect", {"sections": ["sketch"], "feature": "P34 centerline", "detail": "adopt"}),
    ("sw_session", {"action": "close", "name": CASES_PART, "discard": True}),

    # ---------------------------------------------------------------- the cost of D8's model read, in-process and out of process
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": TIMING_PART, "overwrite": True}),
    ("sw_exec", {"code": BUILD}),
    ("sw_exec", {"code": HIS_SKETCH}),
    ("capture", ("p34_rough", r"^ROUGH: (\S+) ")),
    ("note", "plain bracket (29 edges): in-process three times, then sw_inspect detail adopt (out of process) twice"),
    ("sw_exec", {"code": TIMING, "rebuild": False}),
    ("mark", "adopt plain"), ADOPT_ROUGH, ("target_within", ("adopt plain", 2)),
    ("expect_not", "not read:"),
    ("mark", "adopt plain again"), ADOPT_ROUGH, ("target_within", ("adopt plain again", 2)),
    ("sw_exec", {"code": HOLES}),
    ("note", "with 48 holes (125 edges)"),
    ("sw_exec", {"code": TIMING, "rebuild": False}),
    ("mark", "adopt holes"), ADOPT_ROUGH, ("target_within", ("adopt holes", 2)),
    ("expect_not", "not read:"),   # needs 4.6 (the 96 rims read edge-on); without it, drop this line
    ("mark", "adopt holes again"), ADOPT_ROUGH, ("target_within", ("adopt holes again", 2)),
    RESTORE_STEP,
    ("sw_session", {"action": "close", "name": TIMING_PART, "discard": True}),
]

if DOCK:
    STEPS += [
        ("note", "D8 on the dock rear block (work_dir copy, read only), out of process, against the 2 s model-read budget"),
        ("sw_session", {"action": "open", "path": DOCK, "read_only": True}),
        ("expect_error", False),
        ("mark", "adopt dock"),
        ("sw_inspect", {"sections": ["sketch"], "feature": "Slab sketch", "detail": "adopt"}),
        ("target_within", ("adopt dock", 3)),
        ("expect_error", False),
        ("mark", "adopt dock again"),
        ("sw_inspect", {"sections": ["sketch"], "feature": "Slab sketch", "detail": "adopt"}),
        ("target_within", ("adopt dock again", 3)),
        ("sw_session", {"action": "close", "name": DOCK, "discard": True}),
    ]
