# sw-mcp design

This is the design reference of sw-mcp, an MCP server that drives SOLIDWORKS: its purpose, the rules its code and contributors
follow, the design decisions and their reasons, every feature with its status, the tests and the order of the work.

## How to read this

- Sections and items keep fixed numbers and ids (`section 2`, `ground rule 7`, `4.9 b`, `A9`, `R17`, `M8`, `FR1`, `T5`, `P37`).
  Code comments, tests, guides and `README.md` point at them as `DESIGN <id>`, so an id is never reused.
- "The client" is the MCP client that calls the tools (Claude in the README's examples). "The user" is the person whose SOLIDWORKS
  session the server drives. "The owner" is whoever runs an installation.
- Probe results live in `docs/PROBES.md` (section 6 lists the probes). How to use the tools and the library is in the guides,
  `docs/guide/*.md`, which `sw_guide` serves. `sw_api_docs` gives exact API signatures from the installed SOLIDWORKS.
- Status words: **built** (code exists), **built and tested** (a named test passes live), **written** (code, no live run
  recorded), **open** (not built), **parked** (built, no further work), **deferred** or **gated** (waits on a decision).
- Status is as of 2026-12-14. "The first install" below is the one Windows machine every result so far comes from.

## 1. Goal and scope

sw-mcp is for generating new parts, not for reverse engineering. The client builds parts in SOLIDWORKS the way a careful modeler
would, the user edits them there, and the client reads the edits back and carries on. The feature tree and the sketches give the
user and the client a shared language for design intent. Four things make that work:

1. **Client to SOLIDWORKS.** Every sketch is fully defined by relations and named dimensions that express intent. Key sizes are
   named global variables. Features are ordinary SOLIDWORKS features with purpose names, and they can be edited afterwards.
2. **SOLIDWORKS to client.** The client reads a sketch, a feature and the parameter table in the same vocabulary it builds with.
3. **Checks that need no reference model.** Health, parameter flex, and fit against mating parts.
4. **The user's sketch, the client's model, changed in place.** The user starts or changes a shape with a rough sketch. The client
   reads it, states its reading and builds a fully defined sketch and features from it, keeping the user's sketch (4.11, A9).
   After the first build every change is an edit in place with a checkpoint and a short result (4.10, K1, K2).

**The file in the round trip.** The client builds in `<work_dir>\<project>\` (4.14). `sw_session deliver` (G3) copies the file into
the project folder and registers that path as server-created, so the server may read back and change the file the user edits.

The functional requirements, and where this document covers them:

| FR | Requirement | Items | Phase |
|---|---|---|---|
| FR1 | The user sketches roughly on the part (incomplete, possibly a new sketch) and the client takes over | 4.11, D5a, D5b, D7, D8, D9, A9, R24 | 3 |
| FR2 | Cheap iteration: edit one sketch, feature or dimension in place, get a light result, undo one iteration | 4.10, C11, K1, K2, K3 | 3 |
| FR3 | A compact feature-tree outline to point at, so that a request to make one rib taller finds its dimension | D4, D6 | 3 |
| FR4 | Sheet metal for plasma-cut, press-brake-formed parts: flanges, sketched bends, flat DXF, bend list | N1 to N5, R26, R27 | 5 |
| FR5 | Hand-off to open-source stress analysis: STEP of chosen bodies, a face map, material and mass | F4, F5, F6 | 6 |
| FR6 | Scan references: a STEP body placed by a given transform, to model around existing structure | G2, G4, G5, R25 | 6 |
| FR7 | Plywood cabinet assemblies with cut lists and panel DXFs for a CNC router | W1 to W5 | 8 |
| FR8 | One build for any Windows host and user, and SOLIDWORKS on a second host as an option | 4.14, V1, V2, H4, ground rule 12, M18 to M22, P60 to P66 | 3 (V1), 9 (V2) |
| FR9 | Assemblies of the parts the client builds: mates, interference and clearance checks, shared parameters | X1 to X7, R28, M25, M26 | 10 |
| FR10 | A general making kit that can be published: vendor parts by part number, a fastener wizard, hole kinds, sections, appearances, heat-set inserts, with nothing personal built in | Y1 to Y10, R29, M27 to M30 | 11 |

**Out of scope:** reverse engineering from STL (STL is an export format; a scan comes in only as a STEP reference body, M12);
feature recognition on imported STEP; sheet metal beyond base flange, edge flange and sketched bend; weldment profiles; surfacing;
lofts; 3D sketches; modelled threads; more than one configuration; editing a part in the context of an assembly; motion studies;
exploded-view drawings; simulation (the server hands off files); CAM. Section 7 Z lists gaps that may change this.

## 2. Ground rules

These are hard constraints on the code and on anyone, a person or a client, who changes it or drives it.

1. **Do not restart SOLIDWORKS.** A restart needs the user's licence sign-in. If SOLIDWORKS dies, stop and tell the user.
   `sw_session start` is not for recovering from a crash (Z31 describes a later, opt-in start).
2. **Do not change the in-process host contract.** Never edit `shared/ScriptRunner.cs` or `HostIds.Protocol`; batch `addin/*.cs`
   changes for the next SOLIDWORKS restart (I4). A protocol mismatch makes the server refuse the loaded host and every sketch
   script until a restart. A build with the host loaded puts the new DLL in `host-pending\` and warns (expected).
3. **Scratch documents only.** Build and test in parts the server creates under `<work_dir>` (4.14). The user's files are read and
   never saved over. Development and tests never pass `user_file_ok`.
4. **Publishing is the owner's step.** A session commits locally and pushes only where the owner said. Nothing that identifies a
   person, a network, a machine or a private path goes into the tree, and no vendor file (R29); `tests/lint_paths.py` checks.
5. **Sketches only through the host, inside one `sw_exec` script.** SOLIDWORKS 2027 SP0 crashed with a sketch open between
   out-of-process calls. Before sketching, `sw_status` must show the host loaded; if not, call `sw_session load_host`; if that is
   refused, ask the user to run `register-host.ps1` elevated. Never pass `allow_out_of_process_sketch`.
6. **C# 5 only** in `src/`, `shared/`, `lib/` and the script prelude (the build uses the compiler that ships with Windows): no
   `$""`, `?.`, `out var`, expression-bodied members or `nameof`. Named and optional arguments, lambdas, LINQ and `var` are fine.
7. **One SOLIDWORKS, one driver.** Never run two tool calls or two test files against SOLIDWORKS at once; a parallel worker never
   gets the host. While the user works at that machine, do other work, retry after a few minutes and report after about half an
   hour. A lock enforces it (`Local\sw-mcp-driver`, section 7 V). Two hosts count as one SOLIDWORKS (rule 12).
8. **Native faults.** Save the scratch part before the first in-process use of an API. After a caught fault (`SOLIDWORKS RAISED AN
   ACCESS VIOLATION`) the script's `finally` blocks did not run: check the preferences (4.7), record the call in `docs/PROBES.md`,
   and never retry that call shape. Continue only if every open document is server-created, and tell the user a restart gives a
   clean state. After a second fault, or any fault with a user document open, stop, save what is good under a new name and report.
9. **Outputs go through deliver.** Files for the user go to the project's folder inside the project folder through `sw_session deliver` (G3);
   development files stay in the repository. On a host whose disk has no backup, nothing of value stays only in `<work_dir>`.
10. **No model names.** Commits end with the attribution line the session is given; the repository names no AI model elsewhere.
11. **Preferences are the user's.** `sw-mcp.exe` sets and restores any preference a script needs (4.7); a script never sets one.
12. **One host at a time.** A single-seat licence signs in on one machine at a time. Only the user switches, by exiting SOLIDWORKS
    on one host and signing in on the other; the client never starts or exits SOLIDWORKS and never presses a licence, sign-in or
    update dialog. The host is the one where `sw_status` reports SOLIDWORKS running; if two do, stop and tell the user. A file
    saved in a newer release does not open in an older one, so delivered files move between hosts only on the same release.

**What each phase ends with.** Its tests pass twice in a row, `t01` to `t08` still pass, new tests close the documents they
created by captured name, and there is one local commit that says what was verified live (section 9).

**Probe before code.** A behaviour not verified on the install is probed first (section 6), and the result goes into
`docs/PROBES.md`. When it contradicts this document, the probe wins and the item here is corrected. Signatures come from
`sw_api_docs`, never from memory.

**Build and test** in PowerShell on the Windows host, as the user who runs SOLIDWORKS, not elevated: `build.ps1`, then `python
tests\drive.py tests\t01_build_part.py tests\out` for one test (`README.md`, Tests).

`tests/drive.py` runs one steps file against `sw-mcp.exe`. Step forms: `(tool, args)`, `("expect", text)`, `("expect_not", text)`,
`("expect_error", bool)`, `("stop_on_error", True)`, `("capture", (var, regex))`, `("server", name)` or `("server", name,
{"as_user": True})` for a second server playing the user (D5b), and `("run", {...})`. `tests/lint_paths.py` needs no SOLIDWORKS.

**Hosts and access.** SOLIDWORKS, sw-mcp and the shell that starts it run as one Windows user in the signed-in, unlocked desktop
session, without elevation: an elevated server finds no SOLIDWORKS in the Running Object Table. Only `register-host.ps1` runs elevated, and the user
runs it.

## 3. What exists

| Part | Where | What it is |
|---|---|---|
| Server | `src/`, built into `sw-mcp.exe` | The MCP server, over stdio or HTTP. Tools: `sw_status`, `sw_inspect`, `sw_exec`, `sw_set_dimensions`, `sw_parameters`, `sw_render`, `sw_export`, `sw_check`, `sw_session`, `sw_dialog`, `sw_api_docs`, `sw_guide`, `sw_changes`. Unknown argument names are refused, and every tool that changes a model reports the measured change. |
| In-process host | `addin/`, `shared/`, built into `SwMcpHost.dll` | A SOLIDWORKS add-in that runs each `sw_exec` script inside SOLIDWORKS as one call on its main thread, then closes any sketch the script left open and clears the selection. `shared/ScriptRunner.cs` is the contract between server and host (ground rule 2). |
| Modeling library | `lib/*.cs` | `Sk`, `SkRead`, `SkFree`, `SkRough`, `Rough`, `Par`, `Ft`, `Sm`, `Pick`, `Bodies`, `Expect`, `Rules`, `Part`, `Track`, `Asm`, `AsmRead`, `Cab`, `Fast`, `Vendor`, compiled into every script and into the server (4.1). |
| Guides | `docs/guide/*.md`, `src/Guide.cs` | The `sw_guide` topics, embedded at build time (H1). |
| Tests | `tests/` | `drive.py` with one steps file per test (section 8), run against a live SOLIDWORKS on scratch parts; `tests/probes/` (section 6); `lint_paths.py`. |
| Scripts | the repository root, `addin/` | `build.ps1`, `install.ps1`, `install.py`, `install-http.ps1`, `start-http.ps1`, `register-host.ps1`, `unregister-host.ps1`. |
| Per-user state | `%LOCALAPPDATA%\sw-mcp` | Logs, `created.txt` (the files the server created), `delivered.txt`, `pref-restore.txt` and `snapshots\`. Scratch parts, checkpoints and renders are under `<work_dir>`. |

## 4. Design decisions

**4.1 One modeling library, compiled into every script and into the server.** `sw_exec` hands the script and every `lib/*.cs` file
to the compiler as separate sources, so the script's line numbers are untouched. `build.ps1` also compiles the library into
`sw-mcp.exe`, because the readers and the rules run out of process too (4.6). `lib/Ctx.cs` holds the context and is reset after
every script, so no COM reference outlives it. A library failure throws `__ScriptFail`, reported as `Fail: <message>` at the
calling script line (P27). The server refuses a script that sketches unless the host is loaded, and one that calls
`FullyDefineSketch` or `AutoDimension*` (R17). Units are mm and degrees; sketch coordinates are the sketch's own 2D axes (P12).

**4.2 Scripts build; tools read and check.** Building needs loops and picking, so it stays in `sw_exec` with the library. Reading
and checking are fixed questions, so they are tools and `sw_inspect` sections with stable text formats, using the library's entity
ids, relation names and dimension names, so what the client reads turns straight into library calls.

**4.3 Draw at true size, then constrain, then dimension.** Every entity is drawn at its final coordinates (`AddToDB` true,
`AutoInference` false). Relations come next, then dimensions (`AddToDB` false), which adopt the drawn values. Nothing moves, so a
relation or dimension that over-defines the sketch is caught at the call that added it (P4).

**4.4 Fully defined is checked, never assumed, and never automatic.** The client chooses every relation and driving dimension to
match the design intent (5.1). `Close()` reads `GetConstrainedStatus()` (3 is fully constrained); an under-defined sketch fails
with the list of what is still free (A8), unless the caller allowed it and said why. Automatic dimensioning is refused (R17).

**4.5 Parameters are SOLIDWORKS global variables**, written with `IEquationMgr.Add2` (`Add3` fails, P8). Lengths carry a `mm`
suffix, angles `deg`, counts are bare. Dimensions are linked to them by equations, so the user sees and edits them in Tools >
Equations. Sheet sizes may be in inches (`Sm.SetIn`, M13). Only key sizes are variables (M27). One exception: the library pushes
sheet-metal thickness, bend radius and K-factor into the feature data, because the K-factor is not a dimension (N1, R27).

**4.6 Where code runs.**

| What | Runs in | Notes |
|---|---|---|
| `Sk`, `Ft`, `Par` writes, `Pick`, `Bodies`, `Expect`, `Rough`, `Sm`, `Asm`, `Cab`, `Fast` | the script, inside SOLIDWORKS (the host) | through `sw_exec` |
| `sw_session checkpoint`, `checkpoints`, `restore` (K1) | `sw-mcp.exe` | server-created and delivered files only; refused while a sketch is open (4.11) |
| `sw_inspect bends` (N4) | `sw-mcp.exe`, out of process | flattens the part and folds it again in a `finally` |
| `SkRead`, `ParRead`, `Rules`, `Track` | both | written once in `lib/`, used by scripts and by the tools |
| the other `sw_inspect` sections, `sw_parameters list`, `sw_check health` | `sw-mcp.exe`, out of process, read-only | allowed on the user's files |
| `sw_parameters` writes, `sw_set_dimensions`, `sw_check flex` | `sw-mcp.exe`, out of process (no sketch is opened) | server-created files only |
| `sw_check compare`, and `sw_render sketch` when it must open a sketch | built-in scripts run through the host | refused without the host; read-only |

**4.7 Preferences and sketch-manager state belong to the server.** A native fault skips a script's `finally`, so the server, not
the script, owns this state. Around every script `Exec` records and sets, through `Prefs` (kept in `pref-restore.txt` and restored
after a crash): toggle 10 `swInputDimValOnCreate` off, 100 `swSketchOverdefiningDimsPromptToSetState` off, 101
`swSketchOverdefiningDimsSetDrivenByDefault` on, toggle 477 and animation speed 38 off. Afterwards it restores them and resets
`SketchManager.AddToDB` to false and `AutoInference` to true. `Sk.Begin` fails if 10 or 100 is on.

**4.8 Relations by selection.** `ISketchRelationManager.AddRelation` raised an access violation, so every relation is added by
selecting its entities and calling `IModelDoc2.SketchAddConstraints` (ids in section 12). The library confirms that exactly one
relation of the expected type was added, and identifies relations by content (type plus entity ids), never by COM identity.

**4.9 Restore on failure.** Rollback is not enough: deleting a feature with a linked dimension disables the equation table (P8).

- **(a) Equations.** `Exec` records the equation table before every script. On failure it deletes the equations the script added,
  rolls back the features, restores the changed equation texts and rebuilds.
- **(b) Edits of existing sketches or features** (`Sk.Edit`, `Ft.Edit`, `Ft.Delete`, `Par.Rename`, `Rough.Keep`) need a
  server-created document, saved and clean: `Exec` saves a dirty one first (M17) and refuses one never saved. On failure it closes
  the document unsaved, reopens the file and reports `RESTORED FROM <path>`: leaving a sketch without saving opens a dialog (P23).
- **(c) Deletes.** Every library delete first removes the equations that name what it deletes (`Par.UnbindAll`).

**4.10 The part is the master; edits are in place.** A full build on every iteration is slow and discards what the user changed,
so the build script makes only the first version. After that every change edits the existing model: `sw_parameters set` or
`sw_set_dimensions` for values, a short `sw_exec` script (`Sk.Edit`, `Ft.Edit`, `Ft.Suppress`, one new feature) for shape. Feature
ids survive (T6). Each editing call checkpoints first (K1) and returns the light result (K2); health and flex run after the first
build and when asked. After delivery (G3) the delivered file is the master. What the user changes in SOLIDWORKS is part of the
master: the client reads it and never discards it without the user's word.

**4.11 A sketch the user has open is the user's.** Before a tool runs, the server checks whether a sketch is open or a
PropertyManager page is active. If so, every tool except `sw_status`, `sw_dialog`, `sw_guide`, `sw_api_docs`, `sw_inspect` and
`sw_render` refuses with `REFUSED: sketch '<name>' is open for editing in SOLIDWORKS. Exit the sketch, then retry. Nothing was
run.` before anything is compiled or touched (P36). The reason: with the user's sketch active, a new sketch would close it, sketch
calls would draw into it and a feature call would take it as its profile. No tool ever closes or discards the user's open sketch.

**4.12 Own bodies and reference bodies.** One registry (G5) tells the part's own solid bodies from reference bodies (G2). Volume,
mass, box, picks, expectations, checks, exports and renders use own bodies only. Until G5 exists, the light result measures the
box from body extreme points, so a visible sketch does not inflate it (K2).

**4.13 Files for the shop and for analysis.** `sw_export` writes a flat-pattern DXF and bend list, a STEP with its face map, panel
DXFs and a cut list into the project folder where `sw_session deliver` put the part, in `plasma\`, `fea\` and `cnc\` (M15), and
replaces only files it wrote. A bare file name picks the folder: `cnc\` for a cut list (`table` `cutlist`) and for DXF or DWG
files written per body (`bodies`, `per_body`), `plasma\` for the other DXF, DWG and CSV files, `fea\` for STEP.

**4.14 One build, any Windows host and user.** No code, script or test names a Windows user, a host folder or a drive
letter (`tests/lint_paths.py` checks it). Host facts come from `sw-mcp.json` beside `sw-mcp.exe`,
written by the installer (H4), never by `build.ps1`. An environment variable overrides the file, which overrides the default.

| Key | Variable | Default | Used for |
|---|---|---|---|
| `host` | `SWMCP_HOST` | the computer name | `sw_status`, `server.log` |
| `project_root` | `SWMCP_PROJECT_ROOT` | `Documents\sw-mcp-projects`, created on first use | the project folder: deliver (G3), exports beside a delivered part (4.13), render `save_to` |
| `work_dir` | `SWMCP_WORK_DIR` | `%USERPROFILE%\sw-mcp-work` | scratch parts, checkpoints (K1), renders, and the folder where `sw_export` may replace files |
| `vendor_root` | `SWMCP_VENDOR_ROOT` | `<work_dir>\vendor-library` | the vendor library folder (Y1) |
| `locked_flags` | none (file only) | empty | client flags this host refuses: `user_file_ok`, `allow_out_of_process_sketch`, `discard_user_changes` or `all`; a call that sets one true is refused before it runs (Z15) |

- **Local storage.** The repository assumes the project folder and the work folder are on the host's own disk. An installation
  that keeps projects elsewhere points `project_root` there; nothing in the server knows about network drives.
- **Bad configuration and status.** An unknown key or an unreadable file stops the server at start and names the file. `sw-mcp.exe
  config` prints the values in use and where each came from; `sw_status` prints the same line first, and says when
  the project folder does not exist yet. Deliver creates it on first use, and refuses, naming the error, when it cannot.
- **Per-user state stays per user** (`%LOCALAPPDATA%\sw-mcp`, `%TEMP%\sw-mcp-*`), as SOLIDWORKS, its preferences and the Running
  Object Table are. So `created.txt` is per host (M21).
- **After a SOLIDWORKS release change:** run `build.ps1` (it rebuilds the host when the interop version changed), have the user
  run `register-host.ps1` again, then run `t01` to `t08`.

## 5. The modeling rules

The library enforces the **hard** rules (the script fails and says why); **soft** rules print a note. `sw_check health` (E1)
applies the same rules to an existing part and classes each finding ERROR, NOTE or INFO. `sw_guide modeling-rules` serves them.

| # | Rule | Library | `sw_check health` |
|---|---|---|---|
| R1 | Every sketch is fully defined when it is closed, by relations and dimensions the client chose (5.1). | hard: `Close` lists each free degree of freedom (A8); waiver `allowUnderDefined: reason` | ERROR (waived: NOTE) |
| R2 | No Fixed relations; location comes from the origin, a reference plane or existing geometry. | hard; waiver `allowFix: reason` | ERROR (waived: NOTE) |
| R3 | No over-defined, unsolvable, dangling or broken relations. | hard | ERROR |
| R4 | The profile suits its feature: `CheckFeatureUse` returns 0, and a boss or pocket has a closed profile (a cut accepts an open one). | hard when `For()` was given | NOTE |
| R5 | No in-context references to other documents; references within the part are listed. One waiver class, `top-down: <master>`, covers parts saved from a cabinet master (W5). | hard | ERROR (same part: INFO; waived: NOTE) |
| R6 | Every driving dimension has a purpose name, not a default one (`D1`, `RD1`). | hard for bound dimensions | NOTE |
| R7 | A size that appears twice is expressed once: Equal, symmetry or a shared parameter. | soft | NOTE |
| R8 | Symmetric shapes are built symmetric about the origin or a centreline. | guidance (`CenterRect`, `Symmetric`) | not checked |
| R9 | One purpose per sketch: more than 25 segments gets a note, and so does more than one closed profile when `For()` said one. | soft | NOTE (segment count) |
| R10 | Rounds, chamfers and repeated holes are features, not sketch fillets or copied circles. | soft | NOTE |
| R11 | Dimension to functional datums (the mating face, the centre line), not in chains. | guidance | not checked |
| R12 | Driven (reference) dimensions are allowed and listed, and never count toward definition. | report | INFO |
| R13 | Dimension text sits outside the profile and does not overlap. | automatic placement (A4) | not checked |
| R14 | Features and sketches have purpose names, not default ones (`Sketch3`, `Boss-Extrude2`, the sheet-metal defaults included). | hard | NOTE |
| R15 | End conditions state intent: Through All for a through hole, Mid Plane for a symmetric boss. | guidance | not checked |
| R16 | Sketch on the plane or face where the feature starts; an offset plane has a named offset; `Ft.StartOffset` is the named last resort. | guidance | not checked |
| R17 | Nothing in a part comes from automatic dimensioning (`FullyDefineSketch`, `AutoDimension*`, dimensions named `auto_N`). | hard: the script guard; `auto_N` names refused | ERROR, no waiver |
| R18 | Locations are baseline from a datum: no point is three or more location dimensions in a row from the origin or an edge. | guidance today; planned | NOTE (planned) |
| R19 | No dimension is measured to a tangent point (an arc end where it meets another segment): it moves when the radius changes. | soft | NOTE |
| R20 | A profile centred on an origin axis is held centred (Midpoint, Symmetric, `CenterRect` on the origin), not located from one side. | soft | NOTE |
| R21 | Dimensions go to geometry, or to helpers with a meaning (a slot axis, a symmetry or revolve axis, a bolt circle, a pattern frame). | planned | NOTE (planned) |
| R22 | A dimension name says what it controls: not generic (`d1`, `w`, `tmp`), and not contradicting its kind (`_r` on a diameter). | soft | NOTE |
| R23 | Values are design values: more than 3 decimals (mm) or 2 (degrees) with no binding means the value is derived and should be bound or related. | soft | NOTE |
| R24 | A rough sketch the user drew and the client adopted is kept exactly as drawn (A9): renamed `Rough <purpose>`, hidden, in the `Rough sketches` folder, never used by a feature, recorded in the custom property `swmcp_rough:<sketch>`. R1, R6, R14 and the soft notes do not apply to it. | hard (`Rough.Keep`; every `Ft` creator refuses it) | INFO |
| R25 | A reference body (a scan, another maker's STEP) lives in the `Reference` folder, hidden, recorded in `swmcp_ref:<name>`. It is never combined with the part and is left out of volume, mass, box, exports and expectations. | hard (`Ft.Reference`, G5; open) | INFO |
| R26 | A sheet-metal part is made as cut and bent: one thickness; holes and cut-outs at least 2.5 t + r from a bend line; plasma-cut holes at least 1.5 t in diameter; relief where a bend runs into an edge. These are rules of thumb, constants in `lib/FtSheet.cs`. | soft | NOTE |
| R27 | Thickness, inside bend radius and K-factor come from `sm_t`, `sm_r` and `sm_k`; a per-bend radius needs a stored reason. | hard (N1, N2) | ERROR when a value differs with no reason; NOTE for a reasoned override |
| R28 | A mate references the parts' datums (planes, axes, origin, named reference geometry) or a named face, never a face found by a point. A face of a vendor part found by shape is recorded as such (Y2). | checked when the assembly is closed (X2) | NOTE |
| R29 | The server and its library carry no personal data: no stock list, no personal paths, no vendor files. | `tests/lint_paths.py`; `deliver` refuses vendor files (Y1) | not a part rule |
| R30 | Nothing is built on a fillet, chamfer or pattern or mirror copy (a sketch on its face, a relation, dimension or end condition to its edges). Fillets on fillets and copies of copies are the normal chains; a fillet named in `Ft.Core` (one that must come before the shell) is the stated exception. Phase 12, MR6. | health (`lib/RulesRefs.cs`, from `IFeature.GetParents`); `sw_check suppress` | ERROR |
| R31 | Details tie to the core (the first body feature, shells, and what `Ft.Core` names), not to other details, so each can be suppressed or deleted alone. | health; `sw_check suppress` | NOTE |
| R32 | No accidental alignment: a sketch point exactly on a vertex or straight edge of an earlier feature is tied there by a relation. | health | NOTE |
| R33 | A Blind depth equal to the distance from the sketch plane to a face of an earlier feature is meant to reach it: Up To Surface, Offset From Surface or Through All. | health | NOTE |
| R34 | Mates go to component planes, origins, axes or core faces, never a face, edge or vertex of a fillet, chamfer or pattern copy. Phase 12, MR11. | hard in `Asm` (refused); health A4 on mates made by hand | ERROR |

Health also classes rebuild errors and broken equations ERROR, and suppressed features, the body count and extra configurations
INFO. `Sk.StrictIntent = true` makes the soft sketch notes fail `Close`. A waiver is stored in the part as the custom property
`swmcp_waiver:<sketch>` with its reason. The verdict line is `HEALTH: clean (n notes, m info)` or `HEALTH: n errors`.

### 5.1 How the client defines a sketch (the intent procedure)

The full text is the `sw_guide modeling-rules` topic (in `src/Guide.cs`), and `docs/guide/sketch.md` gives the calls. In short:

- Design intent is how the model behaves when a dimension changes. What is zero, level, square, equal, smooth or centred is a
  relation. A value someone chooses, makes or inspects is a dimension, measured from its functional datum and purpose-named.
- The procedure has 14 steps: (1) write an intent table first; (2) draw at true size, then relations, datums, dimensions, close;
  (3) count degrees of freedom before dimensioning; (4) apply the change test to every size and location; (5) zero and 90° are
  relations; (6) the origin is the functional datum; (7) baseline, not chains; (8) dimension what is specified, made and
  inspected; (9) rounds and chamfers are features; (10) face sketches from stable datums, never fillet edges or pattern instances;
  (11) construction geometry only for real datums; (12) snake_case names with purpose suffixes; (13) when `Close` fails, each
  missing line is an unstated decision; (14) after the build, flex, then health.

## 6. Probes

A probe is a short script in `tests/probes/` that asks SOLIDWORKS one question the API help does not settle: whether a call works
in-process, what it returns, what it changes, how long it takes. Probe before code (section 2): a probe runs on a saved scratch
part (ground rule 8), names its fallback first, and its result goes into `docs/PROBES.md` under the same id ("ran" below).

| # | Phase | Question | State |
|---|---|---|---|
| P1 | 0 | Does creating a dimension open the value dialog, and which toggle stops it? | ran |
| P2 | 0 | Relations through `AddRelation` (it faults) against selection plus `SketchAddConstraints` | ran |
| P3 | 0 | Drawing modes: `AddToDB`, `AutoInference`, and what each sketch creator adds by itself | ran |
| P4 | 0 | Sketch, segment and point status after every call | ran |
| P5 | 0 | Selecting the sketch origin | ran |
| P6 | 0 | Where dimension text is placed (model coordinates) | ran |
| P7 | 0 | Renaming sketches, features and dimensions, and what equations do then | ran |
| P8 | 0 | Equations and global variables: `Add2` and `Add3`, units, comments, linked dimensions, deleting a linked feature | ran |
| P9 | 0 | Which display dimensions a feature owns, and in what order | ran |
| P10 | 0 | Editing a sketch that a feature uses | ran |
| P11 | 0 | Entity ids (`GetID`) and how stable they are | ran |
| P12 | 0 | Sketch axes on each base plane | ran |
| P13 | 0 | `CheckFeatureUse` results per feature type | ran |
| P14 | 2 | A sketch on a planar face: relations and dimensions to model edges, Convert Entities, and how they read back | ran |
| P15 | 7 | The up axis of views (P15), display section views (P15b), turning a view for Z up (P15c) | ran |
| P16 | 7 | A writable note on a feature | ran |
| P17 | 1 | Compile time with the library | ran |
| P18 | 2 | Mass-property accuracy levels: value, error and time | ran |
| P19 | 2 | `GetDefinition` and `ModifyDefinition` for extrude, revolve, fillet and chamfer | ran |
| P20 | 6 | Closest distance between a temporary body and the part's faces | open |
| P21 | 2 | Blind and through-all cuts with and against the plane normal; through all both, up to next | ran |
| P22 | 3 | Rendering closed sketches: display toggles, showing named sketches, folders | ran |
| P23 | 2 | Leaving an open sketch without keeping its edits | ran |
| P24 | 3 | Two server processes on one document, with sequential calls | ran |
| P25 | 3 | Time of the deep snapshot on a large part | ran |
| P26 | 2 | Export through a coordinate system | ran |
| P27 | 1 | A library failure reported at the calling script line | ran |
| P28 | 2 | A8 trial semantics: a trial dimension on a free quantity is driving and moves nothing | ran |
| P29 | 2 | A8 exact restore after the trials | ran |
| P30 | 2 | A8 relation trials with the origin | ran |
| P31 | 2 | A8 time per trial | ran |
| P32 | 3 | Sketch fingerprint and change stamps: stable across a rebuild, a save and a reopen | ran |
| P33 | 3 | A sketch drawn the way the SOLIDWORKS UI draws it, read back | ran, partly |
| P34 | 3 | Contours, and the distance from sketch points to model edges | ran |
| P35 | 3 | Keeping a rough sketch: rename, hide, move into a folder | ran |
| P36 | 3 | A sketch the user has open: what the API reports and which tools are safe | ran |
| P37 | 3 | A checkpoint by copy save, and the restore | ran |
| P38 | 3 | The light result: zoom, image time, box from extreme points, the rebuild-error option | ran |
| P39 | 5 | Sheet metal in-process: base flange, edge flange, sketched bend, K-factor (P39b typed calls, P39c flange K-factor, P39d flange profile, P39e flange call forms) | ran |
| P40 | 5 | Flat-pattern DXF: layers, bend lines, the watermark | ran |
| P41 | 5 | Bend data in the flattened state (P41b a sketched bend after a cut, P41c the fixed face, P41d pairing bend lines with bends, P41e flat segments) | ran |
| P42 | 5 | Inch values in a millimetre part; gauge tables | ran |
| P43 | 6 | STEP of chosen bodies; AP214 or AP203; whether face names reach the STEP | open |
| P44 | 6 | Face centroid and surface parameters; material data | open |
| P45 | 6 | A reference body from a STEP: import, transform, no external file reference | open |
| P46 | 8 | Cabinets: cut list, body frames, `int()` in a pattern count, face DXF per body, Save Bodies | ran |
| P47 | 2 | What `IEquationMgr.Disabled` reads | ran |
| P60 | 3 | How the share is mapped for the server's user, whether the server runs elevated, which interop `build.ps1` picks | ran |
| P61 | 9 | Second host, P61 to P65: baseline, attach and host registration, desktop states with software OpenGL, licence switching (observed, never staged), network reach | open |
| P66 | 9 | Timings, second host against the first | open |
| P68 | 3 | The selection after a script | ran |
| P69 | 4 | Hole Wizard values, the countersink and links to parameters | ran |
| P70 | 10 | Inserting components, naming instances, renders with hidden components (P70b, P70c mates; P70d component names) | ran |
| P71 | 10 | Mates through `CreateMateData` and `CreateMate`; what a conflicting mate reads | ran |
| P72 | 10 | Placement status of a component | ran |
| P73 | 10 | Interference detection and clearance measurement | ran |
| P74 | 10 | Saving an assembly; Pack and Go | ran |
| P75 | 10 | A linked equation file across parts and an assembly (P75b: one file shared by two parts) | ran |
| P76 | 10 | What a dimension to a plane or an axis attaches to | ran |
| P77 | 10 | Checks for the library fixes of 2026-12-12 (P77b: an arc's missing degrees of freedom) | ran |
| P78 | 10 | The assembly API members the library uses | ran |
| P79 | 10 | Why component names reset after an insert | ran |
| P80 | 10 | Pack and Go does not overwrite | ran |
| P81 | 11 | Custom properties of a vendor file | ran |
| P82 | 11 | Hole Wizard hole kinds: made (P82) and read back (P83) | ran |
| P83 | 11 | See P82 | ran |
| P84 | 11 | Materials and colours on parts and components | ran |
| P85 | 11 | Section renders of an assembly | ran |
| P86 | 11 | Wall thickness by ray intersection | ran |
| P87 | 11 | Configurations per dimension, feature and material (P87, P88, P89) | ran |
| P90 | 11 | Unit systems, and what equation values read in a non-millimetre document | ran |
| P91 | 10 | Linking an equation file when the part has its own variable of the same name | ran |
| P92 | 10 | `ReloadOrReplace` resets component names | ran |
| P93 | 10 | A part whose equations change while its assembly is open cannot be saved | ran; cause open |
| P94 | 10 | A component's purpose name does not survive closing and opening the assembly | ran; fix open |

## 7. Feature definitions

Each item gives the id, what it does and its status. The named test is the proof (section 8).

### A. Sketch builder (`lib/Sk.cs`, `lib/SkMore.cs`, `lib/SkRead.cs`, `lib/SkFree.cs`, `lib/Rough.cs`)

- **A1 Session and coordinates.** `Sk.Begin(where, name)` opens a sketch on a plane or a planar face, names it, sets the builder
  mode (4.3) and prints the axis mapping; `s.ToModel` and `s.FromModel` convert coordinates. Built and tested (t09).
- **A2 Entities with handles.** `Line`, `CLine`, `Circle`, `CornerRect`, `CenterRect`, `Polyline`, `Arc`, `Arc3`, `TangentArc`,
  `Point`, `Slot`, `Polygon`, `Offset` and `Path`. Each handle has an id (a type letter plus the `GetID()` pair, such as `L1.1`).
  Rectangles and slots are built from lines and arcs with the library's own relations. Built and tested (t09, t10).
- **A3 Relations.** `Horizontal`, `Vertical`, `Coincident`, `Midpoint`, `Concentric`, `Coradial`, `Tangent`, `Equal`, `Parallel`,
  `Perpendicular`, `Collinear`, `Symmetric`, `AtIntersection`, `Fix` (refused without `allowFix`), and `Ref` and `Convert` for
  model edges. Each call confirms its relation (4.8) and removes it if it over-defines. Built and tested (t09, t10).
- **A4 Dimensions.** `Length`, `Dist`, `DistH`, `DistV`, `Dia`, `Rad`, `Angle`, each with a purpose name and an optional `expect:`
  value, placed outside the profile (R13), deleted with a message if over-defining. `d.Bind(expression)` links a dimension only
  when the expression equals the drawn value, so nothing moves; `d.Driven()` makes a reference dimension. Built and tested (t09).
- **A5 Close and verify.** `s.Close()`, optionally after `s.For(use)`, checks R2, R3, R4, R1, R17 and the soft notes in that
  order, closes the sketch and prints one summary line. Built and tested (t09).
- **A6 Diagnostics.** `s.Report()` prints the status, every segment and point with its own status, the relations flagged
  over-defining or dangling, and whether anything ties the sketch to the origin or the model. Built and tested (t09).
- **A7 Edit an existing sketch.** `Sk.Edit(name)` reopens a sketch, even one a feature uses, with all of A2 to A4 plus `Delete`,
  `DeleteRelation` and `DeleteDim`. A failed `Close()` restores the document (4.9 b). Built and tested (t10).
- **A8 What is still free.** `s.Missing()` lists every free degree of freedom of an under-defined sketch (entity, coordinates,
  motion, and a hint at what might hold it, never applied), found by trial dimensions and relations that are all removed again,
  within `Sk.AnalysisBudgetS` (60 s). `Close()` prints the list when it fails (R17). Built and tested (t16).
- **A9 Adopt a rough sketch** (FR1). `Rough.Read(name)` returns D8's analysis as data with a healed copy of the contours (every
  move listed). `s.Trace(contour)` redraws the healed contour at true size in a new sketch, which the script defines by 5.1 and
  builds from; `Rough.Keep(name, purpose)` keeps the user's sketch as drawn (R24). The user's sketch is never merged, repaired,
  derived from or copied; on a file the server did not create, adoption happens in a copy. Built and tested (t18, T5).

### B. Parameters (`lib/Par.cs`, `lib/ParShare.cs`, tool `sw_parameters`)

- **B1 Define and update.** `Par.Set`, `SetAngle`, `SetCount` and `Expr`, with an optional note kept as the equation's comment;
  `Par.Get` reads mm or degrees. Names match `[a-z][a-z0-9_]*`. The kind comes from the unit suffix. Built and tested (t09, t11).
- **B2 List.** `ParRead.List()`: each parameter's name, expression, value, kind and linked dimensions. Built and tested (t11).
- **B3 Link.** `Par.Bind`, `Unbind`, `UnbindAll(feature)`. A driven dimension is refused; so is a linked one without `replace`.
  Linked state is read from the equation table, because a linked dimension reads as driven. Built and tested (t09, t11).
- **B4 Remove, rename.** `Par.Delete` refuses a parameter in use; `Par.Rename` rewrites equations. Built and tested (t11, t12).
- **B5 Tool `sw_parameters`.** Actions `list`, `set`, `add`, `rename`, `delete`, `bind`, `unbind`, and `share`, `link`, `refresh`,
  `unlink` (X5). `set` rebuilds, reports the measured change and reverts on new rebuild errors. Built and tested (t11).
- **B6 `sw_set_dimensions` on a linked dimension.** It refuses and names the equation and the variable, unless `follow_link` is
  true and the link is a plain variable, which it then sets. Built and tested (t11).

### C. Feature library (`lib/Ft*.cs`, `lib/Pick.cs`, `lib/Bodies.cs`)

Every `Ft` call takes the feature name first (R14), names its dimensions and accepts a parameter or expression for any number.

- **C1 Extrude and cut.** `Ft.Extrude` and `Ft.Cut`: `Blind`, `MidPlane`, `ThroughAll`, `ThroughAllBoth`, `UpToNext`, `UpToFace`,
  `OffsetFromFace`, `UpToVertex`, a second direction, draft, `StartOffset` (R16). Built and tested (t09, t12, t12g).
- **C2 Revolve.** `Ft.Revolve(name, sketch, axisLine, angle, cut)`. Built and tested (t12).
- **C3 Fillet and chamfer.** `Ft.Fillet(name, edges, radius)`, `Ft.Chamfer(name, edges, distance, angle)`. Built and tested (t12).
- **C4 Reference geometry.** `Ft.OffsetPlane`, `AnglePlane`, `MidPlane`, `Axis` and `CoordSys`. Built and tested (t12).
- **C5 Patterns and mirror.** `Ft.LinearPattern`, `CircularPattern`, `Mirror`; `Ft.SuppressWhen` switches a feature off by an
  equation, for a pattern whose count can reach 1. Built and tested (t12, t15).
- **C6 Selectors.** `Pick` finds faces, edges and vertices from geometry (a normal, a position, the owner feature, the edge
  between two faces, an outer loop, a rim) and names entities (`Pick.Name`, `Pick.Named`). A call fails, saying what it found,
  when the count is not what was asked. Built and tested (t12).
- **C7 Bodies.** `Bodies` reads and combines solid bodies, makes temporary bodies, imports the bodies of a STEP and applies
  transforms. Built and tested (t12c). `Bodies.Own()` and `Bodies.IsReference` come with G5.
- **C8 Hole Wizard.** `Ft.Hole(name, points, spec, end)` places Hole Wizard holes on sketch points; `Ft.Cbore` gives a counterbore
  with an optional rim chamfer, its sizes linked to parameters. Built and tested (t24). Y3 adds more hole kinds.
- **C9 Shell.** `Ft.Shell(name, facesToRemove, thickness, outward)`. Built and tested (t24).
- **C10 Intent notes.** `Ft.Note(feature, text)` stores a comment on the feature; `outline` prints it. Built and tested (t15, T3).
- **C11 Edit features.** `Ft.Edit` changes an end condition, depth, draft, fillet radius or chamfer size in place (P19), keeping
  id, name and children. `Ft.Delete` (unbinds first; refuses children unless allowed), `Suppress`, `Unsuppress`, `MoveAfter`,
  `RollTo`, `RollToEnd`, `Folder`. The server rolls to the end after every script. Built and tested (t11, t12, t18).

### D. Read-back (SOLIDWORKS to client)

- **D1 `sw_inspect sketch`.** For one sketch: the plane, the feature that uses it, the status, the axis mapping, every entity with
  its id and coordinates, the relations by name, the dimensions with names, values and links, and the waiver. The ids are the ones
  the `Sk` handles print. Built and tested (t09).
- **D2 `features`.** One line per feature: its sketch and plane, end condition and direction, and its dimensions with names,
  values and links; `depends: true` adds parents and children. Built and tested (t11, t12).
- **D3 `parameters`.** B2's list. Built and tested (t11).
- **D4 `outline`** (FR3). Header (up axis, health counts), parameters with what they drive, one line per feature with its sketch
  folded in. Every dimension carries the model axis it measures along (`[X]`, `[Y]`, `[Z]`, or `[Ø]`, `[R]`, `[ang]`, `[n]`), so a
  request for more height finds the up-axis one. Feature names match loosely; two matches are refused. Built and tested (t13).
- **D5a Deep snapshot and diff** (`lib/Track.cs`). Per feature: id, name, type, order, suppression, errors and D2's line; every
  dimension and equation; bodies, volume and box; per sketch a fingerprint to 1e-6 mm (P32). The diff names features added,
  removed, renamed, reordered, suppressed and redefined, changed values, and sketch edits. Built and tested (t17, t18, T2).
- **D5b Change tracking across calls and sessions, tool `sw_changes`.** A snapshot under `%LOCALAPPDATA%\sw-mcp\snapshots` after
  every call that touched a document is compared at the next call that reads the model; differences head the result as `CHANGED IN
  SOLIDWORKS SINCE <time>`. Built and tested (T2, T5), then parked: the user tells the client what changed.
- **D6 `selection`.** For each selected object: a dimension (full name, value, link), a face (kind, normal or axis, box, owner,
  and the `Pick` call that selects it again), an edge, a sketch entity or a feature. Built and tested (t13).
- **D7 Looking at the same thing.** `sw_render sketch:` shows the named sketches even when hidden, hides the others, views normal
  to the first and shows the dimensions, without opening a sketch or marking the document changed. Built and tested (t13, t18).
- **D8 Rough-sketch read-back.** `sw_inspect sketch` with `detail: "adopt"`, allowed on the user's files: D1's block plus the
  plane in model terms, points in model coordinates, the contours with gaps, unmerged ends, crossings and zero-length segments,
  and observations, never applied (nearly level, nearly equal, near tangent, near symmetric). Built and tested (t18).
- **D9 `sketches`.** One line per sketch in tree order: name, plane or face, the feature that uses it, status, segment and contour
  counts, a waiver or rough mark, hidden, `OPEN FOR EDITING`. Built and tested (t18).

### E. Checks (tool `sw_check`, `lib/Expect.cs`, `lib/Rules.cs`)

- **E1 `sw_check health`.** Section 5's rules on the active part; each finding names the feature and the fix. Disabled equations
  are not read (`IEquationMgr.Disabled` is unreliable, P47); a broken equation is a rebuild error. Built and tested (t14).
- **E2 Expectations in scripts.** `Expect.Volume`, `Box`, `Bodies`, `Holes`, `FullyDefined` and `Healthy`. A failed one fails the
  script, which rolls back (4.9). The volume tolerance floor is max(0.02 mm³, 2.5e-6 × V). Built and tested (t12e).
- **E3 `sw_check flex`.** Moves each parameter to the ends of a range (given, or length × 0.8 and × 1.25, angle ±10 %, count ±1),
  rebuilds, and records rebuild errors, sketches no longer fully defined and body-count changes; then restores the values and
  confirms the volume. It checkpoints a saved part first (I7). Server-created files only. Built and tested (t12f, t26, T1).
- **E4 `sw_check fit`.** A mating part's STEP placed by a transform: interference volume, minimum clearance, `require_clearance`.
  Deferred with Phase 6; `sw_check interference` with a path (t26) and the assembly checks (X4) cover the common cases.
- **E5 `sw_check compare`.** The part's body against a STEP body, both ways, optional transform. Built and tested (t12c, T1).
- **E6 Volume accuracy.** `IMassProperty2` gives the same volume at every accuracy level (P18), so `Measure` uses the
  document-level call and never sets `AccuracyLevel`. The body-level call reads about 1 ppm off (E2's floor). Done.

### F. Views and export orientation

- **F1 Up axis.** `sw_render` and the standard views follow the part's up axis (the `Print` coordinate system's, else the
  document's own); `up` overrides it. Each view line names the model directions pointing up and right. Built and tested (t15).
- **F2 Section render.** `sw_render section: {plane, offset, reverse}` cuts the pictures only. Built and tested (t15).
- **F3 Print coordinate system.** `Part.Start(up: "y")` creates the coordinate system `Print`, with Z along the up axis;
  `sw_export` writes STL, 3MF and STEP in it by default and says which system it used. Built and tested (t12g).
- **F4 Chosen bodies on export.** `sw_export bodies: [...]` writes only the named bodies, and `per_body` one file each. Written
  with W4 for STEP, STL and face DXF (t22). Leaving out reference bodies waits on G5.
- **F5 Face map for analysis.** `sw_export` with a STEP path and `face_map: true` writes `<name>.faces.json` beside the STEP: per
  body its volume, mass and material, and per named face its type, area, centroid and surface parameters. Open (Phase 6).
- **F6 Material.** `Part.Material(name, database, body)`; `sw_inspect properties` prints material, density and strength values per
  body, and F5 refuses a body with no material. Open (Phase 6; see Y6).

### G. Reference geometry and delivery

- **G1 Temporary use of a STEP.** `Bodies.StepBodies` and `sw_check compare` cover temporary use. Built and tested (t12c).
- **G2 Reference bodies, placed** (FR6). `Ft.Reference(name, stepPath, transform, bodies, replace)` imports a STEP into a
  temporary part, copies the chosen bodies, applies the transform and creates them in the part with no file reference, hidden and
  filed in the `Reference` folder (R25). `Ft.ReferenceTransform(pointPairs)` gives a rigid best fit. Open (Phase 6).
- **G3 `sw_session deliver`.** Saves the document, copies the file into a project's folder under `<project_root>`, registers it
  as server-created and names the file the user should open. It creates the project root when it is missing, never writes at the root itself,
  creates missing folders and never overwrites a delivered file that changed in the project folder. Built and tested (t12g, t26, T5, T6).
- **G4 Reading and fitting references.** `sw_inspect references`, and a `reference:` argument on the checks. Open (Phase 6).
- **G5 Own bodies and the reference registry** (4.12). `Bodies.Own()` and `Bodies.IsReference(b)`. Open (Phase 6).

### H. Guide and documentation

- **H1 `sw_guide`.** One topic per call, a `docs/guide/<topic>.md` or a constant in `src/Guide.cs`: `iterate`, `adopt`, `outline`,
  `modeling-rules`, `sheet-metal`, `sketch`, `parameters`, `features`, `pick`, `checks`, `api-quirks`, `recipes`, `assemblies`,
  `cabinets`, `fasteners`, `vendor-parts`; `analysis` and `references` with Phase 6. Built and tested (t15, t17).
- **H2 Tool descriptions.** `sw_exec` names the library and `sw_guide`; `sw_inspect` lists its sections. Built and tested (t15).
- **H3 `README.md`.** For someone who installs the tool: tools, library, install, network access, host settings, tests. Done.
- **H4 Installer.** `install.ps1` runs as the Windows user who runs SOLIDWORKS, never elevated. It builds into `<install_dir>`,
  writes `sw-mcp.json` (4.14), prints the one elevated command (`register-host.ps1 -Dll ...`), registers the client only with
  `-RegisterClaude`, and ends with `sw-mcp.exe config` and one `sw_status` call. Built and tested on the first install.
- **H5 Style references.** Read well-built example parts (the tutorial parts installed with SOLIDWORKS, and parts a user names as
  finished) read-only, and correct 5.1 where good practice differs. Open.

### I. Housekeeping

- **I1** `sw_status` ignores passing notification windows, which have no title and no buttons. Done (t15).
- **I2** `Ping` follows the call's time limit; the host says when it is busy; the gaps in the sketch-call and unsafe-call guards
  are closed; `sw_set_dimensions` reads long dimension names; the reported box measures bodies only (K2). Done (t15).
- **I3** `sw_session close_scratch` lists the never-saved parts the server made and closes only the ones named. Done (t15).
- **I4** Host changes wait for the next SOLIDWORKS restart (ground rule 2). Waiting: `Tidy` handles only the active document.
- **I5** Owner's decisions, such as publishing. Local to the first installation; not part of the published tool.
- **I6** `created.txt` is read again when its write time changes, so a second server sees the first one's deliveries. Done.
- **I7** Field-report fixes (2026-12-14). Built: `sw_session save_as` creates a missing folder; the failed-rebuild note is printed
  only for a new problem; `sw_check flex` checkpoints first; `Par.LinkTakeOver` (P91). Open: `Ft.EditEdges`; a checkpoint offer
  and restart request after a caught native fault; `s.DeleteRelation` across the sketch boundary; `s.DeleteDangling()`;
  `Par.Bind(..., snap: true)`; a sliver-face warning.
- **I8** From T9 (2026-12-14). Built: `sw_check clearance` counts touching components as 0 mm; `sw_session save` on an assembly
  first saves the changed server-created parts. Open: P93 (meanwhile change and save each part alone, then open the assembly);
  P94; `Asm.LinkAll` with take-over; never `ReloadOrReplace` on a component (P92); the cropped picture of a very wide part.

### J. Drawings

- **J1** A drawing imports the model's named dimensions (`InsertModelAnnotations3`), read back per view. Built and tested (t03).

### K. Iteration in place (FR2; 4.10)

- **K1 Checkpoints.** `sw_session` actions `checkpoint`, `checkpoints`, `restore`. A checkpoint is a copy save, so the open
  document keeps its title, path and unsaved state (P37); it goes to `<work_dir>\checkpoints\<path hash>\` with D5a's snapshot,
  the last 20 per document kept. One is taken before every editing call (`checkpoint: false` skips it). `restore` checkpoints the
  current state first and refuses while a sketch is open (4.11), or when the document changed in SOLIDWORKS since the server's
  last call unless `discard_user_changes` is true (only when the user asked). SOLIDWORKS undo is not used: it steps back several
  API edits at once and is shared with the user. Built and tested (t17).
- **K2 Light result.** Every editing call ends, in at most 30 lines, with the rebuild errors (new ones first), the checkpoint it
  took, `Changed:` lines from D5a's diff, the volume, area and box delta, and one 800 × 600 image (`render: false` gives none).
  The box comes from body extreme points. Health and flex never run here. Built and tested (t17, t26).
- **K3 Names without the feature.** `sw_set_dimensions` and `sw_parameters set` take a dimension's purpose name without `@` when
  exactly one dimension has it; several are refused and listed. A global variable of that name wins. Built and tested (t17).

### N. Sheet metal (FR4; `lib/FtSheet.cs`)

Scope: M9. N1 to N5 are built and tested (t19, t19a); the shop check (the DXF in CAM, a test bend for `sm_k`, `sm_r`) is open.

- **N1 Sheet-metal parameters and base flange.** `Ft.BaseFlange(name, sketch, ...)`: a closed profile makes a plate, an open one a
  formed section with a depth. `sm_t`, `sm_r` and `sm_k` are global variables that `Sm.Sync()` writes into every Sheet-Metal
  feature (4.5, R27); `sw_parameters set` on an `sm_` parameter runs it. `Sm.SetIn` writes an inch value (M13).
- **N2 Edge flange and sketched bend.** `Ft.EdgeFlange(name, edge, length, angle, position)` and `Ft.SketchedBend(name, face,
  lineSketch, angle, position, fixedFace)`; the bend line is a fully defined one-line sketch located from a datum edge. Both take
  the part's radius; a radius per bend needs a reason (R27). `Ft.EditFlange` changes a flange in place.
- **N3 Flat-pattern DXF.** `sw_export dxf_mode: flat_pattern`. SOLIDWORKS writes the flat, and the server rewrites the layers:
  bend lines on `BEND_UP` or `BEND_DOWN`, outline and holes on `CUT`, in mm or inches. A check lists the layers, compares the
  extents 1:1 with the flat, counts the bend lines against N4 and reports the licence watermark text.
- **N4 Bend list.** `sw_inspect bends` flattens the part, reads it and folds it again: one line per bend in fold order with angle,
  direction, inside radius, K-factor with bend allowance and deduction, bend-line length, and the distances to the parallel outer
  edges for the backgauge. `sw_export` with `table: "bends"` writes it as CSV.
- **N5 Brake and plasma check.** `sw_check bends` with a die given in the call (`die_v`, `rating_t`, `rating_len`) prints the
  air-bend force per bend by a stated rule of thumb against the rating, the die's natural inside radius, the minimum flange and
  R26's notes; without tooling data it prints `tooling unknown` (M11).

### V. Hosts (FR8; 4.14)

- **V1 Host-neutral code and tests, `sw-mcp.json`** (4.14). `src/HostConfig.cs` reads `sw-mcp.json`, then the `SWMCP_*` variables.
  `sw_status` names the host first and says when SOLIDWORKS runs only in another Windows session (`sw_session start` refuses
  then). `build.ps1` takes the newest interop under `api\redist` and never writes `sw-mcp.json`. Built and tested (t23).
- **Network access** (with V1). `sw-mcp.exe serve-http` serves the same tools over MCP's streamable HTTP on port 8766 at `/mcp`,
  on 127.0.0.1 unless `--bind` or `SWMCP_HTTP_BIND` names another address (Z15, 2026-12-14). Plain HTTP: a trusted network or a
  tunnel. Every request needs a bearer key of at least 32 characters (`%LOCALAPPDATA%\sw-mcp\http.key` or `SWMCP_HTTP_KEY`); a
  request with an `Origin` header is refused. Path, key and method are checked from the header, which must arrive within 20 s,
  before the body is read; at most 16 requests are served at once. `install-http.ps1` (not elevated) sets it up for the signed-in
  user and starts it at each logon, its launcher setting `SWMCP_HTTP_BIND` to `-Bind` (default 0.0.0.0); its
  `-Allow` parameter is the allow-list of client addresses for the firewall rule, which the owner adds from an elevated shell. One
  driver per SOLIDWORKS: every sw-mcp process holds the lock `Local\sw-mcp-driver` while a tool runs, so a second client gets
  `BUSY`; `sw_status`, `sw_dialog`, `sw_guide` and `sw_api_docs` never wait. Built and tested (t27).
- **V2 A second host.** The same build installed by `install.ps1` on another Windows machine or VM, with its own `sw-mcp.json` and
  key; one SOLIDWORKS at a time (ground rule 12). In order: the user installs SOLIDWORKS there at the first host's release, signs
  in (M19); the server is installed as that user (M18, H4); probes P61 to P66 and the whole suite run; then the
  code the probes call for, and the shared delivered list (M21). Gated on the owner's decision to add a host.

### W. Cabinets (FR7; `lib/Cab.cs`, `lib/FtBore.cs`, `src/CutList.cs`)

W1 to W5 were written on 2026-12-14 with t22, T8 and the guide topic `cabinets`. Live runs and the CAM check (T4) are open.

- **W1 Panel master part.** One multibody part built from global variables (`cab_w`, `cab_h`, `cab_d`, `ply_t`, `back_t` and
  others). Each panel is a body from its own fully defined sketch, located from the cabinet's datums and identified by the feature
  that made it (P46); its material, grain axis and edge banding are stored in the custom property `swmcp_panel:<feature>`.
- **W2 32 mm system.** `Ft.LineBore` makes one located hole and a linear pattern whose count is an equation with `int()`, so the
  row follows the panel; `Ft.HingeCup` places hinge cups. Every value is a parameter.
- **W3 Cut list.** `sw_inspect cutlist`, and `sw_export` with `table: "cutlist"`: identical bodies grouped, L × W × T in each
  panel's own frame, material, grain and banding. The grouping is the server's own, not the SOLIDWORKS weldment cut list.
- **W4 Panel DXFs.** `sw_export dxf_mode: face` per body: the outline on `CUT`, the holes on `DRILL_<d>_D<depth>` layers, bores
  from an edge or the other face in a sidecar `<panel>.holes.csv`, and a 1:1 check per panel.
- **W5 Assembly from the master.** `Cab.Assemble` saves the bodies as parts plus an assembly, the components fixed where the
  master puts them, with mates only for moving parts such as doors. The saved parts refer only to the master (R5's `top-down`
  waiver). `Cab.Follows` checks that every component followed a change.

### X. Assemblies (FR9; `lib/Asm.cs`, `lib/AsmRead.cs`)

An ordinary assembly the user can edit, built by intent, read back and checked. T9 passed on 2026-12-14; I8 lists what is open.

- **X1 Components.** `Asm.Insert(path, name)` adds a part at a transform and names the instance. The first component is fixed at
  the origin (M25). A file the server did not create is inserted read-only and never saved. Built and tested (t28).
- **X2 Mates by intent.** `Asm.Mate.Coincident`, `Concentric`, `Distance`, `Angle`, `Parallel`, `Width` and `Lock`, each named by
  purpose and bindable to a parameter, to datums or named faces (R28). `Close` checks the assembly as `Sk.Close` checks a sketch:
  every component fully placed, no mate in error; a conflicting mate is deleted and both mates are named. Built and tested (t28).
- **X3 Read-back.** `sw_inspect` on an assembly lists the components (instance, file, fixed or floating, fully placed or what is
  free, position) and the mates (name, type, both entities, value, binding, status). Built and tested (t28, t29).
- **X4 Interference and clearance.** `sw_check interference` on the open assembly lists each interfering pair with its volume
  (coincidence counts as touching). `sw_check clearance` with `min_mm` gives the smallest distance between each pair and flags the
  pairs under the minimum. A part can also be checked against another part without an assembly. Built and tested (t29, t26).
- **X5 Shared parameters.** One equation file per project, linked into every part and the assembly (M26), holds every shared
  value. `Par.Share`, `Link`, `Refresh`, `Unlink`, `LinkTakeOver` and the same `sw_parameters` actions are built and tested for
  parts (t25); `Asm.LinkAll` links an assembly's parts. Open: P93, and `sw_parameters set` writing the file.
- **X6 Save and deliver.** `save_as` of an assembly saves the assembly only. `deliver` copies it with its server-created
  components by Pack and Go into one project folder; the user's own component files stay where they are. Built and tested (t29).
- **X7 Views.** `sw_render` on an assembly fits all components; `components: [...]` shows some and hides the rest without changing
  anything saved. Built and tested (t29). An exploded view is open.

### Y. Making kit (FR10)

Every item is generic: standard sizes and tables, no stock list, no personal paths (M28, R29); Toolbox and Smart Fasteners are not
used (M30). Y1 to Y5 were written on 2026-12-14 after probes P81 to P89; their tests (t30, t31, T10, T11) are open.

- **Y1 Vendor parts by part number** (`lib/Vendor.cs`). `Asm.InsertVendor(pn, name)` finds `<PN>_*.SLDPRT`, or a STEP, in the
  vendor library folder (`vendor_root`) and inserts it read-only; a missing file fails; the server never downloads (M29).
  `sw_inspect components` shows vendor, part number and description. `deliver` refuses to copy vendor files.
- **Y2 Mating vendor and imported parts.** A part with no named faces is mated through `comp.Cyl(dia)` and `comp.FlatAt(axis,
  end)`, which find a face by its shape; the mate records how the face was found (R28).
- **Y3 Holes.** Beside `Ft.Cbore`: `Ft.Clear(size, fit)`, `Ft.Csk(size)`, `Ft.Tap(size, depth, threadDepth)`, and `Ft.Insert(size,
  kind)` for heat-set inserts. Each hole names its axis face and its seat, so mates go to named faces.
- **Y4 Fastener wizard** (`lib/Fast.cs`). `Fast.Holes()` reads every hole of an assembly. `Fast.Plan(hole, head, end, material)`
  finds the coaxial holes, measures the clamped stack, adds the thread engagement and picks the shortest standard length that
  fits. `Fast.Place(plan)` inserts and mates screw, washer and nut and checks interference. Stock is compared outside the server.
- **Y5 Fastener and insert tables** (`lib/FastTable.cs`). Metric and inch socket screws, nuts, washers, ISO 273 clearances,
  counterbore and countersink sizes, heat-set insert pilots and standard lengths, as C# tables that name their sources. A row
  marked CHECK is not yet confirmed from two sources.
- **Y6 Appearances and materials.** `Ft.Material`, `Ft.Color` and `Ft.Appearance` on a part, body, face or feature; `Asm.Color`
  and `Asm.Material` at component level, which corrects a vendor part without writing its file. Open (P84).
- **Y7 Sections.** Assembly section renders work (P85). Open: `sw_check thickness` (ray or section, P86); drawing sections.
- **Y8 Bill of materials.** `sw_inspect bom`: count, description, vendor and material per part number; CSV by `sw_export`. Open.
- **Y9 Sizing rule** (M27). The rules text, 5.1 and the recipes say that only key sizes become variables; R7 notes only names with
  the same purpose; a variable that drives one dimension gets an INFO line. Open.
- **Y10 Configurations.** `Cfg.Add`, `Cfg.Activate`, per-configuration values, suppression; `Ft.Sweep`, `Ft.Loft`. Open (P87).

### Z. Experience gaps (review of 2026-12-14)

Gaps found by reading the code as a maker and as a stranger installing the tool; nothing here was run. Open unless stated.

- **Z1 Units.** Partly built: `sw_session new` sets a new document to MMGS, `sw_session units_mm` converts a server-created one,
  and the measured summary prints a UNITS line when a document is not in mm (P90). Open: template settings in `sw-mcp.json`.
- **Z2 Hole alignment.** `sw_check holes` on an assembly: facing holes off axis, holes with no partner, size mismatches.
- **Z3 Measuring.** `Pick.Distance`, `Pick.Angle`, `sw_inspect measure`; mass with material and density; centre of gravity.
- **Z4 First build path.** Guide topics `start` and `errors`; `sw_session new {name, project}` creates, saves and loads the host.
- **Z5 Clearance by face pairs.** Facing face pairs with gap, area and direction, so a lid modelled size on size is flagged.
- **Z6 Fits.** A cited fits table, fit parameters from a test coupon, tolerances on dimensions, a guide topic `printing`.
- **Z7 Export for printing.** One file per body, component or variant; mesh quality; a 3MF mesh check. Partly written (F4).
- **Z8 Footprints.** A cited table of common mounting patterns, and `s.Footprint(name)` to draw one.
- **Z9 Dialogs and cancel.** Report a dialog that opens during a call at once; progress notifications; a cooperative cancel.
- **Z10 Text, logos and outlines.** Sketch text, emboss, engrave; a DXF, SVG or picture as a rough sketch; wrap on cylinders.
- **Z11 Multibody work.** Feature scope, body names, split, mirror, move and copy body, scale, save bodies as parts.
- **Z12 Checks along a build direction.** `sw_check print` (overhangs, bridges, thin walls) and `sw_check machining`.
- **Z13 Tool description size.** Hold each description near 1,200 characters; move the rest into guide topics per tool.
- **Z14 A local project folder (done).** `project_root` defaults to `Documents\sw-mcp-projects`, created on first deliver, so
  deliver works with no configuration. The repository assumes local storage: no aliases, no client paths (4.14).
- **Z15 Safety defaults.** Partly built (2026-12-14): `serve-http` listens on 127.0.0.1 unless told otherwise, and `locked_flags`
  in `sw-mcp.json` makes a host refuse `user_file_ok`, `allow_out_of_process_sketch` and `discard_user_changes` (README, Host
  settings and Security). Open: tool annotations; a restricted script mode; a limit on where `sw_export` and `save_as` write.
- **Z16 Publishing readiness.** A changelog, examples, offline tests in CI, a lint over the docs and the served text.
- **Z17 After install.** `sw-mcp.exe doctor` and `selftest`, a section on connecting a client, an uninstall script.
- **Z18 API help links.** Each `sw_api_docs` line links to its help page; a guide query over the public findings.
- **Z19 Enclosure kit.** Lip and groove, screw and insert bosses, standoffs, snap hooks, vents, and a recipe.
- **Z20 Bought parts as STEP.** A one-call insert with conversion, a reference body in a part (G2), move face, a hole list.
- **Z21 Drawings library.** Sheets, views, sections, details, dimensions, notes, a bill of materials, `sw_check drawing`.
- **Z22 Router and laser parts.** A layered face DXF outside cabinets, dogbones, tab and slot joints, a sheet of several parts.
- **Z23 Everyday features.** Rib, draft, thin extrude, full-round fillet; curve, sketch-point and fill patterns.
- **Z24 Sheet metal.** Flange width, offset and relief choice; converting a solid to sheet metal.
- **Z25 Records.** A property writer, a one-call release package, a journal per document.
- **Z26 Long sessions, crashes.** Memory and handle counts in `sw_status`; a recover action; `sw_dialog` refuses licence dialogs.
- **Z27 User profile.** Conventions and machine limits in `sw-mcp.json`, and a guide topic for them.
- **Z28 Non-English SOLIDWORKS.** Resolve the base planes by position and default names by feature type.
- **Z29 Assemblies after the first build.** Remove, replace and pattern components; limit mates; a motion sweep; a checkpoint.
- **Z30 Curves, threads and frames.** Splines and ellipses with handles, a helix and a thread, a 3D sketch, a tube on a path.
- **Z31 Start SOLIDWORKS from a session.** `sw_session start` may launch SOLIDWORKS only where the owner allowed it for that host;
  at a sign-in window it stops, presses nothing and tells the user. Until then ground rule 1 holds.

## 8. Acceptance tests

Tests run against a live SOLIDWORKS on scratch parts they create, one file at a time (ground rule 7; `README.md`, Tests).

**The bracket brief** (t12 to t18, T2, T3, T5, T6). An L-bracket, Y up, base leg on the Top Plane: `leg_a` 60, `leg_b` 40, `width`
50, `thick` 4, `hole_d` 4.5, `hole_inset` 10 (four holes in the base leg), `slot_w` 5, `slot_len` 15, `slot_n` 2, `slot_pitch` 20
(slots in the upright), `fillet_r` 3, `edge_c` 0.5. Expected: a box of 60 × 40 × 50 and `Expect.Holes(4.5, 4)`. Flex ranges:
`leg_a` 40 to 90, `leg_b` 30 to 60, `width` 30 to 80, `thick` 3 to 6, `hole_d` 3.4 to 5.5, `slot_n` 1 to 3.

| Test | What it builds and what passes it | Status |
|---|---|---|
| T1 | A cover plate with counterbored screw holes and insert bores, rebuilt as a native parametric part. Every sketch is fully defined with no Fixed relation, every dimension is named, health is clean, the volume is within E2's tolerance, `sw_check compare` against a reference STEP from another CAD system leaves nothing either way, and flex rebuilds cleanly. | passes |
| T2 | Round trip. Server A builds the bracket and restarts. A second server plays the user: a dimension, a fillet, a rename, a deleted relation, a variable and a new rough sketch. A's next call names all six changes. | passes; parked with D5b |
| T3 | The bracket from its brief only: health clean, box and holes as expected, flex over the brief's ranges, the outline within 40 lines. | passes |
| T4 | The user's hands-on check. The user opens a delivered part, edits sketches, dimensions and variables, and says whether it is built the way a modeler would build it. It runs at phase checkpoints; later rounds add a rough sketch the user draws, a flat DXF in the user's CAM with a test bend, an analysis run, and a cut list in the router CAM. | run for Phases 1 to 4; open for the later phases |
| T5 | Rough takeover on a delivered bracket. The new sketch is reported, read and adopted on a checkpoint; `Rib profile` closes fully defined; the rough sketch is kept (R24); a restore brings back the rough-only state. | passes |
| T6 | Iteration loop. Three requests worded as a user would word them, each done in place in one call or a short script. Every feature id is unchanged, each result is at most 30 lines plus one image, and the three take under 60 s. | passes |
| T7 | A formed sheet-metal mount with a hole pattern, two side flanges and two bent tabs, located from a reference body, with its flat DXF, bend list and a STEP with face map (FR4, FR5 and FR6 together). | open (Phase 6) |
| T8 | One base cabinet: sides, top, bottom, back, a shelf and a door on two hinge cups, with line boring on both sides. A height change re-flows every panel and the hole count, and the cut list, the panel DXFs and the assembly follow. | written; run open |
| T9 | A camera module assembly: five printed parts and a reference block, mated to their datums, with the duplicated variables moved into one linked equation file. Every component is fully placed, there is no interference, clearances are at or above the printed-fit rule, and one shared value rebuilds every part. | passed 2026-12-14 (6 components, 15 mates); see I8 |
| T10 | A vendor part by part number. A screw's CAD file is placed in the vendor library folder, inserted with `Asm.InsertVendor`, mated concentric and seated. It is fully placed with no interference, the BOM line carries description and vendor, and `deliver` refuses to copy the vendor file. | open |
| T11 | Fasten a module. `Fast.Holes`, `Fast.Plan` and `Fast.Place` fasten every screw hole of the T9 assembly with screws, heat-set inserts and nuts from standard sizes. Every fastener is fully placed, there is no interference, and the BOM is complete. | open |

The regression and feature tests (`tests/tNN_*.py`). Every phase keeps `t01` to `t08` passing.

| Test | Covers |
|---|---|
| t01 | a plate with a hole built from dimensions, a dimension change, a deliberate break, an export |
| t02 | dimension edits: a good change, one that breaks the rebuild and is reverted, global variables |
| t03 | a drawing with standard views, the model's dimensions read back (J1), a PDF |
| t04 | a call blocked by a modal dialog comes back with the dialog described, and `sw_dialog` clears it |
| t05 | a script that fails halfway leaves the part as it was |
| t06 | the user-file guards, on scratch copies that stand in for a user's files |
| t07 | the repair-round guards: save prompts, assemblies that reference a user's part, dimensions in a referenced part |
| t08 | `sw_exec` inside SOLIDWORKS through the host, and the refusal of sketch scripts once it is unloaded (installed build only) |
| t09 | the library in `sw_exec`: A1 to A6, B1, B3, C1, D1, and the equation restore (4.9 a) |
| t10 | the rest of A2, model references (P14), A7 on a sketch a feature uses, 4.9 b |
| t11 | parameters: B1 to B6, D2, D3, `Ft.Edit` |
| t12 | the bracket built with C1 to C6; C11 delete and suppress; B4 |
| t12c | C7 bodies, G1, E5 compare |
| t12e | E2 expectations |
| t12f | E3 flex |
| t12g | C1's other end conditions, F3 the print coordinate system, G3 deliver |
| t13 | D4 outline, D6 selection, D9, D8 on a clean sketch, D7 renders |
| t14 | E1 health: a clean part, then one variant per ERROR class |
| t15 | H1, H2, F1, F2, C10, I1 to I3 |
| t16 | A8 and the intent notes (R7, R17, R19, R20, R22, R23) |
| t17 | K1, K2, K3, D5a's `Changed:` lines, the guide topics `iterate`, `adopt` and `outline` |
| t18 | a planted rough sketch: D9, D8, D7, A9, R24, C11's tree calls |
| t19, t19a | sheet metal: N1 to N5, R26, R27, inch parameters |
| t20 | F4 to F6 (open) |
| t21 | G2, G4, G5, R25 (open) |
| t22 | W1 to W5 on one scratch cabinet (written) |
| t23 | V1: `sw-mcp.json` and `SWMCP_*` overrides, the work-folder override, a project root that cannot be created, the defaults |
| t24 | C8 Hole Wizard and C9 Shell |
| t25 | the library fixes of 2026-12-12, and parameters shared between parts (X5) |
| t26 | the server fixes of 2026-12-12: the picture after a script, flex in inches, `save`, time limits, PNG files, interference, deliver folders |
| t27 | the HTTP server and the one-driver lock |
| t28 | assemblies through the library: X1 to X6, R28 |
| t29 | the assembly tools: X2 to X7 |
| t30, t31 | the making kit, library and tools (not written yet) |

`x01`, `x02` and the scripts in `tests/probes/` record what SOLIDWORKS does and stay out of the regression.

## 9. Phases, order and status

| Phase | Contents | Tests | Checkpoint | Status (2026-12-14) |
|---|---|---|---|---|
| 0 | Core probes P1 to P13 | `tests/probes/` | none | done 2026-12-11 |
| 1 | Library loading and its guard (4.1), script preferences (4.7), equation restore (4.9 a), A1 to A6 (A2's core), B1, B3, C1 blind and through all, D1, P17, P27 | t09 | a plate with two holes, every dimension bound to a parameter, delivered for T4 | done 2026-12-11 |
| 2 | The rest of A2, A7, A8, B2, B4 to B6, the rest of C1, C2 to C7, C11, D2, D3, E1, E2, E3, E5, E6, F3, G1, G3, 4.9 (b) and (c), P14, P18, P19, P21, P23, P26, P28 to P31, P47 | t10, t11, t12, t12c, t12e, t12f, t12g, t14, t16, T1 | T4 on T1 | done 2026-12-11. The first T4 reopened the sketch-intent rules (M3, M23, M24), settled in Phase 4 |
| 3 | V1 first, then the two-way loop: D5a, the second test server, I6, K1, K2, D9, 4.11, D7, D8, A9 with R24, C11's tree calls, D4, D5b, D6, K3, H1 with `iterate`, `adopt` and `outline` | t13, t17, t18, t23, T2, T5, T6 | T4: the user draws a rough sketch on a delivered part and judges the reading and the takeover | done 2026-12-11, T4 run. D5b (`sw_changes`) and the second-server harness are parked, kept as built, and 4.11 stays as the guard. FR1 now starts from a sketch the user draws, closes and names |
| 4 | Build features I: the fixes from T4, C8 Hole Wizard, C9 Shell, and T1 rebuilt with them | t12, t24, T1 | T4 on T1, second round | done 2026-12-12, T4 run |
| 5 | Sheet metal: N1 to N5, R26, R27, R14's sheet-metal names, inch parameters, the project folders (4.13), H1 `sheet-metal`, P39 to P42 | t19, t19a | T4: the flat DXF loads in the user's CAM, and a test bend sets `sm_k` and `sm_r` (M10) | built and tested 2026-12-12; the shop check is open |
| 6 | Analysis hand-off and references: E4, F4 to F6, G2, G4, G5 (4.12), R25, H1 `analysis` and `references`, P20, P43 to P45 | t20, t21, T7 | T4: an analysis run consumes the STEP and the face map, and a part is checked against a scan reference | deferred 2026-12-12, not started (F4's `bodies` came forward with Phase 8) |
| 7 | The rest: F1, F2, C10, H1's remaining topics, H2, H3, H4, I1 to I3, J1, P15, P16, T3 | t03, t15, T3 | T4 on T3 | done 2026-12-12 (full regression 27 of 27); T4 open |
| 8 | Cabinets: W1 to W5, H1 `cabinets`, P46 | t22, T8 | T4: the cut list and the panel DXFs load in the user's router CAM | in progress 2026-12-14: P46 run; library, cut list, exports, guide topic and both tests written; live runs and T4 open |
| 9 | Second host: V2, P61 to P66 (V1 and H4 first, if not done) | the whole suite and t23 on the second host | T4: the user edits there a part that was built and delivered on the first host | gated on the owner's decision to add a host; not started |
| 10 | Assemblies: P70 to P75 first, then X1 to X7, R28, H1 `assemblies`, M25, M26 | t28, t29, T9 | T4 on T9 | built and tested 2026-12-12 (t28, t29); T9 passed 2026-12-14 with two problems open (I8: P93, P94); T4 open |
| 11 | Making kit: P81 onward first, then Y9 and Y5, then Y1 to Y4, Y6 to Y8, Y10, R29, H1 `fasteners` and `vendor-parts` | t30, t31, T10, T11 | T4 on T11 | in progress 2026-12-14: P81 to P89 run; Y1 to Y5 written; Y6 to Y10 open; tests not written |

Outside the phases (2026-12-12): network access (section 7 V, t27) and field-report fixes (t25 library, t26 server).

Why this order: the two-way loop (FR1 to FR3) comes before the shop work because every part benefits from it, and within Phase 3
the reader (D5a, D8) and the undo (K1) come before adoption. V1 opens Phase 3 because checkpoints and snapshots are stored under a
hash of the canonical document path (4.14). Sheet metal comes before references and the analysis hand-off, which share the body
registry (G5). The owner can pull any item or phase forward.

## 10. Decisions

Each row is a decision the owner took or a default that holds until the owner says otherwise.

| # | Topic | Decision |
|---|---|---|
| M1 | Up axis for new parts | SOLIDWORKS-native Y up with the base sketch on the Top Plane; prints go through the `Print` coordinate system with Z up (F3). |
| M2 | Naming | Parameters and dimensions in `snake_case`; features and sketches in sentence case with spaces; tools match feature names loosely (D4). |
| M3 | Holes | Hole Wizard for counterbored and tapped fastener holes, placed on sketch points (C8); plain cuts concentric with their holes where Hole Wizard cannot give the size. |
| M4 | Part template | The user's default template, in millimetres; `sw_session new` sets MMGS and says so (Z1). |
| M5 | Publishing | Published under the MIT licence, copyright "The sw-mcp authors". Publishing is the owner's step, and nothing private goes into the tree (ground rule 4). |
| M6 | Adopting a rough sketch | Alongside: the client draws a new, fully defined sketch and keeps the user's exactly as drawn (R24), after a checkpoint. The user's sketch is re-profiled in place only on request. |
| M7 | Build at once or wait | Build at once, on a checkpoint, when the result is one new feature or one new profile. State the reading and wait when existing features change or the topology is unclear. Splines are redrawn as lines and tangent arcs and listed. |
| M8 | Light result and checkpoints | One 800 × 600 image of the changed area per editing call, never a four-view sheet. Checkpoints in `<work_dir>\checkpoints` on the host that took them, the last 20 per document, never in the project folder. |
| M9 | Sheet-metal scope and licence | Base flange, edge flange, sketched bend and flat pattern; miter flanges, hems, jogs, lofted bends and forming tools stay out. On a non-commercial licence the DXF watermark is reported and never stripped, and commercial work needs a commercial seat. |
| M10 | Bend data until a test bend | `sm_k` = 0.44 (air-bent mild steel runs about 0.42 to 0.45) and `sm_r` = `sm_t`, both flagged as placeholders in every bend list until a test bend sets them. No gauge tables. |
| M11 | Brake tooling data | None is built in. The die opening, the rating and the rated length are given in the call; otherwise N5 prints `tooling unknown`. |
| M12 | Scan references | STEP only: a fitted body or a reduced faceted mesh. Meshes are not imported. |
| M13 | Parameters in inches | Allowed (`Sm.SetIn`); `Par.Get` stays in mm. |
| M14 | Cabinet master | One multibody master part holds the parameters and gives the cut list and the panel DXFs. The assembly is saved from its bodies, with mates only for moving parts (W5). Bore depth and CAM layer names follow the user's hardware and CAM. |
| M15 | Where shop and analysis files go | `sw_export` writes into the delivered part's folder in the project folder, in `plasma\`, `fea\` and `cnc\`, and never replaces a file it did not write (4.13). |
| M16 | Order of sheet metal and references | Sheet metal first (Phase 5), references after (Phase 6). |
| M17 | Unsaved user changes before an edit script | The server checkpoints the saved file, then saves the open changes into it, and the result says so (4.9 b). |
| M18 | Windows user on a second host | One Windows user runs SOLIDWORKS and the server in one session. Which account that is: local to the first installation; not part of the published tool. |
| M19 | The project folder on a second host | The same project root path on every host, so recorded paths and assembly references stay valid. |
| M20 | Source on a second host | Local to the first installation; not part of the published tool. A published build is installed with `install.ps1`. |
| M21 | A delivered part on another host | A list of delivered paths kept in the project folder, so that a path listed there counts as server-created on any host. Open. |
| M22 | The desktop on a remote host | No automatic logon: the user signs in and leaves the session connected while the client works. |
| M23 | A new part's origin | At the part's centre: the base sketch is a centre rectangle or a circle on the origin. A corner origin only where a mounting corner is the functional datum. |
| M24 | Names on parts the client builds | Purpose names stay, so that the client and the equations edit by name. On a part the server did not create, R6 and R14 report one INFO count line instead of a NOTE per name. |
| M25 | How components are placed | The first component is fixed at the assembly origin, and every other one is placed by mates to datums until it is fully placed (X2). Cabinets keep their own default: fixed, with mates only for moving parts. |
| M26 | A module's shared values | One equation file per project, linked into each part and the assembly (X5). There are no in-context references to break, and each part still opens and rebuilds alone. |
| M27 | Which sizes are global variables | A dimension stays in its sketch under a purpose name. A variable is for a key size only: one that drives several features or sketches, is shared across parts, sets a fit to something outside the part, or is one the user will vary. Sizes tied inside one sketch use relations (Y9). |
| M28 | What the published server may carry | Generic standard sizes only: no stock list, no personal data, no vendor files (R29). Stock is managed outside the server. |
| M29 | How vendor parts reach a model | The server never fetches from a vendor. A vendor's CAD file is downloaded outside the server, by the user or by the client's browser, into `vendor_root`, and is inserted read-only (Y1). |
| M30 | Toolbox and Smart Fasteners | Not used: no API inserts them, and their parts may not open on every seat. The fastener wizard uses vendor files or generated bodies. |

## 11. Risks

| Risk | Mitigation |
|---|---|
| A dimension call opens the value dialog or the "make driven?" prompt and blocks SOLIDWORKS' main thread | 4.7; `Sk.Begin` refuses otherwise |
| A COM call faults SOLIDWORKS (`AddRelation` did, and so did a plain `object[]` of COM objects) | Ground rule 8; relations by selection (4.8); `DispatchWrapper[]` for arrays of COM objects; probes before first use; the server-side preference restore |
| Relations or dimensions move geometry | 4.3, `expect:`, a status check after every call |
| A failed script leaves equations or sketch edits behind; a deleted feature breaks the equation table | 4.9 |
| The library grows the compile time | P17 (0.5 s per script); a precompiled DLL if it passes 1.5 s |
| A sketch script runs out of process when the host is not loaded | 4.1's guard, ground rule 5 |
| The licence session ends while SOLIDWORKS sits idle | Work in sessions; save scratch parts; never restart SOLIDWORKS from a session (ground rule 1) |
| The client misreads a rough sketch and builds the wrong shape | The one- or two-line reading first; a checkpoint before the adopt; both sketches rendered together (D7); ask first when existing features change (M7); the user's sketch kept (R24) |
| A change report says "edited" when nothing changed, or misses an edit | Fingerprints to 1e-6 mm, stable across rebuild and reopen (P32); stamps only as a gate (D5a) |
| The user and the client edit the same file at once | 4.11; restore refuses when the file changed since the server's last call (K1) |
| A restore throws away the user's edits | K1: refused unless the user asked, and the current state is checkpointed first |
| An edit that breaks the rebuild opens a dialog and blocks SOLIDWORKS in-process | The server turns that option off around scripts and edits (4.7, P38) |
| A script leaves the rollback bar up | The server rolls to the end after every script (C11) |
| A new feature, folder, material or reference call faults in-process | Ground rule 8: first use on a saved scratch part, from a probe |
| A feature area is not licensed on the seat (sheet metal, the weldment cut list, Toolbox) | Probes prove it first (P39, P46); otherwise the item is marked unavailable (M30) |
| A wrong K-factor or radius gives a wrong flat blank | The placeholder is flagged in every bend list; a test bend calibrates it (M10); N3 checks the DXF against a hand-worked flat |
| Bend lines land on the wrong layer or are missing from the DXF | N3 rewrites the layers from the API's bend lines and counts them against N4 |
| A bend read leaves the part flattened | N4 folds it again in a `finally` and checks the folded state |
| Large scan STEPs slow every rebuild, measure and render | Reduce the scan first; G5 keeps references out of mass properties |
| Analysis faces do not match after the STEP export | Faces are matched by geometry, and split periodic faces are summed by area (F5) |
| A file saved in a newer release is opened on a host with an older one | `sw_status` prints the revision; a second host starts at the first host's release (V2) |
| A host without a GPU: software OpenGL makes renders slow or blank | P61 to P66 measure first; time budgets are recorded per host |
| A remote desktop session is disconnected, minimised or locked while the client works | M22; a capture failure says the desktop is not available (V2) |
| The server runs elevated or as another user and finds no SOLIDWORKS | One user (M18); only `register-host.ps1` runs elevated; `sw_status` and deliver name the cause (V1) |
| Two SOLIDWORKS trees after an upgrade, and the build takes the older interop | `build.ps1` takes the newest and prints it (V1) |
| A network project folder does not answer, and every `sw_status` waits on it | The reachability check gives up after 2 s (V1) |
| An HTTP port open to a network | A bearer key, a firewall rule for named addresses only, no requests with an `Origin` header (V1); Z15 |
| A long test session exhausts memory | `drive.py` stops at a committed-memory threshold; restart SOLIDWORKS between long sessions (`README.md`, Tests) |

## 12. Appendix: API facts verified on the first install

From the first builds and the probes (`docs/PROBES.md`). `docs/guide/api-quirks.md` has more.

- **Planes and sketch axes:** Front Plane XY, normal +Z (sketch x = X, y = Y); Top Plane XZ, normal +Y (sketch x = X, y = −Z);
  Right Plane YZ, normal +X (sketch x = −Z, y = Y). Sketch creators take sketch coordinates in metres.
- **Builder mode:** draw with `AddToDB = true` and `AutoInference = false` (no automatic relations except those a composite
  creator builds in); lines that meet at identical coordinates share one point. Dimension with `AddToDB = false`.
- **Origin:** `SelectByID2("Point1@Origin", "EXTSKETCHPOINT", 0, 0, 0, append, 0, null, 0)`.
- **Relations:** select, then `IModelDoc2.SketchAddConstraints(id)`: sgHORIZONTAL2D 4, sgVERTICAL2D 5, sgTANGENT 6, sgPARALLEL 7,
  sgPERPENDICULAR 8, sgCOINCIDENT 9, sgCONCENTRIC 10, sgSYMMETRIC 11, sgATMIDDLE 12, sgATINTERSECT 13, sgSAMELENGTH 14, sgFIXED
  17, sgHORIZONTALPOINTS2D 25, sgVERTICALPOINTS2D 26, sgCOLINEAR 27, sgCORADIAL 28. An unknown id adds nothing and says nothing.
  Never call `ISketchRelationManager.AddRelation`. Dimensions also appear as relations (1 distance, 15 diameter).
- **Status:** `ISketch.GetConstrainedStatus()`, `ISketchSegment.Status`, `ISketchPoint.Status` (`swConstrainedStatus_e`: 2 under,
  3 fully, 4 over, 5 no solution, 6 invalid). They are current after every call and readable after the sketch is closed.
- **Dimensions:** `AddDimension2`, `AddHorizontalDimension2`, `AddVerticalDimension2`, `AddDiameterDimension2`,
  `AddRadialDimension2` with the entities selected; the text position is in model coordinates; types 2, 11, 12, 6, 5.
  `IDimension.Name` sets the purpose name; `FullName` is `name@Sketch@<doc>.Part`; `doc.Parameter("name@Sketch")` finds it.
- **Equations:** `IEquationMgr.Add2(-1, text, true)`, never `Add3`; it returns the index or −1 and refuses names that do not
  exist. Units and `'comments` are kept; `get_Value` is in document units. A linked dimension reads DrivenState 1. A rename
  rewrites the equation text. Deleting a feature whose dimension is linked disables the table (rebuild error `Equations`).
- **Feature dimensions:** `GetFirstDisplayDimension` on an extrude gives its depth first, then the sketch's dimensions.
- **Editing:** select the sketch feature, `IModelDoc2.EditSketch()`, change, `InsertSketch(true)`. Ids from `GetID()` (an
  `int[2]`) stay stable across edits and across a save and reopen.
- **CheckFeatureUse:** types 3 boss, 11 cut, 6 revolve; results 0 OK, 6 wrong open profile, 1 self-intersection.
- **Extrude:** `FeatureExtrusion3` with `T0 = 3` (a start offset; `FlipStartOffset` for a negative one) extrudes along the plane
  normal. **Cut:** `FeatureCut4` runs against the normal from its start, so a cut between heights s0 < s1 uses a start offset at
  s1 and a depth down to s0. Through all both: `FeatureCut4(false, ..., 1, 1, ...)`.
- **Planes:** offset `InsertRefPlane(8 | (d < 0 ? 256 : 0), |d|, 0, 0, 0, 0)` with the base selected; angle `InsertRefPlane(4, 0,
  16 | (a < 0 ? 256 : 0), |a|, 0, 0)` with axis and plane selected. `DeleteSelection2(0)` deletes unprompted.
- **Revolve:** `FeatureRevolve2(true, true, false, cut, reverse, false, 0, 0, angle, 0, false, false, 0, 0, 0, 0, 0, true, true,
  true)`, right-handed about the centreline from its start to its end.
- **Chamfer on selected edges:** `InsertFeatureChamfer(4, 1, width, angle, 0, 0, 0, 0)`.
- **Combine:** `InsertCombineFeature(op, null, null)` with the bodies selected: subtract 15902 with the main body on mark 1 and
  the tools on mark 2; add 15903 with every body on mark 2.
- **Temporary bodies:** `IModeler.CreateBodyFromBox3`; `IBody2.Operations2(15901 | 15902 | 15903, tool, out err)`;
  `CreateFeatureFromBody3(body, false, 1)`.
- **Transforms:** a `MathTransform` array is `[R (9, rows), t (3, m), scale, 3 unused]`, and p' = p · R + t.
- **COM arrays** go as `DispatchWrapper[]`: a plain `object[]` made `CreateMate` return null, `RayIntersections` fault (P71, P86).
- **STEP import** (`LoadFile4`) splits multi-lump bodies.
- **Volume:** the document-level `IMassProperty2` is the reference (E6); a large merged body read about 1 ppm off at body level.
- **Mesh:** there are no mesh reverse-engineering calls; STL is export only.
- **Preferences** before any probe on the first install: toggles 9, 10, 100, 101 and 249 on. `Exec` handles 10, 100, 101, 477 and
  animation speed 38 around every script (4.7).
