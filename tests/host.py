"""Host facts for tests and probes (docs/DESIGN.md 4.14, V1, Z14): SWMCP_* variables, then sw-mcp.json beside sw-mcp.exe, then the
defaults (the same order src/HostConfig.cs uses). The defaults name no installation: SHARE and SHARE_MAC are "" unless the variables
or sw-mcp.json give them, and a test that needs the share skips those cases (need_share) and runs the rest. Folders are made on
Windows only, so importing a test on the Mac leaves nothing behind; check test files on the Mac with tests/lint_paths.py, never by
importing or running them.

    from host import EXE, WORK, SHARE, SHARE_MAC, HAS_SHARE, TEMP, WINDOWS, work, need, need_share, mac_note
"""
import json
import ntpath
import os

WINDOWS = os.name == "nt"
PROFILE = os.environ.get("USERPROFILE", r"C:\Users\USER")
TEMP = os.environ.get("TEMP", ntpath.join(PROFILE, "AppData", "Local", "Temp"))
EXE = os.environ.get("SWMCP_EXE") or ntpath.join(PROFILE, "sw-mcp", "sw-mcp.exe")
CONFIG = ntpath.join(ntpath.dirname(EXE), "sw-mcp.json")

_cfg = {}
if WINDOWS and os.path.exists(CONFIG):
    with open(CONFIG, encoding="utf-8") as _f:
        _cfg = json.load(_f)


def _get(env, key, default):
    v = os.environ.get(env)
    if v:
        return os.path.expandvars(v)
    v = _cfg.get(key)
    if isinstance(v, list):
        v = ";".join(str(x) for x in v)
    return os.path.expandvars(v) if v else default


HOST = _get("SWMCP_HOST", "host", os.environ.get("COMPUTERNAME", "?"))
WORK = _get("SWMCP_WORK_DIR", "work_dir", ntpath.join(PROFILE, "sw-mcp-work")).rstrip("\\")
SHARE = _get("SWMCP_SHARE_ROOT", "share_root", "").strip()          # the engineering share's root, ending in \; "" when none
SHARE = SHARE if SHARE == "" or SHARE.endswith("\\") else SHARE + "\\"
HAS_SHARE = SHARE != ""
SHARE_MAC = _get("SWMCP_SHARE_MAC", "share_on_mac", "").strip()      # its path on the client machine, ending in /; "" when none
SHARE_MAC = SHARE_MAC if SHARE_MAC == "" or SHARE_MAC.endswith("/") else SHARE_MAC + "/"
SHARE_ALIASES = [a.strip() for a in _get("SWMCP_SHARE_ALIASES", "share_aliases", "").split(";") if a.strip()]
# The refusal when an action needs the share and none is configured (src/HostConfig.cs NoShareRefusal), after its subject.
NO_SHARE = (" needs the engineering share, and none is configured (set share_root in sw-mcp.json beside sw-mcp.exe, or SWMCP_SHARE_ROOT,"
            " to its drive letter or UNC path), so nothing was written.")


def work(*parts):
    """A folder under work_dir, made on Windows only."""
    p = ntpath.join(WORK, *parts)
    if WINDOWS:
        os.makedirs(p, exist_ok=True)
    return p


def need_share(what):
    """True when the engineering share is configured; else prints SKIP for what and returns False."""
    if HAS_SHARE:
        return True
    print("SKIP " + what + ": no engineering share configured (share_root)")
    return False


def mac_note(rel):
    """What a result line appends for a file on the share at rel (forward slashes, after the root): " (on the Mac: <path>)", or ""
    when share_on_mac is not set (src/HostConfig.cs MacNote)."""
    return " (on the Mac: " + SHARE_MAC + rel + ")" if SHARE_MAC else ""


def share_with_mac():
    """The share root as refusals name it: "<root> (<mac> on the Mac)", or "<root>" when share_on_mac is not set
    (src/HostConfig.cs ShareWithMac)."""
    return SHARE + (" (" + SHARE_MAC + " on the Mac)" if SHARE_MAC else "")


def need(var, what):
    """A file only some hosts have: its path from an environment variable, or None after printing SKIP."""
    p = os.environ.get(var, "")
    if p and os.path.exists(p):
        return p
    print("SKIP " + what + ": set " + var + " to its path on this host" + (" (" + p + " does not exist)" if p else ""))
    return None
