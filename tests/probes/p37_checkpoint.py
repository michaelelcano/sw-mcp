# P37 (docs/DESIGN.md K1, M8, M17): how a checkpoint is best written and how exactly a restore gives the part back. Decides:
#  a. SaveAs3 with Silent | Copy (3) and Silent | Copy | AvoidRebuildOnSave (11) on a part with unsaved changes: the return value, and
#     whether the open document keeps its title, its path and its unsaved flag (K1 writes checkpoints this way; Checkpoint.cs CpTake
#     stops the edit when the path changes);
#  b. the time and size of that copy save against Save3 + File.Copy, on a 3-feature plate and on a server copy of the dock rear block
#     when this host has it (<work_dir>\dock2; the original is opened read-only and never saved);
#  c. whether File.Copy of the file of a part open in SOLIDWORKS works (M17 copies the saved file before sw_exec saves into it);
#  d. whether a copy saved with AvoidRebuildOnSave opens needing a rebuild, and with the same volume;
#  e. 20 copy saves in a row: the mean time and SOLIDWORKS' private memory (a leak would show here);
#  f. close, copy over, reopen (sw_session restore) keeps every feature id and name, every dimension value and every equation, and
#     what the server's own checkpoint and restore cost (the step times and the server log's "checkpoint N ... ms, bytes" lines).
# Scratch parts in <work_dir>\probes, closed at the end. Prints; expects only the restore's exactness (equations compared with the
# blanks around = normalised, PROBES P19) and that the server's own edits are not taken for the user's; the checkpoint and restore
# times are printed targets.
import ntpath
import os
import sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402

PLATE = ntpath.join(WORK, "p37_plate.SLDPRT")
# The dock rear block: SWMCP_DOCK_BLOCK (as P18 and P66), else the copy in this host's work_dir. Opened read-only and never saved.
DOCK = os.environ.get("SWMCP_DOCK_BLOCK") or ntpath.join(ntpath.dirname(WORK), "dock2", "dock2-v39-rear-block-sw.SLDPRT")
DOCK_COPY = ntpath.join(WORK, "p37_dock_copy.SLDPRT")

BUILD = r"""
Par.Set("pw", 100, note: "plate width"); Par.Set("pd", 50, note: "plate depth"); Par.Set("pt", 10, note: "plate thickness");
Par.Set("hd", 8, note: "hole diameter");
// Front Plane: sketch x = model X, sketch y = model Y; the plate runs x 0..100, y 0..10, z 0..50
SkSketch p = Sk.Begin("Front Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = p.CornerRect(0, 0, 100, 10);
p.Coincident(r.BL, p.Origin);
p.Length(r.Bottom, "pw", 100).Bind("pw");
p.Length(r.Left, "pt", 10).Bind("pt");
p.Close();
Ft.Extrude("Plate", "Plate sketch", Ft.Blind("pd"));
IFace2 top = Pick.FaceAt(50, 10, 25);
IEdge endEdge = Pick.EdgesBetween(top, Pick.Face(1, 0, 0), 1)[0], sideEdge = Pick.EdgesBetween(top, Pick.Face(0, 0, 1), 1)[0];
SkSketch h = Sk.Begin(top, "Hole sketch").For(Sk.Use.Cut);
double[] at = h.FromModel(70, 10, 25);
SkCircle c = h.Circle(at[0], at[1], 8);
h.Dia(c, "hd", 8).Bind("hd");
h.Dist(c.Center, h.Ref(endEdge), "hole_x", 30);
h.Dist(c.Center, h.Ref(sideEdge), "hole_z", 25);
h.Close();
Ft.Cut("Hole", "Hole sketch", Ft.ThroughAll());
"""

# a, b, c, d on the active part. Marks it as changed first, so the copy save runs on a part with unsaved changes.
COPY_SAVES = r"""
string p0 = doc.GetPathName(), t0 = doc.GetTitle();
string dir = Path.Combine(Path.GetDirectoryName(p0), "p37"); Directory.CreateDirectory(dir);
string stem = Path.GetFileNameWithoutExtension(p0);
doc.SetSaveFlag();
print("start: " + t0 + " | " + p0 + " | unsaved " + doc.GetSaveFlag() + " | file " + new FileInfo(p0).Length + " bytes");
foreach (int opt in new int[] { 3, 11, 3, 11 })
{
    string f = Path.Combine(dir, stem + "-opt" + opt + ".SLDPRT"); if (File.Exists(f)) File.Delete(f);
    System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
    int e = 0, wn = 0; bool ok = doc.Extension.SaveAs3(f, 0, opt, null, null, ref e, ref wn);
    long ms = w.ElapsedMilliseconds;
    print("a/b SaveAs3 options " + opt + ": returned " + ok + " (error " + e + ", warning " + wn + "), " + ms + " ms, " + (File.Exists(f) ? new FileInfo(f).Length.ToString() : "NO FILE") + " bytes; open part now "
        + doc.GetTitle() + " | " + doc.GetPathName() + " | unsaved " + doc.GetSaveFlag() + (doc.GetTitle() == t0 && doc.GetPathName() == p0 && doc.GetSaveFlag() ? " (title, path and unsaved flag kept)" : " CHANGED"));
}
{
    string f = Path.Combine(dir, stem + "-opencopy.SLDPRT");
    System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
    try { File.Copy(p0, f, true); print("c File.Copy of the open part's file: works, " + w.ElapsedMilliseconds + " ms, " + new FileInfo(f).Length + " bytes"); }
    catch (Exception x) { print("c File.Copy of the open part's file FAILS: " + x.GetType().Name + ": " + x.Message); }
}
{
    string f = Path.Combine(dir, stem + "-opt11.SLDPRT");
    IMassProperty2 m0 = doc.Extension.CreateMassProperty2() as IMassProperty2; m0.UseSystemUnits = true; double v0 = m0.Volume * 1e9;
    int e = 0, wn = 0; IModelDoc2 c = app.OpenDoc6(f, 1, 1 | 2, "", ref e, ref wn); // silent, read-only
    if (c == null) print("d opening the options-11 copy failed: error " + e + ", warning " + wn);
    else
    {
        IMassProperty2 m1 = c.Extension.CreateMassProperty2() as IMassProperty2; m1.UseSystemUnits = true; double v1 = m1.Volume * 1e9;
        print("d options-11 copy opened as " + c.GetTitle() + ": needs rebuild " + c.Extension.NeedsRebuild2 + ", unsaved " + c.GetSaveFlag() + ", volume " + Ctx.N(v1) + " mm3 (the open part: " + Ctx.N(v0) + ")");
        app.CloseDoc(c.GetTitle());
        int ae = 0; app.ActivateDoc3(t0, false, 0, ref ae);
    }
}
{
    System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
    int e = 0, wn = 0; bool ok = doc.Save3(1, ref e, ref wn); long s3 = w.ElapsedMilliseconds;
    string f = Path.Combine(dir, stem + "-saved.SLDPRT"); File.Copy(p0, f, true); long all = w.ElapsedMilliseconds;
    print("b Save3 + File.Copy: Save3 returned " + ok + " (error " + e + ") in " + s3 + " ms, with the copy " + all + " ms, " + new FileInfo(f).Length + " bytes; unsaved now " + doc.GetSaveFlag());
}
"""

# e: 20 copy saves in a row.
REPEAT = r"""
System.Diagnostics.Process sp = null;
foreach (System.Diagnostics.Process q in System.Diagnostics.Process.GetProcessesByName("SLDWORKS")) if (sp == null || q.MainWindowHandle != IntPtr.Zero) sp = q;
string dir = Path.Combine(Path.GetDirectoryName(doc.GetPathName()), "p37"); Directory.CreateDirectory(dir);
string f = Path.Combine(dir, Path.GetFileNameWithoutExtension(doc.GetPathName()) + "-repeat.SLDPRT");
doc.SetSaveFlag();
sp.Refresh(); long m0 = sp.PrivateMemorySize64; long total = 0, worst = 0;
for (int i = 1; i <= 20; i++)
{
    System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
    int e = 0, wn = 0; bool ok = doc.Extension.SaveAs3(f, 0, 11, null, null, ref e, ref wn);
    long ms = w.ElapsedMilliseconds; total += ms; worst = Math.Max(worst, ms);
    if (!ok) print("copy save " + i + " returned false (error " + e + ")");
    if (i % 5 == 0) { sp.Refresh(); print("e after " + i + " copy saves: private memory " + Ctx.N((sp.PrivateMemorySize64 - m0) / 1048576.0) + " MB above the start"); }
}
print("e 20 copy saves: mean " + (total / 20) + " ms, slowest " + worst + " ms; unsaved still " + doc.GetSaveFlag());
"""

# f: every feature's id and name, every dimension's value, every equation and its value.
STATE = r"""
StringBuilder p37ids = new StringBuilder(), p37dims = new StringBuilder(), p37eqs = new StringBuilder();
for (IFeature p37f = doc.FirstFeature() as IFeature; p37f != null; p37f = p37f.GetNextFeature() as IFeature)
{
    p37ids.Append(p37f.GetID() + ":" + p37f.Name + "; ");
    for (IDisplayDimension p37dd = p37f.GetFirstDisplayDimension() as IDisplayDimension; p37dd != null; p37dd = p37f.GetNextDisplayDimension(p37dd) as IDisplayDimension)
    {
        IDimension p37dm = p37dd.GetDimension2(0) as IDimension;
        if (p37dm != null) p37dims.Append(p37dm.FullName + " = " + p37dm.SystemValue.ToString("0.#########", CultureInfo.InvariantCulture) + "; ");
    }
}
IEquationMgr p37em = doc.GetEquationMgr() as IEquationMgr; StringBuilder p37raw = new StringBuilder();
for (int p37i = 0; p37em != null && p37i < p37em.GetCount(); p37i++)
{
    // After a reopen SOLIDWORKS writes a global variable as "pw"= 100mm (PROBES P19, P37): the blanks around the first = are not compared.
    string p37q = p37em.get_Equation(p37i) ?? ""; p37raw.Append(p37q + "; ");
    int p37k = p37q.IndexOf('='); if (p37k > 0) p37q = p37q.Substring(0, p37k).TrimEnd() + " = " + p37q.Substring(p37k + 1).TrimStart();
    p37eqs.Append(p37q + " -> " + p37em.get_Value(p37i).ToString("0.######", CultureInfo.InvariantCulture) + "; ");
}
print("IDS: " + (p37ids.Length == 0 ? "(none)" : p37ids.ToString().TrimEnd()));
print("DIMS: " + (p37dims.Length == 0 ? "(none)" : p37dims.ToString().TrimEnd()));
print("EQS: " + (p37eqs.Length == 0 ? "(none)" : p37eqs.ToString().TrimEnd()));
print("equation text as SOLIDWORKS writes it (not compared): " + (p37raw.Length == 0 ? "(none)" : p37raw.ToString().TrimEnd()));
"""

# Any change the part can take without knowing its parameters: suppress the last feature that is not a folder or sketch.
TOUCH = r"""
IFeature last = null;
for (IFeature f = doc.FirstFeature() as IFeature; f != null; f = f.GetNextFeature() as IFeature)
{
    string t = f.GetTypeName2();
    if (!t.EndsWith("Folder") && t != "ProfileFeature" && t != "OriginProfileFeature" && t != "RefPlane" && t != "MaterialFolder" && !t.Contains("Light") && t != "DetailCabinet") last = f;
}
if (last == null) Fail("no feature to suppress");
doc.ClearSelection2(true); last.Select2(false, 0);
doc.EditSuppress2(); doc.EditRebuild3();
print("suppressed " + last.Name);
"""


def exact(tag, part_name, change, cp_s, restore_s):
    """f on the active part: state, checkpoint, change, restore, state again. cp_s, restore_s: printed targets (seconds)."""
    return [
        ("sw_exec", {"code": STATE, "rebuild": False, "checkpoint": False, "render": False}),
        ("capture", (tag + "_ids", r"^IDS: (.*)$")),
        ("capture", (tag + "_dims", r"^DIMS: (.*)$")),
        ("capture", (tag + "_eqs", r"^EQS: (.*)$")),
        ("mark", tag + " checkpoint"),
        ("sw_session", {"action": "checkpoint", "label": "p37 " + tag}),
        ("target_within", (tag + " checkpoint", cp_s)),
        ("capture", (tag + "_cp", r"^Checkpoint (\d+) ")),
        ("log", 3),
        change,
        ("sw_session", {"action": "checkpoints"}),
        # No discard_user_changes: the server's own sw_parameters and sw_exec edits must not read as the user's (D5b writes its snapshot
        # after them; the 2026-12-11 run showed no "discarded on request"), so a refusal here is a K1/D5b regression.
        ("mark", tag + " restore"),
        ("sw_session", {"action": "restore", "name": "p37 " + tag}),
        ("target_within", (tag + " restore", restore_s)),
        ("expect_error", False),
        ("expect", "Restored checkpoint {%s_cp} (p37 %s) of %s" % (tag, tag, part_name)),
        ("expect", "It matches checkpoint {%s_cp}'s snapshot exactly" % tag),
        ("expect_not", "discarded on request"),
        ("log", 6),
        ("sw_exec", {"code": STATE, "rebuild": False, "checkpoint": False, "render": False}),
        ("expect", "IDS: {%s_ids}" % tag),
        ("expect", "DIMS: {%s_dims}" % tag),
        ("expect", "EQS: {%s_eqs}" % tag),
    ]


DOCK_STEPS = []
if os.path.exists(DOCK):
    DOCK_STEPS = [
        ("note", "b and f on a server copy of the dock rear block (the original is opened read-only and closed unchanged)"),
        ("sw_session", {"action": "close", "name": "p37_dock_copy", "discard": True}),
        # read_only on purpose: the work_dir copy is recorded as server-created (P18's save_as copy), so open would make it editable (P25)
        ("sw_session", {"action": "open", "path": DOCK, "read_only": True}),
        ("expect", "Opened read-only"),
        ("sw_session", {"action": "save_as", "path": DOCK_COPY, "copy": True, "overwrite": True}),
        ("expect_error", False),
        ("sw_session", {"action": "close", "name": "dock2-v39-rear-block-sw"}),
        ("expect_error", False),
        ("sw_session", {"action": "open", "path": DOCK_COPY}),
        ("expect_error", False),
        ("sw_exec", {"code": COPY_SAVES, "rebuild": False, "checkpoint": False, "render": False}),
        ("sw_exec", {"code": REPEAT, "rebuild": False, "checkpoint": False, "render": False}),
    ] + exact("dock", "p37_dock_copy", ("sw_exec", {"code": TOUCH, "render": False}), 5, 30) + [
        ("sw_session", {"action": "close", "name": "p37_dock_copy", "discard": True}),
    ]
else:
    print("P37: no dock rear block at " + DOCK + " on this host; b and f run on the plate only")

STEPS = [
    ("sw_session", {"action": "close", "name": "p37_plate", "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("note", "a to e on the plate (it has unsaved changes since the build)"),
    ("sw_exec", {"code": COPY_SAVES, "rebuild": False, "checkpoint": False, "render": False}),
    ("sw_exec", {"code": REPEAT, "rebuild": False, "checkpoint": False, "render": False}),
    ("note", "f on the plate: an automatic checkpoint (sw_parameters) and a manual one, then restore"),
] + exact("plate", "p37_plate", ("sw_parameters", {"action": "set", "name": "pw", "value": 130}), 2, 15) + [
    ("sw_session", {"action": "close", "name": "p37_plate", "discard": True}),
] + DOCK_STEPS + [
    RESTORE_STEP,
]
