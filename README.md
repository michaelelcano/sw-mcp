# sw-mcp

sw-mcp is an MCP server that runs on the Windows machine where SOLIDWORKS runs. It uses MCP over stdio, or over HTTP for clients
on other machines (Network access, below), and attaches to the SOLIDWORKS session of the same Windows user. Every tool that
changes a model measures the result and reports the volume, bounding box, rebuild problems and what changed in the feature tree.

The aim is new parametric parts that a SOLIDWORKS user can open and edit, with fully defined sketches, named dimensions, sizes
held in global variables and ordinary features with purpose names. The server reads the model back in the same terms, so a part
can be changed in place after the first build.

## Tools and library

### Tools

| Tool | What it does |
|---|---|
| `sw_status` | Reports whether SOLIDWORKS is running, its version, open documents, a measured summary of the active document, open dialogs, whether the in-process host is loaded, and the host, project folder and work folder in use. It shows the result of a call that outlived its time limit, and `wait_s` waits up to 600 s for such a call to end. |
| `sw_inspect` | Reads sections of the active document (summary, features, dimensions, bodies, faces, outline, sketches, sketch, equations, parameters, properties, configurations, selection, components, drawing and bends). |
| `sw_exec` | Compiles and runs a C# script against the SOLIDWORKS API with the modeling library compiled in, then reports the measured change and, after a script that ran to the end on a part, one picture of the whole part (`render` "changed" zooms to the change). A failed script is rolled back, and the result says how to avoid a rerun (split the build, `keep_on_error`, the checkpoint). `save` true saves a part this server created and saved once, after a script that ran cleanly. A script that outlives `timeout_s` (at most 600 s) goes on inside SOLIDWORKS, and `sw_status` shows its result. |
| `sw_set_dimensions` | Changes dimensions or global variables, rebuilds, and puts the old values back if the rebuild produces new errors. |
| `sw_parameters` | Lists, sets, adds, renames, deletes, binds and unbinds named parameters (SOLIDWORKS global variables). `share`, `link`, `refresh` and `unlink` share them between parts through one equation file per project. |
| `sw_render` | Renders images of the active document in standard views, zoomed to a feature or a box, or as named sketches with their dimensions. The views follow the part's up axis (the `Print` coordinate system, or `up` "y" or "z"), and each view is named with the model directions up and right in the picture. `section` cuts the views on a plane at an offset for the pictures only. Every render is also written as PNG files, by default in `<work_dir>\renders`. `save_to` takes a .png file or a folder in the work folder or the project folder. |
| `sw_export` | Writes STEP, STL, 3MF, Parasolid, IGES, PDF, DXF, DWG, or a CSV bend list, then checks the file. |
| `sw_check` | Runs `health` (the modeling rules), `flex` (each parameter to the ends of a range, in inches for one written in inches), `compare` (against a STEP file), `interference` (against another .SLDPRT or a STEP file placed by a transform, with INTERFERENCE and CLEARANCE lines), `clearance` and `bends` (press-brake check). With an assembly active and no path, `interference` checks every pair of its components, up to 150, and puts the assembly's own Interference Detection settings back afterwards; `clearance` measures the gap between each pair, up to 30 components. `interference` with path refuses a .SLDASM. |
| `sw_session` | Handles open, new, activate, close, save, save as a copy, rebuild, checkpoints and restore, deliver into the project folder, and load and unload the host. `close_scratch` lists the never-saved parts this server made and closes only the ones named. Two open documents with one title are named by full path. |
| `sw_dialog` | Lists open SOLIDWORKS dialogs, presses a button, or returns a screenshot of the SOLIDWORKS window. |
| `sw_api_docs` | Reads signatures and enum values from the installed API assemblies. |
| `sw_guide` | Returns procedures by topic (`iterate`, `adopt`, `outline`, `modeling-rules`, `sheet-metal`, `sketch`, `parameters`, `features`, `pick`, `checks`, `api-quirks`, `recipes`, `assemblies`, `cabinets`, `fasteners`, `vendor-parts`), or the list of topics when none is given. It reads no model. |
| `sw_changes` | What changed in SOLIDWORKS outside this server's calls. Built, then parked (`docs/DESIGN.md` section 9, Phase 3). |

The server opens files it did not create read-only by default. `sw_exec`, `sw_set_dimensions` and `sw_parameters` refuse to change
those files unless `user_file_ok` is true, and `save` refuses them the same way. `sw_exec` `save` true never saves them, even
with `user_file_ok`. Work on a copy, made with `sw_session` `save_as` and `copy` true. These guards keep a careful client from
mistakes; they are not a sandbox (Security, below).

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

- Windows, with SOLIDWORKS installed and its API interop assemblies under `api\redist`. `build.ps1` uses the newest one under
  Program Files, or the folder given with `-SwRedist` (`install.ps1 -SwRedist` passes it on).
- SOLIDWORKS with its user interface in English. The library finds the standard planes by their English names (`Front Plane`,
  `Top Plane`, `Right Plane`), the guide topics use those names, and the guard that keeps `sw_dialog` from pressing a save button
  knows a save prompt by its English words: in another language it does not see one. Other languages are an open item
  (`docs/DESIGN.md` Z28).
- The .NET Framework 4 compiler that ships with Windows (`csc.exe` under `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319`).
- Python 3 for `install.py` and the tests.
- An MCP client that starts stdio servers, or one that connects over HTTP (Network access, below).
- One Windows user for everything. SOLIDWORKS, sw-mcp and a stdio MCP client run as the same user in the same signed-in session,
  without elevation. sw-mcp only attaches to a SOLIDWORKS instance in its own Windows session.

## Install

Run `install.ps1` from the source folder in a normal PowerShell as the Windows user who runs SOLIDWORKS.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 [-InstallDir <folder>] [-HostName <name>] [-ProjectRoot <folder>] [-WorkDir <folder>] [-VendorRoot <folder>] [-LockedFlags <flag,flag>] [-SwRedist <folder>] [-RegisterClaude]
```

The script runs these steps in order.

1. Refuses to run in an elevated PowerShell.
2. Runs `build.ps1 -Out <InstallDir>`, with `-SwRedist` when it is given (SOLIDWORKS installed outside Program Files). The
   default folder is `%USERPROFILE%\sw-mcp`.
3. Writes `<InstallDir>\sw-mcp.json` with the values given on the command line and nothing else. If an older file differs, the
   script keeps it as `sw-mcp.json.bak-<time>` and warns about any key of it the new file leaves out, and when no value is given,
   the script leaves an existing file alone.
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

Any other MCP client that starts stdio servers takes an entry like this in its configuration file: the command is the full path of
`sw-mcp.exe`, with no arguments.

```json
{
  "mcpServers": {
    "sw-mcp": { "command": "<InstallDir>\\sw-mcp.exe", "args": [] }
  }
}
```

### By hand

`build.ps1 -Out <folder>` builds `sw-mcp.exe` and `SwMcpHost.dll` into that folder and never writes or deletes `sw-mcp.json`.

### Network access

`sw-mcp.exe serve-http` serves the same tools over MCP's streamable HTTP at `/mcp` on port 8766 (`--port`). Started on its own it
listens on 127.0.0.1, this machine only; `--bind 0.0.0.0` (every network interface), `--bind` with an address of this machine,
or the variable `SWMCP_HTTP_BIND` lets other machines in. Every request needs the header `Authorization: Bearer <key>`, where the
key is the first line of `%LOCALAPPDATA%\sw-mcp\http.key` (or `SWMCP_HTTP_KEY`) and has at least 32 characters. The server checks
the path, the key and the method from the request header before it reads any of the body, and answers at most 16 requests at
once. A request with an `Origin` header (a browser page) is refused. The server keeps no session state, so a client survives its
restart.

The traffic is plain HTTP, without TLS: the key and everything the tools return cross the network as readable text. Use it on a
network you trust, with the firewall rule below naming the client machines, or keep the server on 127.0.0.1 and reach it through
a tunnel (SSH port forwarding or a VPN) that encrypts the traffic. Whoever has the key can do everything Security (below) lists.

Set it up as the signed-in user, not elevated, after the install:

```powershell
.\install-http.ps1 [-Bind <address>] [-Port <n>] [-Allow <client addresses>]
```

The script refuses to run in an elevated PowerShell. It copies `start-http.ps1` next to `sw-mcp.exe`, makes the key if there is
none (it never prints it), and puts `sw-mcp-http.vbs` in the Startup folder so the server starts hidden at each logon in the
session SOLIDWORKS uses. The launcher sets `SWMCP_HTTP_BIND` to `-Bind`: `0.0.0.0` by default, for clients on other machines, or
`127.0.0.1` for clients that come through a tunnel. The script also starts the server, unless a runner is already active: that one
keeps the settings it started with until you sign out and in, or stop it (below) and run the `.vbs` file. `start-http.ps1`
restarts the server when a build puts a new `sw-mcp.exe` in place, and after a pause when it fails. Its log is
`%LOCALAPPDATA%\sw-mcp\http-runner.log`. The firewall rule needs an elevated PowerShell; the script prints the command when the
rule is missing (and none with a 127.0.0.1 bind):

```powershell
New-NetFirewallRule -DisplayName "sw-mcp 8766" -Direction Inbound -Protocol TCP -LocalPort 8766 -RemoteAddress <client addresses> -Action Allow -Profile Any
```

`install-http.ps1 -Allow <client addresses>` takes the addresses or subnets that may connect, comma separated; with none given the
printed rule keeps the placeholder and you fill it in. Never open the port to a whole network you do not control: the key is the
only other protection, and the traffic is plain HTTP.

A client reaches the server at `http://<Windows address>:8766/mcp`. Most MCP clients take an HTTP server as an entry in their
configuration file, like this:

```json
{
  "mcpServers": {
    "sw-mcp": {
      "type": "http",
      "url": "http://<Windows address>:8766/mcp",
      "headers": { "Authorization": "Bearer <key>" }
    }
  }
}
```

Put the key into that file with an editor, never on a command line: a command's arguments, a `$(cat key-file)` expansion
included, are visible to every user of that machine in the process list while it runs. Keep the file readable by its user only
(`chmod 600` on macOS and Linux). A client that expands environment variables in its configuration file can take
`"Bearer ${SWMCP_HTTP_KEY}"` instead, with the variable set at login from a key file only that user can read. A new key means
editing each client again.

To stop the server and remove it, in a normal PowerShell as the same user (stop it while no call is running: a call that is
running goes on inside SOLIDWORKS):

```powershell
# no start at the next logon
Remove-Item (Join-Path ([Environment]::GetFolderPath('Startup')) 'sw-mcp-http.vbs')
# the runner first (it would start the server again), then the server
Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" | Where-Object { $_.CommandLine -like '*start-http.ps1*' } | ForEach-Object { Stop-Process -Id $_.ProcessId }
Get-CimInstance Win32_Process -Filter "Name = 'sw-mcp.exe'" | Where-Object { $_.CommandLine -like '*serve-http*' } | ForEach-Object { Stop-Process -Id $_.ProcessId }
```

Then delete `%LOCALAPPDATA%\sw-mcp\http.key` and `start-http.ps1` in the install folder, and remove the firewall rule from an
elevated PowerShell with `Remove-NetFirewallRule -DisplayName "sw-mcp 8766"`. To restart the server with new settings instead,
stop the two processes and run `install-http.ps1` again with them: it writes the launcher anew and starts it.

One client drives SOLIDWORKS at a time. Every sw-mcp process on the Windows machine, stdio and HTTP alike, holds the lock
`Local\sw-mcp-driver` while a tool runs. A second client gets `BUSY` with the holder's process, client and tool, and nothing
runs. `sw_status`, `sw_dialog`, `sw_guide` and `sw_api_docs` never wait for the lock. A call that outlives its time limit keeps
the lock until its job in SOLIDWORKS ends.

## Security

sw-mcp hands its MCP client the SOLIDWORKS session and the Windows account it runs in. There is no sandbox.

- `sw_exec` compiles and runs any C# the client sends, inside SOLIDWORKS when the in-process host is loaded and in `sw-mcp.exe`
  otherwise, with every right of the signed-in Windows user. A script can read, change and delete any file that user can, start
  programs and reach the network. Its refusals (a sketch opened without the host, threads and exits inside SOLIDWORKS) keep
  SOLIDWORKS from crashing; they do not protect the machine.
- The guards for the user's own files (files opened read-only, `user_file_ok`, no overwrite of a file this server did not write)
  and the other refusals keep a careful client from mistakes. They do not stop a client that means harm, or one that follows
  instructions hidden in a document, a web page or a part's properties: a script can do what the guards refuse.
  `locked_flags` (Host settings, below) makes this host refuse the override flags themselves; it does not limit what a script
  does.
- Over HTTP, whoever has the key has all of this. Keep the key as you would that Windows account's password, open the port only
  to the machines that need it, and keep in mind that the traffic is plain HTTP (Network access, above).

Connect only clients you would let use that Windows account.

## Host settings: project folder and work folder

`sw-mcp.json` beside `sw-mcp.exe` holds the settings that differ between hosts. An environment variable overrides the file, and
the file overrides the default. With no file at all, every setting has a working default.

| Key | Variable | Default | Used for |
|---|---|---|---|
| `host` | `SWMCP_HOST` | the computer name | `sw_status` and `server.log` |
| `project_root` | `SWMCP_PROJECT_ROOT` | `Documents\sw-mcp-projects`, created on first use | the project folder: where `sw_session deliver` puts finished parts and assemblies, one folder per project, and where exports beside a delivered part and `sw_render` `save_to` outside the work folder go |
| `work_dir` | `SWMCP_WORK_DIR` | `%USERPROFILE%\sw-mcp-work` | scratch parts, checkpoints (`<work_dir>\checkpoints`), render PNG files (`<work_dir>\renders`), and the folder where `sw_export` may replace files it did not write |
| `vendor_root` | `SWMCP_VENDOR_ROOT` | `<work_dir>\vendor-library` | the vendor library folder: purchased parts' CAD files by part number, read and inserted, never written (`sw_guide vendor-parts`) |
| `write_roots` | none | empty: `sw_export` and `sw_session save_as` may create files in any existing folder | when set, the only other folders `sw_export` and `sw_session save_as` write to, besides the work folder, the project folder and the vendor converted folder |
| `locked_flags` | none | empty: the flags work as the tools describe | the client flags this host refuses: any of `user_file_ok`, `allow_out_of_process_sketch` and `discard_user_changes`, or `"all"`. A call that sets a listed flag true is refused before anything runs, so no client can pass the guards for the user's files, the out-of-process sketch refusal or the restore refusal with them |

A file that names the host and keeps projects in a folder of the user's choosing:

```json
{
  "host": "cad-workstation",
  "project_root": "%USERPROFILE%\\CAD projects",
  "work_dir": "%USERPROFILE%\\sw-mcp-work"
}
```

- Values may hold `%VARIABLE%`s, and the server expands them.
- `locked_flags` is a list, such as `"locked_flags": ["user_file_ok", "discard_user_changes"]`, and is read from the file only:
  there is no variable for it, so whoever starts the server cannot loosen it. Unset, every call behaves as before. `sw_status` and
  `sw-mcp.exe config` name the locked flags. It locks the flags, not what an `sw_exec` script does (Security).
- `write_roots` is a list of full paths, such as `"write_roots": ["D:\\CAD out"]`, read from the file only. Set it to keep exports
  and saved copies out of the rest of the disk; leave it unset to let them go to any folder that exists. It does not limit what
  an `sw_exec` script does (Security).
- An unknown key or a file that cannot be read stops the server at start, and the message names the file.
- `sw-mcp.exe config` prints the values in use and where each came from. `sw_status` prints the same line first. It marks the
  default project folder `(default)`, and says when the project folder does not exist yet.
- The project folder is created the first time something is delivered into it.
- Deliver and `sw_render` `save_to` write into a project's own folder inside the project folder, never at its root. They create
  the missing folders, and the result lists the folders they made.
- Deliver does not write over a file it delivered that was changed in the project folder since (its write time and size are kept
  in `delivered.txt`): that file counts as the user's edit, and deliver names it and copies nothing. This server's own saves of a
  delivered file keep the record in step.

The server stores per-user state in `%LOCALAPPDATA%\sw-mcp`, where it keeps `server.log`, `host.log`, `created.txt` (the files
this server created), `delivered.txt` (the write time and size of each file deliver wrote), `attached-pid.txt`,
`pref-restore.txt` (SOLIDWORKS options to put back after a crash) and `snapshots\`.

## Command line

With no arguments, `sw-mcp.exe` runs as the stdio server. The same file provides these commands for checks from a shell.

| Command | What it prints |
|---|---|
| `sw-mcp.exe serve-http [--port n] [--bind address]` | runs the HTTP server (Network access), on 127.0.0.1 unless `--bind` or `SWMCP_HTTP_BIND` gives another address; exit code 2 for a bad argument or `SWMCP_HTTP_BIND`, 3 when a new `sw-mcp.exe` replaced it, 4 when the key is missing or short, 5 when the port is taken |
| `sw-mcp.exe config` | the host, project folder and work folder and where each came from (exit code 2 when `sw-mcp.json` is bad) |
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
- `t23_hosts.py` checks the settings file, the variables, a project folder that cannot be created and a host with only the
  defaults.
- The tests that deliver (`t12g`, `t15`, `t19`, `t26`, `t29`, `T5`, `T6`) write under `projects\_sw-mcp-tests` in the project
  folder, the default one when `project_root` is not set.
- `drive.py` stops a test file with exit code 3 when Windows' committed memory passes `SWMCP_COMMIT_STOP` (default 0.85) of the
  commit limit, or when a `load_host` step fails and the next step does not expect that. A script that runs several files should
  stop on exit code 3. On 2026-12-12 a run went on after `t08` could not reload the host (a test build's host loads only when it is
  the registered one), and SOLIDWORKS froze at its commit limit. Run `t08` only on the installed build.
- After about a day of tests (708 new documents in one SOLIDWORKS session), about 30 GB of committed memory was held outside every
  process's own memory, held by SOLIDWORKS (148 GB of address space, about 56,600 handles): Windows' committed memory fell from
  42.8 to 6.8 GB when it exited. Restart SOLIDWORKS between long test sessions.
- `t25_lib_fixes.py`, `t26_server_fixes.py` and `t27_http.py` need the in-process host. `t26` removes the folders it made in the
  project folder (under `projects\_sw-mcp-tests`) at the end.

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
user name, a virtual machine's shared host folder, a literal drive letter other than C:), and `src/` and `lib/` for a client
machine's mount path (`/Volumes/`). No file is exempt. It also checks that every test
file parses. The script is plain Python, runs on the Mac and never imports a test.

## Design and probes

- `docs/DESIGN.md` holds the design: the ground rules (section 2), the design decisions (section 4), the feature definitions
  (section 7) and the status of each phase (section 9).
- `docs/PROBES.md` records what each probe found on one SOLIDWORKS install. Read it before calling an API the library does not use yet.
- `sw_api_docs` gives exact signatures and enum values for any SOLIDWORKS API member, read from the SOLIDWORKS installed on that machine.

## Licence

MIT, see `LICENSE`. SOLIDWORKS is not part of this repository: the server drives a copy that you have installed and licensed.
