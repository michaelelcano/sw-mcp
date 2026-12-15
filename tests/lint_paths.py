"""Host-specific literals in code and tests (docs/DESIGN.md 4.14, V1, Z14), and test files that do not parse. Never imports a test.

    python3 tests/lint_paths.py        (on the Mac or on any Windows host; exit 1 when it finds a problem)

Flags a literal Windows user folder, a VM's shared host folder (C:\\Mac\\Home, \\\\psf\\), the arm64 Python folder and a literal E:\\ in src/,
lib/, shared/, addin/, build.ps1, install*.ps1, start-http.ps1, install.py, README.md, docs/*.md (but the private PLAN), docs/guide/*.md,
tests/*.py and tests/probes/*.py, and a client machine's path (/Volumes/) in src/ and lib/. tests/out/ is not read. No file is exempt but this one: the defaults in src/HostConfig.cs and tests/host.py
name no installation folder, and an installation's own values live in its sw-mcp.json. Python files are parsed with ast, not
imported, so checking them leaves no folders behind (importing a test on the Mac used to create folders named %TEMP%\\sw-mcp-guard).
"""
import ast
import glob
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# A literal Windows user folder (C:\Users\<name>\, also its 8.3 short form such as NAME~1), not a placeholder such as <user>,
# %USERPROFILE% or {user}; a VM's shared host folder; the arm64 Python folder; a literal E:\ share letter.
BAD = re.compile(r"\b[A-Z]:\\{1,2}Users\\{1,2}(?![<%{$]|Public\b|Default\b|USER\b)[^\\/\s\"']+|\b[A-Z0-9]{1,6}~\d\b|C:\\{1,2}Mac\\{1,2}Home|\\\\psf\\|Python312-arm64|\bE:\\", re.I)
CLIENT = re.compile(r"/Volumes/")             # a client machine's path, in the server's code only (src/, lib/)
CLIENT_IN = ("src/", "lib/")
ALLOW = {"tests/lint_paths.py", "docs/PLAN.md"}   # PLAN.md is private (tools/public_export.py)
PATS = ("src/*.cs", "lib/*.cs", "shared/*.cs", "addin/*.cs", "addin/*.ps1", "build.ps1", "install.py", "install*.ps1", "start-http.ps1",
        "README.md", "docs/*.md", "docs/guide/*.md", "tests/*.py", "tests/probes/*.py")


def main():
    bad = 0
    files = sorted(set(g for p in PATS for g in glob.glob(os.path.join(ROOT, p))))
    for f in files:
        rel = os.path.relpath(f, ROOT).replace(os.sep, "/")
        with open(f, encoding="utf-8-sig", errors="replace") as fh:
            text = fh.read()
        if rel.endswith(".py"):
            try:
                ast.parse(text, f)
            except SyntaxError as e:
                print("%s: does not parse: %s" % (rel, e))
                bad += 1
        if rel in ALLOW:
            continue
        client = rel.startswith(CLIENT_IN)
        for n, line in enumerate(text.splitlines(), 1):
            if BAD.search(line) or (client and CLIENT.search(line)):
                print("%s:%d: %s" % (rel, n, line.strip()[:140]))
                bad += 1
    print("%d file(s) checked, %d problem(s)" % (len(files), bad))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
