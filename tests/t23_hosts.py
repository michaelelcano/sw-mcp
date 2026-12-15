# t23 (docs/DESIGN.md V1, 4.14, Z14): host facts from SWMCP_* variables and sw-mcp.json. One server per case through drive.py's
# ("server", name, {"env": ...}); each case builds its own scratch plate from t01's script, and closes it with discard at the end.
# Cases:
#   3 SWMCP_WORK_DIR = %TEMP%\sw-mcp-t23-work (expanded by the server): sw_status names it, a plate is saved there, and sw_export
#     replaces a file there that it did not write (the work_dir rule), while server A (drive.py's first, default work_dir) refuses.
#   4 SWMCP_PROJECT_ROOT = a drive letter that does not exist: sw_status marks it missing, and deliver is refused because the folder
#     cannot be created, with nothing copied.
#   5 sw-mcp.exe config on copies of the exe in %TEMP% (no SOLIDWORKS call): an sw-mcp.json with an unknown key stops it, naming the
#     file; a valid one (project_root, %TEMP% in work_dir) is read and reported; a variable overrides the file.
#   6 the defaults (Z14), on another copy whose sw-mcp.json gives only the host: config names the default project folder
#     (Documents\sw-mcp-projects) and the vendor library folder inside the work folder, and the tool list says deliver creates the
#     project folder when it is missing.
# (Cases 1 and 2, a project root reached by two spellings, were removed with project aliases on 2026-12-14.) Needs drive.py's
# "server" and "run" steps, and the host loaded (t01's plate script sketches). Steps before the first ("server", ...) go to
# drive.py's server A, which has no SWMCP_* options.
# Files are written at import on Windows only (the junk files of case 3 and the exe copies of case 5, all under %TEMP%).
import ctypes
import json
import ntpath
import os
import runpy
import shutil
import time

import host

HERE = os.path.dirname(os.path.abspath(__file__))
PLATE = runpy.run_path(os.path.join(HERE, "t01_build_part.py"))["PLATE"]   # 120 x 80 x 6 mm plate


def free_letter():
    """A drive letter that does not exist on this machine."""
    used = ctypes.windll.kernel32.GetLogicalDrives() if host.WINDOWS else 0
    for c in "QRSTUVWXYZPONMLKJIHG":
        if not used & (1 << (ord(c) - ord("A"))):
            return c + ":\\"
    return None


FREE = free_letter() or "Q:\\"
TESTS_REL = r"projects\_sw-mcp-tests"
WORK_TESTS = host.work("tests")

T23_WORK = ntpath.join(host.TEMP, "sw-mcp-t23-work")
WORK_PART = ntpath.join(T23_WORK, "t23_work.SLDPRT")
STAMP = time.strftime("%Y%m%d-%H%M%S")
JUNK = ntpath.join(T23_WORK, "t23_junk_" + STAMP + ".step")            # written by this test, so only the work_dir rule lets
JUNK_MAIN = ntpath.join(T23_WORK, "t23_junk_main_" + STAMP + ".step")  # sw_export replace it

UNMAPPED_WORK = ntpath.join(WORK_TESTS, "t23_unmapped.SLDPRT")
UNMAPPED_DEST = FREE + TESTS_REL + r"\t23_unmapped.SLDPRT"

CFG_BAD = ntpath.join(host.TEMP, "sw-mcp-t23-cfg-bad")
CFG_OK = ntpath.join(host.TEMP, "sw-mcp-t23-cfg-ok")
CFG_DEFAULT = ntpath.join(host.TEMP, "sw-mcp-t23-cfg-default")
CLEAR = {k: None for k in ("SWMCP_HOST", "SWMCP_PROJECT_ROOT", "SWMCP_WORK_DIR", "SWMCP_VENDOR_ROOT")}

if host.WINDOWS:
    os.makedirs(T23_WORK, exist_ok=True)
    for f in os.listdir(T23_WORK):
        if f.startswith("t23_junk_") and f.endswith(".step"):
            os.remove(ntpath.join(T23_WORK, f))   # this test's own junk from earlier runs
    for p in (JUNK, JUNK_MAIN):
        with open(p, "w") as fh:
            fh.write("not a model; written by t23\n")
    src = ntpath.dirname(host.EXE)
    if os.path.isdir(src):
        for d, cfg in ((CFG_BAD, {"host": "t23-bad", "nope": 1}),
                       (CFG_OK, {"host": "t23-host", "project_root": FREE, "work_dir": r"%TEMP%\sw-mcp-t23-work"}),
                       (CFG_DEFAULT, {"host": "t23-default"})):
            os.makedirs(d, exist_ok=True)
            for f in os.listdir(src):
                fl = f.lower()
                if fl in ("sw-mcp.exe", "sw-mcp.exe.config") or (fl.startswith("solidworks.interop.") and fl.endswith(".dll")):
                    shutil.copy2(ntpath.join(src, f), ntpath.join(d, f))
            with open(ntpath.join(d, "sw-mcp.json"), "w", encoding="utf-8") as fh:
                json.dump(cfg, fh)


def build(path):
    """A new scratch plate saved at path."""
    return [
        ("sw_session", {"action": "new", "kind": "part"}),
        ("expect_error", False),
        ("sw_exec", {"code": PLATE}),
        ("expect_error", False),
        ("sw_session", {"action": "save_as", "path": path, "overwrite": True}),
        ("expect_error", False),
    ]


STEPS = [("sw_session", {"action": "close", "name": n, "discard": True}) for n in ("t23_work", "t23_unmapped")]

# ---------------------------------------------------------------- 3 work_dir
STEPS += [
    ("server", "work", {"env": {"SWMCP_WORK_DIR": r"%TEMP%\sw-mcp-t23-work"}}),
    ("sw_status", {}),
    ("expect", ", work " + T23_WORK + " (from "),
] + build(WORK_PART) + [
    ("sw_status", {}),
    ("capture", ("work_line", r"(t23_work[^\n]*created by this server[^\n]*)")),
    ("sw_export", {"path": JUNK, "overwrite": True}),
    ("expect_error", False),
    ("expect", "Exported " + JUNK + " ("),
    ("server", "A"),
    ("sw_export", {"path": JUNK_MAIN, "overwrite": True}),
    ("expect_error", True),
    ("expect", "File exists and was not written by this server: " + JUNK_MAIN + ". sw_export only replaces files it wrote itself or files in " + host.WORK + ". Nothing was written"),
    ("server", "work"),
    ("sw_session", {"action": "close", "name": "t23_work", "discard": True}),
    ("expect_error", False),
]

# ---------------------------------------------------------------- 4 a project root that cannot be created
STEPS += [
    ("server", "unmapped", {"env": {"SWMCP_PROJECT_ROOT": FREE}}),
    ("sw_status", {}),
    ("expect", "projects " + FREE + " (missing, created on first deliver)"),
] + build(UNMAPPED_WORK) + [
    ("sw_session", {"action": "deliver", "path": UNMAPPED_DEST}),
    ("expect_error", True),
    ("expect", "the project folder " + FREE + " (project_root) could not be created: "),
    ("expect", ". Nothing was copied."),
    ("sw_session", {"action": "list"}),
    ("expect", UNMAPPED_WORK),
    ("expect_not", UNMAPPED_DEST),
    ("sw_session", {"action": "close", "name": "t23_unmapped", "discard": True}),
    ("expect_error", False),
]

# ---------------------------------------------------------------- 5 sw-mcp.json
STEPS += [
    ("run", {"argv": [ntpath.join(CFG_BAD, "sw-mcp.exe"), "config"], "env": CLEAR}),
    ("expect_error", True),
    ("expect", "sw-mcp-t23-cfg-bad\\sw-mcp.json: unknown key 'nope' (known: host, project_root, work_dir, vendor_root, locked_flags, write_roots)"),
    ("run", {"argv": [ntpath.join(CFG_OK, "sw-mcp.exe"), "config"], "env": CLEAR}),
    ("expect_error", False),
    ("expect", "host t23-host, projects "),
    ("expect", ", work " + T23_WORK + " (from "),
    ("expect", "sw-mcp-t23-cfg-ok\\sw-mcp.json)"),
    ("run", {"argv": [ntpath.join(CFG_OK, "sw-mcp.exe"), "config"], "env": dict(CLEAR, SWMCP_HOST="t23-from-env")}),
    ("expect_error", False),
    ("expect", "host t23-from-env, projects "),
    ("expect", "sw-mcp.json and SWMCP_HOST)"),
]

# ---------------------------------------------------------------- 6 the defaults (Z14)
STEPS += [
    ("run", {"argv": [ntpath.join(CFG_DEFAULT, "sw-mcp.exe"), "config"], "env": CLEAR}),
    ("expect_error", False),
    ("expect", "host t23-default, projects "),
    ("expect", "sw-mcp-projects\\ (default"),
    ("expect", ", vendor parts " + ntpath.join(host.PROFILE, "sw-mcp-work", "vendor-library")),
    ("run", {"argv": [ntpath.join(CFG_DEFAULT, "sw-mcp.exe"), "tools"], "env": CLEAR}),
    ("expect_error", False),
    ("expect", "missing folders there are created, the project folder itself included"),
    ("expect_not", "engineering share"),
    ("server", "A"),
    ("sw_status", {}),
    ("expect_not", "t23_"),
]
