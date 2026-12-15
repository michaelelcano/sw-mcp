# sw-mcp

sw-mcp is an MCP server that runs on the Windows machine where SOLIDWORKS runs. It uses MCP over stdio, or over HTTP for clients
on other machines (Network access, below), and attaches to the SOLIDWORKS session of the same Windows user. Every tool that
changes a model measures the result and reports the volume, bounding box, rebuild problems and what changed in the feature tree.

The aim is new parametric parts that a SOLIDWORKS user can open and edit, with fully defined sketches, named dimensions, sizes
held in global variables and ordinary features with purpose names. The server reads the model back in the same terms, so a part
can be changed in place after the first build.

All results so far come from SOLIDWORKS 2027 SP0 (revision 35.0.0) with a 3DEXPERIENCE Makers licence in one Windows VM
(`docs/PROBES.md`).

## Tools and library

### Tools

| Tool | What it does |
|---|---|
| `sw_status` | Reports whether SOLIDWORKS is running, its version, open documents, a measured summary of the active document, open dialogs, whether the in-process host is loaded, and the host, share and work folder in use. It shows the result of a call that outlived its time limit, and `wait_s` waits up to 600 s for such a call to end. |
| `sw_inspect` | Reads sections of the active document (summary, features, dimensions, bodies, faces, outline, sketches, sketch, equations, parameters, properties, configurations, selection, components, drawing and bends). |
| `sw_exec` | Compiles and runs a C# script against the SOLIDWORKS API with the modeling library compiled in, then reports the measured change and, after a script that ran to the end on a part, one picture of the whole part (`render` "changed" zooms to the change). A failed script is rolled back, and the result says how to avoid a rerun (split the build, `keep_on_error`, the checkpoint). `save` true saves a part this server created and saved once, after a script that ran cleanly. A script that outlives `timeout_s` (at most 600 s) goes on inside SOLIDWORKS, and `sw_status` shows its result. |
| `sw_set_dimensions` | Changes dimensions or global variables, rebuilds, and puts the old values back if the rebuild produces new errors. |
| `sw_parameters` | Lists, sets, adds, renames, deletes, binds and unbinds named parameters (SOLIDWORKS global variables). `share`, `link`, `refresh` and `unlink` share them between parts through one equation file per project. |
| `sw_render` | Renders images of the active document in standard views, zoomed to a feature or a box, or as named sketches with their dimensions. The views follow the part's up axis (the `Print` coordinate system, or `up` "y" or "z"), and each view is named with the model directions up and right in the picture. `section` cuts the views on a plane at an offset for the pictures only. Every render is also written as PNG files, by default in `<work_dir>\renders`. `save_to` takes a .png file or a folder in the work folder or on the engineering share (when one is configured), and the result prints the client machine's path of a file on the share when `share_on_mac` gives it. |
| `sw_export` | Writes STEP, STL, 3MF, Parasolid, IGES, PDF, DXF, DWG, or a CSV bend list, then checks the file. |
| `sw_check` | Runs `health` (the modeling rules), `flex` (each parameter to the ends of a range, in inches for one written in inches), `compare` (against a STEP file), `interference` (against another .SLDPRT or a STEP file placed by a transform, with INTERFERENCE and CLEARANCE lines), `clearance` and `bends` (press-brake check). With an assembly active and no path, `interference` checks every pair of its components, up to 150, and puts the assembly's own Interference Detection settings back afterwards; `clearance` measures the gap between each pair, up to 30 components. `interference` with path refuses a .SLDASM. |
| `sw_session` | Handles open, new, activate, close, save, save as a copy, rebuild, checkpoints and restore, deliver to the engineering share (refused when none is configured), and load and unload the host. `close_scratch` lists the never-saved parts this server made and closes only the ones named. Two open documents with one title are named by full path. |
| `sw_dialog` | Lists open SOLIDWORKS dialogs, presses a button, or returns a screenshot of the SOLIDWORKS window. |
| `sw_api_docs` | Reads signatures and enum values from the installed API assemblies. |
| `sw_guide` | Returns procedures by topic (`iterate`, `adopt`, `outline`, `modeling-rules`, `sheet-metal`, `sketch`, `parameters`, `features`, `pick`, `checks`, `api-quirks`, `recipes`, `assemblies`, `cabinets`, `fasteners`, `vendor-parts`), or the list of topics when none is given. It reads no model. |
| `sw_changes` | What changed in SOLIDWORKS outside this server's calls. Built, then parked (`docs/DESIGN.md` section 9, Phase 3). |

The server opens files it did not create read-only by default. `sw_exec`, `sw_set_dimensions` and `sw_parameters` refuse to change
those files unless `user_file_ok` is true, and `save` refuses them the same way. `sw_exec` `save` true never saves them, even
with `user_file_ok`. Work on a copy, made with `sw_session` `save_as` and `copy` true.

### The modeling library

`lib/*.cs` is compiled into `sw-mcp.exe` and into every `sw_exec` script. Lengths are in millimetres and angles are in degrees.

- `Sk` is the sketch builder. It draws each entity at its final size, adds relations and named dimensions, and `Close()` refuses a
  sketch that is not fully defined. `s.Missing()` lists what is still free, and automatic dimensioning is refused.
- `Par` handles parameters as SOLIDWORKS global variables and links dimensions to them with equations of the form
  `"<dimension>" = <expression>`. `Par.Share`, `Par.Link`, `Par.Refresh` and `Par.Unlink` share parameters between parts through
  one equation file per project: the part that owns the values writes it, and the parts that use them link it.
- `Ft` builds extrude and cut features with their end conditions, revolve, fillet, chamfer, reference geometry, patterns, mirror,
  Hole Wizard holes, shell and sheet metal (base flange, edge flange, sketched bend). `Ft.Edit` changes a feature in place, and
  other `Ft` calls suppress or delete a feature. `Ft.SuppressWhen` switches a feature off by an equation on its parameters (a
  pattern whose count can reach 1), and `Ft.Note` attaches an intent note to a feature, and `sw_inspect outline` shows the note.
- `Sm` handles sheet-metal thickness, bend radius and K-factor from parameters, along with the bend list and the flat-pattern DXF.
- `Pick` selects faces, edges and vertices by geometry. `Bodies` reads and combines solid bodies. `Expect` checks a result inside
  a script. `Rules` applies the modeling rules. `Part.Start` makes the `Print` coordinate system that exports use.
- `SkRead`, `SkRough` and `Rough` read a sketch back, including one the user drew by hand, and adopt it.

### The in-process host

`SwMcpHost.dll` is a SOLIDWORKS add-in that runs each `sw_exec` script inside SOLIDWORKS as one call on its main thread while the
add-in is loaded. SOLIDWORKS 2027 SP0 crashed when a sketch was opened from out of process, so the server refuses scripts that
sketch until the host is loaded (`allow_out_of_process_sketch` overrides that, and only the user should decide it). After every
script, the host closes any sketch the script left open and clears the selection.

## Requirements

- Windows, with SOLIDWORKS installed and its API interop assemblies under `api\redist`. `build.ps1` uses the newest one, or the
  folder given with `-SwRedist`.
- The .NET Framework 4 compiler that ships with Windows (`csc.exe` under `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319`).
- Python 3 for `install.py` and the tests.
- An MCP client that starts stdio servers, or one that connects over HTTP (Network access, below).
- One Windows user for everything. SOLIDWORKS, sw-mcp and a stdio MCP client run as the same user in the same signed-in session,
  without elevation. sw-mcp only attaches to a SOLIDWORKS instance in its own Windows session.

## Install

Run `install.ps1` from the source folder in a normal PowerShell as the Windows user who runs SOLIDWORKS.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 [-InstallDir <folder>] [-HostName <name>] [-ShareRoot <drive or UNC path>] [-ShareAliases <path>[;<path>]] [-ShareOnMac <path>] [-WorkDir <folder>] [-VendorRoot <folder>] [-RegisterClaude]
```

The script runs these steps in order.

1. Refuses to run in an elevated PowerShell.
2. Runs `build.ps1 -Out <InstallDir>`. The default folder is `%USERPROFILE%\sw-mcp`.
3. Writes `<InstallDir>\sw-mcp.json` with the values given on the command line and nothing else. If an older file differs, the
   script keeps it as `sw-mcp.json.bak-<time>`, and when no value is given, the script leaves an existing file alone.
4. Prints `sw-mcp.exe hostinfo` (whether the host is registered) and the elevated command below.
5. Runs `install.py --exe <InstallDir>\sw-mcp.exe` only when `-RegisterClaude` is passed, and leaves `.claude.json` untouched
   without it.
6. Ends with `sw-mcp.exe config` and one `sw_status` call (`sw-mcp.exe call sw_status`).

### The elevated step

You register the host once, from an elevated PowerShell. Run the command again after `build.ps1` puts a new `SwMcpHost.dll` in
place, and after a SOLIDWORKS release change:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "<InstallDir>\register-host.ps1" -Dll "<InstallDir>\SwMcpHost.dll"
```

`-LoadAtStartup` makes SOLIDWORKS load the host whenever it starts. Without that flag, `sw_session` with action `load_host` loads
the host into the running SOLIDWORKS session. `unregister-host.ps1` in the same folder removes the registration, and `build.ps1`
copies both scripts beside `sw-mcp.exe`.

While SOLIDWORKS has the host loaded, the DLL stays locked, so a new build waits in `host-pending\` and the next build after
SOLIDWORKS exits moves it into place.

### Registering with the MCP client

`install.ps1 -RegisterClaude`, or `python install.py --exe <InstallDir>\sw-mcp.exe`, adds the user-scope server `sw-mcp` to
`%USERPROFILE%\.claude.json`. The command backs up the file first and creates the file when it is missing.
`python install.py --remove` removes the entry again. Restart the client after either command so it picks up the change.

### By hand

`build.ps1 -Out <folder>` builds `sw-mcp.exe` and `SwMcpHost.dll` into that folder and never writes or deletes `sw-mcp.json`.

### Network access

`sw-mcp.exe serve-http` serves the same tools over MCP's streamable HTTP, so Claude on another machine can use the SOLIDWORKS in
the VM. It listens on port 8766 at `/mcp` (`--port`, `--bind` change that). Every request needs the header
`Authorization: Bearer <key>`, where the key is the first line of `%LOCALAPPDATA%\sw-mcp\http.key` (or `SWMCP_HTTP_KEY`) and has
at least 32 characters. A request with an `Origin` header (a browser page) is refused. The server keeps no session state, so a
client survives its restart.

Set it up as the signed-in user, not elevated, after the install:

```powershell
.\install-http.ps1
```

The script copies `start-http.ps1` next to `sw-mcp.exe`, makes the key if there is none (it never prints it), and puts
`sw-mcp-http.vbs` in the Startup folder so the server starts hidden at each logon in the session SOLIDWORKS uses. It also starts the
server. `start-http.ps1` restarts the server when a build puts a new `sw-mcp.exe` in place, and after a pause when it fails. Its log
is `%LOCALAPPDATA%\sw-mcp\http-runner.log`. The firewall rule needs an elevated PowerShell; the script prints the command when
the rule is missing:

```powershell
New-NetFirewallRule -DisplayName "sw-mcp 8766" -Direction Inbound -Protocol TCP -LocalPort 8766 -RemoteAddress <client addresses> -Action Allow -Profile Any
```

`install-http.ps1 -Allow <client addresses>` takes the addresses or subnets that may connect, comma separated; with none given the
printed rule keeps the placeholder and you fill it in. Never open the port to a whole network you do not control: the key is the
only other protection, and the traffic is plain HTTP.

A client reaches the server at `http://<Windows address>:8766/mcp`. When SOLIDWORKS runs in a Parallels VM, the Mac that hosts it
reaches the VM at the VM's own address, and other machines reach it through a port forward on that Mac
(`prlsrvctl net set Shared --nat-tcp-add sw-mcp,8766,<VM id>,8766`), at the Mac's address. Copy the key
to each client into a file only its user can read (`~/.config/sw-mcp/http.key`, mode 600), then add the server to Claude Code
there:

```bash
claude mcp add --transport http sw-mcp http://<Windows address>:8766/mcp --header "Authorization: Bearer $(cat ~/.config/sw-mcp/http.key)" -s user
```

Claude Code stores the header in its own configuration; a new key means running the command again.

One client drives SOLIDWORKS at a time. Every sw-mcp process on the VM, stdio and HTTP alike, holds the lock
`Local\sw-mcp-driver` while a tool runs. A second client gets `BUSY` with the holder's process, client and tool, and nothing
runs. `sw_status`, `sw_dialog`, `sw_guide` and `sw_api_docs` never wait for the lock. A call that outlives its time limit keeps
the lock until its job in SOLIDWORKS ends.

## Host settings: share and work folder

`sw-mcp.json` beside `sw-mcp.exe` holds the settings that differ between hosts. An environment variable overrides the file, and
the file overrides the default.

| Key | Variable | Default | Used for |
|---|---|---|---|
| `host` | `SWMCP_HOST` | the computer name | `sw_status` and `server.log` |
| `share_root` | `SWMCP_SHARE_ROOT` | none | the engineering share (a drive letter or a UNC path), for `sw_session deliver`, for exports into a delivered part's project folder and for `sw_render` `save_to` outside the work folder; with none, those are refused and everything else works |
| `share_aliases` | `SWMCP_SHARE_ALIASES` | none | other spellings of the share root, such as its UNC path (`;` between them in the variable, a JSON array in the file); ignored without `share_root` |
| `share_on_mac` | `SWMCP_SHARE_MAC` | none | the share's path on the client machine (a Mac mount point, say), which deliver, export and render results print after a file on the share; with none they print no client path |
| `work_dir` | `SWMCP_WORK_DIR` | `%USERPROFILE%\sw-mcp-work` | scratch parts, checkpoints (`<work_dir>\checkpoints`), render PNG files (`<work_dir>\renders`), and the folder where `sw_export` may replace files it did not write |
| `vendor_root` | `SWMCP_VENDOR_ROOT` | `<work_dir>\vendor-library` | the vendor library folder: purchased parts' CAD files by part number, read and inserted, never written (`sw_guide vendor-parts`) |

A file that names the host, the share with one alias and its client path, and the work folder:

```json
{
  "host": "cad-vm",
  "share_root": "S:\\",
  "share_aliases": ["\\\\server\\engineering"],
  "share_on_mac": "/Volumes/share/",
  "work_dir": "%USERPROFILE%\\sw-mcp-work"
}
```

- Values may hold `%VARIABLE%`s, and the server expands them.
- The server rewrites a path that starts with an alias to start with `share_root` before it compares or records the path.
- An unknown key or a file that cannot be read stops the server at start, and the message names the file.
- `sw-mcp.exe config` prints the values in use and where each came from. `sw_status` prints the same line first. It says
  `share: none configured` when there is no share root, and adds `(NOT REACHABLE from this process)` when the share root is not a
  folder the server can see within 2 s.
- With no share root, deliver (part and assembly), a bare file name in `sw_export` (the delivered part's project folder) and
  `sw_render` `save_to` outside the work folder are refused in one sentence that names `share_root` in `sw-mcp.json` and
  `SWMCP_SHARE_ROOT`, and nothing is written. Saves in the work folder, exports to a full path and renders into the work folder
  work as before.
- Deliver refuses a share it cannot reach and names the two causes it knows. Either the drive is not mapped for this Windows user,
  or the server runs elevated and the drive was mapped without elevation.
- Deliver and `sw_render` `save_to` write into a project folder on the share and never at the share root itself. They create
  the missing project folders, and the result lists the folders they made.
- Deliver does not write over a file it delivered that was changed on the share since (its write time and size are kept in
  `delivered.txt`): that file counts as the user's edit, and deliver names it and copies nothing. This server's own saves of a
  delivered file keep the record in step.

The server stores per-user state in `%LOCALAPPDATA%\sw-mcp`, where it keeps `server.log`, `host.log`, `created.txt` (the files
this server created), `delivered.txt` (the write time and size of each file deliver wrote), `attached-pid.txt`,
`pref-restore.txt` (SOLIDWORKS options to put back after a crash) and `snapshots\`.

## Command line

With no arguments, `sw-mcp.exe` runs as the stdio server. The same file provides these commands for checks from a shell.

| Command | What it prints |
|---|---|
| `sw-mcp.exe serve-http [--port n] [--bind address]` | runs the HTTP server (Network access); exit code 3 when a new `sw-mcp.exe` replaced it, 4 when the key is missing or short, 5 when the port is taken |
| `sw-mcp.exe config` | the host, share and work folder and where each came from (exit code 2 when `sw-mcp.json` is bad) |
| `sw-mcp.exe tools` | every tool with its description |
| `sw-mcp.exe call <tool> [args.json]` | one tool call, with its arguments from a JSON file or JSON text (images go to `%LOCALAPPDATA%\sw-mcp`) |
| `sw-mcp.exe compile <code-file> [members-file]` | compiles a script the way `sw_exec` does and prints the DLL path or the errors, plus any sketch, thread, exit or UI call that `sw_exec` would refuse |
| `sw-mcp.exe hostinfo` | what the registry says about the host (exit code 1 when it is not registered) |
| `sw-mcp.exe hostcall <pid> ping` | asks a running host to answer |
| `sw-mcp.exe crashinfo [log]` | the crash block the server would report from a `SolidWorksPerformance.log` |

## Tests

The tests run on the Windows host against the live SOLIDWORKS instance, on scratch parts the tests create. Run one test at a time,
since one SOLIDWORKS takes one driver (`docs/DESIGN.md` ground rule 7).

```powershell
$env:PYTHONIOENCODING = 'utf-8'
python tests\drive.py tests\t01_build_part.py tests\out
```

- `tests/drive.py` starts `sw-mcp.exe`, runs the steps listed in a test file, checks the expectations and saves the images in the
  output folder (default `tests\out`). Its docstring lists the step forms.
- The runner uses `SWMCP_EXE` when `sw-mcp.exe` is not in `%USERPROFILE%\sw-mcp`.
- `T1_tb_cover.py` needs `SWMCP_T1_REF` for its compare steps, and those steps print `SKIP` without it.
- `t23_hosts.py` takes the share's UNC path from `SWMCP_SHARE_UNC`, or from the mapped drive when that variable is not set.
  Without a UNC path, its cases 1 and 2 print `SKIP`; case 1 also needs `share_root`. Its case 6 checks a host with no share.
- Tests that need the engineering share (`t12g`, `t23` case 1, `t26`, `t29`) print `SKIP <what>: no engineering share configured
  (share_root)` for those cases when `share_root` is not set, and run every other case. `T5`, `T6`, `t15` and `t19` deliver to the
  share and need it set.
- `drive.py` stops a test file with exit code 3 when Windows' committed memory passes `SWMCP_COMMIT_STOP` (default 0.85) of the
  commit limit, or when a `load_host` step fails and the next step does not expect that. A script that runs several files should
  stop on exit code 3. On 2026-12-12 a run went on after `t08` could not reload the host (a test build's host loads only when it is
  the registered one), and SOLIDWORKS froze at its commit limit. Run `t08` only on the installed build.
- After about a day of tests (708 new documents in one SOLIDWORKS session), about 30 GB of committed memory was held outside every
  process's own memory, held by SOLIDWORKS (148 GB of address space, about 56,600 handles): Windows' committed memory fell from
  42.8 to 6.8 GB when it exited. Restart SOLIDWORKS between long test sessions.
- `t25_lib_fixes.py`, `t26_server_fixes.py` and `t27_http.py` need the in-process host. `t26` uses the engineering share when
  one is configured, and it removes the folders it made there (under `projects\_sw-mcp-tests`) at the end.

The tests, grouped by what they cover:

| Tests | Area |
|---|---|
| `t01` to `t08` | the server (build, dimensions, drawing with its dimensions read back, dialogs, rollback, user-file guards, repair-round guards and the in-process host) |
| `t09` to `t12g`, `t14`, `t16` | the library (sketches, parameters, features, bodies, expectations, flex, end conditions, export, deliver, health and what is free) |
| `t13`, `t17`, `t18`, `T2`, `T5`, `T6` | reading back, change tracking, iteration in place, checkpoints, rough sketch takeover |
| `t15` | the guide topics, views by up axis, section renders, notes, dimension names, `close_scratch`, two open documents with one title |
| `t24` | Hole Wizard and shell |
| `t19a`, `t19` | sheet metal |
| `t23` | host settings |
| `t25` | the library fixes of 2026-12-12 (sketch paths, Coincident, slot axes, tangent cuts, name clashes, binding, angles, tolerances, picks after later cuts, parameters shared between parts) |
| `t26` | the server fixes of 2026-12-12 (the picture after a script, flex in inches, `save`, rerun hints, timeouts and `wait_s`, PNG files, interference, deliver folders) |
| `t27` | the HTTP server and the one-driver lock (`http_check.py`) |
| `T1` | the dock 2 TB cover as a native parametric part |
| `T3` | a bracket built from a written brief of parameters |

Every phase keeps `t01` to `t08` passing as its regression (`docs/DESIGN.md` section 9), and the phase rows in section 9 name the
wider runs. The probes in `tests/probes/`, `x01` and `x02` record what SOLIDWORKS does and stay out of the regression.

`python3 tests/lint_paths.py` checks the code, the scripts and the tests for host-specific paths outside the defaults (a Windows
user name, the Parallels Mac folder, the arm64 Python folder and a literal share drive letter), and `src/` and `lib/` for a client
machine's path (`/Volumes/`). No file is exempt: the defaults name no share and no client path. It also checks that every test
file parses. The script is plain Python, runs on the Mac and never imports a test.

## Design and probes

- `docs/DESIGN.md` holds the design: the ground rules (section 2), the design decisions (section 4), the feature definitions
  (section 7) and the status of each phase (section 9).
- `docs/PROBES.md` records what each probe found on one SOLIDWORKS install. Read it before calling an API the library does not use yet.
- `docs/api-reference-sketch-params.txt` lists exact signatures for sketches, relations, dimensions, equations and the feature calls.

## Licence

MIT, see `LICENSE`. SOLIDWORKS is not part of this repository: the server drives a copy that you have installed and licensed.
`sw_export` reports the licence watermark text that SOLIDWORKS adds to a DXF on a Makers seat, and leaves it in the file.
