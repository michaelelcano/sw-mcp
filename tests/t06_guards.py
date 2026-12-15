# User-file guards, on scratch copies that stand in for a user's files (never on a real user file).
# Needs t01 to have saved sw-mcp-work\t01_plate.SLDPRT. Copies it to %TEMP%\sw-mcp-guard, which the server did not create.
import ntpath, os, shutil
import host  # paths from tests/host.py; files are copied on Windows only, so importing this on the Mac leaves nothing behind

SRC = ntpath.join(host.WORK, "t01_plate.SLDPRT")
DIR = ntpath.join(host.TEMP, "sw-mcp-guard")
RO = ntpath.join(DIR, "guard_ro.SLDPRT")      # opened read-only (default for files the server did not create)
RW = ntpath.join(DIR, "guard_rw.SLDPRT")      # opened for editing, to check the on-disk change report
JUNK_PRT = ntpath.join(DIR, "existing.SLDPRT")  # an existing file the server did not write
JUNK_STEP = ntpath.join(DIR, "existing.step")
host.require(SRC, "tests/t01_build_part.py")
if host.WINDOWS:
    os.makedirs(DIR, exist_ok=True)
    for p in (RO, RW):
        shutil.copyfile(SRC, p)
    for p in (JUNK_PRT, JUNK_STEP):
        with open(p, "w") as f:
            f.write("not a model; must stay unchanged\n")

SAVE_SELF = r"""
((IDimension)doc.Parameter("D1@Plate")).SetSystemValue3(mm(7), 1, null); doc.EditRebuild3();
int e = 0, w = 0; bool ok = doc.Save3(1, ref e, ref w); print("saved " + ok + " " + e + " " + w);
"""
CHANGE_THEN_FAIL = r"""
((IDimension)doc.Parameter("D1@Plate")).SetSystemValue3(mm(7), 1, null);
doc.EditRebuild3();
Fail("pretend the next step went wrong");
"""
STEPS = [
    ("sw_session", {"action": "open", "path": RO}),
    ("expect_error", False),
    ("expect", "read-only (this server did not create the file"),
    ("sw_exec", {"code": "print(\"must not run\");"}),
    ("expect_error", True),
    ("expect", "REFUSED"),
    ("expect_not", "must not run"),
    ("sw_set_dimensions", {"values": {"D1@Plate": 7}}),
    ("expect_error", True),
    ("expect", "REFUSED"),
    ("sw_session", {"action": "undo"}),
    ("expect_error", True),
    ("expect", "REFUSED"),
    ("sw_exec", {"code": "print(\"allowed\");", "user_file_ok": True}),
    ("expect_error", False),
    ("expect", "allowed"),
    # save_as never writes over an open document's file, nor over a file the server did not create
    ("sw_session", {"action": "save_as", "path": RO, "overwrite": True, "copy": True}),
    ("expect_error", True),
    ("expect", "never writes over an open document's file"),
    ("sw_session", {"action": "save_as", "path": JUNK_PRT, "overwrite": True, "copy": True}),
    ("expect_error", True),
    ("expect", "was not created by this server"),
    ("sw_export", {"path": JUNK_STEP, "overwrite": True}),
    ("expect_error", True),
    ("expect", "was not written by this server"),
    # a failed script on a user document is reported, not rolled back
    ("sw_exec", {"code": CHANGE_THEN_FAIL, "user_file_ok": True}),
    ("expect_error", True),
    ("expect", "NOT ROLLED BACK"),
    # discarding unsaved changes in a user document needs user_file_ok
    ("sw_session", {"action": "close", "name": "guard_ro", "discard": True}),
    ("expect_error", True),
    ("expect", "not created by this server"),
    ("sw_session", {"action": "close", "name": "guard_ro", "discard": True, "user_file_ok": True}),
    ("expect_error", False),
    # a script that saves a user file is reported
    ("sw_session", {"action": "open", "path": RW, "read_only": False}),
    ("expect_error", False),
    ("expect_not", "read-only"),
    ("sw_exec", {"code": SAVE_SELF, "user_file_ok": True}),
    ("expect_error", True),
    ("expect", "USER FILE ON DISK CHANGED"),
    ("sw_session", {"action": "close", "name": "guard_rw", "discard": True, "user_file_ok": True}),
    ("expect_error", False),
    ("sw_status", {}),
    ("expect_not", "CommandInProgress was found ON"),
]
