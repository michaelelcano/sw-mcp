# Phase 0 probe results (SOLIDWORKS 2027 SP0, revision 35.0.0, in-process host SwMcpHost 1.1.0)

Run 2026-12-11, 11:55 am to 12:30 pm PST, on scratch parts in `<work_dir>\probes\`. Scripts are in
`tests/probes/` (run with `tests/drive.py`); `common.py` holds the shared helpers and the RESTORE step that every probe ends with.
Every result below was read from SOLIDWORKS output in that run, not from documentation.

## Faults

- **`ISketchRelationManager.AddRelation(new object[] { line }, 4)` raised an AccessViolationException inside SOLIDWORKS** (p02, 11:59 am
  PST). The host caught it; SOLIDWORKS stayed up. Do not call `AddRelation` or `IAddRelation`. Relations go through selection and
  `IModelDoc2.SketchAddConstraints` (below).
- **A native fault skips the script's own `finally` blocks.** Preference toggles 10, 100 and 101 and the sketch manager's AddToDB and
  AutoInference stayed changed until a separate call put them back. Consequence: preferences and sketch-manager state are set and
  restored by `sw-mcp.exe` around the script (Exec, through `Prefs`), never only by the script or the library.
- After that fault, 25 further scripts (sketches, relations, dimensions, equations, feature deletes) ran without another fault.

## P12 sketch axes (ModelToSketchTransform)

| Plane | sketch x | sketch y | sketch normal |
|---|---|---|---|
| Front Plane | model +X | model +Y | +Z |
| Top Plane | model +X | model −Z | +Y |
| Right Plane | model −Z | model +Y | +X |

`ISketchManager.CreateLine` and the other creators take **sketch** coordinates (metres, z = 0).

## P5 origin

`doc.Extension.SelectByID2("Point1@Origin", "EXTSKETCHPOINT", 0, 0, 0, append, 0, null, 0)` selects the origin (selection type 25) and
`GetSelectedObject6` returns an `ISketchPoint` at (0, 0). It works inside an open sketch, as part of a multi-selection for
`SketchAddConstraints` and for dimensions. `"Origin"` and type `SKETCHPOINT` do not select it. The sketch's own `GetSketchPoints2()`
does not include the origin.

## P3 drawing modes (Top Plane, entities drawn at exact coordinates)

| Mode | automatic relations |
|---|---|
| AddToDB false, AutoInference true (default) | line from (0,0) gets Coincident to origin + Horizontal; every line gets H or V; rectangles their 4 H/V |
| AddToDB true, AutoInference true | lines get nothing; rectangles keep their H/V; center rectangle 2 Coincident (centre on diagonals). The center rectangle and the slot also snap to points of an earlier sketch drawn at the same place, 2 point-point Coincident each: references to that sketch (P1 rerun below) |
| **AddToDB true, AutoInference false** | **only what a composite creator builds in: corner rectangle 4 H/V, center rectangle 4 H/V + centre on both diagonals; polygon Tangent + 6 polygon relations (type 57)** |
| AddToDB false, AutoInference false, toggles 9 and 249 off | nothing, not even the rectangles' H/V; only the polygon keeps its Tangent + 6 polygon relations |

- Consecutive `CreateLine` calls whose end and start coordinates are identical share one sketch point in every mode (no Coincident
  relation is added; the point count drops).
- `CreateSketchSlot` adds 0 to 3 visible relations depending on mode (1 Horizontal by default; that plus 2 snaps to an earlier sketch with AddToDB and inference on; none with inference off); its internal shape constraints are not listed as relations. Build
  slots from lines and arcs instead.
- Builder mode: draw with AddToDB true and AutoInference false; create dimensions with AddToDB false.

## P2 relations by selection (`SketchAddConstraints`)

Every id below added exactly one relation of the type shown, on geometry already satisfying it (nothing moved):

| id | swConstraintType_e | id | swConstraintType_e |
|---|---|---|---|
| sgHORIZONTAL2D | 4 | sgCOINCIDENT | 9 |
| sgVERTICAL2D | 5 | sgCONCENTRIC | 10 |
| sgTANGENT | 6 | sgSYMMETRIC (2 points + centerline) | 11 |
| sgPARALLEL | 7 | sgATMIDDLE (point + line) | 12 |
| sgPERPENDICULAR | 8 | sgATINTERSECT (point + 2 lines) | 13 |
| sgSAMELENGTH (lines or circles) | 14 | sgFIXED | 17 |
| sgHORIZONTALPOINTS2D | 25 | sgVERTICALPOINTS2D | 26 |
| sgCOLINEAR | 27 | sgCORADIAL | 28 |

- `sgMERGEPOINTS` on two points at the same place added no relation record (the points merge).
- An unknown id (`sgNOSUCHTHING`) adds nothing and raises nothing: the library must check that the relation count grew.
- COM identity of `ISketchRelation` objects is not stable between two `GetRelations` calls. Identify a relation by content: type plus the
  `GetID()` of each entity in `GetEntities()`.
- Dimensions appear in `GetRelations(0)` as relations too: type 1 (DISTANCE) for linear, 15 (DIAMETER) for a diameter.

## P4 status

- `ISketch.GetConstrainedStatus()` updates after every relation and dimension while the sketch is open: 2 under, 3 fully, 4 over.
- `ISketchSegment.Status` and `ISketchPoint.Status` are swConstrainedStatus_e values and track the same way (all 3 when fully defined; the
  line and one end point 4 after an over-defining Vertical). Readable after the sketch is closed, through `IFeature.GetSpecificFeature2()`.
- Status 3 with nothing dimensioned in the odd modes of P3 has a cause (P1 rerun): in the default mode Coincident to the origin +
  Horizontal fixes line A and its start; with AddToDB and inference on, the entities snapped to another sketch's points read 3, because
  another sketch's geometry counts as fixed. In builder mode nothing reads 3 until it is defined.

## P1, P6 dimensions

- With toggle 10 (swInputDimValOnCreate) off, `AddDimension2` and the typed variants return an `IDisplayDimension` with no dialog.
- **The text position is in model coordinates** (passed (30, 0, 5) on the Top Plane; annotation `GetPosition()` read (30, 0.1, 5) mm).
- Types (`IDisplayDimension.Type2`): `AddDimension2` on a line 2 (linear), `AddHorizontalDimension2` 11, `AddVerticalDimension2` 12,
  `AddDiameterDimension2` 6, `AddRadialDimension2` 5, `AddDimension2` on a circle 6.
- Over-defining dimension: with toggle 100 off and 101 (driven by default) **on**, the new dimension comes back driven (DrivenState 1) and
  the sketch stays fully defined. With 101 off it comes back driving and the sketch goes over-defined (4). Toggle 100 on would show the
  "make driven?" prompt: never let a script run with 100 on. Toggles on this install before the probes: 9, 10, 100, 101, 249 all on.
- `IDimension.Name = "len"` gives `FullName` `len@Sketch9@p01_sketch.Part` (the document suffix is part of FullName; `doc.Parameter`
  accepts `len@Sketch9`).

## P13 CheckFeatureUse (`ref open, ref closed`)

| profile | BOSSEXTRUDE 3 | CUTEXTRUDE 11 | BASEREVOLVE 6 |
|---|---|---|---|
| rectangle + circle | 0, closed 2 | 0, closed 2 | 0, closed 2 |
| two joined lines (open) | 6 WrongOpen | 0, open 1 | 6 |
| bow-tie (self-intersecting) | 1 EntXEnt | 1 | 1 |

A cut accepts one open chain (P34: not two chains, a branch, or a loop plus a chain), so R4 for a cut must also require `closed > 0` when the intent is a pocket.

## P8 equations and global variables

- **`IEquationMgr.Add3(...)` returns −1 and adds nothing in-process, with any index or configuration option.** `Add2(index, text, true)`
  works; index −1 appends. `Add(index, text)` also works. The return value is the new index, −1 on failure; `Status` repeats the last
  result.
- Accepted texts: `"plate_w" = 140mm`, `"plate_t" = 6`, `"tilt" = 30deg`, `"n_holes" = 4`, `"bore" = 20mm 'bore for the bearing` (the
  comment is kept), `"half_angle" = "tilt" / 2`. Units are kept in the text; `get_Value` answers in document units (mm, degrees).
- An equation that names a variable or dimension that does not exist is refused (−1). So a broken equation cannot be added; it arises when
  something it names is deleted.
- Link: `"plate_wd@Base profile" = "plate_w"` and `"hole_x@Base profile" = "plate_w" / 2 - 10` work. **A linked dimension then reads
  DrivenState 1**, like a reference dimension; tell them apart with the equation table (and `IsReference()`).
- `SetSystemValue3` on a linked dimension returns 0 and changes the value until the next rebuild, which puts the equation's value back. So
  `sw_set_dimensions` on a linked dimension silently does nothing today (B6).
- Renaming a linked dimension or its sketch rewrites the equation text (`plate_wd@` → `plate_width@`, `Plate profile` → `Base profile`).
  Binding before the sketch is named is safe.
- Evaluate an expression: add `"__eval" = <expression>` with Add2, read `get_Value(index)`, `Delete(index)` (worked: 140 / 2 + 1 = 71).
- **Deleting a feature that owns a linked dimension** (`DeleteSelection2(0)` on the extrude `Plate`, no prompt) leaves its equation in the
  table, `EvaluateAll` returns −1 and the part gets a rebuild error `Equations`. (This entry first said it "marks every equation but the
  first Disabled": P47 shows `get_Disabled` reads that on a clean part too.) Any delete
  or rollback must first remove equations that name the features being removed.
- `DeleteSelection2(0)` on a reference plane with no children deleted it with no prompt in-process.

## P7, P9, P10, P11

- P7: see P8 (equations follow renames).
- P9: `GetFirstDisplayDimension` on an extrude returns its depth (`D1@Plate`) first, then every dimension of its sketch. Renaming the depth
  to `depth` works (`depth@Plate`). An offset plane has one display dimension `D1@<plane>` (its offset).
- P10: select the sketch feature, `IModelDoc2.EditSketch()`: the consumed sketch opens (status 3), entities, relations and dimensions can be
  added, `InsertSketch(true)` closes it, `EditRebuild3` true, the extrude follows.
- P11: `ISketchSegment.GetID()` and `ISketchPoint.GetID()` return `int[2]`. Existing ids stay the same after adding entities in an edit,
  after save, close and reopen. A new entity gets a new pair. Handle id format: type letter + `a.b` (for example `L1.1`).

## Phase 1 findings (t09, 2026-12-11, in-process host)

- P17: compiling a script with the whole library (`sw-mcp.exe compile`, process start included) takes 0.45–0.5 s, the same as a one-line
  script. No precompiled library DLL.
- P27: `SwLib.__ScriptFail`, thrown inside a library method, is reported by the loaded host as `Fail: <message> at line N: <the script's
  line>`, without "(inside helper ...)": frames in `#line "lib/<file>"` sources count as helpers. No host change, no fallback.
- A redundant but consistent relation (Vertical on a line already vertical through Perpendicular to a line Collinear with a horizontal
  one) is accepted: one more relation, sketch status unchanged (2, under defined), nothing in `GetRelations(2)`. A contradicting one
  (Horizontal on that line) gives status 4 and is removed again by the library. So the library catches conflicts, not redundancy.
- Two points of one sketch: `sgMERGEPOINTS` merges them (no relation listed); the library's `Coincident(point, point)` does that. Point to
  origin and point to curve get a coincident relation (type 9).
- Circle centres drawn at different places and then `Concentric`, `Coradial`, `Equal`, `Tangent` (line and circle), `Symmetric` (two
  points about a centreline), `AtIntersection`, `Midpoint` (point created on the line) each add exactly one relation of their type.
- An over-defining linear dimension comes back driven (toggles 100 off, 101 on) and the sketch stays fully defined; the library deletes it.
  No dialog opened in any t09 step (toggle 10 off around the script).
- Angular dimension text placed on the bisector towards the two lines' midpoints measures the acute angle (26.5651 deg for 1:2).
- A linear dimension made from one line reads back as a dimension between its two end points (`GetEntities` gives two points); `SkRead`
  names the line when the points are its ends.
- Restoring the equation table: deleting a changed global variable and adding the old text back fails (`Add2` returns −1) once another
  equation names that variable (it is broken in between) and leaves an `Equations` rebuild error. Rewriting the changed equation in place
  with `set_Equation`, then deleting only the equations the script added, restores it exactly (t09 run 2).
- A native center rectangle (t01's plate, `CreateCenterRectangle`) reads back as four lines with H/V relations, two construction diagonals
  and a centre point coincident with both diagonals: the same structure `Sk.CenterRect` builds.
- Building speed inside SOLIDWORKS: the relation test sketch (15 segments, 20 relations, no dimensions) took 3.4 s; the dimension test
  sketch (10 segments, 9 relations, 13 dimensions) 19 s; the checkpoint plate (2 sketches, 4 dimensions, 2 features) 19 s. Dimensions
  are the slow part; not yet looked into.

## Phase 2 findings (p07, t10, 2026-12-11, in-process host)

- P14 face sketches: on the top face (+Y) sketch x = model +X, y = model −Z; on the bottom face (−Y) y = model +Z. A dimension from a
  sketch point to a model edge is driving; the model edge comes back from `GetEntities` as an `ISketchSegment` whose `GetSketch()` names
  no sketch of the part (SkRead labels it "model edge (L0.1)"); a coincident to a model vertex is type 9 with an external point.
- Convert Entities: `SketchUseEdge3(false, false)` on selected model edges gives one "convert entity" relation (type 32) per segment.
  Selecting the face instead gives "offset edge" relations (type 16) and a 0 mm default-named dimension `D1`, so `s.Convert(face)`
  converts the face's edges one by one.
- P21 cuts from face sketches run into the material by default. `FeatureCut4` with end type 9 and the both-directions flag returns
  null; up to next (type 11) needs the direction flag set.
- P23: `RunCommand(1787)` (exit sketch, discard) opens "Discard changes to the sketch?" inside the host, so a failed `Sk.Edit` script is
  undone by closing the document without saving and reopening the saved file (DESIGN 4.9 b, `Exec.RestoreFromFile`; t10 passes it).
- A 0 mm horizontal or vertical dimension is refused by SOLIDWORKS (no dimension, no message); the library checks first and says to use
  Horizontal / Vertical.
- A drawing's sheet sketch reads as `ActiveSketch` while the drawing is active; `OpenSketch.Of` ignores it.
- Arcs: `CreateArc(cx, cy, 0, x1, y1, 0, x2, y2, 0, dir)` with dir 1 is counter-clockwise from the first point; dir −1 clockwise, and
  SOLIDWORKS keeps the given start. `Create3PointArc(start, end, mid)` works. `CreateTangentArc` shares its start with the previous
  line's end but adds no tangent relation: the library adds it.
- Polygon: `CreatePolygon(cx, cy, 0, px, py, 0, sides, true)` returns the lines plus a construction circle; the point (px, py) is a
  corner, and with inscribed = true the circle touches the flats (across flats = circle diameter). It adds a tangent and one "polygon"
  relation (type 57) per side. The library passes the corner for the wanted flat angle and fixes the flat with Horizontal / Vertical.
- Offset: `SketchOffset2(d, false, true, 0, 0, true)` on a selected chain adds the offset segments, "sketch offset" relations (type 47)
  and one dimension D1 = d. A positive distance went outward on a rectangle (t10: box −3..33 × −3..23 from 0..30 × 0..20).
- Automatic definition (retired 2026-12-11 with `AutoDefine`: nothing in a part comes from automatic dimensioning, R17; the Exec guard
  now refuses these calls, so p07 no longer runs as written; kept as a record): `FullyDefineSketch` adds relations and dimensions but never ties the sketch to the origin, whatever is passed as
  the horizontal and vertical datum (four forms tried). Relations from `FullyDefineSketch(..., false, ...)` (no dimensions), then
  `ISketch.AutoDimension2(1, 1, 1, 1, 1)` with the origin selected as `Point1@Origin` / EXTSKETCHPOINT with mark 6 (both datums), fully
  defines it. Autodim enums live in the swconst assembly: scheme baseline 1, ordinate 2, chain 3, centerline 4; placement above 1 /
  below −1, right 1 / left −1; status 0 = success.
- Preferences: a restore that ran while SOLIDWORKS was busy did not stick (toggles 10 and 100 stayed off after an orphaned call).
  Preferences are now put back with a read-back check, and one that did not stick stays in `pref-restore.txt` for the next call.
- License: SOLIDWORKS (Makers, 3DEXPERIENCE login) failed its license re-check exactly 4 h after start (9:46 am → 1:46 pm PST) with the
  network up: "Failed to check license(s) … session functionalities (except local save and close) are now unavailable" and "SOLIDWORKS
  Design will now close". Scripts still ran while the dialogs were open. Only the user can sign in again.
- Selection marks for the Phase 2 feature calls (revolve axis 16, fillet and chamfer edges 1, linear pattern direction 1 / 2 and
  features 4, circular pattern axis 1, mirror features 1 and plane 2, reference plane references 0 / 1) are from the API examples and
  are first checked by t12. `swDelete_Children` = 1, `swDelete_Absorbed` = 2.

## Not probed yet (moved to the phase that uses them, see DESIGN.md section 6)

P15 up axis, P16 feature description, P20 ClosestDistance on temporary bodies, P22 relation glyphs on a
closed sketch in a render (ran once and not answered, below), P25 deep snapshot time (P19 ran on 2026-12-11, below). P32 to P46 were added on 2026-12-11 for the feature requests (P32 ran on 2026-12-11, below); their research
leads are at the end of this file.

## P28–P31 A8 Missing (t16, live 2026-12-11, SOLIDWORKS 2027 SP0, in-process host)

- P28 trial semantics: a trial dimension on a free quantity comes back driving (`DrivenState` 2), moves nothing, and lowers nothing in
  `GetConstrainedStatus()` until the last freedom goes (then 3); on a determined quantity it comes back driven (`DrivenState` 1) with no
  dialog. `Sk.TraceMissing = true` prints every trial and its result.
- P28 entity status: a segment's own `Status` reads 3 as soon as its shape is fixed (a line's direction, an arc's centre and radius)
  while its end points still move, so a segment counts as pinned only when its points are 3 too. Before that fix the walk skipped the
  line-length and sweep trials and fell back to point positions: right count, wrong words.
- P28: a horizontal dimension from the origin to an arc's end at its extremum (a stationary direction) is accepted as driving, so the
  count stays exact while a label can name the odd quantity.
- P29 restore: every trial dimension and relation is deleted again, the snapshot compares equal (arc path, slot, loose circle).
- P30: `HorizontalPoints` with the origin is accepted and shows in `GetRelations`; `Horizontal` on a line that is already horizontal by
  the relations around it is accepted with nothing added (`added` empty), so the library takes "nothing added" as redundant.
- P31: 9 degrees of freedom on the 6-segment arc path in 1.8–2.1 s, under 1 s for the smaller sketches; no budget hit.
- Integer dimensions: a pattern count (`count@Holes`) is `swDimensionParamTypeInteger` (2) and `GetSystemValue3` returns the count
  itself, not metres. Par.Bind and SkRead.DimValue scale only types 0 (×1000) and 1 (rad → deg).
- `IRefAxis.GetRefAxisParams()` gives the two end points in either order (Front/Right axis came back running down −Y); the library
  reports an axis from the end that makes its largest component positive.

## P19 edit in place (t11, live 2026-12-11)

- `IFeature.GetDefinition()` as `IExtrudeFeatureData2` works for Extrusion and for the Instant3D cut type `ICE`; `SetEndCondition`,
  `SetDepth`, `BothDirections`, `ReverseDirection` then `ModifyDefinition(data, doc, null)` change it in place, keeping name, dimension
  names and children. Blind <-> mid plane and a reversed direction work without `AccessSelections`.
- `ModifyDefinition` returns false, with or without `AccessSelections`, when the result would fail: a through-all cut turned to one
  direction away from the body (removes nothing). The library says so and suggests reverse.
- Values (fillet radius, chamfer distance and angle, revolve angle) go through the named dimension (`SetSystemValue3`, then
  `EditRebuild3`); a linked one is unbound first and re-bound after, which moves the link to the end of the equation table
  ("equations reordered").
- After a save, close and reopen, SOLIDWORKS writes equations as `"w"= 120mm` (no blank before `=`); equation comparisons
  (`Measure.EqKey`) ignore spacing, else a 4.9 (b) restore reported every equation as changed.

## P18 mass-property accuracy (tests/probes/p18_mass_accuracy.py, live 2026-12-11)

- Exact part (100 x 50 x 10 block minus a d10 hole, 50000 - 250 pi mm3): `IMassProperty2` at `AccuracyLevel` 0 to 4,
  `IModelDocExtension.GetMassProperties2` at accuracy 0, 1 and 2, and `IBody2.GetMassProperties` all give 49214.60183660256 mm3.
- dock2 rear block (opened read-only, not saved): `IMassProperty2` at every level and `GetMassProperties2` at every accuracy give
  410139.49298505095 mm3; `IBody2.GetMassProperties` gives 410140.0018 mm3 (+1.24 ppm). Each call 0 to 27 ms.
- `AccuracyLevel` reads 2 on the saved dock file's first `CreateMassProperty2` and 0 on a new part; after a probe set it, a new
  instance read the changed value, so setting it changes document state. Never set it (E6).

## Cut from a sketch on a reference plane (T1, live 2026-12-11)

- Caveat to P9 ("the feature's own dimension comes first"): for a cut whose sketch lies on an offset plane, the new feature's display
  dimensions start with the plane's own (`offset@Top face plane`), then `D1@<cut>`, then the sketch's. `Ft.Make` failed with "the
  depth dimension was not found"; the fix walks the display dimensions for `D1@<name>@` (lib/Ft.cs, Phase 2 C1 rest).
- On that plane (normal +Y, at the part's top face), `FeatureCut4` with reverse false cuts down into the part (12.19 x 5.17 x 0.79
  removed 49.79 mm3); reverse true returns null.

## P26 export through a coordinate system (tests/probes/p26_print_cs.py, live 2026-12-11)

- `InsertCoordinateSystem` with the origin (mark 1), the Top Plane (mark 2, X) and the Right Plane (mark 8, Z) builds `Print`:
  X = model +X, Y = model -Z, Z = model +Y. Planes are accepted as directions; the marks read back 1, 2, 8.
- `GetCoordinateSystemTransformByName` ArrayData: rows 1 to 3 are the system's X, Y and Z axes in model coordinates, then the origin
  in metres (`Print` [1,0,0, 0,0,-1, 0,1,0, 0,0,0, 1, ...]; a probe system at the vertex (60, 4, 20): translation 0.06, 0.004, 0.02).
- The export frame is document string option 16 (`swFileSaveAsCoordinateSystem`), for STEP and STL alike. Setting it does not mark
  the document changed, and `""` puts it back. Document option 134 (`swExportOutputCoordinateSystem`) cannot be set (the call returns
  false); application 134 works but is global, so sw-mcp does not use it.
- STEP in `Print` is exact (box X 0..60, Y -20..0, Z 0..40 for the 60 x 40 x 20 L). STL in `Print` is translated to positive space
  (application toggle `swSTLDontTranslateToPositive` is off): sizes right, origin shifted (Y 0.2..20.2 here).

## Extrude type names and the draft flag (t12g, live 2026-12-11)

- `GetTypeName2` reads `Extrusion` for a part's first boss and `ICE` for a boss added to an existing body (and for every cut), so
  feature lines and `sw_inspect` show `[ICE]` for both.
- `FeatureExtrusion3` / `FeatureCut4` `Ddir1` true means the draft tapers OUTWARD. `Ft.Make` reads the side back through
  `IExtrudeFeatureData2.GetDraftOutward` and corrects it if it ever disagrees.
- Up to next, up to a plane, up to a vertex, offset from a face, a start offset and a second direction all build in place with their
  own named dimensions (`depth2`, `start`, `draft`); t12g chains every volume exactly.
- `sw_session deliver` to `<project_root>\projects\_sw-mcp-tests\` copies, reopens the delivered file
  and saves it there without error.

## P47 IEquationMgr.Disabled (tests/probes/p47_eq_disabled.py, live 2026-12-11)

- On a clean part with 6 equations that all drive it, `get_Disabled(i)` returns false for index 0 and true for every other index;
  `get_Suppression(i)` returns false for all. Changing `"pd"` (index 1, "disabled") through `set_Equation` still moved the geometry
  (volume 50000 → 60000). So `get_Disabled` does not say whether an equation drives anything: sw-mcp never reads it.
- `set_Disabled(2, true)` deleted that equation (`GetCount` 6 → 5, `"pt"` gone), left `"depth@Plate" = "pt"` naming a missing
  variable and a rebuild error `Equations`; `set_Disabled(2, false)` then acted on a different equation. Never call it.
- `EvaluateAll` returned −1 after a `set_Equation` that worked, and `Status` read 5 after a clean build: neither is a health signal.
  Broken equations show as a rebuild error `Equations` (GetWhatsWrong) and as names that no longer exist.

## P32 sketch fingerprint and change stamps (tests/probes/p32_fingerprint.py, live 2026-12-11)

- Ran in-process on a scratch part (a 40 x 30 x 10 block, an 8 mm through hole sketched on its top face, a loose two-line sketch on
  the Front Plane), on the Phase 3 server. The steps: two forced rebuilds, a save, a close and reopen in the same SOLIDWORKS session,
  base_t 10 -> 12, and a rename. Then a second server as the user (`SWMCP_TRACK=read`) renamed Hole, set hole_d 8 -> 10, moved a
  point, added a segment and drew a new two-line sketch. The probe's own Track.Diff steps and its hide and show did not compile (a
  path in a plain string; `IModelDoc2.GetType()` returns an int, so reflect on `((object)doc).GetType()`). Everything below comes
  from its read steps, the sketch keys and the server's own diffs.
- `IFeature.GetID` is unchanged by a rename (44 Loose sketch -> Rough one, 43 Hole -> Through hole), by ForceRebuild3,
  EditRebuild3, a save and a reopen. A new feature gets a higher id than every earlier one (44 after 43, 45 after 44). Ids are not
  consecutive (Base 24, Block 32, Hole profile 33, Hole 43).
- Sketch entity and point ids, relation texts and points at 1e-6 mm (the `SketchPrint.Key()` of all three sketches) did not change
  through two forced rebuilds, a save, a reopen and base_t 10 -> 12. The hole sketch sits on the face base_t moves and keeps its
  sketch coordinates (10, -5); the change reads `base_t 10 -> 12 mm` and the volume, nothing more. A point moved with `SetCoords`
  keeps its id (P2.3). A new segment takes the next ids (L2.3, P3.4, P4.5).
- `IModelDoc2.GetUpdateStamp` is one counter per document, kept in the file (148 before the close, 148 after the reopen). It is the
  last feature stamp + 1. A ForceRebuild3 with nothing changed moves it by 17 (114 -> 131 -> 148), gives every feature and most
  system folders a new stamp, and marks the part changed. base_t 10 -> 12 moved it 148 -> 153, the user's edits 153 -> 160. A save
  and a rename leave it alone (153 -> 153).
- `IFeature.GetUpdateStamp` works late bound. It moves on a rebuild, and on a parameter change for the features the change reaches
  (Block, Hole profile, Hole; not Base or the loose sketch), even when their content is the same. It moves on a sketch edit
  (147 -> 157) and not on a rename. `IFeature.DateModified` never moves after a feature is made, and template features keep the
  template's date.
- `IFeature.Visible` reads 1 (`swVisibilityStateHide`) for a hidden sketch (an absorbed one) and for the hidden planes, 2 (Shown)
  for a shown sketch and the origin, and 3 (Unknown) for system folders. P35 recorded 2 -> 1 after BlankSketch.
- `Track.Stamp` moved on every change: the rename (same document stamp, name hash `30e4afb1eb632f43` -> `7b6e68fd8f97444a`) and
  the user's edits (`153|9` -> `160|10`). It also moved with nothing to report on a save (the file's write time) and on the reopen
  (most likely the equation texts SOLIDWORKS rewrites, see P19), which costs one deep read each. Out of process on this 10-feature
  part: stamp 17 ms, deep snapshot 161 ms, JSON parse 23 ms. In-process deep snapshot: 29-50 ms. The JSON round trip gives the same
  snapshot.
- Server A's next call after the user's edits headed with all five: `CHANGED IN SOLIDWORKS SINCE 19:29:22, in p32_block:
  hole_d@Hole profile 8 -> 10 mm; sketch 'Rough one' edited: added L2.3; moved P2.3 (50, 20) -> (55, 25); new sketch 'Sketch1' on
  Front Plane: UNDER DEFINED, 2 segments, 1 open chain, not used by a feature (...); renamed Hole -> Through hole; volume ...`.
- Not covered by this run: whether a hide or a show moves the document stamp (the gate hashes each sketch's visibility, so it does
  not depend on that); a dimension set with no rebuild after it (the fixed probe adds it); the dock rear block time (P25).
- What the code does now: D5a keys features by `GetID` and compares sketch points at 1e-6 mm (no fallback). D5b keeps the stamp gate
  as the default; `SWMCP_TRACK=deep` is for diagnosis. `Measure`'s `features added/removed` and `Sketches not fully defined (new)`
  lines key features by id, so a rename no longer reads as one feature added and another removed.

## P24 two servers on one document (tests/probes/p24_two_servers.py, live 2026-12-11)

- What ran: server A (tracking) built `p24_block` in `<work_dir>\probes` (40 x 30 x 10, parameters blk_w, blk_d and blk_h,
  12000 mm3) and saved it. Server B was then started as the user (`SWMCP_TRACK=read`) while A stayed running. 39 calls, strictly
  alternating, took 60.4 s, against SOLIDWORKS 2027 SP0 (pid 12708) with SwMcpHost 1.1.0.
- B attached to the same SOLIDWORKS 0.2 s after it started and listed the same documents, with p24_block active. It saw the host A
  had used: the host's script count went on from A's 91. Its raw-API script (rename Block to Base block, equation `"blk_h" = 12mm`,
  `EditRebuild3`) ran inside sldworks pid 12708. sw_inspect and `sw_parameters set`/`list` worked. There was no crash and no busy
  answer. Neither server found CommandInProgress on: no NOTE in any sw_status, and no "already ON" line in server.log.
- Each call costs the same on either server: sw_inspect 0.4 s, a read-only sw_exec 2.3 to 2.4 s.
- B's changes read as the user's work to A. A's sw_status shows nothing, because sw_status never compares. A's next sw_inspect
  heads `CHANGED IN SOLIDWORKS SINCE 19:29:55, in p24_block: blk_w 40 -> 50 mm; blk_h 10 -> 12 mm; renamed Block -> Base block;
  volume 12000 -> 18000 mm3.` `sw_changes show` lists the same 4 items "found by sw_inspect". A's own next edit (blk_d 30 -> 35)
  does not repeat them.
- A read-mode server never moves its baseline, so each later call on B heads with B's own earlier changes, and the list grows.
  The head says "(earlier session)" although A, which wrote the snapshot, is still running.
- Checkpoints are per file and shared by every server. B's sw_exec and `sw_parameters set` took checkpoints 1 and 2 of p24_block,
  A's next edit took 3, and B's list showed all three.
- I6: B, started before p24_late existed, listed it as created by this server and changed it (late_v 5 -> 6) without a refusal.
  `CreatedSet.Load` had re-read `created.txt`.
- Stopping A did not disturb B: B's next sw_status and sw_exec were normal. sw_exec puts back the preferences it changes inside
  each call, so A had nothing to put back at exit.
- A restarted: its first tracked call (`sw_session activate` p24_block, made with p24_late active) headed `CHANGED IN SOLIDWORKS
  SINCE 19:30:24 (earlier session), in p24_late: late_v 5 -> 6 mm.` The block read nothing new, and `sw_changes show` twice said
  "Nothing changed in p24_block since 19:30:33".
- Side findings:
  - "Measured change" reads the rename as "features added: Base block [Extrusion]; features removed: Block [Extrusion]".
  - The probes' RESTORE step "closed a sketch left open" on a drawing: that was its sheet sketch, not an open sketch, and the
    drawing stayed saved. Fixed in `tests/probes/common.py`.
  - The light-result images were zoomed far closer than their "30 % margin" (K2).
  - Fixed since: the rename and the '(earlier session)' wording, in src/Measure.cs and src/Changes.cs; server.log lines carry the
    server's pid.
- What the code does now:
  - No `track: false` fallback is built.
  - t17, T2 and T5 play the user on server B (`("server", "B", {"as_user": True})`), one call per visit, with `checkpoint: false`
    and `render: false`.
  - A's first call after B is a tracked tool (sw_inspect, or restore in t17), never sw_status.
  - The probe now holds these answers as expectations, and gives its late part a new name every run.
  - Calls from two servers at the same moment are still untested. CommandInProgress and `pref-restore.txt` are
    shared, so no test does it.

## P37 checkpoints by copy save, and restore (tests/probes/p37_checkpoint.py, live 2026-12-11)

- Ran: on a new 3-feature plate (p37_plate: 8 equations, 4 of them global variables) and on a server copy of the dock rear block
  (p37_dock_copy: 105 features, 44 sketches, no equations), both with unsaved changes, inside the host:
  `IModelDocExtension.SaveAs3(path, 0, options, null, null, ref e, ref w)` with options 3 (Silent | Copy) and 11 (Silent | Copy |
  AvoidRebuildOnSave), twice each; `Save3` + `File.Copy`; `File.Copy` of the open part's own file; opening the options-11 copy; 20
  copy saves in a row with SOLIDWORKS' private memory. Then the server's `sw_session checkpoint`, an edit (`sw_parameters` pw 100 →
  130 on the plate; the dock's last feature suppressed by `sw_exec`) and `sw_session restore` by label, with every feature id and
  name, dimension value and equation read before and after.
- Copy save: true, error 0, warning 0 for both option sets. The open document kept its title, its path and its unsaved flag every
  time. Plate 138–176 ms, 73.3–74.3 KB; dock 288–345 ms, 1.13 MB (AvoidRebuildOnSave about 10 % faster on the dock). `Save3` +
  `File.Copy`: plate 176 ms, dock 244 ms. Sizes match a saved file within 0.1 %.
- `File.Copy` of the file of a part open in SOLIDWORKS works (0–1 ms): SOLIDWORKS does not lock it against reading (M17).
- A copy saved with AvoidRebuildOnSave from a rebuilt part opens with `NeedsRebuild2` 0 and the same volume (49497.3452 and
  410139.493 mm3). Not tried: a part that needed a rebuild when it was copied.
- 20 copy saves: plate mean 152 ms (slowest 373), dock mean 285 ms (slowest 332). Private memory rose steadily by 2.2 and 3.4 MB
  (about 0.11 and 0.17 MB per save): small, accepted.
- Restore (close discarding, copy over the path, `OpenDoc6`): every feature id and name, every dimension value and the volume equal
  on both parts. Equation values are equal, but after the reopen the global variables read `"pw"= 100mm 'plate width` where the open
  part had `"pw" = 100mm 'plate width`. Dimension equations keep their blank (`"pw@Plate sketch" = "pw"`). This refines P19's
  note: only global variables lose the blank. The server's snapshot comparison ignores it, and every equation comparison must.
- The server's own cost before the fix: manual checkpoint 1 took 1329 ms on the plate and 17779 ms on the dock; restore took 11.7 s
  and 60.9 s. The checkpoint that restore takes with the snapshot passed in took 153 and 306 ms. Cause: `sw_session` runs without
  CommandInProgress. The deep snapshot (P25: 2.6–3.1 s on the dock with the flag) was therefore read out of process at about 6 times
  the cost: once in `checkpoint`, three times after the reopen in `restore`.
- Code now: K1 keeps the copy save with options 11 (`CpTake`); the fallback (save first, then copy the file) is not needed.
  `sw_session checkpoint` reads under CommandInProgress and reuses D5b's snapshot while its stamp holds (`Light.Before`).
  `restore` reads under CommandInProgress before the close and after the reopen (the settle between them runs with it off) and reads
  the reopened part once for both the D5b snapshot and the comparison (`src/Checkpoint.cs`).
- Probe fixes: the dock original is opened with `read_only` true (its work_dir copy is server-created through P18's `save_as copy`,
  so it opened editable; nothing wrote to it). Empty lists print `(none)` (the dock's `EQS:` line had lost its trailing blank and the
  capture failed). Equations are compared with the blanks around `=` normalised. `discard_user_changes` was dropped, because D5b
  no longer takes the server's own edits for the user's.

## P38 the light result (tests/probes/p38_light.py, live 2026-12-11)

- Ran on a saved 100 x 10 x 50 plate with an 8 mm through hole (`Hole`, from a sketch on the top face, normal +Y) and a visible,
  unused sketch line out to x = 320 mm; not yet on the dock rear block.
- Zoom: `ViewZoomTo2` on the hole's face box grown 30 % took 3 ms, `ViewZoomToSelection` on the same faces 1 ms. Both pictures are in
  `<work_dir>\probes\p38` for the user to compare. Light keeps `ViewZoomTo2`: no selection to change, and it takes the union box of
  several features.
- Box: `IPartDoc.GetPartBox(true)` gave x 0 to 320 mm, because it counts the visible sketch. The six `IBody2.GetExtremePoint` calls
  per body gave 0 to 100 mm, the body, in 0 ms. Every result's box now comes from the extreme points (`Measure.BodyBox`, `Track`).
- Costs on the plate: `Track.Deep` 51 ms cold and 7 ms warm (4269 characters of JSON), `Track.Diff` 19 ms, `IMassProperty2` 0 ms.
  The server log's `light result` (Light.Result) took 148 to 232 ms over five calls, `light image` 363 to 558 ms and the checkpoint
  159 to 194 ms. A whole `sw_set_dimensions` or `sw_parameters set` took 2.2 s; 0.78 to 0.91 s of that is the edit, `EditRebuild3`
  and `Measure.Take`. On the dock rear block P25's deep read alone is 2.6 to 3.0 s, so K2's 1 s target holds on small parts only
  until the dock steps run.
- `SaveBMP` writes exactly the size asked: 800 x 600 (1440054 bytes) in 52 ms, 1040 x 780 in 55 ms.
- The user's view (orientation, scale 12.571309, translation) read the same after `sw_set_dimensions` with a normal-to image and
  after `sw_parameters set` with an iso image. After `sw_session restore` and its image the part had no unsaved changes.
- Normal To: the rotation part of `ISketch.ModelToSketchTransform`, set as `IModelView.Orientation3` (`Light.NormalTo`), equals
  SOLIDWORKS' `*Normal To` for the sketch on the +Y face: 1 0 0 / 0 0 1 / 0 -1 0 (not symmetric, so a transpose would have shown).
- Options on 2027 SP0: `swShowErrorsEveryRebuild` 77, `swPerformanceVerifyOnRebuild` 102 off, `swLargeAsmModeVerificationOnRebuild`
  659 off, `swWarnSaveUpdateErrors` 329 on.
  - 77 cannot be read from a script: `sw_exec` turns it off around every script when it is on (`Light.ErrorsOff`) and records the
    value it found in `pref-restore.txt` as `t 77 1`.
  - 77 cannot be set back from a script either: `sw_exec` sets it on again after the script.
  - The run left 77 on; the value before it is not known.
- With 77 on, `sw_set_dimensions hole_x 500` (the hole off the plate) was REVERTED (`CutNotIntersectModel`), and `sw_dialog list`
  found no dialog. `Light.ErrorsOff` was in force and there was no run without it, so whether 2027 opens What's Wrong after an API
  `EditRebuild3` at all is not known. The guard stays: one toggle read per call.
- Code now: K2's image is the iso view, or `Light.NormalTo` for the one edited sketch. It is zoomed with `ViewZoomTo2` to the changed
  features' face box grown 30 % and at least 30 % of the part across, rendered 780 high at the window's aspect, and the middle 4:3 is
  scaled to 800 x 600. The view and the display options are put back. `Light.ErrorsOff` runs around `sw_exec`, `sw_set_dimensions` and
  `sw_parameters`.

## P22 sketch render: display toggles, sketch visibility, folders (tests/probes/p22_sketch_render.py, live 2026-12-11, not answered)

- Ran about 7:35 pm PST on the Phase 3 build (sw-mcp 0.2.1, SwMcpHost 1.1.0) on a scratch part in `<work_dir>\probes`. The build
  script stopped at its last line: `Ft.Folder("Pattern group", "Hole", "Holes")` made the folder around 'Hole', then
  `IModelDocExtension.ReorderFeature("Holes", "Pattern group", swMoveToFolder 5)` returned False. P35 moved a sketch that nothing
  depends on into an empty folder with the same call (True), so SOLIDWORKS refused the move when the folder already held the
  feature the moved one is built on. Because Ft.Folder is a tree edit, sw_exec restored the part as saved before the script (4.9
  (b)): planes and origin only. Sketch visibility, the SaveBMP glyph pictures, DimensionLineDirection, D1Axis, *Normal To, the
  folder walk and the three sketch renders all found no sketch or feature: none of them was answered. The *Normal To step did not
  compile (`ShowNamedView2` returns void).
- Display toggles (on that empty part): 198 swViewDisplayHideAllTypes, 196 swDisplaySketches, 229 swViewSketchRelations, 616
  swHideShowSketchDimensions, 664 swDisplaySketchPlanes, 5 planes, 4 axes, 7 temporary axes, 6 origins, 13 coordinate systems
  (`swDisplayCoordSystems`), 19 reference points, 32 feature dimensions, 31 annotations and 197 all annotations all take at
  document level through `IModelDoc2.SetUserPreferenceToggle`. None moved the application value, and none marked the saved part
  changed, set or put back. A new part from Part.prtdot reads 198 off, 5 on, 4 on, 7 off, 6 off, 13 on, 19 on, 32 off, 31 off,
  197 on, 196 on, 229 off, 616 on, 664 on. Not in this interop: `swDisplayCoordinateSystems`, `swDisplayPoints`,
  `swShowFeatureDimensions`. 19 is both `swDisplayRoutePoints` and `swDisplayReferencePoints`; `swDisplayReferencePoints2` is 219
  (not tried yet).
- `swVisibilityState_e`: Hide 1, Shown 2, Unknown 3.
- `sw_render dimensions: true` on the empty part drew a blank picture (0.0 % model), and the part stayed saved.
- What the code does now: Render sets each display toggle at document level and puts it back, which the toggle result supports.
  `RenderRelationGlyphs` stays true, toggle 198 stays off for sketch renders, and BlankSketch / UnblankSketch and *Normal To are
  still unverified. `Ft.Folder` makes a new folder around the named features that follow each other in the tree in one
  `InsertFeatureTreeFolder2` call, and reads placement from the tree (between a folder and its `___EndTag___` entry) instead of
  `GetOwnerFeature`. The outline's folder line reads the same way. The probe files the folder in a step of its own; re-run it.

## P33 a sketch drawn the UI way, read back (tests/probes/p33_ui_sketch.py, live 2026-12-11; partial)

- Ran on a saved scratch part with t18's bracket (L 60 x 40 x 4, 50 wide on the mid plane, bend fillet r 3, 0.5 mm chamfer on the
  base leg's end): t18's rough outline drawn through the host in UI mode (AddToDB false, AutoInference true, after `ViewZoomtofit2`)
  with five `CreateLine` calls and one `CreateTangentArc`, the last end 1.2 mm short of the first, both ends 0.8 mm below the
  upright's top edge, the foot line 2.5° off horizontal. Then a 2 mm circle sketched on the chamfered end face (x = 60), a cut
  through that end (x 55 to 65) that removes the face, and reads of `GetReferenceEntity`, `GetChildren`, `GetParents` and
  `ClosestDistance`.
- UI mode added three relations: Vertical on the two lines drawn exactly vertical, and Tangent between the tangent arc and the line
  before it (in builder mode `CreateTangentArc` adds none, Phase 2). Nothing on the 2.5° line, no Coincident (consecutive ends share
  one point: 8 points for 6 segments, the arc centre included), nothing to model geometry (`GetRelations(3)` 0). The gap stays
  1.2 mm and both ends stay 0.8 mm off the edge, so the defects t18 and T5 plant survive UI mode. The fixtures still draw exactly:
  API inference was seen at one zoom only.
- `GetSketchSegments` lists arcs before lines (here the tangent arc, then the five lines in drawing order; p01: 4 arcs, then 21
  lines). Segment [0] is not the first one drawn.
- `ISketch.GetReferenceEntity(ref type)`: 4 and an `IRefPlane` on a plane; 2 and an `IFace2` on a face; null, with the type left as
  passed, once a later cut removed the face. The sketch then still rebuilds with error code 0, `GetParents` still names
  `Bracket [Extrusion]`, and the transform still reads sketch x = model -Z, normal +X.
- `IFeature.GetChildren()` is null, not an empty array, for an unused sketch. `GetParents()` gave the plane first, then
  `Origin [OriginProfileFeature]` for a sketch tied to the origin.
- `IModelDoc2.ClosestDistance(segment, edge)` (late bound, in-process) is a 3D distance: 27.5862 mm from the tangent arc's end
  (10, 30, 0) to the top edge's end (4, 40, 25), two points 11.6619 mm apart seen along Z. It is never smaller than the distance seen
  along the normal, so it cannot rule an edge out for D8 (e) or P34.
- Not answered: what `ISketchSpline.GetPoints2` and the ellipse getters return (the curves step did not compile: an
  `ISketchSegment`'s own `GetType()` returns int, so reflection needs `((object)x).GetType()`), and how an external entity maps back
  to its model edge (none was inferred). The probe now plants a coincident to a model vertex on the end face and reads both; to rerun.
- The code: D8 (a) takes the plane or face from `GetReferenceEntity`, skips `Origin` among the parents, and when the face is gone names
  the feature from `GetParents` and the plane from the transform (`on a face of Bracket that SOLIDWORKS no longer returns (a later
  feature changed it): plane normal model +X, through (60, 0, 0) ... Begin the new sketch on a plane through that point
  (Ft.OffsetPlane)`); `Rough.Read`'s `r.Plane` is then null. D8 never rolls the tree back. D8 (d) lists the inferred relations with
  Vertical marked `inferred while drawing?`, and (e) says nothing about lines that already carry their relation. Nothing calls
  `ClosestDistance`.

## P34 contours and D8's model read (tests/probes/p34_contours.py, live 2026-12-11)

Ran about 7:30 pm PST with the Phase 3 server (0.2.1) on scratch parts in `work_dir\probes`. Eight sketches on the Front Plane,
drawn exactly (AddToDB on, inference off); for each, `CheckFeatureUse` as a boss (3) and a cut (11), `ISketch.GetSketchContours`
with each contour's `IsClosed` and segment count (late-bound), `GetSketchRegions`, and `SkRough.Contours` (D8's end-point graph).
Then `SkRough.Read` three times in-process on t18's rough sketch, on the plain bracket (29 edges) and after a 48-hole pattern in the
base leg (125 edges), and `sw_inspect ... detail adopt` once on the second.

| sketch | CheckFeatureUse boss / cut (result: open, closed) | GetSketchContours (IsClosed, segments) | GetSketchRegions | graph (open, closed) |
|---|---|---|---|---|
| rectangle | 0: 0, 1 / 0: 0, 1 | true 4 | 1 | 0, 1 |
| open chain of 3 lines | 6: 0, 0 / 0: 1, 0 | false 3 | null | 1, 0 |
| rectangle + separate 2-line chain | 11: 0, 0 / 11: 0, 0 | true 4; false 2 | 1 | 1, 1 |
| T-junction (3 lines on one point) | 4: 0, 0 / 4: 0, 0 | false 1; false 1; false 1 | null | 3, 0 |
| two crossing lines | 9: 0, 0 / 9: 0, 0 | false 1; false 1 | null | 2, 0 |
| circle | 0: 0, 1 / 0: 0, 1 | true 1 | 1 | 0, 1 |
| 4-line chain left open by 0.3 mm | 6: 0, 0 / 0: 1, 0 | false 4 | null | 1, 0 |
| two lines, ends 0.01 mm apart, not merged | 9: 0, 0 / 9: 0, 0 | false 1; false 1 | null | 2, 0 |

- `ISketchContour.IsClosed` true means closed, and open chains are listed (false). This settles the help's disagreement.
- A SOLIDWORKS contour runs between ends and branch points. A T-junction is three open contours of one segment each. Crossing lines
  are not cut where they cross. Ends join only when merged: ends 0.01 mm apart make two contours. D8's end-point graph gives the
  same contours in all eight cases.
- `CheckFeatureUse` fills open and closed only when its result is 0. All 10 non-zero results read 0, 0, next to up to 3 open chains.
  The probe passed 0 in, so "left alone" and "set to 0" look the same.
- `CheckFeatureUse` results new here: 4 ThreeEnts (a branch point), 9 ManyOpen (two separate open chains, crossing or not; P13's
  bow-tie loop gave 1), 11 MixedContours (a loop plus a chain, for a cut too).
- A cut takes one open chain (0, open 1), but not two chains, a branch, or a loop plus a chain.
- `GetSketchRegions` is 1 for each sketch with a closed area, and null (not an empty array) for the others.
- D5a's own count, `Track.ContourCounts`, counted connected parts, not chains. It printed "1 open chain" for the T-junction in the
  `Changed:` line while D8 printed 3.
- In-process model read (sw_exec): 100, 14 and 13 ms with 29 edges; 97, 34 and 18 ms with 125 edges. Both gave 2 near-edge lines.
  The 96 hole rims (axes along model Y, seen edge-on from +Z) were listed as not checked.
- Out of process (D8's real path), the whole `sw_inspect ... detail adopt` call took 1.3 s on the 125-edge part, against 0.8 s for
  the same sketch on the plain bracket in P33. That is about 5 ms per edge, against 0.05 to 0.2 ms in-process.
- The dock rear block (300 faces) was not run. The 2 s budget was never reached.
- What the code does now:
  - D8 (c) is the end-point graph, with no fallback.
  - `Track.ContourCounts` walks the same graph (`SkRough.Graph`) on ends joined by position, so sw_changes, D5a, D9 and D8 give
    the same counts.
  - `CheckFeatureUse` results are named (`SkRead.CheckUseName`), and their counts are printed only for a result of 0, in D8,
    `Sk.Close` (R4) and sw_check health (R4).
  - Circle edges seen edge-on are read as straight segments, if 4.6 of the review is applied.
  - The model read keeps its 2 s budget. Whether the dock block stays inside it out of process is the rerun's question.

## P35 keeping a rough sketch (tests/probes/p35_keep_rough.py, live 2026-12-11)

- Ran in-process on a saved scratch part (`probes\p35_part.SLDPRT`: t18's bracket and his 6-segment rough sketch on the Front Plane):
  rename, hide, a folder, reorders, the rollback bar, a later sketch and boss, a save, close and reopen, then `Rough.Keep` end to end
  and its refusal of 'L profile'. 26 steps, about 2 minutes, nothing faulted.
- Interop values (2027 SP0): `swMoveRollbackBarTo_e` ToEnd 1, PreviousPosition 2, BeforeFeature 3, AfterFeature 4; `swMoveLocation_e`
  ToEnd 1, Before 2, After 3, ToTop 4, ToFolder 5; `swFeatureTreeFolderType_e` EmptyBefore 1, Containing 2, Mold 3;
  `swVisibilityState_e` Hide 1, Shown 2, Unknown 3; `swNameType_e` BodyName 0, FeatureName 1.
- `IFeatureManager.IsNameUsed(1, "Bracket")` is true, false for a free name; type 0 (body names) is false for both.
- Renaming through `IFeature.Name` works. Hiding works with the sketch selected and `IModelDoc2.BlankSketch`: `IFeature.Visible` reads
  2, then 1, and 1 again after a save and reopen.
- `InsertFeatureTreeFolder2(1)` (EmptyBefore) makes an empty folder 'Folder1' above the selected sketch, which stays outside it;
  Containing (2) puts the selected feature in it. The folder is an `FtrFolder` and can be renamed through `IFeature.Name`.
- The FirstFeature / GetNextFeature walk lists a folder's features flat, between the folder and an end marker: a second `FtrFolder`
  named after the folder's first name (`P35 folder`, `P35 second`, `Folder1___EndTag___`). Renaming the folder does not rename the
  marker, and the next folder's marker is `Folder1___EndTag___0`. `IFeature.GetOwnerFeature` returns null for a feature in a folder;
  it names only the feature that absorbed a sketch ('L profile' in 'Bracket').
- `ReorderFeature(name, folder, 5)` moved an unused sketch into an empty folder; `ReorderFeature(name, "Bend fillet", 3)` moved it out
  to after Bend fillet; both returned true.
- `EditRollback(3, "End chamfer")` returned true and `IsRolledBack` read true for End chamfer and everything below it, folders and
  markers included; `EditRollback(1, "")` put the bar back at the end. sw_exec found a bar a script left up and moved it to the end
  ("ROLLED TO THE END ... above 'End chamfer' and 1 more feature below it"; folders are not counted).
- `SkRough.Fingerprint` (`5c4843fb55cfcdc5`) did not change with the rename, the hide, a rollback and rebuild, a later sketch and boss
  on the same plane, or a save, close and reopen, and `GetChildren` stayed null. It is a content key: a second sketch drawn by the same
  code read the same value, so it never identifies a sketch (R24 compares it per name, Track matches sketches by feature id).
- `IPartDoc.GetPartBox(true)` counts a visible sketch (max x 80 mm with a line out to 80) and not a hidden one (60 mm, the body).
- `Rough.Keep("Sketch1", "rib")` renamed, hid, filed and recorded it ('Rough sketches', 'Rough rib', 'Folder1___EndTag___0'); health
  gives INFO R24 "Unchanged since it was kept". `Rough.Keep("L profile", ...)` is refused ("is used by 'Bracket'"); as an edit call
  it saves first and restores by reopening (12.2 s).
- The code now: `Ft.Folder` reads a feature's folder from the tree walk (`FolderOf`) and fails when SOLIDWORKS reports success but the
  feature is not inside; the Containing fallback is 2; the outline's folder lines read the same walk; sketches recorded as rough are
  left out of "Sketches not fully defined"; sw_exec counts a late-bound `"EditRollback"` as the script moving the bar.
- Not covered: filing into a folder that already holds a feature (P22: `ReorderFeature(..., 5)` refused 'Holes' into a folder holding
  'Hole'), and a rough sketch on a face of a feature that comes after 'Rough sketches'.

## P1 sketch basics, rerun on the Phase 3 build (tests/probes/p01_sketch_basics.py, live 2026-12-11)

- Ran about 7:30 pm PST with sw-mcp 0.2.1 on a new scratch part `p01_sketch`: RECORD (toggles 9, 101, 249 all True), the P12 and P5
  script on the three base planes, the four P3 modes on the Top Plane (each saved), `sw_inspect features`, RESTORE. 15 steps, no
  error, no rebuild problem; the steps that do not draw left the part clean.
- Reproduced: P12 axes (Top Plane rows [1 0 0] [0 0 1] [0 -1 0], Right Plane [0 0 1] [0 1 0] [-1 0 0]); P5 (`Point1@Origin` as
  EXTSKETCHPOINT selects an `ISketchPoint` at (0, 0), type 25; "Origin" never; an empty sketch has 0 points); two lines that meet
  share one point in every mode (28 points each); P4 status, the same after the close; P11 id pairs unchanged by the close. New:
  `Point1@Origin` with type ORIGINFOLDER selects the origin too.
- Corrected above (P3 table): with AddToDB true and AutoInference true, `CreateCenterRectangle` and `CreateSketchSlot` each added two
  point-point Coincident relations to the points of the earlier sketch 'Mode 1 default' drawn at the same coordinates. They are
  references to that sketch: it then reads "used by 'Mode 2 AddToDB'", and every entity they pin (the whole center rectangle, both
  slot centres, the slot's centreline and centre point) reads status 3. Lines, the corner rectangle, the circle, the polygon and the
  point did not snap. With AutoInference false (modes 3 and 4) no sketch refers to another.
- Corrected above: with toggles 9 and 249 off the polygon still gets its Tangent and 6 polygon relations (type 57); and the P4
  "not trustworthy" note: every status 3 has a cause (origin + Horizontal in the default mode, the snaps in mode 2).
- `ISketchManager.AutoSolve` read False before every mode, outside the sketch; sw-mcp never sets it, and `GetConstrainedStatus` never
  read 7 (AutosolveOff). Not explained, not used.
- Phase 3 server: no checkpoint before the part's first feature, checkpoints 1 to 3 before modes 2 to 4, "No checkpoint kept:
  nothing changed." on RESTORE; D5a named each new sketch (UNDER DEFINED, 25 segments, 5 closed contours, 1 open chain); RESTORE
  matched the record and deleted it, no `TOGGLE 101 DIFFERS` (DESIGN V1 (e)). `sw_exec` took 3.0 to 12.9 s, of which 3.0 to 5.0 s
  outside the script (more once the part holds sketches: D5a's deep reads and K1's copy save).
- What the code does now: the library draws in builder mode (AddToDB true, AutoInference false: `lib/Sk.cs`), which refers to no
  other sketch. D5a reports a sketch whose only change is its users as "sketch 'Mode 1 default' now used by 'Mode 2 AddToDB'"
  (`lib/Track.cs`; before, "... edited: now used by ..."). A rough sketch drawn in the UI with inference on may snap to other
  sketches' points; `SkRead` names such points `'<sketch>' P…`. The probe checks these results with expect steps and closes
  `p01_sketch` at the end.

### P68 the selection after a script (2026-12-11, about 9:10 pm PST)
t13 step 18 read "Selected objects: 0" right after an sw_exec with keep_selection_after. P68 selected one face (Pick.Face(-1, 0, 0),
Select4) and read the count in the next script and with sw_inspect, with SWMCP_TRACK=off and with tracking on, with and without a K1
checkpoint: the count was 0 every time, so neither D5b nor K1 was the cause. The cause is sw_exec's own rebuild after the script
(IModelDoc2.EditRebuild3), which drops the selection. Exec now skips that rebuild when keep_selection_after is true and
IModelDocExtension.NeedsRebuild2 reads 0; rerun: "P68 count now 1", and t13 30 steps, 0 failed.

### P36 a sketch the user has open is his (2026-12-11, about 9:43-9:48 pm PST, the user at the VM)
Ran from a terminal on the VM with the user answering: 0 failed expectations, 16 tool errors (the intended refusals). With his sketch
'Base profile' open in the UI, the 4.11 check read SketchManager.ActiveSketch = the sketch, IFeature.GetEditStatus 2 and
GetRunningCommandInfo id -3, PropertyManager '', UI active False, and refused sw_exec, sw_set_dimensions, sw_parameters, sw_session,
sw_export, sw_check, sw_inspect, sw_render and sw_changes on server A before touching the model. With a Fillet PropertyManager open
it read GetRunningCommandInfo id 9, PropertyManager 'Fillet', UI active True and refused sw_parameters. A new sketch of his ('Sketch3')
was refused the same way. Server R (SWMCP_ALLOW_WHILE_SKETCH_OPEN=sw_inspect,sw_render) ran sw_inspect three times (429, 279, 149 ms)
and sw_render twice (896, 1210 ms) with his sketch open; nothing crashed and his sketch was unchanged. sw_status ran each time.
Result: sw_inspect and sw_render joined UserEdit.Allowed (src/Program.cs).

### T4 live, Phase 3 (2026-12-11, about 10:00-10:40 pm PST, the user's sketch on tb_cover)
He drew one fully defined sketch (Sketch1) holding three intents: a construction 12 x 10 rectangle for M3 counterbored holes, located
14 mm left of and level with the back-left corner of 'Rear clamp relief'; an 8 mm circle on the plate centre; an open chain (R10 blend,
line, R4 tip, line, R10 blend) across the back-right corner. Built in <project_root>\phase 3 T4\tb_cover.SLDPRT: 'M3 hole
positions' (construction frame, four points on its corners, bound to frame_w, frame_d and "clamp_x2" - "relief_w" / 2 - "frame_off",
"relief_f" + "relief_len"), 'M3 counterbores' (Hole Wizard), 'M3 counterbore chamfers' (m3_chamfer), 'Centre bore' (bore_d, at
cover_w / 2, cover_d / 2), 'Corner cut' (his chain traced, closed along the two edges, corner_size, corner_r, corner_blend_r);
his sketch kept as 'Rough holes bore corner'. frame_off 14 -> 13 -> 14 moved all four holes 1 mm and back. Found on the way:
- IFeatureManager.HoleWizard5 with the position sketch feature selected returns null; with its four sketch points selected (Select4,
  append) it makes one CBORE feature with four holes, a 3D position sketch and its own profile sketch. ISO socket head = 139.
- HoleWizard5 counterbore with Value4 = 7.2 mm, Value5 = 90 deg made no near-side countersink (0 cones): the value order is not the one
  assumed; the chamfer was made as a Chamfer feature instead (bound to a parameter, which Hole Wizard sizes cannot be).
- Sk: s.Line(a, s.Point(x, y)) / s.CLine(...) with a freshly made point leaves that point detached (UNDER DEFINED, the point "tied
  to nothing"); drawing by coordinates and s.Coincident(end, end) works. To fix in SkMore.JoinPoint.
- Bind expressions need quoted names ("\"a\" - \"b\" / 2"); a bare a - b / 2 fails as "could not evaluate".
- sw_check health flags Hole Wizard's own profile sketch (Fixed point: ERROR R2; default name: R14; spec values: R7). R2, R14 and R7
  must skip Hole Wizard's sketches.

### T3 the bracket from the brief (2026-12-12, morning)
tests/T3_brief_to_part.py, 11 steps green on the third run.
- A linear pattern of one instance is a rebuild error ("Slots: Unknown" when flex set slot_n 2 -> 1). SOLIDWORKS' own answer is a
  feature-state equation, "Slots" = IIF("slot_n" < 2, "suppressed", "unsuppressed"): IEquationMgr.Add2 takes it, and the pattern is
  suppressed at slot_n 1 and back at 2 and 3 (flex 12 of 12). Ft.SuppressWhen writes it.
- Health had read the quoted words "suppressed" and "unsuppressed" as names that no longer exist (an ERROR). A state equation's left
  side is a feature, not a dimension or a global variable (IEquationMgr.GlobalVariable false, no @); Rules now checks that the feature
  exists and skips the two words. Par.UnbindAll removes a feature's state equation with it.
- sw_set_dimensions found bw@Block sketch@t15_block.SLDPRT through IModelDoc2.Parameter, but the equation's left side is
  bw@Block sketch, so the parameter-link check missed it and the equation undid the change at the next rebuild (t15). A part's own long
  names are now read as the short ones first.

### P15, P15b, P15c Up axis and section views (2026-12-12)
tests/probes/p15_views_notes.py, on a 60 x 20 x 40 block (scratch p15.SLDPRT in work_dir).
- IModelView.UpAxisFlyout reads 0 for Y up and 1 for Z up. It belongs to the document: a second new part read 0 while the first
  was set to 1. Setting it marks the document dirty, so sw_render never sets it.
- P15c: SOLIDWORKS' Z-up standard views are C x the Y-up rotation, where C has rows (0 0 1), (1 0 0), (0 1 0). Checked for front,
  top, right and iso. The Z-up front looks from +X, with Z up and screen right = +Y. Setting IModelView.Orientation3 (a transform
  from IMathUtility.CreateTransform) leaves the document clean, so sw_render turns the views itself (Render.TurnUp).
- P15b: IModelViewManager.CreateSectionViewData() returns a SectionViewData. CreateSectionView takes the class type; the
  ISectionViewData interface does not compile (CS1503). With FirstPlane (the plane feature), FirstOffset (m) and ShowSectionCap set,
  CreateSectionView returns True, the document stays clean, and SaveBMP shows the cut (p15_section.png against p15_plain.png).
  RemoveSectionView returns True and leaves the document clean. GetSectionViewData("") returns the data while a section is on (offset
  0.005, the plane); after RemoveSectionView a second section render was not mistaken for one already on (t15). sw_render leaves a
  section that is already on alone; a section the user turned on in the UI has not been tried.

### P16 Intent notes (2026-12-12)
- IFeature.Description defaults to the feature name and can be set.
- IFeature.AddComment(text) returns an IComment whose Name is the owner's name. The comment goes in the Comments folder (feature
  type CommentsFolder; ICommentFolder.GetComments; IComment.FeatureOwner and Text).
- The description and the comment both survive a save, close and reopen. Ft.Note keeps one comment per feature (a second Ft.Note
  replaces its text), and Ft.Notes reads them back for sw_inspect outline.

### T19 sheet metal, N3 and N4 (2026-12-12, about 1:15 am PST)
tests/t19_sheet_metal.py: 27 steps, 0 failed expectations after the P41d/P41e pairing and the eight-map DXF match below.
- Sm.Bends names each bend by the feature that owns it ('Right flange' (EdgeBend1), 'Bend 1' (SketchBend1), 'Channel' (BaseBend1)),
  reads angle, radius and K from IOneBendFeatureData, and works BA = A (r + K t), BD = 2 (r + t) tan(A/2) - BA: 90 deg, r = t = 6.35,
  K 0.44 gives BA 14.3634, BD 11.0366; 30 deg gives BA 4.7878, BD 2.0181.
- Sm.FlatDxf: 3 bend lines (1 up, 2 down) on BEND_UP / BEND_DOWN, 6 curves on CUT, matched under "DXF x, y = sketch y, x"
  unshifted; extents 120 x 267.9267 = the flat. The Maker watermark (2 MTEXT) stays on layer 0, outside the extents.
- Inches: extents 4.7244 x 10.7656 in after sm_t 0.1875in and Sm.Sync.
- A sketched bend made through ISketchedBendFeatureData carries its own K 0.5 (UseDefaultBendAllowance false), not the part's:
  Sm.MatchK now writes sm_k into it ("own K 0.44 = sm_k (SOLIDWORKS gave it 0.5)").

### P41d, P41e Pairing a bend line with its bend (2026-12-12, about 1:00 am PST)
tests/probes/p41d_bend_pairing.py, p41e_flat_segments.py; P41's part, scratch, closed discarding.
- The flat's bend lines are not in the bends' order: t19 paired 'Right flange' with the left lip's line by order.
- IOneBendFeatureData (typed, on EdgeBend1 / EdgeBend2 / SketchBend1 [OneBend] and BaseBend<n> [SketchBend]) gives BendAngle (rad),
  BendRadius, BendOrder, BendDown, BendDirection (ro), KFactor and GetCustomBendAllowance. The owning feature is the one whose
  sub-feature list holds it (Flange up [EdgeFlange], Bend 30 [SM3dBend]); the flat's UiBend has the OneBend as its only parent.
- FlatPatternSketchSegments2 is empty while folded. While flattened (Flat-Pattern unsuppressed) it holds exactly one ISketchLine,
  the bend's line in Bend-Lines2, with or without AccessSelections. That is the pairing Sm.Bends uses.
- Model "up" (toward +Y on a plate whose flat is seen from -Y) is BendDown True, BendDirection 2, bend-line direction 2.
  Sm.Bends reports direction as the flat is seen: 1 = up, 2 = down, the same as the DXF line types.
- IFace2.GetFeature on the flat's faces gives 'Flat pattern' or the base flange, never the bend: no pairing by faces.

### P41b, P41c Sketched bend after a cut (2026-12-12, about 12:30 am PST)
tests/probes/p41b_sketched_bend_null.py, p41c_fixed_face.py; scratch plates.
- A sketched bend made after any cut (blind or through all) returned null from CreateFeature; made before the cut it worked.
- I1, the fixed face passed as SetFixedFace's 4th argument: still null. I2, SetFixedFace(x, y, z, null) and then the fixed face
  appended to the selection (IEntity.Select4(true, null)): made. Ft.SketchedBend does I2.

### P42 Inch values and gauge tables (2026-12-12, about 12:20 am PST)
tests/probes/p42_inch_values.py, scratch.
- "0.25in" in an MMGS part gives 6.35 mm and survives sw_parameters and a reopen; "0.25*1in" works.
- "1/4in" is accepted but gives 0.00984 mm. "(1/4)in", "0.25 in" and "1/4 in" are refused. Sm.SetIn refuses E notation.
- Excel is not installed. Gauge tables: 8 files in ...R2027x\SOLIDWORKS\lang\english\Sheet Metal Gauge Tables, 5 in
  ...\Sheetmetal Bend Tables; the file-location preferences still point at R2026x paths. The probe found no table (it filters
  on "gauge" in the file name) and wrote no gauge. IBaseFlangeFeatureData has UseGaugeTable, GaugeTablePath, ThicknessTableName,
  TableThickness, TableRadius, TableKFactor; ISheetMetalFeatureData has Get/SetUseGaugeTable(bool, string). Untried.

### P41 Bend data (2026-12-12, about 12:10 am PST)
tests/probes/p41_bend_data.py, scratch part built with the library: plate, 20 mm hole, flange up 50, flange down 40, 30 deg
sketched bend at x = -60.
- Flat-Pattern sub-features: Bend-Lines2, Bounding-Box2, Flatten-<EdgeBend1>1 [UiBend] (parent EdgeBend1 [OneBend]), ...,
  Sketch Transformation1.
- The Bend-Lines sketch normal is (0, -1, 0), x axis model -X, y axis model -Z. Its lines say IsBendLine True and construction
  True. GetBendLineDirection is relative to that view: the up flange reads 2, the down flange 1.
- The flat face has the hole as an inner loop; each bend line's distances to the outer edges sum to the flat length.
- IPartDoc has no GetBendState; late-bound IFlatPatternFeatureData GetBendLines gives DISP_E_UNKNOWNNAME. In and out of
  process read the same.
- A sketched bend on the centreline leaves the flat unchanged: 267.9267 with 2 flanges and a 30 deg bend.

### P40 Flat-pattern DXF (2026-12-12, about 12:00 am PST)
tests/probes/p40_flat_dxf.py, scratch part built with the library.
- ExportToDWG2(path, model, 1, true, null, false, false, 5, null) writes outline, holes and bend lines, folded or flattened, with
  the DXF font and line-style preferences either way (swDxfOutputFonts id 1, swDxfOutputLineStyles id 135; both 0, restored).
  Bend lines are left out only when the Bend-Lines sketch is suppressed. sw_export flat_pattern writes the same file.
- Everything is on layer 0. Bend lines: direction 1 = LINE Continuous, direction 2 = LINE HIDDEN; outline lines are Continuous
  on 0 too, so an up bend line is found by geometry only.
- Header AC1015, $INSUNITS 4, $MEASUREMENT 1. Extents equal the flat exactly.
- DXF frame = the Bend-Lines sketch frame with x and y swapped (unshifted); mirror or rotation is ambiguous on a symmetric part.
- Maker watermark: 2 MTEXT outside the outline, "SOLIDWORKS Maker Product." and "For Personal Use Only.".

### T19a Sheet-metal library on the typed calls (2026-12-12, about 12:45 am PST)
tests/t19a_sheet_metal_core.py, scratch parts t19a_plate / t19a_bend in <work_dir>, closed discarding. lib/FtSheet.cs rewritten on the
P39b to P39e calls: 0 failed expectations.
- Flat lengths match the hand numbers to 0.0001 mm: 200 x 120 plate, t = r = 6.35, K 0.44, flanges 50 and 40 from the outer
  virtual sharp: flat 267.9267. After sm_t 4.7625 (sm_r = sm_t) and Sm.Sync: 273.445. After sm_k 0.33 and Sm.Sync (written into
  each edge flange's own allowance, the part's K stays 0.44): 271.7992.
- The "stray Sketch9" of P39e is the flange's own profile: InsertSheetMetalEdgeFlange renames the profile sketch to a default
  name. Ft.EdgeFlange finds it among the flange's parents (IFeature.GetParents, a ProfileFeature with a default name) and names it
  back to "<flange> profile". The profile is a parent, not a sub-feature: Ft.EditFlange looks there for flange_len.
- A flange height linked to sm_t (outer sharp: flange_len = (length) - sm_t) did not follow a thickness change until a second
  rebuild: Sm.Sync runs IEquationMgr.EvaluateAll and ForceRebuild3(false) at the end. With only EditRebuild3 the flange stood
  1.5875 mm short (box top 43.65 instead of 45.2375).
- Par.Rhs quotes a bare parameter name only: a composite expression must quote each name itself ("(" + Par.Rhs(a) + ") - " +
  Par.Rhs("sm_t")), or SOLIDWORKS cannot evaluate it.
- Sketched bend on a 200 x 120 plate, line 40 mm from the -X edge, fixed side at (50, 0, 0), 90 deg, bend centreline, r = t =
  6.35: box (-65.2191, -6.35, -60) to (100, 38.8691, 60); the flat stays 200 x 120.

### P39c, P39d, P39e Edge flange and K-factor (2026-12-12, about 12:15 am PST)
Scratch parts only (p39c_a/b, p39d_a/b, p39e_a/b in <work_dir>\probes, closed discarding). All calls typed.
- K-factor at creation: IFeatureManager.CreateCustomBendAllowance() (Type 2, KFactor k) passed to IBaseFlangeFeatureData.Initialize(
  false, true, cba, false, 1, true, 0.5, 0.0001, 0.0001) before OverrideDefaultSheetMetalParameters / Thickness / BendRadius and
  CreateFeature: Sheet-Metal1 reads K. Setting IBaseFlangeFeatureData.KFactor or its GetCustomBendAllowance() object instead is
  ignored (reads 0.5).
- Proven on the flat: plate 200 x 120 x 6.35, r 6.35, one 90 deg edge flange 50 mm high on the x = 100 edge: flat 245.9118 long with
  K 0.5, 244.2162 with K 0.33; difference 1.6956 against (pi/2) * 0.17 * 6.35 = 1.6957.
- K-factor after creation, part level: not writable by any route tried (base flange KFactor / its allowance / Initialize again on
  its definition; Sheet-Metal1 KFactor, SetCustomBendAllowance with the read or a new allowance; all with AccessSelections and
  ModifyDefinition true): Sheet-Metal1 keeps the creation K. Per bend it is: IEdgeFlangeFeatureData.UseDefaultBendAllowance false
  + SetCustomBendAllowance(new allowance K) + ModifyDefinition -> the flat moved to 244.2162, the same as a part made with K 0.33.
  So Sm.Sync writes K into each bend's own allowance; the part K is set once, at creation.
- Edge flange: IModelDoc2.InsertSketchForEdgeFlange(edge, angle, flip) makes an EMPTY profile sketch on the edge (0 segments, not left
  open). Draw the profile in it (Sk.Edit: a rectangle from the edge out to the flange height; the sketch plane maps model
  (100, 0, -60) -> (60, 0) and (100, 50, 60) -> (-60, 50), so model Y is sketch y), then IFeatureManager.InsertSheetMetalEdgeFlange(
  (Edge)edge, (Feature)profile, 129 = default radius + default relief, pi/2, 0, 1 = material inside, 0.05, 0, 0.5, 0.0001, 0.0001,
  1 = outer virtual sharp, null) with nothing selected -> 'Edge-Flange1' [EdgeFlange]. Its definition reads angle 90, OffsetType 1,
  OffsetDistance 56.35 (the height from the outer virtual sharp: 50 above the top face + t); it owns D7@<flange> = 0 and the angle
  D4@EdgeBend1 (radians); the height lives only in the profile sketch, so dimension that sketch and bind it. A second sketch
  (Sketch9) appears at the top level after the flange: not yet looked at.
- Returned null on this seat, profile drawn or not, edge and sketch selected or not: InsertSheetMetalEdgeFlange2 with object[],
  IEdge[] + IFeature[] or DispatchWrapper[] arrays; the definition route (CreateDefinition 37 + AddEdges(edges, sketches): returns
  1 but GetEdgeCount stays 0, CreateFeature null). Untested: IModelDoc2.IInsertSheetMetalEdgeFlange (the loop stopped at the first
  call that worked).

### P39 and P39b Sheet metal in process (2026-12-11, about 11:35 pm PST)
Scratch parts only (p39_plate, p39_channel, p39b_plate in <work_dir>\probes, closed discarding). Sheet metal is licensed on this seat.
- Base flange: IFeatureManager.CreateDefinition(swFmBaseFlange 34) -> IBaseFlangeFeatureData; set OverrideDefaultSheetMetalParameters
  true, Thickness, BendRadius; CreateFeature -> 'Base-Flange1' [SMBaseFlange]. Initialize(...) is not needed (late bound it threw
  DISP_E_TYPEMISMATCH). Closed profile (200 x 120 on the Top Plane): plate Y -6.35..0 (ReverseThickness true, the sheet grows down).
  Open profile (a channel): D1OffsetType 0 + D1OffsetDistance 0.15 -> blind 150; it owns D2@<feature> = 150 and makes BaseBend1/2
  [SketchBend] (IOneBendFeatureData) and Flatten-<BaseBend1>1 [UiBend] under Flat-Pattern1. Mid plane through ModifyDefinition
  (D1OffsetType 6) did not take (late bound).
- Added with it: Sheet<1> [CutListFolder], Sheet-Metal1 [SheetMetal] (ISheetMetalFeatureData), Flat-Pattern1 [FlatPattern]
  suppressed with Bend-Lines2 / Bounding-Box2 [ProfileFeature] and Sketch Transformation1 [FoldUpDownSketchFolder]. No display
  dimension holds the thickness, so an equation cannot link it: values are pushed (4.5).
- Flat: Flat-Pattern1.SetSuppression2(1, 1, null) flattens, SetSuppression2(0, 1, null) folds again; volume unchanged.
- Writing t and r after creation (P39b, typed): IBaseFlangeFeatureData from the base flange's GetDefinition, AccessSelections(doc,
  null) true, Thickness / BendRadius, ModifyDefinition true -> 4.7625 / 4 took (box Y 4.7625, Sheet-Metal1 reads the same) and back to
  6.35 took. Writing Sheet-Metal1's ISheetMetalFeatureData changes nothing while the base flange overrides the defaults. Late bound
  (P39) AccessSelections threw DISP_E_TYPEMISMATCH and nothing took: sheet-metal code must be typed (drafts/FtSheet.cs is late bound).
- K-factor: not writable after creation by either route (KFactor and CustomBendAllowance.KFactor set, SetCustomBendAllowance on
  Sheet-Metal1, ModifyDefinition true, reads 0.5). Next: typed Initialize at creation with fm.CreateCustomBendAllowance (P39c).
- Sketched bend (P39b): a fully defined one-line sketch on the top face selected (mark 0), CreateDefinition(swFmSketchBend 35) ->
  ISketchedBendFeatureData, SetFixedFace(x, y, z, null) with a point on the fixed side, BendAngle pi/2, UseDefaultBendRadius,
  PositionType 1 -> 'Sketched Bend1' [SM3dBend], box 160 x 50.44 x 120.
- Edge flange: not made. CreateDefinition(swFmEdgeFlange 37) -> IEdgeFlangeFeatureData; AddEdges(new object[] { edge }, null)
  returns 1 but GetEdgeCount stays 0 and CreateFeature returns null, with or without the edge selected; InsertSheetMetalEdgeFlange2
  with SketchFeats null returned null (P39). Open: a profile sketch per edge, or the edge-flange route through a selected edge and
  InsertSheetMetalEdgeFlange2's option bits (P39c). Until then brake parts are a base flange from an open profile, or a plate and
  sketched bends, both proven.

### T4 round 2 on the Phase 4 T1 (2026-12-11, about 11:15 pm PST)
The user drew Sketch7 on the bottom face of the delivered T1 (a diagonal line across the front-left corner, a circle through the
back-left corner, a 31 mm line off the right side) and asked: chamfer and fillet the marked corner, fillet the circle corner, a 5 mm
wide extension 20 mm long with an M3 hole for a screw-on zip-tie mount. Read with sw_inspect sketch detail adopt (exact points) and
sw_render sketch while the sketch was still open (P36). Three numbers went back to him with walls computed: the chamfer as drawn left
0.6 mm to the front-left counterbore and the 1 mm reveal broke through it (he chose 6 x 6, R2 end rounds); the circle gave the corner,
not a size (R6.5); 5 mm wide leaves 0.8 mm beside an M3 hole (20 out x 12 wide, full thickness, 3.4 clearance 6 from the end).
Finding: SOLIDWORKS had snapped his sketch to the reveal's edges and a corner vertex while he drew (4 inferred coincident relations),
so Ft.Delete of the reveal was refused ("has features that depend on it") and the new corner round would have left a dangling
relation. Fix used: Sk.Edit + DeleteRelation of the four external relations (geometry unchanged), then Rough.Keep. Built: Corner
chamfer, Corner chamfer rounds, Back-left corner round, Zip-tie tab (rectangle + hole in one Top Plane sketch, Collinear with the plate
edge), the reveal re-made last on 12 edges. 22865.37 mm3, health clean, flex 10 of 10. Follow-up: Rough.Keep should offer to drop a
rough sketch's external relations (they tie a reference drawing to geometry that later edits remove).

### P69 Hole Wizard values, countersink and links (2026-12-11, about 10:05 pm PST)
On a 40 x 30 x 8 scratch plate with two sketch points selected: IFeatureManager.HoleWizard5 (counterbore 0, ISO 8, socket head cap 139,
"M3", through all, Diameter 3.4 mm, Value1 6.2, Value2 3.2, Value3..12 -1) made 'CBORE for M3 Hex Socket Head Cap Screw1' with
ThruHoleDiameter 3.4, CounterBoreDiameter 6.2, CounterBoreDepth 3.2 and no countersink (Value4 7.2 and Value5 90 deg ignored). With
distinct small positive values in Value3 and Value6 to Value12 it returned null. IWizardHoleFeatureData2: AccessSelections true,
NearSideCounterSink true, NearCounterSinkDiameter 7.2, NearCounterSinkAngle pi/2, ModifyDefinition true: 2 cones (one per hole). The
profile sketch's dimensions are "Thru Hole Dia.", "Thru Hole Depth", "C'Bore Dia.", "C'Bore Depth" and two unnamed ones (the
countersink diameter and angle); binding C'Bore Dia. (full name with @part.Part) to a parameter at 6.2, then setting it to 6.5, rebuilt
the counterbores at 6.5. Used by Ft.Hole (lib/FtHole.cs), checked by t24 (14 steps, 0 failed).

## P76, P77, P77b checks for the fixes to the camera module test's 19 problems (tests/probes/p76_plane_dim_entities.py, p77_lib_fix_probes.py, p77b_arc_missing.py; live 2026-12-12, 3:05 to 3:15 pm PST)

- **P76 dimensions to datums (issue 13).** A sketch dimension from a point to the Right Plane, the Top Plane or a model edge reaches
  `ISketchRelation.GetEntities` the same way in all three cases: the point and a hidden line of the sketch itself
  (`swSketchRelationEntityType_Line`, not among the drawn segments), so `SkRead.EntityId` called all three "model edge". The display
  dimension's `IAnnotation.GetAttachedEntities3` tells them apart: `feature 'Right Plane' RefPlane` (`swSelDATUMPLANES`), or an `IEdge`
  (`swSelEDGES`); a dimension to the origin has two `ISketchPoint`s (`swSelEXTSKETCHPOINTS` for the origin). `SkRead.DatumIds` now renames
  such ids "plane '<name>'" / "axis '<name>'"; R5 excludes them. The same probe: two redundant dimensions added with `AddDimension2` (input
  dialog off) come out driven, and `RelationManager.GetRelations(2)` (over-defining) still lists them while the sketch reads under
  defined; health no longer counts a driven dimension as over-defining (`Rules.DrivenDim`). t14 section 9 covers both.
- **P77 the library's fixes** (each on a scratch part):
  - a circle centre and a `CenterRect` centre drawn at the same place: `sgMERGEPOINTS` does not merge them (6 points before and after);
    the fallback prints "SOLIDWORKS did not merge the two points, so a coincident relation holds them". `sgCOINCIDENT` between the two
    adds a relation of type 9.
  - `Angle` on lines at 98 degrees: 98 by default, 82 with `supplement: true`.
  - a 15.0001 mm side dimensioned 15: Close prints "SET snap_w 15.0001 -> 15 mm" and the sketch is fully defined at exactly 15.
  - a sketch dimension: `IsReference` false throughout; `DrivenState` 2 plain, 1 linked to a parameter (P8), 2 again right after
    `Par.Unbind`, before any rebuild.
  - an equation file linked into a part: 3 equations (the part's own plus the file's two, appended), the file unchanged. With
    `LinkToFile = false` all 3 equations and their values stay (the global-variable flag drops), `FilePath` keeps the old path.
  - a through-all cut of a 10 mm circle tangent to a wall: `FeatureCut4` returns nothing, and the failure now ends with the touch note.
  - `ISketchArc.GetRotationDir`: 1 counter-clockwise, -1 clockwise.
- **P77b two free arcs, `Close(allowUnderDefined)`** failed in `Missing`'s Prune with "could not put back the trial relation for A0.1
  centre P0.3 (0, 0) swings about its end P1.1", on the last commit as well. Cause: `SkRead.RelKey` labels any sketch point at (0, 0) as
  "origin", so "horizontal origin to P1.1" and "horizontal P0.3 to P1.1" (P0.3 the arc centre at (0, 0)) had one key, and Prune deleted
  the other one. `RelKey` now adds the point's own id to such a point; the probe then closes with its waiver.

## P78 to P80 assembly API, component names, Pack and Go overwrite (tests/probes/p78_asm_api.py, p79_comp_names.py, p80_packandgo_overwrite.py; live 2026-12-12, 5:27 to 5:39 pm PST, installed build)

- P78: every swMateType_e and swMateAlign_e value lib/Asm.cs uses read by name (CONCENTRIC 1, PARALLEL 3, DISTANCE 5, ANGLE 6, LOCK 16,
  ANTI_ALIGNED 1). CreateMateData returns the typed IConcentric/IParallel/IAngle/ILockMateFeatureData; setting their properties
  through the interface works ("ok (interface)"). Each mate's specific feature is IMate2 with IMateEntity2 ends (ReferenceComponent,
  ReferenceType2). GetSpecificFeature2 on a "Reference" node is the IComponent2. GetCorresponding on a named face gives an IFace2,
  and IEntity.GetComponent on it the component; the Origin feature's sketch point corresponds, the feature itself does not.
  D1@<angle mate> reads in radians (0.5236 for 30 deg). Rename with option 633 on: the node, Name2 and the title change, the file
  path does not (on this install).
- P79: **AddComponents3 gives every renamed top-level component back its file-based name, with new instance numbers** ('Alpha' ->
  'p78_plate-2', 'Bravo' -> 'p78_pin-4'), whatever swExtRefUpdateCompNames (18) is (False here, and False held around an insert
  too). The name lasts through EditRebuild3, a new call, a save and DeleteSelection2 of another component; only an AddComponents3
  insert resets it. AddComponent5 leaves names alone, but places the component's bounding-box centre at (x, y, z) (a 20 mm pin
  asked for y 50 had its origin at y 40). IComponent2.Name2 = x reads back unchanged (with option 18 on or off). This is what broke
  t28 and t29 on 2026-12-12: Asm.Insert now reads the names before AddComponents3 and puts them back after, on each component object.
- P80: **SavePackAndGo never writes over a file.** Into an empty folder: statuses [0, 0, 0], all three files written. Into the same
  folder again: one status, [2] (swPackAndGoSaveStatus_FileAlreadyExist), nothing written, with SetSaveToName(true, folder) and
  with SetSaveToName2(true, folder) alike (statuses: 0 Succeed, 1 UserInputNotCorrect, 2 FileAlreadyExist, 3 SaveToEmpty,
  4 SaveError). A document with no unsaved changes is copied keeping its write time (the parts read 01:26:52 and 01:27:01 UTC,
  their own save times, the assembly the pack time), so a rewritten unchanged part reads exactly as the file it replaced. deliver
  with overwrite true now moves the files it delivered before aside (<name>.swmcp-replaced-<time>), packs,
  and deletes them once the new file is there, moving back any Pack and Go did not write; a file found again where one was moved
  aside counts as written whatever its stamp. **Pack and Go also marks the assembly
  as changed** (GetSaveFlag false before, true after; its parts stay false); a Save3 after it kept the work path. deliver takes a
  flag that appears across Pack and Go alone as Pack and Go's and runs its read-back, which closes the assembly without saving.

## P70 to P75 assemblies (tests/probes/p70_assembly.py, p70b, p70c, p70d; live 2026-12-12, 2:38 to 2:46 pm PST, in-process host)

Scratch parts in `<work_dir>\probes`: a 60 x 40 x 6 plate with a 6.2 hole at its centre, a 6 x 20 pin; one assembly. Decides DESIGN X1
to X6 (Phase 10). Every call below was compiled with `sw-mcp.exe compile` first.

- **P70 inserting.** `AddComponent5` returns null while the part is closed and works once it is open (`OpenDoc6`, then
  `ActivateDoc3` back to the assembly); it places the component's bounding-box centre at the point given, not its origin (the plate's
  origin landed at y -3). `AddComponents3` works with the part closed and places the origin by the 16-number transform (rotation 9,
  translation 3 in metres, scale 1, 3 unused). `FixComponent` on the selected component works (`IsFixed` true).
- **P70 naming.** `IComponent2.Name2 = x` changes nothing (tried with `swExtRefUpdateCompNames` off and with
  `swFeatureManagerEnableRenamingComponent` (633) on). Renaming the component's FeatureManager node works: walk `FirstFeature` for
  type `Reference`, set `IFeature.Name`; `Name2` then reads the new name ("Base plate", "Pin", no "-1"), with 633 off or on, and holds
  after a rebuild.
- **P71 mates.** `CreateMateData` + `CreateMate` returns null when `EntitiesToMate` is a plain `object[]`, whatever the entities came
  from. It works when the array is `DispatchWrapper[]` and each entity is the part's own feature taken into the assembly by
  `IComponent2.GetCorresponding(((IPartDoc)comp.GetModelDoc2()).FeatureByName(plane))`. The base `IMateFeatureData` has no
  `EntitiesToMate`; cast to the typed data (`ICoincidentMateFeatureData`, `IDistanceMateFeatureData`). Three mates (Right/Right and
  Front/Front coincident, Top/Top distance 2 mm) left the pin fully placed. A conflicting Top/Top coincident is still created: its
  `GetErrorCode2` is 47, the distance mate it fights reads 46 as a warning, and the pin's status reads over-defined (4); deleting it
  (`DeleteSelection2`) clears all three. The distance mate's dimension is `D1@Pin lift` (`doc.Parameter` finds it, full name
  `D1@Pin lift@p70_asm.Assembly`), and the equation `"D1@Pin lift" = "lift"` drives it.
- **P72 placement status.** `IComponent2.GetConstrainedStatus()` (`swConstrainedStatus_e`): fixed plate 3, free pin 2, fully mated
  pin 3, over-defined 4.
- **P73 interference and clearance.** `InterferenceDetectionManager` (`TreatCoincidenceAsInterference` false) reports nothing for
  the mated pair, nothing for two plates touching on a face, and 4679.2 mm3 for two plates overlapping by 30 x 4 x 40 mm less two
  half holes, the volume worked out by hand; about 1 to 2 s on three components. `IMeasure.Calculate(null)` on two selected components
  gives their smallest distance: 27.0002 mm for the free pin above the plate, 0.1 mm once the pin is mated in its hole.
- **P74 saving.** `sw_session save` of the assembly left both part files' write times unchanged. Pack and Go (`PackAndGo`, the class
  type, from `GetPackAndGo`; `SetSaveToName(true, folder)`, `FlattenToSingleFolder`) wrote the assembly and both parts, statuses 0.
- **P75 linked equation file.** On the pin part: `FilePath` = the file, `LinkToFile` = true, `UpdateValuesFromExternalEquationFile()`
  brought `"pin_h" = 25` in (volume 565.5 to 706.9 mm3). After the file was changed to 30, a plain `ForceRebuild3` of the assembly
  picked it up (848.2 mm3) without another update call.
- **P75b one file, two parts** (tests/probes/p75b_shared_equation_file.py, 2:46 pm PST). Linking appends the file's equations
  (`"shared_t" = 6`, `"shared_h" = 20`) to each part's own and writes none of the part's equations into the file. A change made in
  the plate's own equation manager (`set_Equation` on the linked `shared_t`) does not take: the plate still reads 6. Saving the plate
  (`Save3`) leaves the file as it was, and the pin still reads the file's values. So with the API the file is the only place a
  shared value changes, and sharing one file did not lose anything; the help's warning was not reproduced. Not tried: an edit of a
  linked equation in SOLIDWORKS' own Equations dialog.

## P81 to P89 and P46: making kit and cabinets (live 2026-12-14, 1:05 to 1:30 pm PST, in-process host, scratch parts `sw-mcp-work\probes\p82_holes.SLDPRT` and `p46_cab.SLDPRT`, a scratch assembly holding one vendor part)

**Rule found twice: an array of COM objects handed to SOLIDWORKS is `DispatchWrapper[]`, never a plain `object[]`** (as P71 found for
mates). `IModelDocExtension.RayIntersections` with a plain `object[]` of bodies raised an access violation (1:24 pm PST; never call it
that way again). `IFeatureManager.CreateSaveBodyFeature` with a plain `object[]` returned null and left an empty assembly file. Both
work with `DispatchWrapper[]`.

**P81 vendor file (a vendor's SOLIDWORKS part for an M3 x 10 socket head screw, supplied by the user).** File properties read
through `Extension.CustomPropertyManager[""]`: `PartNo`, `Material` (the material as text, a stainless grade here), `Finished
Material`, `Vendor`, `Copyright`, a terms-of-use property, `Desc1` to `Desc3`, `Product Detail Link`. The part's Material feature is empty: density 1000 kg/m3, mass 0.1191 g for 119.07 mm3.

**P82 and P83 Hole Wizard, `HoleWizard5(type, standard, fastenerType, size, endType, diameter, depth, length, value1..value12, threadClass, reverse, featureScope, autoSelect, ...)`, ISO = standard 8.**
- Counterbore 0 / 139 (in use since P69). Countersink 1 / 140 `"M4"` through all: made; value1 = countersink diameter, value2 = angle
  (rad); defaults from the table when -1 (M4: thru 4.5, csk 8.96 at 90 deg). Dimensions `Thru Hole Dia.`, `Thru Hole Depth`,
  `Near C'Sink Dia.`, `Near C'Sink Angle`. Read back `Type` 44.
- Clearance hole 2 / 144 (`Screw Clearances`) `"M3"`: **through all (end 1) returns null** whatever the diameter and depth; blind is made
  (default Ø3.4 normal fit), then `EndCondition = 1` through `ModifyDefinition` makes it through all. For this type value1 is read as the
  hole fit (2.06 gave fit 2). `HoleFit` 0 close, 1 normal, 2 loose, but changing it afterwards does not change the diameter: the
  library passes the diameter itself (its own ISO 273 table). Blind reads `HoleDiameter`, through all reads `ThruHoleDiameter` (the
  other is 0). Dimensions `Hole Dia.`, `Hole Depth`, `Drill Angle`. Read back `Type` 22.
- Drill sizes 2 / 143: the size string is `"Ø4.0"` (with the sign and one decimal; `"4.0"` and `"Ø4"` return null); an explicit
  diameter off the table (4.1) is kept. `NearSideCounterSink` + `NearCounterSinkDiameter` + `NearCounterSinkAngle` add a lead-in;
  `DrillAngle = pi` makes a flat bottom. This is the insert pilot.
- Tapped hole 4 / 147: `"M5x0.8"` and `"M4"` both accepted, read back as `M5`, `M4`. Blind: `TapDrillDiameter` (M4 3.3, M5 4.2),
  `TapDrillDepth` = the depth given, `ThreadDepth` defaults to 2 d: **deeper than the drill it leaves a rebuild warning** (M5 at 9 mm,
  1/4-20 at 9 mm), so the library always sets `ThreadDepth`. Through all: `ThruTapDrillDiameter`, `ThreadEndCondition` 0.
  `CosmeticThreadType = 2` adds a `CosmeticThread` sub-feature (`Hole Thread1`), and the setting sticks for the next hole, so it is set
  every time. Dimensions `Tap Drill Dia.`, `Tap Drill Depth`, `Thread Major Dia.`, `Thread Depth`, `Drill Angle`. Read back `Type` 31.
- ANSI inch = standard 0: clearance 22 `"#6"` gives Ø4.318; tapped 27 `"1/4-20"` gives tap drill 5.105.
- Read back for the fastener wizard: `IWizardHoleFeatureData2.Type`, `Standard2`, `FastenerType2`, `FastenerSize`, `EndCondition`,
  the diameters and depths above, `GetSketchPointCount()`.

**P84 materials and colours.**
- `IPartDoc.SetMaterialPropertyName2("", "SOLIDWORKS Materials", name)` (an empty database name also works) sets the material and
  the mass follows (ABS 1020, 6061 Alloy 2700, AISI 304 8000, Plain Carbon Steel 7800, Nylon 6/10 1400 kg/m3). **An unknown name
  changes nothing and reports nothing** (PLA, PETG are not in the SOLIDWORKS library): read back with `GetMaterialPropertyName2` and
  fail, and give print plastics a density from the library's own table.
- `IBody2.SetMaterialProperty(config, db, name)` returned 1 and changed neither the name nor the mass: body materials are not used.
- Colours (9 doubles: r, g, b, ambient, diffuse, specular, shininess, transparency, emission): part `IModelDoc2.MaterialPropertyValues`,
  face `IFace2.MaterialPropertyValues` (`HasMaterialPropertyValues`), feature `IFeature.SetMaterialPropertyValues2(values, 2, null)`.
- Component level: `IComponent2.SetMaterialPropertyValues2(values, 1, null)` colours the component and leaves the vendor file clean.
  `IComponent2.SetMaterialIdName("SOLIDWORKS Materials|AISI 304")` (database, a bar, the name; the bare name is accepted and does
  nothing) is stored but **the assembly's mass does not change** (0.1191 g before and after). So a vendor part's mass in the BOM is
  its volume (`IComponent2.GetBodies3` + `IBody2.GetMassProperties`) times a density from the library's table keyed by the vendor's
  `Material` text (0.953 g at 8000 kg/m3 for the M3 x 10 screw).

**P85 assembly section.** `sw_render` with `section: {plane: "Front Plane"}` on the assembly cut the component in the picture: the
existing section code serves assemblies.

**P86 ray thickness.** `IModelDocExtension.RayIntersections(DispatchWrapper[] bodies, double[] points, double[] directions,
options 1 + 4 (normals, entry and exit), hitRadius 1e-7, offset 0, highPrecision true)` returns the hit count;
`IModelDoc2.GetRayIntersectionsPoints()` gives 9 doubles per hit: body index, ray index, kind (17 entry, 33 exit), x, y, z (m), and the
normal. A ray down the 12 mm block gave hits at y = 12 and y = 0; a ray down a through hole gave none; a ray across two holes gave
both walls. Wall thickness = distance between an entry and the next exit of the same ray.

**P87 configurations.** `IModelDoc2.AddConfiguration3(name, comment, "", 0)` makes the configuration and activates it;
`IDimension.SetSystemValue3(value, 1, null)` changes the dimension in this configuration only (100 mm in Default, 120 mm in Long);
`IFeature.SetSuppression2(0, 1, null)` suppresses per configuration; `SetMaterialPropertyName2(config, ...)` sets a material per
configuration; `ShowConfiguration2(name)` switches back; `GetSystemValue3(3, names)` and `IsSuppressed2(3, names)` read several
configurations at once. A global variable keeps one value: `SetEquationAndConfigurationOption(..., 3, names)` returned -1, so
configurations vary dimensions, not variables.

**P46 cabinets.**
- `int()` works in an equation: `"bore_n" = int(("cab_h" - 37 - 37) / 32) + 1` gave 21, and as the count of `Ft.LinearPattern` it made
  21 holes at `cab_h` 720 and 23 at 800.
- A body's name is the name of the last feature that changed it (`Side left` became `Bores`, then `Rear bore`); assigning
  `IBody2.Name` did not rename it. `IBody2.GetFeatures()` lists its features with the creating one first: a panel is identified by
  that first feature, never by the body name.
- `CreateSaveBodyFeature(DispatchWrapper[] bodies, string[] paths, assemblyPath, false, false)` writes one derived part per body,
  adds a `Save Bodies1` feature (type `CreateAssemFeat`), opens the new parts and an assembly (unsaved `AssemN` when the assembly
  path is empty) and makes the assembly the active document: the caller closes or saves them and activates the master again.
- Not probed: the SOLIDWORKS cut list (weldment feature). The cut list is sw-mcp's own, from the bodies (the plan's default).

## P90 to P94 and T9: units, equation hand-over, component names, saving parts under an open assembly (live 2026-12-14, 1:50 to 2:20 pm PST, in-process host, SOLIDWORKS pid 5500; scratch files `sw-mcp-work\tests\T9\` and `probes\p91_lip.SLDPRT`)

- **P90 units.** The user's part template reads unit system 4 (Custom) with linear unit 0 (mm), so a units check reads
  `swUnitsLinear`, never the system. In an IPS document `IEquationMgr.get_Value` returns document units: `"w" = 120mm` reads
  4.72440945, `Par.Set("v", 50)` writes `50mm` and reads 1.9685, and a bare number (`"u" = 2`) is in document units and stays 2 when
  the units change. `SetUserPreferenceInteger(swUnitSystem, 0, swUnitSystem_MMGS)` sets system 5, linear 0, and the values then read
  120, 50, 2. `sw_session units_mm` does this on a part or assembly this server created.
- **P91 a linked file and a part's own variable of the same name.** Setting `FilePath` and `LinkToFile` while the part has its own
  `"bar_len"` puts the file's equation in the place of the part's own, where it stood (index kept, the file's text and comment), and
  appends the file's other variables at the end; the part then has one `bar_len`, not two, and the equations that use it keep
  working (file 13in over own 12in: the dimension read 330.2). Deleting the own copies first and then linking left every equation
  that used them in error, reading 0, with the file's variables appended after them; `Add2` with solve true then returned -1.
  `Par.LinkTakeOver` therefore links first and never deletes; when a handed-over value differs it turns the link off, writes the own
  text back with `set_Equation` and deletes what the file added. Checked on the scratch part: refusal with the part as before (12in
  kept), link with equal values, a change in the file read by `Par.Refresh` (14in, 355.6 mm wide), `Par.Set` on a handed-over
  variable refused. After `LinkToFile = false` the variables stay in the part with the file's text.
- **P92 `IModelDocExtension.ReloadOrReplace` resets component names.** Called on one component's document (ReadOnly false, the same
  path, DiscardChanges true, ForceReload true) while its assembly was open: every renamed top-level component took its file-based
  name back with a new instance number (`Cabinet lip` to `T9_lip-8`), as `AddComponents3` does (P79). `sw_session activate` of a part
  and back did not. The server never calls ReloadOrReplace; a script should not either.
- **P93 a part whose equations change while an assembly that uses it is open cannot be saved until the assembly is closed.**
  `Save3(1)` on the part returns false with `swGenericSaveError` (1); `Save3(0)` shows "An unknown error occurred while accessing
  <part file>"; `SaveAs3` with Silent and Copy fails the same way (the target file is created); `Save3(Silent | SaveReferenced)` on
  the assembly returns true and leaves the parts unsaved and dirty. Only SOLIDWORKS held the files (Restart Manager), the folder was
  writable, the parts were not read-only. Narrowed on a copy of the T9 assembly (2:52 to 3:00 pm PST): one new global variable
  (`IEquationMgr.Add2`, solved or not, then `EvaluateAll` and rebuilds of the part and the assembly) is enough, linked file or not;
  deleting it again makes the part save. A part made dirty by opening the assembly (its linked file read again) saves. The
  assembly's own new variable saves. The same link or variable on a part with no assembly open saves at once. **Way out, checked
  on a part loaded only through the assembly (`Visible` false):** `IModelDoc2.Visible = true` and `ISldWorks.ActivateDoc3(part
  path)` give it a window; `CloseDoc(assembly)` then leaves it open with its changes; `Save3` succeeds; `OpenDoc6` opens the
  assembly again. `sw_session save` does this itself since the build of 3:06 pm PST. So `Asm.LinkAll` (which links through the component
  documents) leaves parts that need it. Run live 3:07 pm PST on the copy `probes\p94_module.SLDASM`: a new variable in the end cap
  through the open assembly, then `sw_session save` saved four parts at once, was refused on the end cap, saved and closed the
  assembly, saved the end cap, opened the assembly again and put back six purpose names. The variable was removed and saved again
  (deleting an equation does not set the dirty flag: `SetSaveFlag` first).
- **P94 a component's purpose name does not survive closing and opening the assembly; `ComponentReference` does.** Names set
  through the FeatureManager node (P70) held through a save; after `sw_session close` and `open` every component read its
  file-based name with instance 1 (`body-1`), with `swExtRefUpdateCompNames` (18) false and option 633 false (seen
  twice). On a copy of the assembly, `IComponent2.ComponentReference = "Body"` (set on four components, saved) read back after a
  close and open ('Cabinet lip', 'Body', 'Tray', 'Camera clamp'), while the node renames were gone again. So the purpose name is
  kept in `ComponentReference` and put back on the node when the assembly is read. After the second close and open all six
  references held ('End cap', 'Tray', 'Back cover', 'Cabinet lip', 'Body', 'Camera clamp') and every node read `<file>-1` again,
  so the node is reset on every open. `sw_session open` puts the names back for an assembly this server created (build of 3:09 pm PST, not run yet);
  `Asm.Comp` must also look a name up in `ComponentReference`.
- **IMeasure on two components that touch.** `Calculate(null)` returns true with `Distance` -1 and `IsIntersect` true (six
  face-to-face pairs of the module); `sw_check clearance` listed them as NOT MEASURED. It now counts them as 0 mm (touching).
- **T9 result.** `T9_module.SLDASM`: the lip block fixed at the origin; body, tray, back cover and end cap each with three coincident
  mates of their planes to the assembly's (they are modelled in the module's frame); the clamp concentric on the left post pilot,
  seated on the post top, parallel to the tray's Right Plane. 6 components, 15 mates, every component fully placed, no mate error,
  `INTERFERENCE: none`, `CLEARANCE: all pairs >= 0.3 mm or touching (15 pairs)` (six touching), `HEALTH: clean`. The 25 variables that
  two or more parts carried, each with one expression, became the assembly's own (`Par.Expr`), were written to
  `T9_module.equations.txt` (`Asm.Shared`) and each part was linked with `Par.LinkTakeOver`. `bar_len` 12in to 13in in the assembly,
  shared again, one `ForceRebuild3` of the assembly: lip and body 304.8 to 330.2 mm, end cap moved 12.7 mm, 637960.09 to 678840.52
  mm3, no interference; back to 12in gave 637960.09 mm3 again. The same after closing and opening the assembly. Because of P93 the
  parts were saved by linking each one by itself and saving it before the assembly was opened.

## P95 Hole Wizard tapped holes and flat-bottom pilots (live 2026-12-14, 3:15 to 3:28 pm PST, in-process host, scratch part `sw-mcp-work\probes\p95_tap.SLDPRT`, closed without saving)

- **A blind tapped hole from HoleWizard5 is cut at the thread's major diameter over the thread depth.** `Ft.Tap("M3", 8, 6)`
  made `Type` 31 (`swTapBlind`) with a 3.0 mm cylinder (56.55 mm2) over the 6 mm thread and the 2.5 mm tap drill only below
  it. Such a hole could not be tapped; the t30 reader saw it as "counterbore 3 x 6".
- Setting `TapType` (0 to 3, always reads -1), `CosmeticThreadType` (0, 1, 2) or `ThreadDiameter` (2.5 or 3) through
  ModifyDefinition, with a rebuild after each, left the 3 mm cylinder in place.
- **`Type = 46` (`swTapBlindCosmeticThread`) through ModifyDefinition fixes it:** one 2.5 mm cylinder the whole 8 mm and
  the thread kept as `Hole Thread` (cosmetic). The same call reset `DrillAngle` to 0.17 deg (a 4 mm tip cone). A second
  ModifyDefinition that sets only `DrillAngle = 118 deg` holds: removed volume 40.499 mm3 = a 2.5 x 8 bore with a
  118 deg tip, exactly.
- **An insert pilot's flat bottom did not hold either.** `Ft.Insert("M3")` set `DrillAngle = pi` in the same
  ModifyDefinition as the lead-in (`NearSideCounterSink`, 4.6 mm); it read back 118 deg with a cone floor (y 4.1 to 5.3),
  so `NameHoleFaces` found no floor to name. A second ModifyDefinition with only `DrillAngle = pi` gave a plane floor
  at the 6.7 mm depth, lead-in kept.
- Built 3:30 pm PST in `Ft.Hole` (lib/FtHole.cs): a blind tap gets `Type = 46`, and a blind tap or insert gets a second
  pass that sets the drill angle alone and fails loudly when it does not read back.

## P96 Equations added without a solve (live 2026-12-14, 6:28 to 6:36 pm PST, in-process host, SOLIDWORKS pid 6880; a scratch rehearsal of the camera module part, 59 features)

- **Why:** stage times of the camera module build grew from 22 s to over 120 s. Timed in one script: a sketch with 4 dimensions closed
  in 2.3 s without parameter links and 19.9 s with 4 (`Bind`); a cut took 4.3 s with a plain depth and 11.7 s with a bound one.
  A full rebuild of the part (`ForceRebuild3` or `EditRebuild3`) took 2.7 to 2.9 s. Sketch calls themselves took 80 to 250 ms.
- `IEquationMgr.Add2(-1, text, true)` (solve) took 1.8 s; `Add2(-1, text, false)` took 10 to 36 ms. `Par.Bind` called it twice
  (once in `Par.Eval` for a temporary `__eval`, once for the link), so each link cost two rebuilds.
- **Without a solve the value is there at once:** `get_Value` right after `Add2(..., false)` read 7 for `"wall" * 2` and 35.925
  for `"lip_drop" + 1`; a dimension reference (`"probe2_w@Probe timing 2" + 1` = 8), a function (`tan("gusset_ang") * 10` = 10)
  and an inch variable (`"bar_len" / 2` = 152.4) evaluated too.
- **A bad expression is still refused without a solve:** an unknown name and a syntax error (`3 +* 2`) both returned -1, as with a
  solve.
- **A link added without a solve moves geometry only at the next rebuild:** binding a 10 mm dimension to `"wall" * 2` left it at
  10 mm; `EvaluateAll` (0 ms) did not change it; `EditRebuild3` made it 7 mm. `Par.Bind` only links a dimension to an expression
  that already equals it, so nothing waits for that rebuild.
- Changed (built 2026-12-14, Phase 12): `Par.Bind`, `Par.Eval`, the global-variable add in `Par.Write` and the suppression condition in `Ft` add with
  `solve = false`.

## P97 Relations to model geometry, and what happens when the edge is split (live 2026-12-14, 6:38 to 6:44 pm PST, in-process host, SOLIDWORKS pid 6880; scratch part `sw-mcp-work\probes\p97_snap.SLDPRT`)

Block 100 x 60 x 20 on the Top Plane with a 20 mm through hole; sketch 'P97 snaps' on its top face; points and lines made with
`AddToDB` on (no inference), then each relation added with `SketchAddConstraints` on a sketch entity and a model edge or vertex
(`IEntity.Select4`):
- **Every relation the library lacked is accepted against model geometry:** `sgATMIDDLE` point + model edge (type 12; the point
  went to the edge's midpoint), `sgSAMELENGTH` line + model edge (14; the line became 60 mm), `sgHORIZONTALPOINTS2D` and
  `sgVERTICALPOINTS2D` point + model vertex (25, 26), `sgCOINCIDENT` model vertex + sketch line (9; the line's infinite extension
  passes through the vertex), `sgATINTERSECT` point + two model edges (13), `sgCOLINEAR` line + model edge, `sgTANGENT` line +
  the hole's circular edge.
- `ISketchRelation.GetEntities` returns the model edge or vertex as an `ISketchSegment` or `ISketchPoint` whose `GetSketch` is the
  sketch itself; `GetSketchSegments` does not list it (the sketch kept its 4 segments). SOLIDWORKS holds a hidden projected copy.
- **Off the sketch plane:** in a sketch on the Top Plane (y = 0), midpoint of the top front edge (y = 20) put the point at
  (0, 0, 30) and collinear with the top right edge put the line at x = 50: the relation acts on the projection.
- **Change test:** block 100 x 60 -> 140 x 80 and one rebuild: every snapped entity followed (midpoint at the new centre, the equal
  line 80 mm, the aligned points and the intersection at the new corner, the line through the vertex re-aimed at the new corner,
  both projected snaps); 0 dangling, 0 broken.
- **Split test (the research's open question):** a 10 x 10 mm notch cut through the middle of the front edge and moved before the
  sketches (`ReorderFeature`, swMoveBefore). **The midpoint relation re-attached to one piece without any error:** the point jumped
  from x = 0 to x = -37.5 (the middle of the left piece, -70 to -5), with 0 dangling, 0 broken and no rebuild warning; the projected
  midpoint jumped the same way. Collinear and intersection relations on the same edge stayed right (any piece gives the same line
  and corner). Deleting the notch put the point back at x = 0. Only the change report saw it ("moved P0.1 (0, -40) -> (-37.5,
  -40)").

## P98 Replace Entity versus delete and redraw (live 2026-12-14, 6:44 to 6:46 pm PST, same part)

- **`ISketchManager.SketchReplace2(false, false)`** with the old segment selected first (`Select4(false)`) and the new one second
  (`Select4(true)`) returned true. The old line went, the new one took its place: the `block_w` dimension stayed on it, and every
  relation in later sketches that referenced the edge or face it made (8 in 'P97 snaps', 2 in 'P97 projection') stayed attached,
  0 dangling, no rebuild warning. The old line's own Horizontal relation went with it (the sketch became under defined).
- **Delete and redraw the same line instead:** 5 of the 8 relations in 'P97 snaps' (types 12, 25, 26, 27, 13: midpoint, both
  vertex alignments, collinear, intersection) and 1 of 2 in 'P97 projection' dangled; both sketches got the rebuild warning
  `swSketchErrorExtRefFail`; `block_w` was deleted with the line.

## P99 The mates the library lacked (live 2026-12-14, 6:52 to 6:56 pm PST, in-process host, SOLIDWORKS pid 6880; scratch parts and assembly `sw-mcp-work\probes\p99_*`)

A base 80 x 10 x 40 with a 10 mm hole at x = 25, a tab 20 x 10 x 10 and a pin 10 x 30, faces named in the parts; one fresh component
per mate, each made with `CreateMateData(type)`, its typed data filled, then `CreateMate`:
- **Width** (`IWidthMateFeatureData`: `WidthSelection` = the base's two end faces, `TabSelection` = the tab's two side faces,
  `ConstraintType` = `swMateWidth_Centered` 0): made as `MateWidth`, error 0; the tab moved from x = 10 to x = 0.
- **Profile Center** (`IProfileCenterMateFeatureData`: the tab's bottom face and the base's top face, `MateAlignment` 1 anti-aligned,
  `LockRotation` false, `OffsetDistance` 0): `MateProfileCenter`, error 0; the tab went to (0, 10, 0) and read **fully constrained
  (status 3)**: a rectangle on a rectangle also lines up the edges. One dimension D1 = 0 (the offset).
- **Symmetric** (`ISymmetricMateFeatureData`: `SymmetryPlane` the base's Right Plane, unwrapped; `EntitiesToMate` two entities):
  **two component Right Planes: `CreateMate` returned null** with alignment 0, 1 or 2. Two faces (one tab's right face, the other's
  left): `MateSymmetric`, error 0, the tabs went to x = -30 and 30 about x = 0. A wrapped `SymmetryPlane` threw "Specified cast is not
  valid".
- **Tangent** (`ITangentMateFeatureData`: the pin's side and the base's top face): `MateTangent`, error 0; the pin lay down on the top
  face (its axis 5 mm above it).
- **Perpendicular** (`IPerpendicularMateFeatureData`, the pin's Top Plane and the base's Right Plane; no alignment member): made,
  error 0.
- **Concentric with `LockRotation` = true**: made; `GetDefinition()` reads `LockRotation` True back.
- **Distance limit** (`IDistanceMateFeatureData` with `IsAdvancedMate` true, `Distance` 20, `MinimumDistance` 10, `MaximumDistance`
  30 mm): made as **`MateLimitDistanceDim`** named LimitDistance1; one display dimension, D1 = 20; the range is read back from the
  definition only (advanced True, 20, 10, 30). The pin moved to y = -20 (the other side of the plane).
- **Angle limit** (`IAngleMateFeatureData`, `IsAdvancedMate`, `Angle` 30, `MinimumAngle` 0, `MaximumAngle` 90 deg):
  **`MateLimitPlanarAngleDim`**, D1 = 30 deg; the tab stayed at 0 deg, inside the range.
- `AsmRead.FreeOf` read "it moves freely" for every one of them: mates made outside `Asm` have no record, so the free read has nothing
  to work from (the library's own mates now record their kind).

## P100 A motion study showing when its document closes (crash 2026-12-15, 12:54 am PST, SOLIDWORKS pid 13044; probed live the same day until 12:26 pm PST, in-process host, pid 1204, scratch assemblies `sw-mcp-work\motion_probe\` and `tests\t38_motion.SLDASM`)

**The crash.** An assembly this server built had a motion study showing whose start keys no longer matched the model. `sw_session
close` (discard) answered "Closed ... Active document now: none", and SOLIDWORKS then showed the prompt **"Update Initial
Animation State"** ("Due to model changes, the following components or features cannot be set to their previously-specified
locations or values at the start of the animation ... Yes / No") with no document open. Pressing No killed SOLIDWORKS.
`swxJRNL.BAK` ends with `SetTime(0)`, `EditRebuild3`, `CloseDoc`, then a stack in sldanimateu (nearest symbols
`uiCreateMotionReportCmd_c::~uiCreateMotionReportCmd_c`, twice) called from mfc140u; `SolidWorksPerformance.log` (in the CXPA zip)
has `Access Violation at 694C624F435F7573 ... attempt to write`. That address is text (the bytes read "su_CObLi"): a pointer
overwritten by a string, so an object used after it was freed. The prompt's handler ran on a study that went with the document.
The Windows event log has no entry for it. Not reproduced on purpose (it costs the session, and the sign-in is the user's).

**When SOLIDWORKS asks** (two pegs, a distance mate driven by a parameter, Motion Study 1 keyed):
- The model is changed on the Model tab (the mate's parameter, 30 to 10 mm), then the study is shown again
  (`IMotionStudy.Activate`, `SetTime(0)`): the prompt opens after the script has returned, between 0.2 and 1 s later (it is
  posted; a `sw_dialog` call 0.17 s after the script did not list it yet).
- A study left in that state asks again at the next event while it shows: after a save, after a script that only read, after
  the change to the Model tab. Answered once on the Model tab, it did not come back (rebuild, save, close).
- No prompt: a study just made (`CreateMotionStudy`, which shows it at once), a study that was never keyed, a study keyed
  and changed without leaving it, and (one run) a stale study that a script showed and left again before it returned.
- From out of process the prompt was open 9 ms after `ActivateMotionStudy("Model")` returned.
- The prompt can also open inside a script: in one run the calls after `Activate` (`SetTime(0)`, `EditRebuild3`) opened it
  three times inside the script, which waited at each one until it was answered and outlived its 120 s limit. The dialog
  lists what no longer fits: "D1@Gap@... - mate dimension value" and "Peg B - position".
- And inside `Activate` itself: with `Activate` as the script's last call the prompt came after the script in nine runs and
  inside the call in one (1:53 pm PST). The script waits there; answered No through `sw_dialog` (document open) it ended, and
  the close that followed asked once more on the tab change and the guard answered it.
- Answered while its document is open, the prompt is harmless: No pressed more than a dozen times that day (by hand and by
  the guard) and Yes three times the night before, no crash. No leaves the animation unchanged and nothing in the document changes.
- The API closes a document under that prompt or just before it opens: the close that crashed came 14 s after a script that
  had shown the stale study, and nothing checked for a dialog in between.

**Leaving a study.** `IMotionStudy` has no Deactivate (members read from the interop: Activate, IsActive, Calculate, Play, Stop,
SetTime, GetTime, SetDuration, StudyType, CreateDefinition, CreateFeature, SaveToAVI and others).
`IMotionStudyManager.ActivateMotionStudy("Model")` returns True and every study's `IsActive` reads False afterwards; `""`,
`"model"` and `"3D Views"` return False. The name is the tab's, so English only. `swCommands_e` has no command for the Model tab.
A document saved with a study showing opens on its Model tab.

**Consequence** (`Session.MotionCloseGuard`, test t38): before `sw_session close`, `close_scratch`, `deliver`, `restore`, the
rollback of a failed script and the save that closes an assembly to save its parts, the server brings the Model tab forward when
a study is showing, waits up to 3 s for the prompt, presses No, and refuses the close when the prompt stays or the tab cannot
be changed. `sw_dialog` refuses to answer that prompt while no document is open.

**Verified** (2026-12-15, 1:13 to 2:01 pm PST, SOLIDWORKS pid 8212 after a restart). t38: 35 steps, 0 failed expectations,
four runs. The guarded close ran in the state that crashed seven times (five in test runs, two from the live session): the
Model tab came forward, the prompt was answered No, the assembly closed, no dialog was left and SOLIDWORKS went on. One more
t38 run stopped in its own script (the prompt inside `Activate`, above), not in the guard; the test now answers that prompt
and reads the script's result from `sw_status` (drive.py step `when`), a path no run has taken since. The other close paths on
the same build: t05, t08, t12g, t15, t17, t18, t19, t23, t26, t28, t29, t37, T5 and T6, each 0 failed expectations. Not
tested: `sw_dialog` refusing the prompt with no document open (that state cannot be made safely).

## P101 Create3rdAngleViews2 needs the model open in its own window (live 2026-12-15, 1:28 to 1:50 pm PST, in-process host, SOLIDWORKS pid 8212; test t03 on `sw-mcp-work\t01_plate.SLDPRT`)

- No document open: `IDrawingDoc.Create3rdAngleViews2(path)` returned False and made no view. In the same script
  `CreateDrawViewFromModelView3(path, "*Isometric", ...)` then made its view from the same file, so the file itself loads.
- The model loaded only as the reference of another open drawing (listed "not visible"): False again.
- The model open in its own window: True, three views, 6 model dimensions brought in (12:59 am and 1:49 pm PST after t01; 1:50 pm
  PST with `sw_session open` on the file as the test's own step and nothing else open).
- t03 had passed only because t01 leaves the plate open. Run alone it failed, and the drawing a failed run leaves open keeps
  the plate loaded, so t01's `save_as` was then refused (it never writes over an open document's file). t03 now opens the
  plate itself.

## P102 Which way a mate turns a part: a test assembly's retries, and the library changes (2026-12-15, 2:11 to 2:32 pm PST, in-process host, SOLIDWORKS pid 8212; test t37 and a scratch copy of a 20-part articulated test assembly)

A 20-part articulated test assembly (67 mates) had to make every mate through its own helper: make it, check that no component
turned more than 135 deg off the pose it was inserted in, delete it and make it the other way when one did. Its last full run
(12:30 am PST) retried 13 mates: 9 concentric mates with a named cylindrical face at one or both ends, 2 distance mates on the
wrong side, a tangent and one that over-defined. What the library did, and does now:

- **Concentric.** With a named face the mate was ALIGNED, and which way a cylinder's axis runs is SOLIDWORKS' choice, so the
  part turned end for end in 9 of 11 such mates. Only a face found by shape took swMateAlignCLOSEST. Now a face of either kind
  at either end takes CLOSEST: t37 mates one pin as inserted and one turned upside down first to the same hole, and each keeps
  its own way up (Y axis 1 and -1). Two datum axes stay ALIGNED. The assembly's build stage on a scratch copy: 1 retry instead of
  10 (the distance mate 'J1 bearing gap', wrong side first), HEALTH clean, interference none.
- **Coincident between two faces.** flip false leaves them flush (side by side, looking the same way): a tab's bottom face on a
  base's top face turned the tab over into the base. A seat is flip: true (tab upright at y = 10). Unchanged; the call now
  prints "Both faces look the same way (flush) ... pass flip: true" when both ends are planar faces and flip is false.
- **Distance between two faces that look at each other** could not be made: the mate was always ALIGNED and flip is the side of
  the dimension. New argument opposed: true (ANTI_ALIGNED) on Asm.Distance and Asm.DistanceLimit: the tab 5 mm above the base's
  top face, upright (y = 15). The mate's record stays "distance".
- **Limit mates.** With two plane mates and a distance limit as the only thing on its third direction, SOLIDWORKS reads the pin
  as fully constrained (status 3), and the library said "fully placed". It now says "reads fully placed in SOLIDWORKS, but it
  moves within the limit mate 'Pin D travel' (range 10 to 30 mm): it still slides along Y" (the mate's line, sw_inspect
  components, and a sentence at Asm.Close). A component whose other mates hold that motion still reads fully placed.
- **Width and ProfileCenter** leave a half turn open (a jaw turned end for end in its slot under Width; a ProfileCenter mate came
  back turned 180 deg on a later rebuild). Seen on the fixture, not probed again; the guide says to hold the direction with
  one more mate.
- **Flex ranges** for a parameter written in inches are in inches (guide checks said so; the tool description said mm). Wording
  fixed, behaviour unchanged.

Not built: mates that keep a posed component where it is in general (the least-movement choice of alignment and side for
every mate kind, which would replace the fixture's helper), and Asm.Insert with an orientation.

Regressions on this build, all 0 failed: t37 (22 steps, with the new cases), t28, t29, t30, t22, T8, t12f.

## Other observations

- **SOLIDWORKS memory over a long test session (2026-12-12).** After about 24 h and 708 new documents in one SOLIDWORKS session
  (started 2026-12-11 3:26 pm PST), Windows' committed memory stood at 42.8 of 44.3 GB while every process's own memory came to
  12.6 GB; SOLIDWORKS had 148 GB of address space, about 56,600 handles and 4,035 GDI objects. A regression that went on without the
  host added scratch parts, and SOLIDWORKS showed five "critically low on committed memory" warnings (Yes / No, "strongly recommends
  that you do not continue"), stopped answering (all 155 threads suspended once, no debugger, no error report) and was gone between
  3:32 and 3:49 pm PST with nothing logged. With it gone, committed memory was 6.8 GB. `tests/drive.py` now stops at 85 % of the
  commit limit (`SWMCP_COMMIT_STOP`); restart SOLIDWORKS between long test sessions.
  Before it died, the strain showed as false failures, not errors: t01's sketch read status 2 (under defined) where it reads 3, and
  t03 imported 0 dimensions where it imports 6. Both passed unchanged on the restarted SOLIDWORKS (6 annotations, status 3, 4:51 pm
  PST start). A test that fails on a value that has not moved in many runs, late in a long session: check committed memory first.

- 2026-12-12: by 9:10 am PST the user's Part54 and Part91 and the delivered tb_cover (<project_root>\phase 4 T1) were no longer
  open (SOLIDWORKS pid 12708 unchanged since 12-11 3:26 pm). The SOLIDWORKS journal shows Part91 and Part54 closed in one run of closes
  with test documents (t03 drawing, Part143, t01_plate, Part197, p01_sketch), the shape of Window > Close All; no sw-mcp call closes a
  list of documents or one it did not create, so who closed them is not known. tb_cover is another case: T1's leftover step closes
  "tb_cover" by title with discard, and the delivered copy (server-made, same title) would match it; the journal has CloseDoc
  "tb_cover" right after t18_rough's close, where T1 runs in the regression, but whether that was the delivered copy is not known.
  sw_session's Find also fell back from an unmatched full path to the file name. Fixed: T1 and T3 close their own file by full path,
  and a full path now matches that file only. ISldWorks.CloseDoc takes a full path and closes that file only while another document
  of the same title stays open (two t01_plate from different folders, the H4 check's leftover): sw_session close, deliver, the
  restore after a script and checkpoint restore now close by path, and a bare title shared by two open documents is refused with
  both paths (t15). ISldWorks.ActivateDoc3 takes a full path the same way (t15: each of two t15_block came to the front by its
  path, checked by its body). An independent review of this change found four gaps, all fixed and covered by t15: deliver's
  same-name guard skipped a different file of the work copy's title (it now skips the work copy by path); checkpoint restore and
  the restore after a script closed the part and then could not reopen it while another document had its title (both now refuse
  before closing); activate went by title; and the close-by-path error blamed the shared title when a referencing document keeps
  the file loaded.
  The delivered tb_cover.SLDPRT in the project folder is intact (saved 12-11 11:06 pm with its round 2 picture).
- 2026-12-11: after a parameter edit breaks a cut, the edit's own read says CutNotIntersectModel, and sw_check health right after
  gets swFeatureErrorUnknown from both What's Wrong and IFeature.GetErrorCode2 (t14 step 19). By the 9:20 pm PST regression run the edit's own read gave Unknown as well (t11 step 9), in the same SOLIDWORKS session that gave CutNotIntersectModel an hour earlier, so it is SOLIDWORKS session state, not the server. Not explained; t11 and t14 accept either name.
- 2026-12-11: IModelDoc2.BlankSketch / UnblankSketch mark a part changed even when the visibility is put back (P22). sw_render saves a
  part this server made again after the picture when it was clean before; other documents keep the "marked as changed" note.

- The bounding box the server reports includes visible sketch geometry (p03: a sketch out to x = 200 made the "part" 265 mm wide).
  Done in K2: the box is the union of each solid body's six extreme points (P38: `GetPartBox` 0 to 320 mm with a visible sketch,
  the extreme points 0 to 100 mm).
- Scratch documents left open by the Phase 0 run: `p01_sketch`, `p03_params` (both server-created, saved). p03 closes its part; p01
  closes `p01_sketch` since its Phase 3 rerun (p02 opens it again by path).

## Research leads for P32 to P46 (2026-12-11; from the SOLIDWORKS API help (2024 to 2026 editions) and forums, NOT run on this install)

Nothing in this section has been run here. Confirm every signature with `sw_api_docs` before use; values marked "from memory" were
not found in the help. Each probe's question and fallback are in DESIGN.md section 6.

**P32 change stamps.**
- `IFeature.GetID()`: the help calls it unique in the document, persistent across sessions and unchanged by a rename.
- `IFeature.GetUpdateStamp()` and `IModelDoc2.GetUpdateStamp()`. The document stamp does not move on a rename or a colour change.
- Feature stamps miss some cross-feature effects (the help's example: a fillet added on a hole leaves the hole's stamp unchanged), so a
  stamp is a gate, never proof of no change.
- `IFeature.CreatedBy` / `DateCreated` / `DateModified` cannot tell the user from Claude: both run as the same Windows user.

**P33 a UI-like sketch.**
- `ISketch.GetReferenceEntity(ref int type)`: type 4 = plane, 2 = face. It returns null once later features consume the face; fall back
  to `IFeature.GetParents()` and the sketch transform.
- `IFeature.GetChildren()` is null or empty for an unused sketch.
- Model edges the sketch touches: `GetRelations(3)` (external), plus `IModelDoc2.ClosestDistance(segment, edge or body)` for edges it
  only sits near. (P33 ran: ClosestDistance is a 3D distance, so it does not find edges a sketch sits near seen along its normal.)

**P34 contours.**
- `ISketch.GetSketchContours()` and `ISketchContour.IsClosed`: the return-value text and the help's own examples disagree on what true
  means, and it is unclear whether open chains are listed at all (answered by P34: true = closed; open chains are listed).
- `ISketch.MergePoints` needs exactly one open contour; it is not used on the user's sketch (DESIGN A9).
- There is no Repair Sketch method in the API, only the command (`swCommands_RepairSketch` 380, sketch edit mode only), which very
  likely opens a PropertyManager.

**P35 keeping a sketch.**
- `IFeatureManager.IsNameUsed` before a rename.
- Hide: select the sketch, then `IModelDoc2.BlankSketch`.
- Folder: `IFeatureManager.InsertFeatureTreeFolder2(swFeatureTreeFolderType_e)` on a consecutive selection, or
  `IModelDocExtension.ReorderFeature(name, folder, swMoveLocation_e)` with ToEnd 1, Before 2, After 3, ToTop 4, ToFolder 5.
- Rolling back: `IFeatureManager.EditRollback(3 = before feature, name)`, then `EditRollback(1 = to end, "")` in a `finally`.

**P36 a sketch the user has open.**
- `IFeature.GetEditStatus()` (`swFeatureEditStatus_e`): 0 editable; 1 not editable (a feature is being edited, also returned for its
  dependents); 2 under editing (a sketch is being edited).
- `ISldWorks.GetRunningCommandInfo(out CommandID, out PMTitle, out IsUiActive)` reads -3 with an empty title when idle (observed 2026-12-10).
- `ISketchManager.InsertSketch` also closes an active sketch, so Exec's "close the sketch left open" cleanup could close his.
- `IFeature.SetSuppression2` is refused while a PropertyManager page is open (documented); expect other edits to be refused too.

**P37 checkpoints.**
- `IModelDocExtension.SaveAs3(path, 0 = current version, options, null, null, ref errors, ref warnings)` with `swSaveAsOptions_e` Silent
  1, Copy 2, AvoidRebuildOnSave 8 (CopyAndOpen 512 is not wanted). Without AvoidRebuildOnSave a copy save may rebuild first.
- The help says SaveAs3 saves the active document: activate it first.
- SOLIDWORKS opens only one document per file name, so checkpoint files need unique names.
- Undo is not a rollback: `EditUndo2(1)` stepped back several edits and removed two equations (observed 2026-12-10).

**P38 the light result.**
- Exact box: `IBody2.GetExtremePoint(dx, dy, dz, out x, out y, out z)` six times per solid body. `IBody2.GetBodyBox()` and
  `IPartDoc.GetPartBox(true)` are documented as approximate, and on this install GetPartBox counts visible sketches (Other, below).
- `IModelDoc2.ViewZoomTo2(x1, y1, z1, x2, y2, z2)` in metres, against `ViewZoomToSelection`.
- Rebuild: `EditRebuild3` rebuilds only out-of-date features; `ForceRebuild3` rebuilds everything.
- If the system option `swShowErrorsEveryRebuild` is on, a rebuild error opens What's Wrong, which blocks in-process; read it with
  `GetUserPreferenceToggle`.

**P39 sheet metal.**
- `(BaseFlangeFeatureData)fm.CreateDefinition((int)swFeatureNameID_e.swFmBaseFlange)`, then `Initialize(...)` (required: without it
  `CreateFeature` returns null with no error), then `OverrideDefaultSheetMetalParameters`, `Thickness`, `BendRadius`, then
  `fm.CreateFeature(d)`. `Initialize` takes the flange's options as its arguments; `sw_api_docs` gives their names and order.
- Edge flange: `swFmEdgeFlange`, edges added to the definition; `OffsetType` (`swFlangeOffsetTypes_e`): Blind 1, UpToVertex 2,
  UpToSurface 3, FromSurface 4, MidPlane 5, UptoEdgeAndMerge 6. Sketched bend: `swFmSketchBend`.
- K-factor: not a dimension. `ISheetMetalFeatureData.GetCustomBendAllowance()` → `ICustomBendAllowance` with Type 2 (K-factor) and
  `KFactor`, written back by `ModifyDefinition`. `IFeatureManager.CreateCustomBendAllowance()` makes a new one.
- Linking the thickness by equation is reported fragile on forums (new configurations drop the link).
- Lengths in metres, angles in radians. Type names, from memory: `SMBaseFlange`, `SheetMetal`, `FlatPattern`, `EdgeFlange`,
  `SketchBend`, `OneBend`.
- The `Insert*` sheet-metal methods are obsolete but may still work in 2027. Sheet metal on the Makers seat is likely (core
  SOLIDWORKS) but not confirmed.

**P40 flat DXF.**
- `IPartDoc.ExportToDWG2(path, modelPath, action, singleFile, alignment, xFlip, yFlip, sheetMetalOptions, views)`. Action
  (`swExportToDWG_e`): 1 sheet metal, 2 selected faces or loops, 3 annotation views. Sheet-metal option bits: 1 geometry, 2 hidden
  edges, 4 bend lines, 8 sketches, 16 merge coplanar faces, 32 library features, 64 forming tools, 2048 bounding box. No bit for bend
  notes. `src/Export.cs` passes 5 (1 | 4) when bend lines are asked for.
- Layer mapping by preference: `swDxfMapping` and `swDXFDontShowMap` toggles, `swDxfMappingFiles` (paths separated by line feeds),
  `swDxfMappingFileIndex` (set 0 if it reads -1); the map file assigns "Bend lines - up direction" and "down direction" to layers.
  Related: `swDxfVersion`, `swDxfEndPointMerge`, `swDxfMergingDistance`, `swDxfExportSplinesAsSplines`, `swDxfUseSolidworksLayers`.
- Reported pitfalls: macro exports put bend lines on layer 0 even with mapping set; bend lines missing unless the DXF options use
  TrueType fonts and SOLIDWORKS custom line styles and the Bend-Lines sketch is unsuppressed; before 2022 all bend lines went to one
  layer. Hence DESIGN N3 rewrites the layers itself.

**P41 bend data.**
- Flattened state: bend sub-features of Flat-Pattern give `IOneBendFeatureData` (angle, radius, `BendDirection`, `BendOrder`).
- `((ISketchLine)segment).GetBendLineDirection()`: 0 not a bend line, 1 up, 2 down; bend-line segments from the flat pattern's
  `FlatPatternSketchSegments2` (look up).
- Air-bend rules of thumb for DESIGN M10 and N5: K about 0.42 to 0.45 for mild steel (0.44 used), inside radius about 0.16 × V.

**P42 inch values.** No API lead beyond `Add2` and `get_Value`. Gauge tables are .xlsx (or .txt bend tables); whether this seat reads
.xlsx without Excel is untested.

**P43 STEP of chosen bodies.**
- STEP toggles: `swStepExportFaceEdgeProps` ("exports face and edge properties"), `swStepExportAppearances`,
  `swStepExportSplitPeriodic`, `swStepExport3DCurveFeatures`, `swStepExportAtomicSave`. Colours need AP214, not AP203.
- Split periodic faces turn a cylinder into two faces: keep it off, or match split faces by summed area.
- Whether `SetEntityName` names reach the STEP is unconfirmed; grep the file for `ADVANCED_FACE('<name>'`.
- String preference `swExportOutputCoordinateSystem` names the coordinate system an export is written in (a lead for P26).

**P44 face map and material.**
- Centroid: area-weighted from `IFace2.GetTessTriangles(true)` (9 floats per triangle, metres, display quality). `IMeasure` gives no
  face centroid. Surface kind and parameters: `ISurface.Identity()` (4001 = plane, then cylinder, cone, sphere, torus; look up the
  rest) and the `*Params` properties.
- Face names: `IPartDoc.SetEntityName(face, name)` succeeds only on an unnamed face with a unique name; `GetEntityName`,
  `GetEntityByName(name, swSelFACES)`, `DeleteEntityName`.
- Material: `IPartDoc.GetMaterialPropertyName2("", out db)` (blank when none; used at `src/Tools.cs`), `SetMaterialPropertyName2`,
  `ISldWorks.GetMaterialDatabases()` lists the .sldmat XML files. Property names, from memory: EX (Pa), NUXY, DENS (kg/m³), SIGYLD,
  SIGXT. With no material the mass uses the document density (reported as 1000 kg/m³).
- Mass: `CreateMassProperty2()`, `UseSystemUnits = true`, `AccuracyLevel` 2 (Lower 0, Medium 1, Higher 2); still about 1 ppm off here.
- Client side: Gmsh `occ.importShapes` with `Geometry.OCCTargetUnit` set first; CalculiX is on conda-forge for osx-arm64, not in Homebrew.

**P45 reference bodies.**
- `ISldWorks.LoadFile4(path, "r", importData, ref err)` into a temporary part with 3D Interconnect off and import diagnostics off;
  `IBody2.Copy2(false)`, `ApplyTransform(xf)`, then `IPartDoc.CreateFeatureFromBody3(body, makeRefSurface, options)` with
  `swCreateFeatureBodyOpts_e` Check 1, Simplify 2: an "Imported" feature with no file link. If it returns null, retry as a surface.
  These calls already run in sw-mcp (C7).
- `LoadFile4` splits multi-lump bodies (Phase 2 findings): expect several bodies per scan.
- `IFeatureManager.InsertMoveCopyBody2` moves by translation or rotation per call; `InsertPart3` makes an external reference. Neither is
  used.
- Mass without references: `IMassProperty2.SelectedItems = own bodies` (2020+). It applies only to that object: the UI Mass
  Properties dialog and SW-Mass properties still count a visible solid reference.
- Mesh import (STL as graphics body, mesh BREP): feasible per the help, open whether graphics bodies appear in `GetBodies2` and
  whether `Copy2` works on them. Not probed or used unless the user asks for meshes (DESIGN M12).

**P46 cabinets.**
- Cut list: `IFeatureManager.InsertWeldmentFeature`, `UpdateCutList`, `IBodyFolder`.
- Assemblies: `IAssemblyDoc.AddComponents3` with 16-double transforms (components already open); `CreateMateData` / `CreateMate`
  (`AddMate5` is obsolete).
- The help warns against sharing one linked equation file between models.
- 32 mm system: Ø5 holes on a 32 mm pitch, front row 37 mm from the front edge; no pin depth was confirmed (DESIGN W2 takes it from the hardware maker's sheet, M14).

