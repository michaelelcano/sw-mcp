"""Drive sw-mcp.exe over stdio MCP: run the steps in a steps file, print the results, save the images.

    python drive.py steps_file.py [out_dir]

A steps file defines STEPS, a list of tuples run in order:
  (tool_name, args_dict)          a tools/call on the current server
  ("expect", "text")              the previous result contains text; ("expect_not", "text"): it does not
  ("expect_re", r"regex")         the previous result matches the regex (re.search, multiline)
  ("expect_error", bool)          the previous result's isError flag
  ("expect_lines_at_most", n)     the previous result's text has at most n lines (images not counted)
  ("expect_images", n)            the previous result carried exactly n images
  ("stop_on_error", True)         stop at the first tool call that returns an error
  ("require", "text")             as expect, and the run stops here when it fails: for a result the later steps are unsafe without
                                  (t38: the close guard must have answered SOLIDWORKS' prompt before a document is really closed)
  ("when", "text", step)          run step (any step of this list's kinds) only when the previous result contains text; otherwise
                                  it is skipped and the previous result stays (t38: SOLIDWORKS opens a prompt inside a script
                                  in some runs and after it in others)
  ("capture", (var, regex))       store the regex's first group from the previous result; a later string argument containing {var}
                                  gets it, and so does the text of a later expect, expect_not or expect_re (for titles such as
                                  Part48 that a test cannot know ahead)
  ("server", name)                later steps go to the server called name; it starts now if it is not running. Tool steps before the
                                  first ("server", ...) go to "A".
  ("server", name, options)       options: as_user True (environment SWMCP_TRACK=read: that server writes no D5b snapshots, so what
                                  it changes reads as the user's work to the others, docs/DESIGN.md D5b and P24); env {VAR: value};
                                  restart True (stop it and start it again now); stop True (stop it; a later step that uses it starts
                                  it again). Options stay with the name. Different options for a running server fail the step unless
                                  restart is given.
  ("instructions", None)          the current server's initialize instructions become the previous result (for expect)
  ("tools", None)                 every tool's "name: description" from tools/list, blank-line separated, becomes the previous result
  ("mark", name)                  remember the time now
  ("sleep", s)                    wait s seconds (lets SOLIDWORKS repaint between stages of a recorded demo)
  ("target_within", (name, s))    report whether at most s seconds passed since the mark: a target, printed and not counted
  ("note", "text")                print text (what a probe wants the reader to look at)
  ("run", {"argv": [...], "env": {VAR: value or None}, "timeout_s": 60})
                                  run a program with no stdin (sw-mcp.exe config, t23): its stdout and stderr become the previous
                                  result and a non-zero exit code counts as isError; env adds variables to drive.py's own, None removes one
  ("ask", "text")                 print text for the user and wait for the user's answer at the keyboard; the answer is printed. "stop" (or
                                  n, no, q) ends the run. Stops at once when stdin is not a terminal: such probes need the user at the SOLIDWORKS machine.
  ("log", n)                      print the last n lines of the servers' log (%LOCALAPPDATA%\\sw-mcp\\server.log)
Two guards stop a run, exit code 3 (2026-12-12: a regression on a test build ran 15 files without the host, SOLIDWORKS reached its
commit limit, showed five low-memory warnings and froze, and was lost):
  - before every tool call, Windows' committed memory above SWMCP_COMMIT_STOP of the commit limit (default 0.85);
  - a sw_session load_host that fails, unless the next step is ("expect_error", True): the rest of the file would run without the
    host, out of process, and leave its scratch parts open.
SWMCP_EXE names sw-mcp.exe (tests/host.py's EXE: the variable, else <profile>\\sw-mcp\\sw-mcp.exe). Each server's stderr goes to
<out_dir>/<steps>-server-<name>.stderr.txt. Every server started is stopped at the end.
"""
import base64
import json
import os
import re
import runpy
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
try:
    from host import EXE, HOST  # noqa: E402  (FR8: SWMCP_EXE, else the default install folder; docs/DESIGN.md 4.14)
except ImportError:
    EXE = os.environ.get("SWMCP_EXE") or os.path.expandvars(r"%USERPROFILE%\sw-mcp\sw-mcp.exe")
    HOST = os.environ.get("SWMCP_HOST") or os.environ.get("COMPUTERNAME", "?")

LOG = os.path.join(os.environ.get("LOCALAPPDATA", ""), "sw-mcp", "server.log")
GUARD_EXIT = 3


def commit_use():
    """(committed bytes, commit limit) from GetPerformanceInfo, or None off Windows or on failure."""
    if os.name != "nt":
        return None
    try:
        import ctypes
        from ctypes import wintypes

        class PI(ctypes.Structure):
            _fields_ = [("cb", wintypes.DWORD), ("CommitTotal", ctypes.c_size_t), ("CommitLimit", ctypes.c_size_t),
                        ("CommitPeak", ctypes.c_size_t), ("PhysicalTotal", ctypes.c_size_t), ("PhysicalAvailable", ctypes.c_size_t),
                        ("SystemCache", ctypes.c_size_t), ("KernelTotal", ctypes.c_size_t), ("KernelPaged", ctypes.c_size_t),
                        ("KernelNonpaged", ctypes.c_size_t), ("PageSize", ctypes.c_size_t), ("HandleCount", wintypes.DWORD),
                        ("ProcessCount", wintypes.DWORD), ("ThreadCount", wintypes.DWORD)]
        pi = PI()
        pi.cb = ctypes.sizeof(PI)
        if not ctypes.windll.psapi.GetPerformanceInfo(ctypes.byref(pi), pi.cb):
            return None
        return pi.CommitTotal * pi.PageSize, pi.CommitLimit * pi.PageSize
    except Exception:
        return None


def commit_refusal():
    """The STOPPED text when committed memory is past SWMCP_COMMIT_STOP of the limit, else None."""
    try:
        limit_share = float(os.environ.get("SWMCP_COMMIT_STOP", "0.85"))
    except ValueError:
        limit_share = 0.85
    u = commit_use()
    if u is None or u[1] <= 0 or u[0] <= limit_share * u[1]:
        return None
    return ("STOPPED: Windows' committed memory is %.1f of %.1f GB (more than %d%%). Near the limit SOLIDWORKS shows low-memory warnings "
            "and can freeze (2026-12-12). Close the scratch parts or restart SOLIDWORKS before running more tests."
            % (u[0] / 2 ** 30, u[1] / 2 ** 30, round(limit_share * 100)))
STOP_WORDS = ("stop", "n", "no", "q", "quit")


def env_of(options):
    return {str(k): str(v) for k, v in (options.get("env") or {}).items()}


class Server:
    def __init__(self, name, options, out, tag):
        self.name = name
        self.as_user = bool(options.get("as_user"))
        self.env = env_of(options)
        e = dict(os.environ)
        e.pop("SWMCP_TRACK", None)  # a server tracks unless its options say it plays the user
        if self.as_user:
            e["SWMCP_TRACK"] = "read"
        e.update(self.env)
        self.err_path = os.path.join(out, "%s-server-%s.stderr.txt" % (tag, name))
        self.err = open(self.err_path, "wb")
        self.p = subprocess.Popen([EXE], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=self.err, env=e)
        self.n = 0
        init = self.rpc("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "drive", "version": "0"}})
        if "result" not in init:
            raise RuntimeError("server %s: initialize failed: %s" % (name, json.dumps(init.get("error"))))
        self.rpc("notifications/initialized", notify=True)
        self.info = init["result"].get("serverInfo")
        self.instructions = init["result"].get("instructions") or ""
        listed = self.rpc("tools/list")["result"]["tools"]
        self.tools = [t["name"] for t in listed]
        self.described = "\n\n".join("%s: %s" % (t["name"], t.get("description") or "") for t in listed)

    def same(self, options):
        return bool(options.get("as_user")) == self.as_user and env_of(options) == self.env

    def rpc(self, method, params=None, notify=False):
        msg = {"jsonrpc": "2.0", "method": method}
        if params is not None:
            msg["params"] = params
        if not notify:
            self.n += 1
            msg["id"] = self.n
        try:
            self.p.stdin.write((json.dumps(msg) + "\n").encode("utf-8"))
            self.p.stdin.flush()
        except OSError as x:
            raise RuntimeError("server %s closed (%s): %s" % (self.name, x, self.stderr()))
        if notify:
            return None
        line = self.p.stdout.readline()
        if not line:
            raise RuntimeError("server %s closed: %s" % (self.name, self.stderr()))
        return json.loads(line.decode("utf-8"))

    def stderr(self):
        try:
            self.err.flush()
            with open(self.err_path, "rb") as f:
                return f.read().decode("utf-8", "replace")[-4000:]
        except OSError:
            return ""

    def close(self):
        try:
            self.p.stdin.close()
            self.p.wait(timeout=30)  # sw-mcp gives a running call up to 5 s to finish, so CommandInProgress goes off
        except Exception:
            self.p.kill()
        finally:
            self.err.close()


def describe(options):
    parts = []
    if options.get("as_user"):
        parts.append("as the user (SWMCP_TRACK=read)")
    if options.get("env"):
        parts.append("env " + ", ".join("%s=%s" % kv for kv in sorted(env_of(options).items())))
    return (" " + "; ".join(parts)) if parts else ""


def main():
    try:
        sys.stdout.reconfigure(errors="replace", line_buffering=True)
    except Exception:
        pass
    steps = runpy.run_path(sys.argv[1])["STEPS"]
    out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(os.path.abspath(sys.argv[1])), "out")
    os.makedirs(out, exist_ok=True)
    tag = os.path.splitext(os.path.basename(sys.argv[1]))[0]
    print("drive: %s with %s on host %s" % (tag, EXE, HOST))
    if not os.path.exists(EXE):
        sys.exit("sw-mcp.exe not found at " + EXE + " (set SWMCP_EXE to its path)")

    servers, options, marks, vars_ = {}, {}, {}, {}
    state = {"current": "A"}
    last_text, last_body, last_images, last_err = "", "", 0, False
    fails, k, stop_on_error, guarded = 0, 0, False, False
    errors, unchecked, pending = 0, 0, False  # tool calls that returned isError; those no expect_error step looked at (P32)

    def start(name):
        o = options.setdefault(name, {})
        s = Server(name, o, out, tag)
        servers[name] = s
        print("\n--- server %s started%s: %s; tools: %s" % (name, describe(o), s.info, ", ".join(s.tools)))
        return s

    def stop(name):
        s = servers.pop(name, None)
        if s is not None:
            s.close()
            print("--- server %s stopped" % name)

    def fill(v):
        if isinstance(v, str):
            for key, val in vars_.items():
                v = v.replace("{" + key + "}", val)
            return v
        if isinstance(v, dict):
            return {kk: fill(vv) for kk, vv in v.items()}
        if isinstance(v, (list, tuple)):
            return type(v)(fill(x) for x in v)
        return v

    def check(ok, what):
        print("   [%s] %s" % ("PASS" if ok else "FAIL", what))
        return 0 if ok else 1

    try:
        for si, step in enumerate(steps):
            if step[0] == "when":
                hit = step[1] in last_text
                print("   when %r: %s" % (step[1], "yes" if hit else "no, skipped %s" % step[2][0]))
                if not hit:
                    continue
                step = step[2]
            name, arg = step[0], step[1]
            current = state["current"]
            if name == "capture":
                m = re.search(arg[1], last_text, re.M)
                print("   [%s] capture %s = %r" % ("PASS" if m else "FAIL", arg[0], m.group(1) if m else None))
                if m:
                    vars_[arg[0]] = m.group(1)
                fails += 0 if m else 1
                continue
            if name == "server":
                o = dict(step[2]) if len(step) > 2 and step[2] else {}
                want_stop, want_restart = o.pop("stop", False), o.pop("restart", False)
                if want_stop:
                    stop(arg)
                    continue
                running = servers.get(arg)
                if o:
                    if running is not None and not running.same(o) and not want_restart:
                        fails += check(False, "server %s is already running with other options than%s (pass restart: True)" % (arg, describe(o)))
                        continue
                    options[arg] = o
                state["current"] = arg
                if want_restart:
                    stop(arg)
                    running = None
                if running is None:
                    try:
                        start(arg)
                    except Exception as x:
                        fails += check(False, "server %s did not start: %s" % (arg, x))
                        break
                else:
                    print("\n--- now on server %s" % arg)
                continue
            if name == "note":
                print("\n### " + fill(arg))
                continue
            if name == "ask":
                print("\n>>> USER: " + fill(arg))
                if not sys.stdin.isatty():
                    print("STOPPED: this step needs the user at the SOLIDWORKS machine, and stdin is not a terminal.")
                    fails += 1
                    break
                try:
                    answer = input(">>> your answer (Enter = done or yes; stop = end the run): ")
                except EOFError:
                    answer = "stop"
                print("   answer: %r" % answer)
                if answer.strip().lower() in STOP_WORDS:
                    print("STOPPED by the user.")
                    break
                continue
            if name == "log":
                try:
                    with open(LOG, encoding="utf-8", errors="replace") as f:
                        tail = f.read().splitlines()[-int(arg):]
                    print("\n--- last %d lines of %s\n%s" % (int(arg), LOG, "\n".join(tail)))
                except OSError as x:
                    print("\n--- no log: %s" % x)
                continue
            if name == "run":
                a = fill(arg)
                env = dict(os.environ)
                for kk, vv in (a.get("env") or {}).items():
                    if vv is None:
                        env.pop(kk, None)
                    else:
                        env[kk] = str(vv)
                k += 1
                t0 = time.time()
                try:
                    r = subprocess.run(a["argv"], stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env,
                                       timeout=a.get("timeout_s", 60))
                    last_text, rc = (r.stdout + r.stderr).decode("utf-8", "replace"), r.returncode
                except (OSError, subprocess.TimeoutExpired) as x:
                    last_text, rc = "RUN FAILED " + repr(x), -1
                last_body, last_images, last_err = last_text, 0, rc != 0
                print("\n=== %d run %s  (%.1f s, exit %d)%s" % (k, " ".join(a["argv"]), time.time() - t0, rc, "  isError" if last_err else ""))
                print(last_text.rstrip())
                continue
            if name == "sleep":
                time.sleep(float(arg))
                continue
            if name == "mark":
                marks[arg] = time.time()
                print("   mark %s" % arg)
                continue
            if name == "target_within":
                dt = time.time() - marks.get(arg[0], time.time())
                print("   [%s] target: %s within %s s (%.1f s)" % ("MET" if dt <= arg[1] else "MISSED", arg[0], arg[1], dt))
                continue
            if name in ("instructions", "tools"):
                try:
                    s = servers.get(current) or start(current)
                except Exception as x:
                    fails += check(False, "server %s did not start: %s" % (current, x))
                    break
                last_text = last_body = s.instructions if name == "instructions" else s.described
                last_images, last_err = 0, False
                print("\n=== %s of server %s (%d characters)" % ("instructions" if name == "instructions" else "tool descriptions", current, len(last_text)))
                continue
            arg = fill(arg)
            if name == "expect":
                fails += check(arg in last_text, "expect %r" % arg)
                continue
            if name == "expect_not":
                fails += check(arg not in last_text, "expect_not %r" % arg)
                continue
            if name == "require":
                ok = arg in last_text
                fails += check(ok, "require %r" % arg)
                if not ok:
                    print("\nSTOPPED: step %d did not give what the later steps need (require)" % k)
                    break
                continue
            if name == "expect_re":
                fails += check(re.search(arg, last_text, re.M) is not None, "expect_re %r" % arg)
                continue
            if name == "expect_lines_at_most":
                lines = len(last_body.rstrip("\n").splitlines())
                fails += check(lines <= arg, "at most %d lines (%d)" % (arg, lines))
                continue
            if name == "expect_images":
                fails += check(last_images == arg, "%d image(s) (%d)" % (arg, last_images))
                continue
            if name == "stop_on_error":
                stop_on_error = bool(arg)
                continue
            if name == "expect_error":
                fails += check(last_err == arg, "expect isError=%s" % arg)
                pending = False
                continue

            why = commit_refusal()
            if why:
                print("\n" + why)
                fails, guarded = fails + 1, True
                break
            k += 1
            t0 = time.time()
            try:
                s = servers.get(current) or start(current)
                r = s.rpc("tools/call", {"name": name, "arguments": arg})
            except Exception as x:
                r = {"error": {"message": str(x)}}
                try:
                    stop(current)
                except Exception:
                    servers.pop(current, None)
            dt = time.time() - t0
            res = r.get("result") or {"content": [{"type": "text", "text": "RPC ERROR " + json.dumps(r.get("error"))}], "isError": True}
            last_err = bool(res.get("isError"))
            if pending:
                unchecked += 1
            pending = last_err
            errors += 1 if last_err else 0
            texts, bodies, last_images = [], [], 0
            for i, c in enumerate(res["content"]):
                if c["type"] == "text":
                    texts.append(c["text"])
                    bodies.append(c["text"])
                else:
                    data = base64.b64decode(c["data"])
                    f = os.path.join(out, "%s-%02d-%d.png" % (tag, k, i))
                    with open(f, "wb") as fh:
                        fh.write(data)
                    texts.append("[image %s, %d bytes]" % (f, len(data)))
                    last_images += 1
            last_text, last_body = "\n".join(texts), "\n".join(bodies)
            short = json.dumps(arg)
            on = "" if current == "A" else "[%s] " % current
            print("\n=== %d %s%s %s  (%.1f s)%s" % (k, on, name, short if len(short) < 160 else short[:157] + "...", dt, "  isError" if last_err else ""))
            print(last_text.rstrip())
            if stop_on_error and last_err:
                print("\nSTOPPED: step %d returned an error (stop_on_error)" % k)
                fails += 1
                break
            nxt = steps[si + 1] if si + 1 < len(steps) else None
            if (name == "sw_session" and isinstance(arg, dict) and arg.get("action") == "load_host" and last_err
                    and not (nxt and nxt[0] == "expect_error" and nxt[1] is True)):
                print("\nSTOPPED: step %d could not load the in-process host; the rest of this file would run without it and leave "
                      "its scratch parts open. A test build's host loads only when it is the registered one (register-host.ps1 -Dll)." % k)
                fails, guarded = fails + 1, True
                break
    finally:
        for n in list(servers):
            try:
                stop(n)
            except Exception as x:
                print("--- server %s did not stop cleanly: %s" % (n, x))
    if pending:
        unchecked += 1
    print("\n%d steps, %d failed expectations, %d tool errors (%d not checked by expect_error)" % (k, fails, errors, unchecked))
    sys.exit(GUARD_EXIT if guarded else (1 if fails else 0))


if __name__ == "__main__":
    main()
