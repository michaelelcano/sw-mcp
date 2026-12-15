# P35 (docs/DESIGN.md section 6, Phase 3; A9, R24, C11): keeping a sketch as drawn, and the tree calls Rough.Keep and Ft.RollTo,
# Ft.MoveAfter and Ft.Folder are built on, all called late bound in lib/FtEdit.cs, lib/Rough.cs and src/Exec.cs.
# Decides
#   - the swconst values the library falls back to when the interop lacks a name: swMoveRollbackBarTo_e (end 1, before feature 3),
#     swMoveLocation_e (after 3, to folder 5), swFeatureTreeFolderType_e (containing 2; 1 is EmptyBefore, an empty folder above the selection), swVisibilityState_e (hide 1), swNameType_e;
#   - IFeatureManager.IsNameUsed: which name type finds a feature name;
#   - renaming a sketch (IFeature.Name), hiding it (Select2 + IModelDoc2.BlankSketch, read back with IFeature.Visible);
#   - IFeatureManager.InsertFeatureTreeFolder2(containing) on a selected sketch: what it returns, its type name (FtrFolder?),
#     renaming it, IFeature.GetOwnerFeature of the sketch inside it, and how FirstFeature / GetNextFeature list a folder and its
#     contents (P35 2026-12-11: GetOwnerFeature names no folder; Ft.Folder reads placement from this walk; TreePos and RolledBack walk it too);
#   - IModelDocExtension.ReorderFeature(name, folder, to folder) and (name, target, after): return values and the order after;
#   - IFeatureManager.EditRollback(before feature, name) and (to end, ""), with IFeature.IsRolledBack read for every feature
#     between (Ft.RollTo, Ft.RollToEnd, Exec's rollback check after every script);
#   - that SkRough.Fingerprint (Track's key) does not change with the rename, the hide, the folder, a rebuild, or a save, close and
#     reopen: R24's "Unchanged since it was kept" depends on it;
#   - whether a later sketch on the same plane and a boss built from it leave the user's sketch alone (fingerprint equal, no children);
#   - whether IPartDoc.GetPartBox(true) still counts a hidden sketch that lies outside the body;
#   - Rough.Keep end to end on a second rough sketch, and its refusal of a sketch a feature uses ('L profile').
# Scratch part <work_dir>\probes\p35_part.SLDPRT (tests/host.py), new, never the user's; closed at the end discarding changes.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, MEMBERS, RECORD_STEP, RESTORE_STEP
from t18_rough import BUILD, HIS_SKETCH

PART = WORK + r"\p35_part.SLDPRT"

ENUMS = r'''
Type any = typeof(swDocumentTypes_e);
foreach (string n in new string[] { "swMoveRollbackBarTo_e", "swMoveLocation_e", "swFeatureTreeFolderType_e", "swVisibilityState_e", "swNameType_e" })
{
  Type t = any.Assembly.GetType("SolidWorks.Interop.swconst." + n);
  if (t == null) { print(n + ": not in this interop"); continue; }
  print(n + ": " + string.Join(", ", Enum.GetNames(t).Select(x => x + " " + Convert.ToInt32(Enum.Parse(t, x))).ToArray()));
}
'''

# Shared by the steps below: late-bound calls, the top-level walk, the fingerprint.
HELP = r'''
static object L(object o, string m, bool prop, params object[] args)
{
  try { return o.GetType().InvokeMember(m, prop ? System.Reflection.BindingFlags.GetProperty : System.Reflection.BindingFlags.InvokeMethod, null, o, args); }
  catch (Exception x) { return "threw " + (x.InnerException != null ? x.InnerException.Message : x.Message); }
}
static string Tree()
{
  List<string> l = new List<string>();
  for (IFeature f = doc.FirstFeature() as IFeature; f != null; f = f.GetNextFeature() as IFeature)
  {
    string t = f.GetTypeName2(); if (t.EndsWith("Light") || t == "DetailCabinet" || t == "HistoryFolder" || t == "SensorFolder" || t == "MaterialFolder" || t == "EnvFolder" || t == "InkMarkupFolder" || t == "OriginProfileFeature" || t == "CommentsFolder" || t == "FavoriteFolder" || t == "SelectionSetFolder" || t == "EqnFolder" || t == "RefPlane") continue;
    object rb = L(f, "IsRolledBack", false); IFeature own = L(f, "GetOwnerFeature", false) as IFeature;
    l.Add(f.Name + " [" + t + "]" + (rb is bool && (bool)rb ? " ROLLED BACK" : "") + (own != null ? " in '" + own.Name + "' [" + own.GetTypeName2() + "]" : ""));
  }
  return string.Join("; ", l.ToArray());
}
static string Fp(string sketch) { IFeature f = Feat(sketch); return f == null ? "(no " + sketch + ")" : SkRough.Fingerprint(doc, f); }
'''

KEEP_STEPS = r'''
IFeature f = Feat("{p35_rough}"); if (f == null) Fail("no sketch {p35_rough}");
string fp0 = Fp("{p35_rough}"); print("fingerprint as drawn " + fp0);
Type nt = typeof(swDocumentTypes_e).Assembly.GetType("SolidWorks.Interop.swconst.swNameType_e");
if (nt != null) foreach (string n in Enum.GetNames(nt)) { int v = Convert.ToInt32(Enum.Parse(nt, n)); print("IsNameUsed(" + n + " " + v + ", 'Bracket') = " + L(doc.FeatureManager, "IsNameUsed", false, v, "Bracket") + ", ('P35 rough') = " + L(doc.FeatureManager, "IsNameUsed", false, v, "P35 rough")); }

f.Name = "P35 rough"; print("renamed: " + f.Name + "; fingerprint " + Fp("P35 rough") + (Fp("P35 rough") == fp0 ? " (same)" : " (CHANGED)"));

print("Visible before hide: " + L(f, "Visible", true));
doc.ClearSelection2(true); print("Select2 " + f.Select2(false, 0)); print("BlankSketch: " + L(doc, "BlankSketch", false)); doc.ClearSelection2(true);
print("Visible after hide: " + L(f, "Visible", true) + "; fingerprint " + (Fp("P35 rough") == fp0 ? "same" : "CHANGED " + Fp("P35 rough")));

doc.ClearSelection2(true); f.Select2(false, 0);
object box = L(doc.FeatureManager, "InsertFeatureTreeFolder2", false, 2); doc.ClearSelection2(true);
IFeature folder = box as IFeature;
print("InsertFeatureTreeFolder2(2) returned " + (folder == null ? Convert.ToString(box) : "'" + folder.Name + "' [" + folder.GetTypeName2() + "]"));
if (folder != null) { folder.Name = "P35 folder"; print("folder renamed: " + folder.Name); }
IFeature own = L(f, "GetOwnerFeature", false) as IFeature;
print("GetOwnerFeature of the sketch: " + (own == null ? "null" : "'" + own.Name + "' [" + own.GetTypeName2() + "]") + "; fingerprint " + (Fp("P35 rough") == fp0 ? "same" : "CHANGED " + Fp("P35 rough")));
print("TREE " + Tree());
'''

# A second unused sketch at the end of the tree, then moved into the folder and after 'Bend fillet'.
REORDER = r'''
ISketch s = OpenOn("Front Plane"); doc.SketchManager.AddToDB = true; doc.SketchManager.AutoInference = false;
doc.SketchManager.CreateLine(0.07, 0, 0, 0.08, 0.01, 0); doc.SketchManager.AddToDB = false; doc.SketchManager.AutoInference = true;
IFeature g = CloseSk(); g.Name = "P35 second";
// the part box with a sketch outside the body, before and after hiding it (does a hidden sketch still count?)
double[] b0 = ((IPartDoc)doc).GetPartBox(true) as double[];
doc.ClearSelection2(true); g.Select2(false, 0); L(doc, "BlankSketch", false); doc.ClearSelection2(true);
double[] b1 = ((IPartDoc)doc).GetPartBox(true) as double[];
print("GetPartBox(true) max x with 'P35 second' shown " + (b0 == null ? "null" : Ctx.N(b0[3] * 1000)) + " mm, hidden " + (b1 == null ? "null" : Ctx.N(b1[3] * 1000)) + " mm (the body ends at 60)");
print("ReorderFeature(to folder 5) = " + L(doc.Extension, "ReorderFeature", false, "P35 second", "P35 folder", 5));
print("TREE " + Tree());
print("ReorderFeature(after 3, 'Bend fillet') = " + L(doc.Extension, "ReorderFeature", false, "P35 second", "Bend fillet", 3));
print("TREE " + Tree());
'''

ROLLBACK = r'''
print("EditRollback(3, 'End chamfer') = " + L(doc.FeatureManager, "EditRollback", false, 3, "End chamfer"));
print("TREE " + Tree());
print("EditRollback(1, '') = " + L(doc.FeatureManager, "EditRollback", false, 1, ""));
print("TREE " + Tree());
doc.EditRebuild3();
print("after a rebuild: fingerprint " + Fp("P35 rough"));
'''

# A later sketch on the same plane and a boss built from it: the user's sketch must not change.
LATER = r'''
SkSketch q = Sk.Begin("Front Plane", "P35 boss profile").For(Sk.Use.Boss);
SkRect b = q.CornerRect(45, 4, 55, 8);
q.Length(b.Bottom, "p35_w"); q.Length(b.Left, "p35_h"); q.DistH(q.Origin, b.BL, "p35_x"); q.DistV(q.Origin, b.BL, "p35_y");
q.Close();
Ft.Extrude("P35 boss", "P35 boss profile", Ft.Blind(5));
print("after a later sketch and a boss on the Front Plane: fingerprint " + Fp("P35 rough") + "; GetChildren of 'P35 rough' " + Convert.ToString(Feat("P35 rough").GetChildren() == null ? "null" : ((object[])Feat("P35 rough").GetChildren()).Length.ToString()));
'''

AFTER_REOPEN = r'''
IFeature f = Feat("P35 rough");
print("after save, close and reopen: fingerprint " + Fp("P35 rough") + "; Visible " + (f == null ? "?" : Convert.ToString(L(f, "Visible", true))));
print("TREE " + Tree());
'''

FOLDER_AFTER = r'''
print("ReorderFeature(after 3, 'P35 rough', which is in 'P35 folder') = " + L(doc.Extension, "ReorderFeature", false, "P35 second", "P35 rough", 3));
print("TREE " + Tree());
'''

STEPS = [
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("sw_exec", {"code": BUILD}),
    RECORD_STEP,
    ("sw_exec", {"code": ENUMS, "rebuild": False}),
    ("expect", "swFeatureTreeFolderType_e: swFeatureTreeFolder_EmptyBefore 1, swFeatureTreeFolder_Containing 2"),
    ("sw_exec", {"code": HIS_SKETCH}),
    ("capture", ("p35_rough", r"^ROUGH: (\S+) ")),
    ("sw_session", {"action": "save"}),

    ("note", "rename, hide, folder: the fingerprint must not change"),
    ("sw_exec", {"code": KEEP_STEPS, "members": MEMBERS + HELP}),
    ("capture", ("p35_fp", r"^fingerprint as drawn (\S+)")),
    ("expect", "IsNameUsed(swFeatureName 1, 'Bracket') = True, ('P35 rough') = False"),
    ("expect", " (same)"),
    ("expect", "Visible before hide: 2"),
    ("expect", "Visible after hide: 1; fingerprint same"),
    ("expect", "InsertFeatureTreeFolder2(2) returned 'Folder1' [FtrFolder]"),
    ("expect", "P35 folder [FtrFolder]; P35 rough [ProfileFeature]; Folder1___EndTag___ [FtrFolder]"),
    ("expect_not", "CHANGED"),
    ("note", "into a folder that already holds 'P35 rough': does 'P35 second' land above or below it? (P22's Ft.Folder failure)"),
    ("sw_exec", {"code": REORDER, "members": MEMBERS + HELP}),
    ("expect", "shown 80 mm, hidden 60 mm"),
    ("expect", "ReorderFeature(to folder 5) = True"),
    ("expect", "ReorderFeature(after 3, 'Bend fillet') = True"),
    ("note", "rollback bar: before 'End chamfer', then to the end"),
    ("sw_exec", {"code": ROLLBACK, "members": MEMBERS + HELP, "rebuild": False}),
    ("expect", "EditRollback(3, 'End chamfer') = True"),
    ("expect", "End chamfer [Chamfer] ROLLED BACK"),
    ("expect", "EditRollback(1, '') = True"),
    ("expect", "after a rebuild: fingerprint {p35_fp}"),
    ("note", "Exec's check: a script that leaves the bar up"),
    ("sw_exec", {"code": 'doc.FeatureManager.GetType().InvokeMember("EditRollback", System.Reflection.BindingFlags.InvokeMethod, null, '
                         'doc.FeatureManager, new object[] { 3, "End chamfer" });', "rebuild": False}),
    ("expect", "ROLLED TO THE END: the script left the rollback bar above 'End chamfer'"),
    ("sw_exec", {"code": "print(\"TREE \" + Tree());", "members": MEMBERS + HELP, "rebuild": False}),
    ("expect_not", "ROLLED BACK"),

    ("note", "a later sketch on the same plane and a boss from it: the fingerprint must not change"),
    ("sw_exec", {"code": LATER, "members": MEMBERS + HELP}),
    ("expect", "fingerprint {p35_fp}; GetChildren of 'P35 rough' null"),
    ("note", "save, close, reopen: the fingerprint, the hide and the folder with its sketch survive?"),
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "close", "name": PART}),
    ("sw_session", {"action": "open", "path": PART}),
    ("sw_exec", {"code": AFTER_REOPEN, "members": MEMBERS + HELP, "rebuild": False}),
    ("expect", "after save, close and reopen: fingerprint {p35_fp}; Visible 1"),
    ("expect", "P35 folder [FtrFolder]; P35 rough [ProfileFeature]; Folder1___EndTag___ [FtrFolder]"),
    ("note", "ReorderFeature after a folder member: inside the folder or after its end marker?"),
    ("sw_exec", {"code": FOLDER_AFTER, "members": MEMBERS + HELP}),
    ("expect_error", False),

    ("note", "Rough.Keep end to end on a second rough sketch, then on 'L profile' (used by Bracket: refused)"),
    ("sw_exec", {"code": HIS_SKETCH}),
    ("capture", ("p35_rough2", r"^ROUGH: (\S+) ")),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": 'Rough.Keep("{p35_rough2}", "rib");'}),
    ("expect", "Made folder 'Rough sketches' and filed 'Rough rib'."),
    ("expect", "renamed 'Rough rib', hidden, in folder 'Rough sketches'"),
    ("expect_not", "Sketches not fully defined (new): Rough rib"),
    ("sw_exec", {"code": "print(\"TREE \" + Tree());", "members": MEMBERS + HELP, "rebuild": False}),
    ("expect_re", r"Rough sketches \[FtrFolder\]; Rough rib \[ProfileFeature\]; Folder\d+___EndTag___\d* \[FtrFolder\]"),
    ("sw_check", {"action": "health"}),
    ("expect", "Unchanged since it was kept."),
    ("sw_exec", {"code": 'Rough.Keep("L profile", "outline");'}),
    ("expect_error", True),
    ("expect", "is used by 'Bracket'"),
    ("note", "after 4.9(b)'s reopen: the kept sketch is still in its folder"),
    ("sw_exec", {"code": "print(\"TREE \" + Tree());", "members": MEMBERS + HELP, "rebuild": False}),
    ("expect_re", r"Rough sketches \[FtrFolder\]; Rough rib \[ProfileFeature\]; Folder\d+___EndTag___\d* \[FtrFolder\]"),
    RESTORE_STEP,
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
]
