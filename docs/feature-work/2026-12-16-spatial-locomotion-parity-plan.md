# Spatial Locomotion Parity

Follow up on [Planar and Spatial Locomotion Parity](done/2026-12-07-planar-locomotion-profiles-plan.md).
Use the stronger behavior from either dimension when the same host action
should have the same result. Start with jump commitment. Preserve the
[spatial handler guard](issue-tracker.md#trb-issue-167--spatial-handler-can-remove-jump-during-traversal)
when changing the timing of jump callbacks.

## First priority — commit only accepted jumps

**A rejected launch spends no jump.** An actor pressed against a low ceiling
can try again on the next eligible frame. An airborne actor keeps its remaining
launch if the host accepts only the ascent it already had.

Today [spatial traversal](../../src/Trailblazer/Navigation/Motor/NavMotor.Traversal.cs)
calls `RegisterJump()` before the host resolves motion. It can also emit a
start event, stop climbing, and suppress platform motion. By the time
[`FinalizeTraversal`](../../src/Trailblazer/Navigation/Motor/NavMotor.Finalization.cs)
sees the accepted pose, observers may already have acted on a rejected jump.
The [tuned planar motor](../../src/Trailblazer/Navigation/Motor/NavMotor2D.Jump.cs)
keeps the proposed impulse separate until commit.

### 1. Prove the rule on a standalone motor

Add failing cases through `NavMotor.TryTraversal` and `FinalizeTraversal`.
Start grounded with one launch available. Accept zero displacement, verify
the allowance and callbacks, then accept a retry. Pair each case with a
successful control and the equivalent [tuned side-view tests](../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DJump.Tests.cs).
Preserve successful trajectories. At 32 Hz with gravity 8, launch speed 4
and extra height 1, check peaks of 17/16 units for a tap and 33/16 for
eight held steps.

Include the [settings-only planar arc](../../src/Trailblazer/Navigation/Motor/NavMotor2D.cs)
in the comparison. At 16 Hz with gravity 16, jump speed 4 and two launches,
accept the first 3/16 step. Request another 3/16 but accept only the 2/16
that gravity alone would leave. The settings-only path currently counts any
positive ascent. Compare `Locomotion.JumpCount` and a third press against
the tuned path. Preserve the settings-only speed reset and decide how to
measure an accepted extra launch without changing successful arcs.

| Host result | Expected outcome |
| --- | --- |
| Blocked launch, horizontal travel only, or impulse rounded away | No launch, new hold, launch cooldown, or start event. Preserve ordinary motion. |
| Extra jump clipped to the prior ascent after gravity | Keep the original launch and remaining allowance. Positive vertical travel alone proves nothing. |
| One representable step of extra upward travel, even with lateral clipping | Spend exactly one launch. Start cooldown on exhaustion and extend only an accepted jump. |
| Abort, stale frame, or changed clock lifetime | Discard the proposal without spending a launch or advancing its timers. Reject stale finalization before publication. |
| Landing after an accepted launch | Replenish the allowance once and preserve an active cooldown. |

### 2. Stage the launch and publish it once

Keep proposed direction, hold timing, cooldown progression and the baseline
travel for the step on the motor until validation succeeds. Compare accepted
motor travel against the prepared no-launch baseline using identical fixed-point
rounding, before platform inertia or ceiling clamps change the derived velocity.
Exclude carrier and unrelated host motion. Prove the distinction
with a rising platform and a blocked launch. If the final pose alone is
ambiguous, establish the smallest explicit host evidence needed before
changing the public API.

Use the proposal for same-frame calculations that currently read `IsJumping`.
Publish the accepted result once during finalization. A rejected launch still
allows normal gravity, landing, and existing cooldown progress on a committed
frame. Abort discards pending Jump work. Keep pending data out of snapshots.

Reuse `JumpAllowance` and `JumpTiming`. Compare the staged state with
`JumpState2D` and extract common acceptance and timing rules where both
motors can use them. Keep spatial normals, launch axes and contact evidence
native. A second state type is useful only if it owns distinct spatial data.

### 3. Verify transitions and host integration

- Exercise ground and extra jumps, water breach, and climb detach. Rejection
  must not detach a still-valid climber or announce a breach. Independent
  support or attachment loss still applies. Check carrier motion exactly once.
- Publish `OnStartJump` or `OnStartWaterBreach` only for an accepted launch.
  Verify ordering with detach, ceiling and landing events. Audit callers that
  use the grounding delay during preparation. Throwing or reentrant callbacks
  must leave the committed launch observable, close the prepared frame in both
  motor and adapter, and prevent duplicate publication.
- Drive the same cases through [Navigator](../../src/Trailblazer/Navigation/Navigator/Navigator.cs)
  and the [Gravitas adapter](../../src/Trailblazer.Gravitas/GravitasNavigator3D.cs).
  Resolve a blocked and a free actor in one batch. Check body pose, occupancy,
  jump state and next-frame eligibility against the accepted motion.
- Replay accepted and rejected frames through JSON and Standard MemoryPack.
  Cover reset, profile replacement and a restored clock. Document callback
  timing, host changes and any record impact in the guides, XML and migration
  notes. Verify both profiles, full raw coverage, and warmed complete-frame
  costs against the committed baseline.

## Further parity findings

Record a concrete host scenario, the differing outcomes, the owning component
and the test that would settle each finding. Promote an agreed change to an
implementation step here. Route independent defects to the [issue tracker](issue-tracker.md)
and measured costs to the [benchmark backlog](benchmark-signal-hardening-backlog.md).

| Candidate | Current difference | Decision and evidence needed |
| --- | --- | --- |
| Completing a change of medium | Spatial `NavSteering.CompletePendingTransition` changes the query's start medium on lease completion and checks actual medium separately. Planar completion also requires the accepted landing and fresh admission. | Clip a takeoff, deny flight at the exact destination, then retry with permission. Compare occupancy, pending stamps and save boundaries. Decide whether spatial hosts need an opt-in accepted-landing check while preserving host-owned trajectories. |
| Advancing a held Climb action | With a valid instruction, spatial A* [`TryAdvanceStep`](../../src/Trailblazer/Pathing/Search/AStar/NavigationGuideLease.cs) reports `Stale` and planar guides report `Pending`. Both keep the action and accept its exact completion once. | Decide whether a host polling an active action should see `Pending` in both modes. Test copied leases at the source, then distinguish a valid hold from a disposed lease and duplicate completion. Check [existing spatial expectations](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationTransitionGuideTests.cs) before changing status mapping. |
| Reusing a ladder ID | Spatial `IsCompatibleClimbAffordance` accepts equal IDs before checking kind or geometry. Side-view also requires a stable kind and lifetime. | Replace a ladder with a ledge under the same ID while attached, then repeat after restore. Decide how hosts can distinguish generations without losing anonymous spatial grips. |
| Completing a mantle | Spatial `HandleClimbState` can complete on solid contact before validating the exit, or on proximity alone. Side-view requires renewed clearance and exact supported arrival. | Block the lip, accept early shelf contact and then reach the exit without support. Compare completion events, retry and replay. Decide which spatial completion rules need explicit host policy. |
| Entering a pool at speed | Spatial `HandleSwimState` clears all transient state on entry, including the velocity just calculated from accepted movement. Planar Water retains accepted entry velocity. | Enter with lateral speed above a low swim acceleration budget. Compare the first steering step and replay, then decide which components should carry into the pool. |
| Breach admission | Spatial `CanApplyJumpForce` accepts a liquid jump without a surface test and starts the breach during preparation. Planar Water requires surface contact and spends the launch on confirmed exit. | Test deep input, a blocked surface, a still-wet partial exit and two successive presses. Decide when to emit the start event and how to retain the unassisted swim component on rejection. |
| Aborting flight entry | Spatial `NavMotor.UpdateFlightState` sets Fly and clears Fall and jump holds during preparation. Planar flight publishes the switch only at commit. | Start a fall or held jump, prepare flight, abort and retry without permission. Decide which module transitions should wait for accepted motion. Verify standalone and Navigator replay across the abort. |
| Press versus hold | Spatial `IsRequestingJump` can both extend a hold and request another launch. Planar input separates the two. | With two launches available, compare one sustained press with two distinct presses. Decide how to express both intents without changing input semantics in the commitment work. |
| Spent launches across module changes | Spatial Jump owns the count. The planar handler retains it across module changes. | Spend the last launch, disable and re-enable or replace Jump before landing, then try again. Decide which state belongs to the actor for the entire airtime and verify replay. |
| Partial downward clipping without support | `NavMotor2D` retains downward motor speed until grounding. `NavMotor` resumes from accepted body velocity. | Clip a fall by half without walkable contact and compare next-frame motion and replay. Include a step that rounds to zero travel before deciding how to preserve sub-step acceleration. |
| Carrier speed after takeoff | Side-view Platform keeps inherited X independent of Move until clipped, cleared or superseded. Spatial `PermaTransfer` adds to Move, then `PlatformLocomotion.HandlePlatformChange` clears the captured contribution on refresh. | Jump from a translating platform, remove the contact and oppose travel for several frames. Compare neutral drift, wall clipping and replay. Decide how long the spatial contribution should survive without a live attachment. |
| Hold duration after retuning | Planar Jump captures the hold window at launch. Spatial Jump derives it from current tuning during traversal. | Compare mid-ascent retuning and replay on both motors. Decide whether an accepted launch keeps its original window while later launches use the new tuning. |
