"""Host facts for tests and probes (docs/DESIGN.md 4.14, V1, Z14): SWMCP_* variables, then sw-mcp.json beside sw-mcp.exe, then the
defaults (the same order src/HostConfig.cs uses). The defaults name no installation: PROJECTS is Documents\sw-mcp-projects under the
user's profile unless the variables or sw-mcp.json give project_root. Folders are made on Windows only, so importing a test on the Mac leaves nothing behind; check test files on the Mac with tests/lint_paths.py, never by
importing or running them.

    from host import EXE, WORK, PROJECTS, TEMP, WINDOWS, work, need, require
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
# The project folder's root, ending in \. Its default follows src/HostConfig.cs (Documents\sw-mcp-projects), except that a Documents
# folder redirected elsewhere is not followed here: set project_root when it is.
PROJECTS = _get("SWMCP_PROJECT_ROOT", "project_root", "").strip() or ntpath.join(PROFILE, "Documents", "sw-mcp-projects")
PROJECTS = PROJECTS if PROJECTS.endswith("\\") else PROJECTS + "\\"


def work(*parts):
    """A folder under work_dir, made on Windows only."""
    p = ntpath.join(WORK, *parts)
    if WINDOWS:
        os.makedirs(p, exist_ok=True)
    return p


def require(path, made_by):
    """A file an earlier test saves: on Windows, stop with a message naming that test when it is missing (not a traceback at
    import). On the Mac nothing is checked, so importing the test there still leaves nothing behind."""
    if WINDOWS and not os.path.exists(path):
        raise SystemExit("missing " + path + ": run " + made_by + " first, which saves it, then run this test again")
    return path


def need(var, what):
    """A file only some hosts have: its path from an environment variable, or None after printing SKIP."""
    p = os.environ.get(var, "")
    if p and os.path.exists(p):
        return p
    print("SKIP " + what + ": set " + var + " to its path on this host" + (" (" + p + " does not exist)" if p else ""))
    return None
