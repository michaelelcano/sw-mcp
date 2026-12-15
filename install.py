"""Register sw-mcp with Claude Code / the Claude desktop app's Code tab for this Windows user.

    python install.py                    add (or update) the user-scope server "sw-mcp"
    python install.py --exe <path>       the same, for an sw-mcp.exe somewhere other than %USERPROFILE%\\sw-mcp
    python install.py --remove           take it out again

Only the "sw-mcp" key under mcpServers in %USERPROFILE%\\.claude.json is touched; a backup copy is written first.
"""
import json, os, shutil, sys, time

cfg = os.path.join(os.environ["USERPROFILE"], ".claude.json")
exe = sys.argv[sys.argv.index("--exe") + 1] if "--exe" in sys.argv[:-1] else os.path.join(os.environ["USERPROFILE"], "sw-mcp", "sw-mcp.exe")
exe = os.path.abspath(exe)
name = "sw-mcp"

data = {}
if os.path.exists(cfg):
    with open(cfg, encoding="utf-8") as f:
        data = json.load(f)
    shutil.copy2(cfg, cfg + ".bak-sw-mcp-" + time.strftime("%Y%m%d-%H%M%S"))
servers = data.setdefault("mcpServers", {})
if "--remove" in sys.argv:
    print("removed" if servers.pop(name, None) else "was not registered")
else:
    if not os.path.exists(exe):
        sys.exit("build first: " + exe + " not found")
    servers[name] = {"type": "stdio", "command": exe, "args": [], "env": {}}
    print("registered", name, "->", exe)
tmp = cfg + ".tmp-sw-mcp"
# Both files closed before the replace: Windows refuses to replace a file that is still open.
with open(tmp, "w", encoding="utf-8") as f:
    json.dump(data, f, indent=2)
os.replace(tmp, cfg)
print("servers now:", ", ".join(servers))
