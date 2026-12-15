# t27 (docs/DESIGN.md, network access, 2026-12-12): sw-mcp.exe serve-http and the one-driver lock. The checks are in http_check.py,
# which starts its own serve-http on 127.0.0.1:18766 with a throwaway key; this steps file runs it through drive.py's "run" step and
# expects ALL PASS. Needs SOLIDWORKS running with the host loaded (the lock check runs a 12 s script on a new scratch part, closed
# with discard). Run on the SOLIDWORKS machine only.
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))

STEPS = [
    ("run", {"argv": [sys.executable, os.path.join(HERE, "http_check.py")], "timeout_s": 400}),
    ("expect", "ALL PASS"),
    ("expect_error", False),
]
