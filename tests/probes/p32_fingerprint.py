# P32 (docs/DESIGN.md section 6, Phase 3; D5a lib/Track.cs, D5b src/Changes.cs): feature ids, change stamps and the sketch fingerprint
# on a scratch part this probe builds (a 40 x 30 x 10 block, a hole sketched on its top face, a loose two-line sketch on the Front
# Plane). Decides
#   - whether IFeature.GetID() survives a rename, EditRebuild3, ForceRebuild3, a save, and a close and reopen in the same SOLIDWORKS
#     session, and whether a new feature's id is above every earlier one (D5a keys features by id; a rename is an id whose name
#     changed);
#   - whether sketch entity and point ids (L1.2, P0.3, from GetID) and the relation texts survive the same, and whether a rebuild with
#     nothing changed moves any sketch point by more than the 1e-4 mm the diff ignores (solver noise; Track.Diff must say nothing);
#   - what IModelDoc2.GetUpdateStamp does on a rename, a hide, a show, a parameter change and a save, and whether IFeature.
#     GetUpdateStamp (late bound: not in every interop) is callable and moves (Track.Stamp is a gate only; if the document stamp misses
#     something the gate must not skip the deep read, the stamp then needs more content);
#   - IFeature.Visible's raw value for a shown and a hidden sketch, and the values of swVisibilityState_e (Track's HideValue);
#   - that a sketch's Key() is the same after a rename and after a hide and a show (t18 and R24 rely on that), and that the JSON
#     round trip gives back the same snapshot;
#   - what the diff says for an unrelated parameter change (the hole sketch sits on a face the change moves: moved points must not be
#     reported as an edit), and what CHANGED IN SOLIDWORKS SINCE says for a user's raw edits (server B, as the user): a rename, a
#     dimension value, a point moved, a segment added, a new unused two-line sketch.
# Sketches drawn raw here use AddToDB true and AutoInference false (as t18 does): no automatic relations, no merged end points.
# First run 2026-12-11: every DIFF and the hide and show did not compile (a path in a plain string; IModelDoc2.GetType() is an int);
# the answers were read from the READ lines (PROBES.md P32). Every tool step is now followed by expect_error, and the pass line is
# checked with expect.
# Prints what it sees and expects little (the head's first words): a difference is a finding. Snapshots are written to
# <work_dir>\probes\p32_<label>.json so a later run can compare across a SOLIDWORKS restart by hand. Needs the in-process host (the
# probe sketches). The user need not be present: only the scratch part is opened, and it is closed at the end without saving.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402  (also puts tests/ on sys.path)

PART = WORK + r"\p32_block.SLDPRT"

BUILD = r"""
Par.Set("base_w", 40, note: "block width, along X");
Par.Set("base_d", 30, note: "block depth, along Z");
Par.Set("base_t", 10, note: "block height, along Y");
SkSketch s = Sk.Begin("Top Plane", "Base").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 40, 30);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "base_w", 40).Bind("base_w");
s.Length(r.Left, "base_d", 30).Bind("base_d");
s.Close();
Ft.Extrude("Block", "Base", Ft.Blind("base_t"));

IFace2 top = Pick.Face(0, 1, 0);
IEdge ex = Pick.EdgesBetween(top, Pick.Face(1, 0, 0), 1)[0], ez = Pick.EdgesBetween(top, Pick.Face(0, 0, 1), 1)[0];
SkSketch h = Sk.Begin(top, "Hole profile").For(Sk.Use.Cut);
double[] at = h.FromModel(10, 10, 5);
SkCircle c = h.Circle(at[0], at[1], 8);
h.Dia(c, "hole_d", 8);
h.Dist(c.Center, h.Ref(ex), "hole_x", 10);
h.Dist(c.Center, h.Ref(ez), "hole_z", 10);
h.Close();
Ft.Cut("Hole", "Hole profile", Ft.ThroughAll());
"""

# A rough sketch drawn raw (two lines, open, under-defined), as the user would leave one.
LOOSE = r"""
doc.ClearSelection2(true);
if (!doc.Extension.SelectByID2("Front Plane", "PLANE", 0, 0, 0, false, 0, null, 0)) Fail("no Front Plane");
doc.SketchManager.InsertSketch(true);
doc.SketchManager.AddToDB = true; doc.SketchManager.AutoInference = false;
doc.SketchManager.CreateLine(0.03, 0.0, 0, 0.05, 0.0, 0);
doc.SketchManager.CreateLine(0.05, 0.0, 0, 0.05, 0.02, 0);
doc.SketchManager.InsertSketch(true);
doc.ClearSelection2(true);
IFeature p32loose = doc.FeatureByPositionReverse(0) as IFeature;
if (p32loose == null) Fail("no sketch was made");
print("P32 loose sketch: made as " + p32loose.Name + " [" + p32loose.GetTypeName2() + "], id " + p32loose.GetID());
p32loose.Name = "Loose sketch";
"""

MEMBERS = r"""
static object P32Late(object o, string m, bool prop)
{
  try { return o.GetType().InvokeMember(m, prop ? System.Reflection.BindingFlags.GetProperty : System.Reflection.BindingFlags.InvokeMethod, null, o, null); }
  catch (Exception e) { return "(" + (e.InnerException ?? e).GetType().Name + ")"; }
}
static void P32Line(IFeature f, string ind)
{
  print("P32   " + ind + f.GetID() + " " + f.Name + " [" + f.GetTypeName2() + "] update stamp " + P32Late(f, "GetUpdateStamp", false) + ", DateModified " + P32Late(f, "DateModified", true) + ", Visible " + P32Late(f, "Visible", true));
}
"""

# Every feature with its id, stamps and visibility; the document stamp and Track.Stamp; a deep snapshot written to FILE and read back.
READ = r"""
string p32file = @"P32_FILE";
print("P32 P32_LABEL: document update stamp " + doc.GetUpdateStamp() + ", Track.Stamp " + Track.Stamp(doc) + ", unsaved changes " + doc.GetSaveFlag());
for (IFeature p32f = doc.FirstFeature() as IFeature; p32f != null; p32f = p32f.GetNextFeature() as IFeature)
{
  P32Line(p32f, "");
  for (IFeature p32s = p32f.GetFirstSubFeature() as IFeature; p32s != null; p32s = p32s.GetNextSubFeature() as IFeature) P32Line(p32s, "  ");
}
Type p32vt = typeof(swDocumentTypes_e).Assembly.GetType("SolidWorks.Interop.swconst.swVisibilityState_e");
print("P32 P32_LABEL: swVisibilityState_e " + (p32vt == null ? "is not in this interop" : string.Join(", ", Enum.GetNames(p32vt).Select(n => n + " = " + Convert.ToInt32(Enum.Parse(p32vt, n))).ToArray())));
TrackSnap p32now = Track.Deep(doc);
string p32json = p32now.ToJson();
File.WriteAllText(p32file, p32json);
TrackSnap p32back = TrackSnap.FromJson(File.ReadAllText(p32file));
TrackDiff p32rt = p32back == null ? null : Track.Diff(p32now, p32back);
print("P32 P32_LABEL: deep snapshot " + p32now.Ms + " ms, " + p32now.Features.Count + " features, " + p32now.Dims.Count + " dimensions, " + p32now.Params.Count + " parameters; JSON " + p32json.Length + " characters in " + p32file +
  "; read back: " + (p32rt == null ? "NOT READ" : p32rt.Empty ? "same" : "DIFFERS: " + string.Join("; ", p32rt.Lines(0).ToArray())));
string p32path = doc.GetPathName();
print("P32 P32_LABEL: equations " + string.Join(" | ", p32now.Equations.ToArray()) + "; file written " + (string.IsNullOrEmpty(p32path) || !File.Exists(p32path) ? "never" : File.GetLastWriteTimeUtc(p32path).ToString("o")));
foreach (SketchPrint p32k in p32now.Sketches)
{
  print("P32 P32_LABEL: sketch '" + p32k.Name + "' id " + p32k.Id + ", key " + p32k.Key() + ": " + p32k.Summary());
  print("P32     entities " + string.Join("; ", p32k.Entities.Select(kv => kv.Key + " " + kv.Value).ToArray()));
  print("P32     points " + string.Join("; ", p32k.Points.Select(kv => kv.Key + " (" + kv.Value + ")").ToArray()));
  print("P32     relations " + string.Join(" | ", p32k.Relations.ToArray()) + "; dimensions " + string.Join(", ", p32k.Dims.ToArray()));
}
"""

# Track.Diff from the snapshot in P32_FROM_FILE to the part now, with what D5a keys on: ids gone and new, stamps that moved, sketch keys.
DIFF = r"""
TrackSnap p32was = TrackSnap.FromJson(File.ReadAllText(@"P32_FROM_FILE"));
if (p32was == null) Fail("the snapshot P32_FROM_LABEL is not readable");
TrackSnap p32is = Track.Deep(doc);
TrackDiff p32d = Track.Diff(p32was, p32is);
print("P32 DIFF P32_FROM_LABEL -> P32_TO_LABEL: " + (p32d.Empty ? "nothing" : p32d.Count + " lines"));
foreach (string p32l in p32d.Lines(0)) print("P32   " + p32l);
print("P32 DIFF P32_FROM_LABEL -> P32_TO_LABEL: features named by the diff: " + string.Join(", ", p32d.FeatureNamesChanged().ToArray()));
int p32max = p32was.Features.Count == 0 ? 0 : p32was.Features.Max(x => x.Id);
foreach (TrackFeature p32t in p32is.Features)
  if (!p32was.Features.Any(x => x.Id == p32t.Id)) print("P32   new id " + p32t.Id + " " + p32t.Name + (p32t.Id > p32max ? " (above every earlier id, " + p32max + ")" : " (NOT ABOVE the earlier maximum " + p32max + ")"));
foreach (TrackFeature p32t in p32was.Features)
  if (!p32is.Features.Any(x => x.Id == p32t.Id)) print("P32   id gone " + p32t.Id + " " + p32t.Name);
foreach (TrackFeature p32t in p32is.Features)
{
  TrackFeature p32o = p32was.Features.FirstOrDefault(x => x.Id == p32t.Id);
  if (p32o != null && p32o.Stamp != p32t.Stamp) print("P32   feature update stamp moved: " + p32t.Name + " " + p32o.Stamp + " -> " + p32t.Stamp);
  if (p32o != null && p32o.Visible != p32t.Visible) print("P32   Visible changed: " + p32t.Name + " " + p32o.Visible + " -> " + p32t.Visible);
}
foreach (SketchPrint p32a in p32is.Sketches)
{
  SketchPrint p32b = p32was.Sketches.FirstOrDefault(x => x.Id == p32a.Id);
  if (p32b == null) continue;
  List<string> p32moved = p32a.Points.Keys.Where(k => p32b.Points.ContainsKey(k) && p32b.Points[k] != p32a.Points[k]).Select(k => k + " (" + p32b.Points[k] + ") -> (" + p32a.Points[k] + ")").ToList();
  print("P32   sketch id " + p32a.Id + " '" + p32b.Name + "' -> '" + p32a.Name + "': key " + (p32a.Key() == p32b.Key() ? "same" : "CHANGED") + ", hidden " + p32b.Hidden + " -> " + p32a.Hidden +
    ", entity ids " + (p32a.Entities.Keys.OrderBy(k => k).SequenceEqual(p32b.Entities.Keys.OrderBy(k => k)) ? "same" : "DIFFER") + ", points changed at 1e-6 mm: " + (p32moved.Count == 0 ? "none" : string.Join("; ", p32moved.ToArray())));
}
print("P32 DIFF P32_FROM_LABEL -> P32_TO_LABEL: document update stamp " + p32was.DocStamp + " -> " + p32is.DocStamp + ", Track.Stamp " + (p32was.Stamp == p32is.Stamp ? "same" : "moved") + ", volume " + p32was.Volume + " -> " + p32is.Volume + " mm3");
"""

RENAME = r"""
IFeature p32r = null;
for (IFeature p32f = doc.FirstFeature() as IFeature; p32f != null; p32f = p32f.GetNextFeature() as IFeature) if (p32f.Name == "Loose sketch") p32r = p32f;
if (p32r == null) Fail("no 'Loose sketch'");
p32r.Name = "Rough one";
print("P32 renamed Loose sketch -> " + p32r.Name + " (id " + p32r.GetID() + ")");
"""

HIDE = r"""
doc.ClearSelection2(true);
if (!doc.Extension.SelectByID2("Rough one", "SKETCH", 0, 0, 0, false, 0, null, 0)) Fail("could not select 'Rough one'");
print("P32 BlankSketch " + P32Late(doc, "BlankSketch", false)); doc.ClearSelection2(true);
print("P32 hid 'Rough one'");
"""

SHOW = r"""
doc.ClearSelection2(true);
if (!doc.Extension.SelectByID2("Rough one", "SKETCH", 0, 0, 0, false, 0, null, 0)) Fail("could not select 'Rough one'");
print("P32 UnblankSketch " + P32Late(doc, "UnblankSketch", false)); doc.ClearSelection2(true);
print("P32 showed 'Rough one'");
"""

# The user's edits, raw through the host on server B (SWMCP_TRACK=read): a rename, a dimension value (hole_d is unbound), a point
# moved and a segment added in 'Rough one', a new unused two-line sketch on the Front Plane.
USER = r"""
IFeature p32h = null;
for (IFeature p32f = doc.FirstFeature() as IFeature; p32f != null; p32f = p32f.GetNextFeature() as IFeature) if (p32f.Name == "Hole") p32h = p32f;
if (p32h == null) Fail("no feature 'Hole'");
p32h.Name = "Through hole";
IDimension p32dd = doc.Parameter("hole_d@Hole profile") as IDimension;
if (p32dd == null) Fail("no dimension hole_d@Hole profile");
int p32sv = p32dd.SetSystemValue3(0.010, 1, null);
bool p32rb1 = doc.EditRebuild3();

doc.ClearSelection2(true);
if (!doc.Extension.SelectByID2("Rough one", "SKETCH", 0, 0, 0, false, 0, null, 0)) Fail("could not select 'Rough one'");
doc.EditSketch(); doc.ClearSelection2(true);
ISketch p32sk = doc.SketchManager.ActiveSketch as ISketch;
if (p32sk == null) Fail("EditSketch did not open 'Rough one'");
doc.SketchManager.AddToDB = true; doc.SketchManager.AutoInference = false;
ISketchPoint p32end = null;
foreach (object p32o in (object[])p32sk.GetSketchPoints2()) { ISketchPoint p32q = (ISketchPoint)p32o; if (Math.Abs(p32q.X - 0.05) < 1e-7 && Math.Abs(p32q.Y - 0.02) < 1e-7) p32end = p32q; }
bool p32moved = p32end != null && p32end.SetCoords(0.055, 0.025, 0);
string p32endId = p32end == null ? "?" : string.Join(".", ((Array)p32end.GetID()).Cast<object>().Select(x => Convert.ToString(x)).ToArray());
ISketchSegment p32seg = doc.SketchManager.CreateLine(0.03, 0.03, 0, 0.045, 0.03, 0) as ISketchSegment;
string p32segId = p32seg == null ? "?" : string.Join(".", ((Array)p32seg.GetID()).Cast<object>().Select(x => Convert.ToString(x)).ToArray());
doc.SketchManager.InsertSketch(true);

doc.ClearSelection2(true);
if (!doc.Extension.SelectByID2("Front Plane", "PLANE", 0, 0, 0, false, 0, null, 0)) Fail("no Front Plane");
doc.SketchManager.InsertSketch(true);
doc.SketchManager.AddToDB = true; doc.SketchManager.AutoInference = false;
doc.SketchManager.CreateLine(-0.05, 0.03, 0, -0.03, 0.03, 0);
doc.SketchManager.CreateLine(-0.03, 0.03, 0, -0.03, 0.05, 0);
doc.SketchManager.InsertSketch(true);
doc.ClearSelection2(true);
IFeature p32new = doc.FeatureByPositionReverse(0) as IFeature;
bool p32rb2 = doc.EditRebuild3();
print("P32 USER: renamed Hole -> " + p32h.Name + "; hole_d -> 10 (SetSystemValue3 " + p32sv + ", rebuild " + p32rb1 + "); point " + p32endId + (p32end == null ? " NOT FOUND" : " SetCoords " + p32moved) +
  "; segment added " + p32segId + "; new sketch " + (p32new == null ? "?" : p32new.Name + " id " + p32new.GetID()) + ", rebuild " + p32rb2);
"""

# The user sets a dimension and does not rebuild: does Track.Stamp move? If it does not, the gate holds the old snapshot until a rebuild.
USER2 = r"""
IDimension p32dz = doc.Parameter("hole_z@Hole profile") as IDimension;
if (p32dz == null) Fail("no dimension hole_z@Hole profile");
int p32sz = p32dz.SetSystemValue3(0.012, 1, null);
print("P32 USER2: hole_z -> 12 with no rebuild (SetSystemValue3 " + p32sz + "); document update stamp " + doc.GetUpdateStamp() + ", Track.Stamp " + Track.Stamp(doc));
"""

OK = ("expect_error", False)


def snap(label):
    return WORK + "\\p32_" + label.replace(" ", "_") + ".json"


def read(label):
    code = READ.replace("P32_FILE", snap(label)).replace("P32_LABEL", label)
    return [("sw_exec", {"code": code, "members": MEMBERS, "rebuild": False, "checkpoint": False, "render": False}), OK]


def diff(a, b, *expects):
    code = DIFF.replace("P32_FROM_FILE", snap(a)).replace("P32_FROM_LABEL", a).replace("P32_TO_LABEL", b)
    return [("sw_exec", {"code": code, "rebuild": False, "checkpoint": False, "render": False}), OK] + [("expect", e) for e in expects]


def same(a, b):
    """A diff that must say nothing."""
    return diff(a, b, "P32 DIFF %s -> %s: nothing" % (a, b))


def raw(code):
    return [("sw_exec", {"code": code, "members": MEMBERS, "rebuild": False, "checkpoint": False, "render": False}), OK]


STEPS = [
    ("server", "A"),
    # leftovers from an earlier run (not checked)
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("sw_session", {"action": "load_host"}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    OK,
    ("sw_exec", {"code": BUILD}),
    OK,
    ("sw_exec", {"code": LOOSE}),
    OK,
    ("sw_session", {"action": "save"}),
    *read("built"),

    ("note", "Nothing changed: an EditRebuild3, a ForceRebuild3 and a save. Each diff should say nothing; the stamps may move."),
    *raw("bool p32er = doc.EditRebuild3(); print(\"P32 EditRebuild3 \" + p32er);"),
    *read("rebuilt"),
    *same("built", "rebuilt"),
    *raw("bool p32fr = doc.ForceRebuild3(false); print(\"P32 ForceRebuild3 \" + p32fr);"),
    *read("forced"),
    *same("rebuilt", "forced"),
    ("sw_session", {"action": "save"}),
    *read("saved"),
    *same("forced", "saved"),

    ("note", "Closed and opened again (same SOLIDWORKS session): do feature ids, sketch entity and point ids and relation texts survive? A later run after a SOLIDWORKS restart can diff p32_saved.json by hand."),
    ("sw_session", {"action": "close", "name": PART}),
    ("sw_session", {"action": "open", "path": PART}),
    OK,
    ("expect_not", "CHANGED IN SOLIDWORKS"),
    *read("reopened"),
    *same("saved", "reopened"),

    ("note", "An unrelated change: base_t 10 -> 12 moves the top face the hole is sketched on. Expected: the parameter line, no 'sketch ... edited' line."),
    ("sw_parameters", {"action": "set", "name": "base_t", "value": 12}),
    OK,
    ("expect_not", "sketch 'Hole profile' edited"),
    *read("taller"),
    *diff("reopened", "taller", "base_t 10 -> 12 mm"),
    ("expect_not", "sketch 'Hole profile' edited"),

    ("note", "A rename alone, then a hide, then a show: does the document stamp move? Is the sketch key the same throughout?"),
    *raw(RENAME),
    *read("renamed"),
    *diff("taller", "renamed", "renamed Loose sketch -> Rough one"),
    *raw(HIDE),
    *read("hidden"),
    *diff("renamed", "hidden", "hid sketch 'Rough one'", "key same, hidden False -> True"),
    *raw(SHOW),
    *read("shown"),
    *diff("hidden", "shown", "showed sketch 'Rough one'", "key same, hidden True -> False"),

    ("note", "Server B, as the user (it writes no snapshot), edits the part raw through the host. A's next call should head with all of it."),
    ("server", "B", {"as_user": True}),
    ("sw_exec", {"code": USER, "checkpoint": False, "render": False}),
    OK,
    ("expect", "P32 USER: renamed Hole -> Through hole"),
    ("server", "A"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "CHANGED IN SOLIDWORKS SINCE"),
    ("expect", "hole_d@Hole profile 8 -> 10 mm"),
    ("expect", "sketch 'Rough one' edited: added L2.3; moved P2.3 (50, 20) -> (55, 25)"),
    ("expect", "new sketch 'Sketch1' on Front Plane"),
    ("expect", "renamed Hole -> Through hole"),
    ("sw_changes", {"action": "show", "timing": True}),
    OK,
    *read("user"),
    *diff("shown", "user"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "Rough one"}),

    ("note", "The user sets hole_z and does not rebuild. A FAIL on the expect below means Track.Stamp misses an edit SOLIDWORKS has not rebuilt yet (then apply the NeedsRebuild2 patch in the P32 review)."),
    ("server", "B", {"as_user": True}),
    ("sw_exec", {"code": USER2, "rebuild": False, "checkpoint": False, "render": False}),
    OK,
    ("expect", "P32 USER2: hole_z -> 12"),
    ("server", "A"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "hole_z@Hole profile 10 -> 12"),
    ("sw_changes", {"action": "show"}),

    # clean up: preferences from a separate call, then the scratch part without saving
    RESTORE_STEP,
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    OK,
]
