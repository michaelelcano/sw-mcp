# Repair-round guards: save prompts in sw_dialog, assemblies that reference a user's part with unsaved changes, and
# dimensions that live in a referenced user part. Uses a scratch copy of t01's plate in %TEMP%\sw-mcp-guard, which the
# server did not create and so stands in for a user's file (never a real user file). Needs t01 to have saved
# sw-mcp-work\t01_plate.SLDPRT. Run on a SOLIDWORKS session with no work of the user's open.
import ntpath, os, shutil
import host  # paths from tests/host.py; files are copied on Windows only, so importing this on the Mac leaves nothing behind

SRC = ntpath.join(host.WORK, "t01_plate.SLDPRT")
DIR = ntpath.join(host.TEMP, "sw-mcp-guard")
WORK = host.WORK
REF_STAMP = None
if host.WINDOWS:
    os.makedirs(DIR, exist_ok=True)
    DIR = os.path.realpath(DIR)  # long form of %TEMP% (C:\Users\<USER>~1\... when TEMP is a short path), as SOLIDWORKS reports open paths
REF = ntpath.join(DIR, "guard_ref.SLDPRT")
ASM = ntpath.join(WORK, "t07_asm.SLDASM")
ASM_COPY = ntpath.join(WORK, "t07_asm_copy.SLDASM")
host.require(SRC, "tests/t01_build_part.py")
if host.WINDOWS:
    shutil.copyfile(SRC, REF)
    for p in (ASM, ASM_COPY):
        if os.path.exists(p):
            os.remove(p)
    REF_STAMP = (os.path.getmtime(REF), os.path.getsize(REF))

ADD = r'''
IComponent2 c = ((IAssemblyDoc)doc).AddComponent5(@"%s", 0, "", false, "", 0, 0, 0)  /* 0 = swAddComponentConfigOptions_CurrentSelectedConfig; 1 needs a new configuration name and returns null without one */ as IComponent2;
if (c == null) Fail("AddComponent5 returned null");
print("component " + c.Name2);
''' % REF
CHANGE = r'''
((IDimension)doc.Parameter("D1@Plate")).SetSystemValue3(mm(7), 1, null); doc.EditRebuild3();
print("dirty " + doc.GetSaveFlag());
'''
STEPS = [
    # 1. A save prompt is not answered with Yes or Save unless the user asked.
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("doc", r"New part from [^:]+: (.+?) \(part")),
    ("expect_error", False),
    ("sw_exec", {"code": "int r = app.SendMsgToUser2(\"sw-mcp test: save changes to the scratch part?\", 3, 5);\nreturn \"answered \" + r;", "timeout_s": 6, "rebuild": False}),
    ("expect_error", True),
    ("expect", "save changes"),
    ("sw_dialog", {"action": "press", "button": "Yes"}),
    ("expect_error", True),
    ("expect", "REFUSED"),
    ("sw_dialog", {"action": "press", "button": "No"}),
    ("expect", "No dialogs remain"),
    ("expect", "answered"),
    ("sw_session", {"action": "close", "name": "{doc}", "discard": True}),
    ("expect_error", False),
    # 2. An assembly of a user's part: dimensions inside the part are refused, saves are refused while the part has unsaved changes.
    ("sw_session", {"action": "open", "path": REF, "read_only": False}),
    ("expect_error", False),
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("expect_error", False),
    ("sw_exec", {"code": ADD}),
    ("expect_error", False),
    ("expect", "component guard_ref-1"),
    ("sw_session", {"action": "save_as", "path": ASM}),
    ("expect_error", False),
    ("expect_not", "USER FILE ON DISK CHANGED"),
    # The forms SOLIDWORKS resolves in an assembly (probe 2026-12-11): component instance, or the part document.
    # "D1@Plate@guard_ref-1@t07_asm" resolves to nothing (it needs ".Assembly" on the end).
    ("sw_set_dimensions", {"values": {"D1@Plate@guard_ref-1": 8}}),
    ("expect_error", True),
    ("expect", "REFUSED"),
    ("expect", "belongs to"),
    ("sw_set_dimensions", {"values": {"D1@Plate@guard_ref.Part": 8}}),
    ("expect_error", True),
    ("expect", "REFUSED"),
    ("expect", "belongs to"),
    ("sw_session", {"action": "activate", "name": "guard_ref.SLDPRT"}),
    ("expect_error", False),
    ("sw_exec", {"code": CHANGE, "user_file_ok": True}),
    ("expect", "dirty True"),
    ("sw_session", {"action": "activate", "name": "t07_asm.SLDASM"}),
    ("expect_error", False),
    ("sw_session", {"action": "save"}),
    ("expect_error", True),
    ("expect", "REFUSED"),
    ("expect", "guard_ref"),
    ("sw_session", {"action": "save_as", "path": ASM_COPY, "copy": True}),
    ("expect_error", True),
    ("expect", "REFUSED"),
    # 3. Clean up: assembly first (it holds the part), then the user's part without saving it.
    ("sw_session", {"action": "close", "name": "t07_asm.SLDASM", "discard": True}),
    ("expect_error", False),
    ("sw_session", {"action": "close", "name": "guard_ref.SLDPRT", "discard": True, "user_file_ok": True}),
    ("expect_error", False),
    ("sw_status", {}),
    ("expect_not", "CommandInProgress was found ON"),
]
# After the run, check by hand that guard_ref.SLDPRT is unchanged on disk: REF_STAMP holds its (mtime, size) before the run.
