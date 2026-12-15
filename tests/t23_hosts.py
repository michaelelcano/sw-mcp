# t23 (docs/DESIGN.md V1, 4.14, Z14): host facts from SWMCP_* variables and sw-mcp.json. One server per case through drive.py's
# ("server", name, {"env": ...}); each case builds its own scratch plate from t01's script, and closes it with discard at the end.
# Cases:
#   1 SWMCP_SHARE_ALIASES = the share's UNC path: a part delivered to <share>projects\_sw-mcp-tests\ and opened again by its UNC
#     path opens for editing as server-created, and saves. Needs the share configured (share_root).
#   2 SWMCP_SHARE_ROOT = that UNC path: deliver to it succeeds and names the file's path on the Mac (when share_on_mac is set).
#   3 SWMCP_WORK_DIR = %TEMP%\sw-mcp-t23-work (expanded by the server): sw_status names it, a plate is saved there, and sw_export
#     replaces a file there that it did not write (the work_dir rule), while server A (drive.py's first, default work_dir) refuses.
#   4 SWMCP_SHARE_ROOT = a drive letter that is not mapped: sw_status says NOT REACHABLE, and deliver is refused naming both causes,
#     with nothing copied.
#   5 sw-mcp.exe config on copies of the exe in %TEMP% (no SOLIDWORKS call): an sw-mcp.json with an unknown key stops it, naming the
#     file; a valid one (share_root, share_aliases as a JSON array, %TEMP% in work_dir) is read and reported; a variable overrides
#     the file.
#   6 no share (Z14), on another copy whose sw-mcp.json gives no share_root: config says "share: none configured" and leaves the
#     aliases out, the vendor library folder defaults into the work folder, the tool list says deliver is refused, and one
#     sw-mcp.exe call of sw_session deliver is refused naming share_root, with nothing written.
# The UNC path is SWMCP_SHARE_UNC, else the path Windows maps the share's drive letter to (WNetGetConnectionW); without one, cases 1
# and 2 are skipped with SKIP. Needs drive.py's "server" and "run" steps, and the host loaded (t01's plate script sketches). Steps
# before the first ("server", ...) go to drive.py's server A, which has no SWMCP_* options.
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


def unc_of(root):
    """The UNC path Windows maps a drive-letter share root to, or None."""
    if not host.WINDOWS or len(root) < 2 or root[1] != ":":
        return None
    buf = ctypes.create_unicode_buffer(1024)
    n = ctypes.c_ulong(len(buf))
    rc = ctypes.windll.mpr.WNetGetConnectionW(root[:2], buf, ctypes.byref(n))
    return buf.value if rc == 0 and buf.value else None


def free_letter():
    """A drive letter nothing is mapped to."""
    used = ctypes.windll.kernel32.GetLogicalDrives() if host.WINDOWS else 0
    for c in "QRSTUVWXYZPONMLKJIHG":
        if not used & (1 << (ord(c) - ord("A"))):
            return c + ":\\"
    return None


UNC = (os.environ.get("SWMCP_SHARE_UNC") or (unc_of(host.SHARE) if host.HAS_SHARE else None) or "").rstrip("\\") or None
FREE = free_letter() or "Q:\\"
TESTS_REL = r"projects\_sw-mcp-tests"
WORK_TESTS = host.work("tests")

ALIAS_WORK = ntpath.join(WORK_TESTS, "t23_alias.SLDPRT")
ALIAS_DELIVERED = host.SHARE + TESTS_REL + r"\t23_alias.SLDPRT"
ALIAS_BY_UNC = (UNC + "\\" + TESTS_REL + r"\t23_alias.SLDPRT") if UNC else None
UNC_WORK = ntpath.join(WORK_TESTS, "t23_unc.SLDPRT")
UNC_DELIVERED = (UNC + "\\" + TESTS_REL + r"\t23_unc.SLDPRT") if UNC else None
UNC_MAC_NOTE = host.mac_note("projects/_sw-mcp-tests/t23_unc.SLDPRT")

T23_WORK = ntpath.join(host.TEMP, "sw-mcp-t23-work")
WORK_PART = ntpath.join(T23_WORK, "t23_work.SLDPRT")
STAMP = time.strftime("%Y%m%d-%H%M%S")
JUNK = ntpath.join(T23_WORK, "t23_junk_" + STAMP + ".step")            # written by this test, so only the work_dir rule lets
JUNK_MAIN = ntpath.join(T23_WORK, "t23_junk_main_" + STAMP + ".step")  # sw_export replace it

UNMAPPED_WORK = ntpath.join(WORK_TESTS, "t23_unmapped.SLDPRT")
UNMAPPED_DEST = FREE + TESTS_REL + r"\t23_unmapped.SLDPRT"

CFG_BAD = ntpath.join(host.TEMP, "sw-mcp-t23-cfg-bad")
CFG_OK = ntpath.join(host.TEMP, "sw-mcp-t23-cfg-ok")
CFG_NONE = ntpath.join(host.TEMP, "sw-mcp-t23-cfg-none")
ALIAS_IN_JSON = r"\\t23-nowhere\engineering"
MAC_IN_JSON = "/t23-nowhere/engineering/"
CLEAR = {k: None for k in ("SWMCP_HOST", "SWMCP_SHARE_ROOT", "SWMCP_SHARE_ALIASES", "SWMCP_SHARE_MAC", "SWMCP_WORK_DIR", "SWMCP_VENDOR_ROOT")}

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
                       (CFG_OK, {"host": "t23-host", "share_root": FREE, "work_dir": r"%TEMP%\sw-mcp-t23-work", "share_aliases": [ALIAS_IN_JSON]}),
                       (CFG_NONE, {"host": "t23-none", "share_on_mac": MAC_IN_JSON, "share_aliases": [ALIAS_IN_JSON]})):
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


STEPS = [("sw_session", {"action": "close", "name": n, "discard": True}) for n in ("t23_alias", "t23_unc", "t23_work", "t23_unmapped")]

# ---------------------------------------------------------------- 1 share alias
if UNC and host.need_share("t23 case 1 (a share alias)"):
    STEPS += [
        ("server", "alias", {"env": {"SWMCP_SHARE_ALIASES": UNC}}),
        ("sw_status", {}),
        ("expect", "share " + host.SHARE),
        ("expect", "(also " + UNC + "\\)"),
    ] + build(ALIAS_WORK) + [
        ("sw_session", {"action": "deliver", "path": ALIAS_DELIVERED, "overwrite": True}),
        ("expect_error", False),
        ("expect", "File to open: " + ALIAS_DELIVERED + " ("),
        ("sw_session", {"action": "close", "name": "t23_alias", "discard": True}),
        ("expect_error", False),
        ("sw_session", {"action": "open", "path": ALIAS_BY_UNC}),
        ("expect_error", False),
        ("expect", "Opened"),
        ("expect_not", "read-only"),
        ("sw_status", {}),
        ("capture", ("alias_line", r"(t23_alias[^\n]*created by this server[^\n]*)")),
        ("sw_session", {"action": "save"}),
        ("expect_error", False),
        ("expect_not", "was not created by this server"),
        ("sw_session", {"action": "close", "name": "t23_alias", "discard": True}),
        ("expect_error", False),
    ]

# ---------------------------------------------------------------- 2 UNC share root
if UNC:
    STEPS += [
        ("server", "unc", {"env": {"SWMCP_SHARE_ROOT": UNC}}),
        ("sw_status", {}),
        ("expect", "share " + UNC + "\\, work "),
    ] + build(UNC_WORK) + [
        ("sw_session", {"action": "deliver", "path": UNC_DELIVERED, "overwrite": True}),
        ("expect_error", False),
        ("expect", "File to open: " + UNC_DELIVERED + UNC_MAC_NOTE + "."),
        ("expect_not", "READ-ONLY"),
        ("sw_session", {"action": "close", "name": "t23_unc", "discard": True}),
        ("expect_error", False),
    ]
else:
    print("SKIP t23 cases 1 and 2: no UNC path for " + (host.SHARE or "the share") + "; set SWMCP_SHARE_UNC to it")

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

# ---------------------------------------------------------------- 4 share root not mapped
STEPS += [
    ("server", "unmapped", {"env": {"SWMCP_SHARE_ROOT": FREE}}),
    ("sw_status", {}),
    ("expect", "share " + FREE + " (NOT REACHABLE from this process)"),
] + build(UNMAPPED_WORK) + [
    ("sw_session", {"action": "deliver", "path": UNMAPPED_DEST}),
    ("expect_error", True),
    ("expect", "the engineering share " + FREE + " is not reachable from this server: it is not mapped for this Windows user, or the server runs elevated and the drive was mapped without elevation. Nothing was copied."),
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
    ("expect", "sw-mcp-t23-cfg-bad\\sw-mcp.json: unknown key 'nope' (known: host, share_root, share_aliases, share_on_mac, work_dir, vendor_root)"),
    ("run", {"argv": [ntpath.join(CFG_OK, "sw-mcp.exe"), "config"], "env": CLEAR}),
    ("expect_error", False),
    ("expect", "host t23-host, share "),
    ("expect", "(also " + ALIAS_IN_JSON + "\\)"),
    ("expect", ", work " + T23_WORK + " (from "),
    ("expect", "sw-mcp-t23-cfg-ok\\sw-mcp.json)"),
    ("run", {"argv": [ntpath.join(CFG_OK, "sw-mcp.exe"), "config"], "env": dict(CLEAR, SWMCP_HOST="t23-from-env")}),
    ("expect_error", False),
    ("expect", "host t23-from-env, share "),
    ("expect", "sw-mcp.json and SWMCP_HOST)"),
]

# ---------------------------------------------------------------- 6 no share (Z14)
STEPS += [
    ("run", {"argv": [ntpath.join(CFG_NONE, "sw-mcp.exe"), "config"], "env": CLEAR}),
    ("expect_error", False),
    ("expect", "host t23-none, share: none configured (share_aliases ignored without share_root), work "),
    ("expect", ", vendor parts " + ntpath.join(host.PROFILE, "sw-mcp-work", "vendor-library")),
    ("expect_not", "t23-nowhere"),
    ("run", {"argv": [ntpath.join(CFG_NONE, "sw-mcp.exe"), "tools"], "env": CLEAR}),
    ("expect_error", False),
    ("expect", "deliver (refused until an engineering share is configured: share_root in sw-mcp.json beside sw-mcp.exe, or SWMCP_SHARE_ROOT; then: "),
    ("expect", " in the work folder (no engineering share is configured, so nowhere else)"),
    ("expect_not", MAC_IN_JSON),
    ("run", {"argv": [ntpath.join(CFG_NONE, "sw-mcp.exe"), "call", "sw_session", json.dumps({"action": "deliver", "path": UNMAPPED_DEST})], "env": CLEAR, "timeout_s": 120}),
    ("expect_error", True),
    ("expect", "deliver" + host.NO_SHARE),
    ("server", "A"),
    ("sw_status", {}),
    ("expect_not", "t23_"),
]
