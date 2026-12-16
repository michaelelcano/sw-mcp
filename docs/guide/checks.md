sw_guide checks: sw_check health, flex, suppress, compare, interference and bends, the Expect calls in scripts, and when to run which

The rules themselves are in sw_guide modeling-rules, and section 5 of sw_guide iterate says when to run a check during edits.

1. sw_check {"action": "health"} applies the modeling rules to a saved part. It runs read-only and out of process, and it is
   allowed on any part, including the user's own. It prints one line per finding that names the sketch, feature or dimension and
   its fix:
     LEVEL Rule Subject: Text Fix: ...
   ERROR reports an under-defined sketch with no waiver (R1), a Fixed relation with no waiver (R2), and over-defined, unsolvable,
   dangling or broken relations (R3). It also reports a reference to another document (R5), a dimension named auto_N (R17),
   rebuild errors, and an equation that names something that no longer exists.
   NOTE reports waived R1 or R2, rules R4, R6, R7, R9, R10, R14, R19, R20, R22 and R23 (R23 also names a sketch dimension driven by an
   equation of two or more parameters), and rebuild warnings.
   What each sketch and feature is tied to (Phase 12; sw_guide modeling-rules R30 to R33):
   - ERROR R30: a sketch or feature built on a fillet, chamfer or pattern or mirror copy (read from IFeature.GetParents: a sketch on
     its face, a relation or dimension to its edges, an end condition to its face). Fillets on fillets and copies of copies are
     not flagged.
   - NOTE R31: a detail tied to another detail. The core is the first body feature and every shell, or what Ft.Core names.
   - NOTE R32: a sketch point exactly on a vertex or straight edge of an earlier feature with no relation tying it (or a line it
     ends) to the model, held there by dimensions or by nothing. A side that runs along a model edge from a tied end counts as tied
     (the far corners of a rectangle tied by one corner), and so does a line Collinear with it.
   - NOTE R33: a Blind depth equal to the distance from the sketch plane to a face of an earlier feature.
   R32 and R33 look at the core's geometry only, the one geometry a detail may tie to (R30, R31): two details that agree through
   shared parameters, each placed from the core, are what R31 asks for.
   On an assembly, ERROR A4 is a mate that takes a face, edge or vertex of a fillet, chamfer or pattern copy (R34).
   INFO reports driven dimensions (R12), references to the same part (R5), suppressed features, rough sketches (R24), reference
   bodies (R25), a body count other than 1, and more than one configuration. Hole Wizard's own sketches read "INFO wizard sketch
   '<name>'". SOLIDWORKS makes and sizes them from the hole spec, so the sketch rules do not apply.
   The last line is the verdict: "HEALTH: clean (n notes, m info)" when there is no ERROR, and "HEALTH: n errors" otherwise. Clean
   means the part passes, while NOTE and INFO lines are for review and for the user.
   Passing feature: "<text>" keeps only findings on sketches, features and dimensions whose name contains that text, while
   findings on the whole part stay. Passing verbose: true also lists what was checked and which rules are not checked. The default
   timeout is 120 s.
   A broken equation shows as the rebuild error "Equations" and as a name that no longer exists. Health never reads
   IEquationMgr.Disabled, and EvaluateAll -1 or Status are not health signals (P47).

2. sw_check {"action": "flex"} tests whether the part survives its parameters changing.
   - The check moves each parameter to the ends of a range, one case at a time and always from the start state, and rebuilds the
     part. A case breaks on new rebuild errors, a sketch that is no longer fully defined, a change in the number of solid
     bodies, a feature that no longer makes any face (it misses the part or another feature swallowed it), more dangling
     relations than at the start, or, in a part with a mirror, the loss of symmetry about a standard plane the part was
     symmetric about (centre of mass and bounding box). The check reports face count and volume.
   - After every case, the check puts every equation back, rebuilds the part and compares it with the start state, and at the end
     it confirms the volume within max(0.02, 2.5e-6 x V). If the part does not return to its start state, the check reports "FLEX:
     THE PART WAS NOT PUT BACK AS IT WAS".
   - On a saved part the check takes a checkpoint before the first case and drops it again when the part comes back. When the part
     does not come back, the message names that checkpoint: restore it (sw_session restore with its number) before anything else.
   - A part that already has rebuild problems is the one that does not come back: a fillet or chamfer that has lost some of its
     edges loses the rest when a case changes the faces around it, and setting the value back does not find them again (seen
     2026-12-14: 183 faces before, 173 after). The check says so in a NOTE. Run sw_check health first and fix what it lists, or
     flex a copy (sw_session save_as with copy true) and throw the copy away.
   - The check prints "FLEX: n of m cases rebuild cleanly." followed by the cases.
   - parameters takes the names to test (by default, every plain parameter that drives something, with expressions skipped and
     listed). ranges takes {"leg_a": [40, 90]} in the unit each parameter is written in (mm, inches for a value written in inches,
     degrees, or counts as whole numbers of at least 1). Without a range, a length goes to x0.8 and x1.25, an angle goes +-10 %, and a count goes +-1. max_cases: 40.
   - A parameter written in inches ("12in", as Sm.SetIn writes it) is flexed in inches: its range is in inches, each case is
     written back as a plain decimal such as 9.6in, and the case checks that SOLIDWORKS then reads 9.6 x 25.4 mm. Other unit
     words and fractions ("1/4in" reads wrong, P42) are skipped and listed.
   - The check starts no new case after 150 s (or after 70 % of timeout_s when you pass it, with a default timeout of 300 s), and
     it lists any cases that did not run.
   - The server refuses flex on a part this server did not create, on anything other than a part, and while a sketch is open.

3. sw_check {"action": "compare", "path": "...step"} compares the part's single solid body against a body of a STEP file.
   - It runs a boolean difference both ways on temporary bodies, leaves the part as it was, and closes the imported document. This
     check needs the in-process host (sw_session load_host).
   - transform takes 16 numbers, a 4x4 matrix row by row with the translation in mm as numbers 4, 8 and 12, applied to the STEP
     bodies (default identity). T1 maps a Fusion export with
       [1, 0, 0, -56.525,  0, 0, 1, 4,  0, -1, 0, 337.05,  0, 0, 0, 1]     p_part = (xF - 56.525, zF + 4, -yF + 337.05)
   - body keeps only STEP bodies whose name contains its text. If several bodies remain, the check uses the one closest in volume
     to the part.
   - tolerance is the mm3 allowed each way (default 0.01). The last line reads:
       COMPARE: MATCH (part minus STEP a mm3, STEP minus part b mm3; tolerance 0.01 mm3 each way)      or COMPARE: DIFFERENT (...)
   - A difference is a result rather than a failure. In a script, Bodies.Compare(stepPath, transform, tolerance, filter) runs the
     same check.

4. sw_check {"action": "interference", "path": "...SLDPRT or .step"} tells whether the active part overlaps another part placed
   beside it.
   - It works on temporary bodies as compare does, so neither part changes, and it needs the in-process host. The other part is a
     .SLDPRT or a STEP file. A .SLDPRT that is not open is opened read-only and closed again. One that is open is read as it is,
     unsaved changes included. A STEP of an assembly brings every component's bodies where the assembly places them.
   - transform takes the same 16 numbers as compare and moves the other part into the active part's frame. body keeps only the
     other file's bodies whose name contains its text. tolerance is the overlap in mm3 that still counts as none (default 0.01).
   - Each pair of solid bodies whose boxes overlap is intersected. When SOLIDWORKS returns no common body, the overlap is the part
     body's volume minus what is left of it after the other is taken away. The result lists each piece with its box and volume:
       INTERFERENCE: none (overlap 0 mm3; tolerance 0.01 mm3)      or      INTERFERENCE: 2 pieces, 12.5 mm3 (tolerance 0.01 mm3)
   - When no two bounding boxes overlap, a CLEARANCE line gives their gap, a lower bound: the bodies are at least that far apart.
   - It checks one pair placed by a matrix and is not an assembly tool (no mates, no components). Check an assembly through its
     STEP export, or pair by pair. An open document with the same file name but another path blocks a .SLDPRT, because SOLIDWORKS
     opens one document per file name. Pass a STEP export of it instead.

5. sw_check {"action": "bends"} runs the press-brake check on a sheet-metal part, per bend. It flattens the part, reads it, and
   folds it again.
   - For each bend, it checks the air-bend force over the bend line by the rule of thumb 575 t^2 / V tons per foot (mild steel)
     against the brake's rating, the die's natural inside radius 0.16 V against the bend radius, and the minimum flange 0.7 V.
   - The tooling parameters are die_v (V opening, in), rating_t (tons) and rating_len (in). Without them, the check prints "BRAKE:
     tooling unknown", and with them it ends with "BRAKE: n of m bends over the brake (...)".
   - sw_guide sheet-metal covers the bend list and Sm.Check (R26, R27).

6. Expect calls run inside sw_exec scripts. Each call measures the active part and prints "EXPECT ok: ..." or fails the script
   with "EXPECT FAILED: ...", so sw_exec rolls back what the script added and puts the equation table back. Only visible solid
   bodies count.
   - Expect.Volume(mm3, tol = 0) checks the volume with a tolerance never below max(0.02, 2.5e-6 x mm3), and returns the measured
     volume.
   - Expect.Box(x, y, z, tol = 0.01) checks the size along model X, Y and Z from each body's extreme points (exact, P38, rather
     than GetPartBox, which counts visible sketches). Expect.BoxOf() returns [x0, y0, z0, x1, y1, z1] in mm.
   - Expect.Bodies(n).
   - Expect.Holes(diameter, count, tol = 0.01) checks for holes of that diameter. A hole is a set of coaxial cylindrical faces of
     that diameter that close round the axis. Fillets and slot ends are partial cylinders and do not count, and the rims tell a
     hole from a boss.
   - Expect.FullyDefined() checks that every sketch that is not suppressed and not rough is fully defined, and a waived sketch
     still fails.
   - Expect.Healthy(noNotes = false) checks that health finds no ERROR (and no NOTE either when noNotes is true), and it returns
     the report.
   On the bracket before its end chamfer (t12e), running
     Expect.Volume(18285.0222); Expect.Box(60, 40, 50); Expect.Bodies(1); Expect.Holes(4.5, 4); Expect.FullyDefined(); Expect.Healthy();
   prints, among others, "EXPECT ok: box 60 x 40 x 50 mm, from (0, 0, -25) to (60, 40, 25)", and Expect.Holes(6, 0) prints "EXPECT
   ok: 0 holes of 6 mm; 1 partial cylinder (fillets, slot ends) left out".

2b. sw_check {"action": "suppress"} tests whether the details are tied to the core and not to each other (the robustness test
   of the research, Phase 12).
   - Each detail feature (not the core), fillet, chamfer and pattern is suppressed alone from the start state, the part rebuilt,
     and the feature unsuppressed again. SOLIDWORKS suppresses whatever depends on a feature with it, so a feature that takes
     another with it is tied where it should not be: "FAIL Lug [ICE]: 'Knob' [ICE] went with it (it depends on Lug)". Its own
     sketch, its own fillets and chamfers and its pattern or mirror copies are expected to go with it and are listed in brackets.
   - A fillet or chamfer with a child that is not a fillet or chamfer FAILS: nothing is built on it (R30).
   - New rebuild errors fail the feature, and so does a part that falls apart into more solid bodies without it (another
     feature was attached only through it, as a rail hanging off a seat: make the two one feature). After each one the part is compared with the start state; one that does not come back
     stops the check and names the checkpoint taken first.
   - It ends with "SUPPRESS: all n clean" or "SUPPRESS: n of m take other features with them or fail", and the call is an error
     when anything failed. Parts this server created only.

7. When to run which.
   - In a build script, put Expect calls after the features with numbers worked out beforehand, so a wrong pick or a feature that
     went the wrong way fails the script and nothing of it stays.
   - After the first build, run sw_check flex, suppress and then health (sw_guide modeling-rules, step 14). After later changes, follow
     sw_guide iterate.
   - Run compare when the part rebuilds a shape that exists as a STEP file (another CAD system's model of the same part).
   - Run interference when parts of one product are built apart: a lid on its box, a bracket on the part it bolts to.
   - Run bends on a sheet-metal part before it goes to the brake.
   - Every editing call already reports rebuild problems and the measured change, and a check adds the rules, the flexing or the
     comparison on top.
