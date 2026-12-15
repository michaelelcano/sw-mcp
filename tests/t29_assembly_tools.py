# The assembly tools of Phase 10 (docs/DESIGN.md X2 to X7, 2026-12-12) on two scratch parts and a scratch assembly, built with raw API
# scripts as P70 to P71 settled them (AddComponents3 with a 16-number transform, the instance renamed through its "Reference" node,
# FixComponent, CreateMate with DispatchWrapper entities taken through GetCorresponding):
#  - a plate 60 (X) x 6 (Y) x 40 (Z) with a 6.2 hole at its centre, and a pin 6 across and 20 long, each from its Top Plane;
#  - the assembly: the plate fixed at the origin ("Base plate"); the pin ("Pin") coincident Right/Right and Front/Front with it and 3 mm
#    from its Top Plane ("Pin lift"), so the pin stands in the hole with 0.1 mm all round whichever way the extrusions and the distance
#    go (3 mm up or down, the pin's 20 mm always crosses the plate's 6);
#  - sw_inspect (X3), sw_check health (X2, X3), interference: none (X4), clearance: the pin at 0.1 mm listed at min_mm 0.3, not at 0.05
#    (X4), sw_render components (X7), refusals on a part and with the assembly active;
#  - a second plate fixed at (36, 2, 0) mm: it overlaps the first by 24 x 4 x 40 = 3840 mm3, both holes and the pin outside the overlap
#    (P73's layout, a plate at (30, y, 0) for 30 x 4 x 40 less two half holes = 4679.2 mm3, also takes half the pin, two pairs);
#  - deliver (X6): Pack and Go into a new folder on the share, three files each with its Mac path, the read-back check, a second deliver
#    without overwrite refused, a third with overwrite replacing all three, and a fourth refused once a delivered file's write time
#    changed on the share (the user's edit, review 2026-12-12); an assembly that uses a file this server did not create (a copy the test makes in %TEMP%) is refused
#    and nothing is written.
# Scratch parts and assemblies in <work_dir>\tests, created by this test; the share folder and the %TEMP% copy are removed at the end.
# With no share configured (share_root), the deliver cases print SKIP: deliver is checked to refuse instead, and the rest runs.
# Needs no in-process host: the assembly checks run out of process.
import ntpath
import re
import sys
import time

from host import work  # work_dir from tests/host.py; the folder is made on Windows only
import host  # noqa: E402  (the share root, its Mac path and TEMP, tests/host.py)

OUT = work("tests")
PLATE = ntpath.join(OUT, "t29_plate.SLDPRT")
PIN = ntpath.join(OUT, "t29_pin.SLDPRT")
ASM = ntpath.join(OUT, "t29_asm.SLDASM")
USER_ASM = ntpath.join(OUT, "t29_user_asm.SLDASM")
USER_PIN = ntpath.join(host.TEMP, "t29_userpin.SLDPRT")   # not made by the server: it stands for the user's own part

STAMP = time.strftime("%Y%m%d-%H%M%S")
SHARE_OK = host.need_share("t29 deliver by Pack and Go (X6) and the refusal of an assembly with the user's file")
SHARE_DIR = host.SHARE + "projects\\_sw-mcp-tests\\t29_" + STAMP   # used only when SHARE_OK
SHARE_MAC = host.SHARE_MAC + "projects/_sw-mcp-tests/t29_" + STAMP + "/"   # used only when host.SHARE_MAC is set
USER_DIR = SHARE_DIR + "\\user"

# sw_check picks the check with this argument (src/Check.cs). timeout_s is accepted by every tool.
CHECK_ARG = "action"


def check(action, **kw):
    d = {CHECK_ARG: action, "timeout_s": 300}
    d.update(kw)
    return ("sw_check", d)


def move(x=0, y=0, z=0):
    """A 4x4 transform, row by row, that moves by (x, y, z) mm."""
    return [1, 0, 0, x, 0, 1, 0, y, 0, 0, 1, z, 0, 0, 0, 1]


def delivered(name):
    """A line of deliver's file list: the file on the share and its Mac path when share_on_mac is set (file names in any case)."""
    mac = r" \(on the Mac: " + re.escape(SHARE_MAC + name) + r"\)" if host.SHARE_MAC else ""
    return ("expect_re", r"(?im)^  " + re.escape(SHARE_DIR + "\\" + name) + mac + r"$")


def file_to_open(name):
    """deliver's line naming the file to open, with its Mac path when share_on_mac is set."""
    mac = r" \(on the Mac: " + re.escape(SHARE_MAC + name) + r"\)" if host.SHARE_MAC else ""
    return ("expect_re", r"(?im)^File to open: " + re.escape(SHARE_DIR + "\\" + name) + mac + r"\.$")


PLATE_BUILD = r"""
Par.Set("plate_w", 60); Par.Set("plate_d", 40); Par.Set("plate_t", 6); Par.Set("hole_d", 6.2);
SkSketch s = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 60, 40); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 60).Bind("plate_w"); s.Length(r.Left, "plate_d", 40).Bind("plate_d");
SkCircle h = s.Circle(0, 0, 6.2); s.Coincident(h.Center, s.Origin); s.Dia(h, "hole_d", 6.2).Bind("hole_d");
s.Close();
Ft.Extrude("Plate", "Plate sketch", Ft.Blind("plate_t"));
"""

PIN_BUILD = r"""
Par.Set("pin_d", 6); Par.Set("pin_h", 20);
SkSketch s = Sk.Begin("Top Plane", "Pin sketch").For(Sk.Use.Boss);
SkCircle c = s.Circle(0, 0, 6); s.Coincident(c.Center, s.Origin); s.Dia(c, "pin_d", 6).Bind("pin_d");
s.Close();
Ft.Extrude("Pin", "Pin sketch", Ft.Blind("pin_h"));
"""

# Raw API helpers for the assembly scripts (P70: AddComponents3 and the Reference node; P71: CreateMate with DispatchWrapper[] of
# entities from GetCorresponding; P72: GetConstrainedStatus 3 = fully placed). AddComponents3 gives every renamed component back its
# file-based name (P79), so AsmInsert reads the names before and puts them back after, as lib/Asm.cs Insert does.
HELPERS = r"""
static IComponent2 AsmInsert(string path, double x, double y, double z) {
  List<KeyValuePair<IComponent2, string>> was = new List<KeyValuePair<IComponent2, string>>();
  object[] cs = (object[])((IAssemblyDoc)doc).GetComponents(true);
  if (cs != null) foreach (object o in cs) { IComponent2 c = (IComponent2)o; was.Add(new KeyValuePair<IComponent2, string>(c, c.Name2)); }
  double[] t = new double[16]; t[0] = 1; t[4] = 1; t[8] = 1; t[9] = x / 1000; t[10] = y / 1000; t[11] = z / 1000; t[12] = 1;
  object[] r = (object[])((IAssemblyDoc)doc).AddComponents3(new string[] { path }, t, new string[] { "" });
  if (r == null || r.Length != 1 || r[0] == null) Fail("AddComponents3 did not insert " + path);
  foreach (KeyValuePair<IComponent2, string> kv in was)
    if (kv.Key.Name2 != kv.Value) { AsmRename(kv.Key.Name2, kv.Value); if (kv.Key.Name2 != kv.Value) Fail("could not put the name " + kv.Value + " back"); }
  return (IComponent2)r[0];
}
static void AsmRename(string start, string name) {
  IFeature f = (IFeature)doc.FirstFeature();
  while (f != null) {
    if (f.GetTypeName2() == "Reference" && f.Name.StartsWith(start, StringComparison.OrdinalIgnoreCase)) { f.Name = name; return; }
    f = (IFeature)f.GetNextFeature();
  }
  Fail("no component node whose name starts with " + start);
}
static void AsmFix(IComponent2 c) {
  doc.ClearSelection2(true);
  if (!c.Select4(false, null, false)) Fail("could not select " + c.Name2);
  ((IAssemblyDoc)doc).FixComponent(); doc.ClearSelection2(true);
  if (!c.IsFixed()) Fail(c.Name2 + " is not fixed");
}
static object AsmPlane(IComponent2 c, string name) {
  IModelDoc2 md = (IModelDoc2)c.GetModelDoc2(); if (md == null) Fail(c.Name2 + ": GetModelDoc2 returned null");
  IFeature f = (IFeature)((IPartDoc)md).FeatureByName(name); if (f == null) Fail(c.Name2 + " has no " + name);
  object e = c.GetCorresponding(f); if (e == null) Fail("GetCorresponding returned null for " + name + " of " + c.Name2);
  return e;
}
static object AsmWrap(object a, object b) { return new System.Runtime.InteropServices.DispatchWrapper[] { new System.Runtime.InteropServices.DispatchWrapper(a), new System.Runtime.InteropServices.DispatchWrapper(b) }; }
static void MateCoincident(string name, IComponent2 a, IComponent2 b, string plane) {
  IAssemblyDoc asm = (IAssemblyDoc)doc;
  ICoincidentMateFeatureData md = (ICoincidentMateFeatureData)asm.CreateMateData((int)swMateType_e.swMateCOINCIDENT);
  md.EntitiesToMate = AsmWrap(AsmPlane(a, plane), AsmPlane(b, plane)); md.MateAlignment = (int)swMateAlign_e.swMateAlignALIGNED;
  IFeature f = (IFeature)asm.CreateMate(md); if (f == null) Fail("CreateMate returned null for " + name);
  f.Name = name;
}
static void MateDistance(string name, IComponent2 a, IComponent2 b, string plane, double mm) {
  IAssemblyDoc asm = (IAssemblyDoc)doc;
  IDistanceMateFeatureData dm = (IDistanceMateFeatureData)asm.CreateMateData((int)swMateType_e.swMateDISTANCE);
  dm.EntitiesToMate = AsmWrap(AsmPlane(a, plane), AsmPlane(b, plane)); dm.MateAlignment = (int)swMateAlign_e.swMateAlignALIGNED;
  dm.Distance = mm / 1000; dm.FlipDimension = false;
  IFeature f = (IFeature)asm.CreateMate(dm); if (f == null) Fail("CreateMate returned null for " + name);
  f.Name = name;
}
static void MateOk(string name) {
  IFeature f = (IFeature)doc.FirstFeature();
  while (f != null) {
    if (f.GetTypeName2() == "MateGroup") {
      IFeature m = (IFeature)f.GetFirstSubFeature();
      while (m != null) {
        if (m.Name == name) { bool w; int ec = m.GetErrorCode2(out w); if (ec != 0) Fail("mate " + name + " reports error " + ec + (w ? " (warning)" : "")); return; }
        m = (IFeature)m.GetNextSubFeature();
      }
    }
    f = (IFeature)f.GetNextFeature();
  }
  Fail("no mate named " + name);
}
static double[] CompAt(IComponent2 c) { double[] t = (double[])((IMathTransform)c.Transform2).ArrayData; return new double[] { t[9] * 1000, t[10] * 1000, t[11] * 1000 }; }
static int CompStatus(IComponent2 c) { return Convert.ToInt32((object)c.GetConstrainedStatus()); }
"""

ASSEMBLE = r"""
IComponent2 plate = AsmInsert(@"PLATE", 0, 0, 0), pin = AsmInsert(@"PIN", 0, 30, 0);
AsmRename("t29_plate", "Base plate"); AsmRename("t29_pin", "Pin");
AsmFix(plate);
MateCoincident("Pin centre X", pin, plate, "Right Plane");
MateCoincident("Pin centre Z", pin, plate, "Front Plane");
MateDistance("Pin lift", pin, plate, "Top Plane", 3);
doc.EditRebuild3();
foreach (string n in new string[] { "Pin centre X", "Pin centre Z", "Pin lift" }) MateOk(n);
double[] at = CompAt(pin);
print(plate.Name2 + " fixed " + plate.IsFixed() + "; " + pin.Name2 + " at (" + Math.Round(at[0], 3) + ", " + Math.Round(at[1], 3) + ", " + Math.Round(at[2], 3) + ") mm, constrained status " + CompStatus(pin) + " (3 = fully placed)");
if (plate.Name2 != "Base plate" || pin.Name2 != "Pin") Fail("the components read as " + plate.Name2 + " and " + pin.Name2);
if (Math.Abs(at[0]) > 0.001 || Math.Abs(at[2]) > 0.001 || Math.Abs(Math.Abs(at[1]) - 3) > 0.001) Fail("the pin is not on the hole's axis 3 mm from the plate's Top Plane");
if (CompStatus(pin) != 3) Fail("the pin is not fully placed");
print("Pin fully placed in the hole");
"""

SECOND = r"""
IComponent2 second = AsmInsert(@"PLATE", 36, 2, 0);
AsmRename("t29_plate", "Second plate");
AsmFix(second);
doc.EditRebuild3();
double[] at = CompAt(second);
print(second.Name2 + " fixed " + second.IsFixed() + " at (" + Math.Round(at[0], 3) + ", " + Math.Round(at[1], 3) + ", " + Math.Round(at[2], 3) + ") mm");
if (second.Name2 != "Second plate") Fail("the new plate reads as " + second.Name2);
print("Second plate placed");
"""

INSERT_USER = r"""
IComponent2 c = AsmInsert(@"USERPIN", 0, 0, 0);
AsmFix(c);
print("inserted " + c.Name2 + " from " + c.GetPathName());
"""


def fill(code):
    return code.replace('@"PLATE"', '@"' + PLATE + '"').replace('@"PIN"', '@"' + PIN + '"').replace('@"USERPIN"', '@"' + USER_PIN + '"')


STEPS = [
    # ---------------------------------------------------------------- the scratch parts, and the refusals on a part
    ("sw_session", {"action": "new", "kind": "part"}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": PLATE_BUILD, "render": False}),
    ("expect_error", False),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),
    check("clearance"),
    ("expect_error", True),
    ("expect", "sw_check clearance measures between the components of an assembly; the active document 't29_plate"),
    ("expect", "is a part. Activate the assembly with sw_session activate, or check this part against another with sw_check interference and path"),
    ("expect", "Nothing was done."),
    ("sw_render", {"components": ["Pin"]}),
    ("expect_error", True),
    ("expect", "components: works on assemblies only; the active document is a part"),
    ("expect", "Nothing was rendered."),
    ("expect_images", 0),
    ("sw_session", {"action": "close", "name": PLATE}),
    ("expect_error", False),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": PIN, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": PIN_BUILD, "render": False}),
    ("expect_error", False),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),
    ("sw_session", {"action": "close", "name": PIN}),
    ("expect_error", False),

    # ---------------------------------------------------------------- the assembly: plate fixed, pin mated in the hole
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": ASM, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": fill(ASSEMBLE), "members": HELPERS, "render": False, "timeout_s": 180}),
    ("expect_error", False),
    ("expect", "Pin fully placed in the hole"),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    # ---------------------------------------------------------------- X3: sw_inspect reads the assembly back
    ("sw_inspect", {}),
    ("expect_error", False),
    ("expect", "components: 2"),
    ("expect", "Assembly read-back (components, mates, linked equation file):"),
    ("expect_not", "the read-back failed"),
    ("expect", "Base plate"),
    ("expect", "Pin"),

    # ---------------------------------------------------------------- X2, X3: health on the assembly
    check("health"),
    ("expect_error", False),
    ("expect_re", r"^Health of 't29_asm(\.SLDASM)?': 2 components, 3 mates\.$"),
    ("expect", "HEALTH: clean ("),
    check("health", verbose=True),
    ("expect_error", False),
    ("expect", "Checked:"),
    ("expect", "the assembly rules of lib/AsmRead.cs (AsmRead.Problems) on 2 top-level components and 3 mates"),

    # ---------------------------------------------------------------- X4: interference and clearance
    check("interference"),
    ("expect_error", False),
    ("expect", "INTERFERENCE: none (2 components)"),
    ("expect", "faces that touch are not interference"),
    check("interference", transform=move(x=1)),
    ("expect_error", True),
    ("expect", "transform belongs to the part check with path. Leave it out. Nothing was done."),
    check("clearance"),
    ("expect_error", False),
    ("expect_re", r"^  (Base plate / Pin|Pin / Base plate): 0\.1\d* mm$"),
    ("expect", "CLEARANCE: 1 pairs under 0.3 mm and not touching (1 pairs measured)"),
    check("clearance", min_mm=0.05),
    ("expect_error", False),
    ("expect", "CLEARANCE: all pairs >= 0.05 mm or touching (1 pairs)"),
    ("expect_not", "Pin: 0.1"),
    check("clearance", min_mm=0),
    ("expect_error", True),
    ("expect", "min_mm must be a distance in mm above 0, not 0. Nothing was done."),
    check("clearance", tolerance=1),
    ("expect_error", True),
    ("expect", "sw_check clearance does not take tolerance (compare or interference), so nothing was done."),

    # ---------------------------------------------------------------- X7: render some components only
    ("sw_render", {"components": ["Pin"]}),
    ("expect_error", False),
    ("expect_images", 1),
    ("expect", "Shown for this picture: Pin; hidden for this picture: Base plate. "),
    ("expect", "Component visibility was put back afterwards; the assembly was not saved."),
    ("expect_not", "put back the visibility of"),
    ("sw_render", {"components": "nope"}),
    ("expect_error", True),
    ("expect", "components: no top-level component of t29_asm"),
    ("expect_re", r"Its components: (Base plate, Pin|Pin, Base plate)\. Nothing was rendered\."),
    ("expect_images", 0),

    # ---------------------------------------------------------------- X4: a second plate overlapping the first
    ("sw_exec", {"code": fill(SECOND), "members": HELPERS, "render": False, "timeout_s": 120}),
    ("expect_error", False),
    ("expect", "Second plate placed"),
    check("interference"),
    ("expect_error", False),
    ("expect_re", r"^INTERFERENCE: 1 pairs, 38(39\.9|40\.[01]) mm3$"),
    ("expect_re", r"^  (Base plate / Second plate|Second plate / Base plate): 38(39\.9|40\.[01]) mm3(, overlap centre \([^)]*\) mm)?$"),
    ("expect", "every pair of its 3 components"),

    # refusals with the assembly active
    check("interference", path=PIN),
    ("expect_error", True),
    ("expect", "is an assembly. Call sw_check interference without path to check every pair of its components"),
    check("interference", path=ASM),
    ("expect_error", True),
    ("expect", "it is not an assembly tool (no mates, no components). Export the assembly to STEP"),
    ("expect", "call sw_check interference without path, which checks every pair of its components"),

    ("sw_guide", {"topic": "assemblies"}),
    ("expect_error", False),
    ("expect", "sw_guide assemblies:"),
]

# ---------------------------------------------------------------- X6: deliver by Pack and Go, and an assembly with the user's file
if SHARE_OK:
    STEPS += [
        ("sw_session", {"action": "deliver", "path": SHARE_DIR + "\\other.SLDASM"}),
        ("expect_error", True),
        ("expect", "Pack and Go writes every file under its own name, so the delivered assembly is t29_asm"),
        ("sw_session", {"action": "deliver", "path": SHARE_DIR + "\\"}),
        ("expect_error", False),
        ("expect", "Delivered t29_asm"),
        ("expect", " by Pack and Go to " + SHARE_DIR + " (3 of 3 files written; folder"),
        delivered("t29_asm.SLDASM"),
        delivered("t29_plate.SLDPRT"),
        delivered("t29_pin.SLDPRT"),
        file_to_open("t29_asm.SLDASM"),
        ("expect", "Check: the delivered assembly opened read-only with 3 components, as the work assembly has, each from " + SHARE_DIR + "; none missing. It was closed again."),
        ("expect", "was opened again"),
        ("run", {"argv": [sys.executable, "-c", "import os, sys; sys.exit(0 if all(os.path.getsize(p) > 1000 for p in sys.argv[1:]) else 1)",
                          SHARE_DIR + "\\t29_asm.SLDASM", SHARE_DIR + "\\t29_plate.SLDPRT", SHARE_DIR + "\\t29_pin.SLDPRT"], "timeout_s": 30}),
        ("expect_error", False),
        ("sw_session", {"action": "deliver", "path": SHARE_DIR + "\\"}),
        ("expect_error", True),
        ("expect", "File exists: "),
        ("expect", "Pass overwrite true to replace the files this server delivered there before"),
        # deliver again with overwrite, as the result advises after a change: the files are as this server left them, so all are replaced
        ("sw_session", {"action": "deliver", "path": SHARE_DIR + "\\", "overwrite": True}),
        ("expect_error", False),
        ("expect", " by Pack and Go to " + SHARE_DIR + " (3 of 3 files written"),
        ("expect", "; none missing. It was closed again."),
        # a delivered file changed on the share since is the user's edit (review 2026-12-12, finding 3): overwrite does not replace it
        ("run", {"argv": [sys.executable, "-c", "import os, sys, time; t = time.time() + 5; os.utime(sys.argv[1], (t, t))", SHARE_DIR + "\\t29_pin.SLDPRT"], "timeout_s": 30}),
        ("expect_error", False),
        ("sw_session", {"action": "deliver", "path": SHARE_DIR + "\\", "overwrite": True}),
        ("expect_error", True),
        ("expect_re", r"(?i)" + re.escape(SHARE_DIR + "\\t29_pin.SLDPRT") + r" was changed after this server delivered it, so it is the user's edit now; deliver into another folder\. Nothing was copied\."),
        ("sw_session", {"action": "close", "name": ASM, "discard": True}),
        ("expect_error", False),

        # X6: an assembly that uses a file this server did not create
        ("run", {"argv": [sys.executable, "-c", "import shutil, sys; shutil.copyfile(sys.argv[1], sys.argv[2])", PIN, USER_PIN], "timeout_s": 30}),
        ("expect_error", False),
        ("sw_session", {"action": "new", "kind": "assembly"}),
        ("expect_error", False),
        ("sw_session", {"action": "save_as", "path": USER_ASM, "overwrite": True}),
        ("expect_error", False),
        ("sw_exec", {"code": fill(INSERT_USER), "members": HELPERS, "render": False, "timeout_s": 120}),
        ("expect_error", False),
        ("sw_session", {"action": "deliver", "path": USER_DIR + "\\"}),
        ("expect_error", True),
        ("expect", "REFUSED: t29_user_asm"),
        ("expect_re", r"(?i)uses a file this server did not create: .*t29_userpin\.sldprt"),
        ("expect", "Nothing was copied."),
        ("run", {"argv": [sys.executable, "-c", "import os, sys; sys.exit(1 if os.path.exists(sys.argv[1]) else 0)", USER_DIR], "timeout_s": 30}),
        ("expect_error", False),
        ("sw_session", {"action": "close", "name": USER_ASM, "discard": True}),
        ("expect_error", False),
        # clean up the share folder and the %TEMP% copy
        ("run", {"argv": [sys.executable, "-c", "import os, shutil, sys; shutil.rmtree(sys.argv[1], ignore_errors=True); os.path.exists(sys.argv[2]) and os.remove(sys.argv[2])",
                          SHARE_DIR, USER_PIN], "timeout_s": 60}),
        ("expect_error", False),
    ]
else:
    # No share: deliver refuses before anything is saved or written, and the assembly is closed as the share branch closes it.
    STEPS += [
        ("sw_session", {"action": "deliver", "path": OUT + "\\"}),
        ("expect_error", True),
        ("expect", "deliver" + host.NO_SHARE),
        ("sw_session", {"action": "close", "name": ASM, "discard": True}),
        ("expect_error", False),
    ]

# ---------------------------------------------------------------- clean up
STEPS += [
    ("sw_status", {}),
    ("expect_not", "t29_"),
    ("expect_not", "CommandInProgress was found ON"),
]
