"""serve-http checks for t27 (src/Http.cs, src/Driver.cs). drive.py's "run" step starts it on the SOLIDWORKS machine; never run it elsewhere.

Starts sw-mcp.exe serve-http on 127.0.0.1:18766 with a throwaway key (SWMCP_HTTP_KEY, so the real http.key is not read), checks
the transport, then the driver lock and the restart after a new build. Prints one PASS or FAIL line per check, then ALL PASS (exit
0) or the number of failures (exit 1). Uses a new scratch part (closed with discard) for the lock check only; no user file is
opened. Copies of the installed sw-mcp.exe and its DLLs go to %TEMP%\\sw-mcp-t27 for the restart check and are deleted after.
"""
import glob
import http.client
import json
import ntpath
import os
import secrets
import shutil
import socket
import subprocess
import sys
import threading
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import host  # noqa: E402

PORT, PORT2 = 18766, 18767
KEY = secrets.token_urlsafe(36)
FAILS = []


def check(name, ok, detail=""):
    print(("PASS " if ok else "FAIL ") + name + ("" if ok else ": " + str(detail)[:600]))
    sys.stdout.flush()
    if not ok:
        FAILS.append(name)


def start(exe, key, port):
    env = dict(os.environ)
    env["SWMCP_HTTP_KEY"] = key
    return subprocess.Popen([exe, "serve-http", "--port", str(port), "--bind", "127.0.0.1"], env=env,
                            stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.PIPE)


def listening(port, seconds=30):
    end = time.time() + seconds
    while time.time() < end:
        try:
            socket.create_connection(("127.0.0.1", port), 1).close()
            return True
        except OSError:
            time.sleep(0.3)
    return False


def req(method, path="/mcp", body=None, key=KEY, headers=None, timeout=120, chunked=False, port=PORT):
    c = http.client.HTTPConnection("127.0.0.1", port, timeout=timeout)
    h = {"Content-Type": "application/json", "Accept": "application/json"}
    if key:
        h["Authorization"] = "Bearer " + key
    h.update(headers or {})
    data = None if body is None else (body if isinstance(body, bytes) else json.dumps(body).encode("utf-8"))
    if chunked and data is not None:
        c.request(method, path, body=iter([data[:7], data[7:]]), headers=h)   # no length: http.client sends it chunked
    else:
        c.request(method, path, body=data, headers=h)
    r = c.getresponse()
    b = r.read().decode("utf-8", "replace")
    hd = {k.lower(): v for k, v in r.getheaders()}
    c.close()
    return r.status, hd, b


def rpc(method, params=None, rid=1, accept="application/json", port=PORT):
    m = {"jsonrpc": "2.0", "id": rid, "method": method}
    if params is not None:
        m["params"] = params
    return req("POST", body=m, headers={"Accept": accept}, port=port)


def sse_messages(text):
    out = []
    for block in text.split("\n\n"):
        data = [ln[5:].strip() for ln in block.split("\n") if ln.startswith("data:")]
        if data:
            out.append(json.loads("\n".join(data)))
    return out


def tool_text(body):
    r = json.loads(body)
    res = r.get("result") or {}
    return "\n".join(c.get("text", "") for c in res.get("content", []) if c.get("type") == "text"), res.get("isError")


def call(name, args, port=PORT):
    s, _, b = rpc("tools/call", {"name": name, "arguments": args}, port=port)
    if s != 200:
        return "HTTP %d %s" % (s, b), True
    return tool_text(b)


def cli(name, args=None):
    argv = [host.EXE, "call", name] + ([json.dumps(args)] if args else [])
    r = subprocess.run(argv, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=120)
    return r.stdout.decode("utf-8", "replace") + r.stderr.decode("utf-8", "replace")


def transport():
    s, h, _ = req("POST", body={"jsonrpc": "2.0", "id": 1, "method": "ping"}, key=None)
    check("no key is 401 with WWW-Authenticate", s == 401 and "www-authenticate" in h, (s, h))
    s, _, _ = req("POST", body={"jsonrpc": "2.0", "id": 1, "method": "ping"}, key=KEY[:-1] + ("x" if KEY[-1] != "x" else "y"))
    check("a wrong key is 401", s == 401, s)
    s, _, _ = req("POST", body={"jsonrpc": "2.0", "id": 1, "method": "ping"}, headers={"Origin": "http://evil.example"})
    check("an Origin header is 403", s == 403, s)
    s, h, _ = req("GET")
    check("GET is 405 with Allow", s == 405 and "allow" in h, (s, h))
    s, _, _ = req("POST", path="/other", body={"jsonrpc": "2.0", "id": 1, "method": "ping"})
    check("another path is 404", s == 404, s)
    s, h, b = rpc("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "t27", "version": "1"}})
    ok = s == 200 and h.get("content-type", "").startswith("application/json")
    r = json.loads(b) if ok else {}
    check("initialize answers as JSON with serverInfo sw-mcp",
          ok and r.get("result", {}).get("serverInfo", {}).get("name") == "sw-mcp", (s, b[:300]))
    check("initialize issues no session id (stateless)", "mcp-session-id" not in h, h)
    s, _, b = req("POST", body={"jsonrpc": "2.0", "method": "notifications/initialized"})
    check("a notification is 202 with no body", s == 202 and b == "", (s, b))
    s, _, b = rpc("tools/list", {}, rid=2)
    names = [t["name"] for t in json.loads(b)["result"]["tools"]] if s == 200 else []
    check("tools/list lists sw_exec and sw_status", "sw_exec" in names and "sw_status" in names, names)
    s, _, b = req("POST", body={"jsonrpc": "2.0", "id": 3, "method": "tools/list"}, chunked=True)
    check("a chunked request body is read", s == 200 and '"sw_exec"' in b, (s, b[:200]))
    s, _, b = req("POST", body=[{"jsonrpc": "2.0", "id": 4, "method": "ping"}, {"jsonrpc": "2.0", "method": "notifications/x"}])
    arr = json.loads(b) if s == 200 else None
    check("a batch gets an array with one reply per request", isinstance(arr, list) and len(arr) == 1 and arr[0].get("id") == 4, (s, b))
    s, _, b = req("POST", body=b"{not json")
    check("bad JSON is 400 with -32700", s == 400 and "-32700" in b, (s, b))
    text, err = call("sw_guide", {})
    check("tools/call sw_guide answers as JSON", not err and len(text) > 20, text[:300])
    s, h, b = rpc("tools/call", {"name": "sw_status", "arguments": {}}, rid=5, accept="application/json, text/event-stream")
    msgs = sse_messages(b) if s == 200 else []
    check("tools/call with an event-stream Accept answers as an event stream",
          h.get("content-type", "").startswith("text/event-stream") and len(msgs) == 1 and msgs[0].get("id") == 5, (s, h, b[:300]))


def refusals(exe):
    p = start(exe, "short", PORT2)
    try:
        rc = p.wait(30)
    except subprocess.TimeoutExpired:
        p.kill()
        rc = None
    check("a key under 32 characters stops serve-http (exit 4)", rc == 4, rc)
    p = start(exe, KEY, PORT)   # the port is taken by the server under test
    try:
        rc = p.wait(30)
    except subprocess.TimeoutExpired:
        p.kill()
        rc = None
    check("a port in use stops serve-http (exit 5)", rc == 5, rc)


SPIN = 'var t = System.Diagnostics.Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 12000) { } print("spun");'


def driver_lock():
    text, err = call("sw_session", {"action": "new", "kind": "part"})
    check("a new scratch part", not err, text)
    if err:
        return
    text, err = call("sw_exec", {"code": 'print("title=" + doc.GetTitle());'})
    title = text.split("title=", 1)[1].split()[0] if "title=" in text else None
    check("the scratch part's title is read", title is not None, text)
    box = {}

    def long_call():
        box["a"] = call("sw_exec", {"code": SPIN, "timeout_s": 60})

    t = threading.Thread(target=long_call)
    t.start()
    time.sleep(3)
    other = cli("sw_inspect")
    check("another process gets BUSY while the call runs", "BUSY: another sw-mcp client" in other and "http 127.0.0.1" in other, other)
    text, err = call("sw_inspect", {})
    check("a second request to the same server gets BUSY", err and "BUSY: another sw-mcp client" in text, text)
    text, err = call("sw_status", {})
    check("sw_status is not refused meanwhile", "BUSY: another sw-mcp client" not in text, text)
    t.join(90)
    a = box.get("a", ("", True))
    check("the long call finished", not a[1] and "spun" in a[0], a)
    other = cli("sw_inspect")
    check("the lock is free once the call returned", "BUSY" not in other, other)
    if title:
        text, err = call("sw_session", {"action": "close", "name": title, "discard": True})
        check("the scratch part is closed", not err, text)


def new_build(exe):
    d = ntpath.join(host.TEMP, "sw-mcp-t27")
    shutil.rmtree(d, ignore_errors=True)
    os.makedirs(d)
    for f in glob.glob(ntpath.join(ntpath.dirname(exe), "*.dll")) + [exe]:
        shutil.copy2(f, d)
    copy = ntpath.join(d, "sw-mcp.exe")
    p = start(copy, KEY, PORT2)
    try:
        if not listening(PORT2):
            check("the copy listens", False, p.stderr.read().decode("utf-8", "replace") if p.poll() is not None else "no answer")
            return
        os.rename(copy, copy + ".old1")            # what build.ps1's Move-IntoPlace does with a running sw-mcp.exe
        shutil.copy(exe, copy)                     # a fresh write time, as a new build has
        try:
            rc = p.wait(40)
        except subprocess.TimeoutExpired:
            rc = None
        check("a new sw-mcp.exe in place stops serve-http with exit 3", rc == 3, rc)
    finally:
        if p.poll() is None:
            p.kill()
            p.wait(10)
        shutil.rmtree(d, ignore_errors=True)


def main():
    if not host.WINDOWS:
        sys.exit("http_check runs on the SOLIDWORKS machine only")
    exe = host.EXE
    p = start(exe, KEY, PORT)
    try:
        if not listening(PORT):
            print("FAIL serve-http did not listen: " + (p.stderr.read().decode("utf-8", "replace") if p.poll() is not None else "no answer"))
            sys.exit(1)
        transport()
        refusals(exe)
        driver_lock()
        new_build(exe)
    finally:
        p.terminate()
        try:
            p.wait(10)
        except subprocess.TimeoutExpired:
            p.kill()
    print("ALL PASS" if not FAILS else "%d FAILED: %s" % (len(FAILS), ", ".join(FAILS)))
    sys.exit(0 if not FAILS else 1)


if __name__ == "__main__":
    main()
