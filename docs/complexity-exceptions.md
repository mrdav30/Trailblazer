# Cyclomatic Complexity Exception Register

Review runtime methods with cyclomatic complexity above **10**. Record an
exception when keeping the branches together makes a state transition,
validation order, or deterministic work budget easier to verify, or preserves a
measured single-pass or allocation-free hot path. For a generated state machine,
review the authored method that produces it. Record the owning method, the
reason to retain its structure, and the condition that should prompt review.

The raw Cobertura gate requires **100% reported lines, branches, and executable
methods** in Trailblazer and Trailblazer.Gravitas in both Release and
ReleaseLean. A complexity exception applies only to the method's structure.
Cover reachable behavior with tests and remove proven unreachable branches.
[Coverage validation](../CONTRIBUTING.md#coverage-validation)

Revisit an exception when its contract, branch structure, coverage, or measured
cost changes. Check the whole behavior through its production callers before
changing the structure.

## Recorded exceptions

| Method                                                                                                                                                     | Reason to keep the branches together                                                                                                                                                   | Review trigger                                                                        |
| ---------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------- |
| [`NavigationSurfaceAStarWork.Advance(ref NavigationAcquisitionSlice)`](../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.cs)              | Resumes the same search, meters expansion and reconstruction, and commits the result only after the terminal stage.                                                                    | Search stages, work units, or terminal status precedence change.                      |
| [`NavigationGuideScheduler.Advance()`](../src/Trailblazer/Pathing/Search/Guide/NavigationGuideScheduler.cs)                                                | Drives one FIFO cohort through admission, payload reuse, and completion while sharing the frame allowance.                                                                             | Cohort membership, pin/lease ownership, or frame budget changes.                      |
| [`Navigator.RecordData(IChronicler)`](../src/Trailblazer/Navigation/Navigator/Navigator.Serialization.cs)                                                  | Keeps the schema, validation, graph rebind, and staged restore together so an invalid record leaves the live shell intact.                                                             | A schema, accepted restore, or transactional mutation boundary changes.               |
| [`GravitasContactTranslator.Sample(...)`](../src/Trailblazer.Gravitas/GravitasContactTranslator.cs)                                                        | Keeps immediate versus bounded support queries and incomplete or accepted contact classification with the result they publish.                                                         | Support query completion semantics or the accepted-contact contract changes.          |
| [`NavigationStructuralCompositionWork.AdvanceChangedMapCapture(...)`](../src/Trailblazer/Pathing/Graph/Publication/NavigationStructuralCompositionWork.cs) | Keeps the retained scope, structural media checks, and budget debits together across yields. Earlier phases establish the scope before its component and address changes are captured. | Scope precedence, retained cursor state, or maintenance work accounting changes.      |
| [`NavigationSurfaceComponentBuildWork.TryBeginNextComponent(...)`](../src/Trailblazer/Pathing/Graph/Surface/NavigationSurfaceComponentBuildWork.cs)        | Resumes the current medium without resetting its probe allowance or visited roots, then advances through the remaining media in canonical order.                                       | Medium order, root admission, or the unmetered probe ceiling changes.                 |
| [`NavigationSelectedEdgeProgressWork.TryRejoin(...)`](../src/Trailblazer/Pathing/Search/Flow/NavigationSelectedEdgeProgressWork.cs)                        | Keeps the source anchor and two selected-edge targets in priority order under one sample meter and workspace lock.                                                                     | Rejoin targets, constraint validation, or meter accounting changes.                   |
| [`NavigationSelectedEdgeProgressWork.TrySampleVolume(...)`](../src/Trailblazer/Pathing/Search/Flow/NavigationSelectedEdgeProgressWork.cs)                  | Keeps cursor advancement, terminal placement, and selected-edge proofs under one sample allowance. The logical center selects the prism and the feet drive swept clearance.            | Volume anchors, goal proofs, or cursor and budget accounting change.                  |
| [`NavigationVolumeAnchorEvaluator.Trace(...)`](../src/Trailblazer/Pathing/Graph/Traversal/NavigationVolumeAnchorEvaluator.cs)                              | Validates each swept-cell witness's grid generation before recording coverage, then filters the surviving media in the same pass.                                                      | GridForge witness roles, missing-cell dependency scope, or status precedence changes. |
| [`NavMotor.ApplyEnvironmentalForces()`](../src/Trailblazer/Navigation/Motor/NavMotor.Traversal.cs)                                                         | Keeps the priority of flight, climbing, support, buoyancy, descent, and ordinary gravity visible. Only ordinary airborne motion admits the held jump adjustment.                       | Force ordering or the interaction of Jump and Fall changes.                           |
| [`NavMotor2D.RecordMotor(...)`](../src/Trailblazer/Navigation/Motor/NavMotor2D.Serialization.cs)                                                           | Stages pose, carrier, and module continuation together so a failed standalone or nested load cannot partially replace accepted motion.                                                 | The motor schema, module state, or point of publication changes.                      |
