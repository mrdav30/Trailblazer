# Spatial Locomotion Parity

A host moving from a side-view game to a spatial one should recognize how to
configure an actor, run a motor on its own, and let a Navigator drive it.
Keep path and guide queries independent of both. Compare top-down wherever
the behavior applies. A top-down swimmer still needs steering, but has no
vertical fall within its plane.

**Start with Phase 1.** This is the implementation plan following
[Planar and Spatial Locomotion Parity](done/2026-12-07-planar-locomotion-profiles-plan.md).
The target behaviors below describe planned work. Use the stronger contract
from either dimension and keep differences that physical evidence warrants.

<a id="further-parity-findings"></a>

## Implementation sequence

| Phase | What a host should be able to do |
| --- | --- |
| [1. Jump commitment](#phase-1--commit-only-accepted-jumps) | Retry a blocked jump without spending it. |
| [2. Environmental forces](#phase-2--share-environmental-forces) | Give two worlds different gravity and let an actor opt out of the fall speed limit. |
| [3. Jump lifetime](#phase-3--separate-jump-input-from-actor-state) | Hold a jump or ask for another one, even across a profile change. |
| [4. Platforms](#phase-4--carry-momentum-through-takeoff) | Predict how far an actor drifts after leaving a moving platform. |
| [5. Water](#phase-5--enter-water-and-breach-the-surface) | Swim out of a fast entry and retry a blocked breach. |
| [6. Flight](#phase-6--commit-flight-changes) | Cancel a proposed takeoff without losing the current movement state. |
| [7. Climbing](#phase-7--validate-grips-and-mantle-exits) | Replace a ladder or block a ledge safely. |
| [8. Guidance](#phase-8--complete-guided-actions) | Poll and complete an action once the actor reaches an eligible destination. |
| [9. Closeout](#phase-9--verify-the-whole-journey) | Replay the same journey through the supported integrations. |

<a id="first-priority--commit-only-accepted-jumps"></a>

## Phase 1 — Commit only accepted jumps

**A rejected launch spends no jump.** Today [spatial traversal](../../src/Trailblazer/Navigation/Motor/NavMotor.Traversal.cs)
can announce a jump, detach a climber, call `RegisterJump()` and suppress
platform motion before the host resolves collisions. Start by pressing against
a low ceiling, accepting no movement, then trying again on the next eligible
frame.

### Prove the rule on a standalone motor

Add failing cases through `NavMotor.TryTraversal` and
[`FinalizeTraversal`](../../src/Trailblazer/Navigation/Motor/NavMotor.Finalization.cs).
Check the allowance, callbacks and retry with one launch available. Pair
each rejection with a successful control and the equivalent
[tuned planar cases](../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DJump.Tests.cs).
At 32 Hz with gravity 8, launch speed 4 and extra height 1, preserve peaks
of 17/16 units for a tap and 33/16 for eight held steps.

Include the [settings-only planar arc](../../src/Trailblazer/Navigation/Motor/NavMotor2D.cs).
At 16 Hz with gravity 16, jump speed 4 and two launches, accept the first
3/16 step. Request another 3/16 but accept only the 2/16 that gravity alone
would leave. Today any positive ascent can spend the second launch. Check
`Locomotion.JumpCount` and a third press against the tuned path. Preserve
the settings-only speed reset on successful jumps.

| Host result | Required outcome |
| --- | --- |
| Ordinary upward jump blocked, only lateral travel accepted, or impulse rounded away | Preserve ordinary motion. No new launch, hold, launch cooldown or start event. |
| Extra jump clipped to the prior ascent after gravity | Keep the original launch and remaining allowance. |
| One representable increment of extra upward travel, even with lateral clipping | Spend once, start cooldown on exhaustion and allow a hold only on an accepted jump. |
| [Horizontal climb detach](../../src/Trailblazer/Navigation/Motor/NavMotor2D.Climb.cs) | Require outward travel along the proposed detach direction. An upward correction alone cannot spend it. Do not grant an upward hold. |
| Abort, stale frame or changed clock lifetime | Reject stale finalization before publication. Discard the proposal on abort without advancing Jump timers. |
| Accepted jump, ceiling interruption, then landing | Replenish once even if the ceiling cleared `IsJumping`. Preserve active cooldown and prove the next eligible press succeeds. |

### Stage the launch and publish it once

Keep the proposed direction, hold timing, cooldown progression and no-launch
travel on the motor. Compare accepted motor travel with that baseline using
identical fixed-point rounding before platform inertia or ceiling clamps
change the derived velocity. Exclude carrier motion and unrelated host
corrections. Test a rising carrier under a blocked jumper. If the pose alone
is ambiguous, prove what additional host evidence is necessary before
expanding the API.

Use the proposal for same-frame decisions that read `IsJumping`. Commit
normal gravity, landing and existing cooldown progress even on a rejected
launch. Keep proposals out of snapshots. Reuse `JumpAllowance` and
`JumpTiming`. Compare [planar impulse staging](../../src/Trailblazer/Navigation/Motor/NavMotor2D.Jump.cs)
and `JumpState2D` before adding state. Share acceptance and timing where
possible, keeping axes, normals and contact evidence native.

### Follow the result through the host

- Exercise ground and extra jumps, climb detach and water breach. Preserve a
  valid grip on rejection, respect independent contact loss and apply carrier
  motion once. Phase 5 covers surface admission.
- Publish `OnStartJump` or `OnStartWaterBreach` only on acceptance. Verify
  ordering with detach, ceiling and landing. Audit hosts that consume the
  grounding delay before resolution. Preserve the
  [handler guard](issue-tracker.md#trb-issue-167--spatial-handler-can-remove-jump-during-traversal).
- Throw or attempt reentry from a start callback. Keep the committed result
  observable, close motor and adapter frames, clear the
  [Navigator request](../../src/Trailblazer/Navigation/Navigator/Navigator.cs)
  and finish committed-cell bookkeeping. A retry must never republish it.
- Resolve a blocked actor and a free actor in one
  [Gravitas batch](../../src/Trailblazer.Gravitas/GravitasNavigator3D.cs).
  Compare body pose, occupancy, remaining jumps, replay and the next press.
  Show the retry and event timing in [NavMotor](../site/guides/NavMotor.md#events)
  and [Gravitas](../site/guides/Gravitas.md#one-fixed-frame).

## Phase 2 — Share environmental forces

Run a low-gravity world alongside an ordinary one. A side-view and a spatial
actor in the same world inherit its gravity and ordinary terminal speed.
Changing one actor's limit leaves its gravity alone. Clearing that override
makes the actor follow the world's **current** limit again.

Today [LocomotionForces](../../src/Trailblazer/Navigation/Motor/Locomotion/Forces/LocomotionForces.cs)
uses process-wide mutable defaults. Side-view takes gravity from settings,
starts uncapped and copies the constant 53 when `WithFall()` is called.
Both motors already share [FallSpeed.Clamp](../../src/Trailblazer/Navigation/Motor/Locomotion/FallSpeed.cs).
The gap is who supplies its inputs.

### Give each world its own defaults

1. Move mutable defaults onto [TrailblazerWorldContext](../../src/Trailblazer/Runtime/TrailblazerWorldContext.cs).
   Start each world at the built-in gravity magnitude (about 9.8 units/s²)
   and terminal speed (53 units/s). Keep constants shared. Retire the static
   mutable source and avoid storing live state on shared context settings.
2. Reuse `LocomotionForces` on both handlers. Resolve each property from
   the actor's explicit override or its bound world. Make inheritance the
   default for new side-view and spatial actors. Migrate explicit planar
   gravity and fall limits to actor overrides. Remove competing force fields
   from settings and Fall once their callers use the shared owner. Give
   ordinary fall speed three distinct choices.

   | Actor choice | When the world's limit changes |
   | --- | --- |
   | Inherit | Follow the new cap or the world's uncapped setting. |
   | Fixed limit | Keep the chosen downward speed limit. |
   | Uncapped | Keep applying gravity without a terminal speed clamp. |

   Support uncapped fall at world and actor level. Clearing either local
   override resumes inheritance independently. Preserve the spatial meaning
   of a zero cap, which stops downward speed. Test negative inputs against
   today's spatial clamp and planar validation before aligning them. Never
   use zero, a missing field or a very large number to mean uncapped.
3. Publish world changes at a deterministic fixed-frame boundary. All actors
   in a tick must see the same world values, regardless of preparation order.
   An edit between prepare and commit cannot change prepared motion. Check
   direct handler edits, profile replacement, actor reuse, reset, disposal
   and binding to a different world. Preserve overrides on ordinary module
   swaps. A new actor must never inherit another actor's overrides.
4. Separate planar mode selection from gravity. [Settings validation](../../src/Trailblazer/Navigation/Navigator/Planar/NavigationMotorSettings2D.cs)
   and [profile construction](../../src/Trailblazer/Navigation/Motor/Locomotion/Profiles/LocomotionProfile2D.cs)
   currently use its magnitude to distinguish modes or install Fall and
   Platform. Resolve eligibility from the mode even when gravity is inherited.
   Top-down must gain no vertical motion or side-view modules.

### Prove the motion and restore it

Start airborne at rest at 16 Hz. Read downward speed in units/s after each
accepted step. Run the same example through both motors.

| Actor | World gravity (units/s²) | World limit (units/s) | Actor choice | First four speeds |
| --- | ---: | ---: | --- | --- |
| Scout | 16 | 3 | Inherit | 1, 2, 3, 3 |
| Diver | 16 | 3 | Uncapped | 1, 2, 3, 4 |
| Scout in a second world | 8 | Uncapped | Inherit | ½, 1, 1½, 2 |

Lower the first world's limit to 2 and clear the diver's override. On step
five both actors there fall at 2. The other scout reaches 2½. Interleave
both contexts, reverse actor order and reset just one world.

- Leave falling state and controlled descent tuning on Fall. Disabling Fall
  must not suspend ordinary gravity or its limit. Check controlled braking
  and release, a tighter limit mid-fall, the last representable uncapped step
  and overflow before mutation. Preserve planar fused rounding and spatial
  step rounding. Compare [existing fall traces](../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DFall.Tests.cs).
- Clip a downward step by half without support. Planar retains motor speed
  while spatial resumes from accepted velocity. Compare the following step
  and replay against full acceptance, landing and sub-step travel that rounds
  to zero. Choose a shared rule that respects clipping without losing small
  accelerations. Record any necessary difference.
- Trace the resolved forces through Jump, Fly, Water and Climb where applicable.
  Protect height-derived spatial impulses and speed-driven planar jumps.
  Gravitas continues to resolve the requested motion with gravity applied once.
- Restore the world environment alongside the host clock before populating
  actors. Persist each actor's override choices independently of the effective
  value. Save an inherited and a pinned actor with identical limits, plus an
  uncapped actor. Change the world after load to prove the three stay distinct.
  Validate malformed records before mutation.

Teach the two-world example in [Gravity](../site/guides/Gravity.md). Replace
the advice about process-wide settings and explain the difference between
acceleration and maximum speed. Update [Overview](../site/guides/Overview.md#one-world-one-context),
both motor entry points, [side-view Fall](../site/guides/Navigator.md#limit-side-view-fall-speed)
and [Serialization](../site/guides/Serialization.md). Show how callers move
from `GlobalForces`, explicit planar gravity and `WithFall` to the new model,
including how to retain previously uncapped motion.

## Phase 3 — Separate jump input from actor state

- Give spatial callers a way to distinguish one sustained press from two
  presses. Today `IsRequestingJump` can extend a hold and spend another
  launch. Compare both input sequences with two launches available, then
  release and press again at the apex and during descent.
- Keep spent launches with the actor through disablement, removal, replacement
  and reinstallation. Compare the spatial Jump counter with the planar handler.
  Exhaust the allowance, swap modules in the air, save, restore and retry
  before and after landing. Check cooldown on exhaustion and on entering a
  fall with an unused launch.
- Retune extra height mid-ascent. Compare spatial recalculation with the
  planar window captured at launch. Verify the accepted hold and the next
  launch independently. Explain press, hold and retuning with a short input
  sequence in [Gravity](../site/guides/Gravity.md#jump-height-and-held-input)
  and [Navigator](../site/guides/Navigator.md#manual-input).

## Phase 4 — Carry momentum through takeoff

Jump from a translating platform and remove the contact. Side-view keeps
inherited X separate from Move. Spatial `PermaTransfer` adds to Move and
`HandlePlatformChange` clears the captured contribution on refresh.

Compare neutral drift, opposing input, partial wall clipping, landing and
replay. Determine how long inherited speed survives detachment. Check a
rotating anchor and a rejected jump for lost or doubled carry. Show which
component the host supplies on the first airborne step in
[NavMotor](../site/guides/NavMotor.md#leaving-the-platform) and [Gravitas](../site/guides/Gravitas.md#contacts-and-moving-platforms).

## Phase 5 — Enter water and breach the surface

1. Enter a pool faster than one swim acceleration step. Spatial
   `HandleSwimState` clears accepted velocity with transient state. Planar
   Water retains it. Compare the first steering step and replay, including
   top-down swimming. Decide which components survive entry.
2. Spatial `CanApplyJumpForce` currently allows a liquid jump without a
   surface test. Exercise deep input, blocked and still-wet partial exits,
   a confirmed exit and two successive presses. Require surface evidence and
   an accepted exit for a breach. Retain unassisted swim motion on rejection.
   Use Phase 1 for event publication and spending.

Show how to supply surface contact and recognize a successful exit in
[Gravity](../site/guides/Gravity.md#liquid-and-buoyancy) and [Navigator](../site/guides/Navigator.md#guide-a-swimmer-or-flyer).

## Phase 6 — Commit flight changes

Spatial `UpdateFlightState` can enable Fly and clear Fall and jump holds
during preparation. Follow the planar commit boundary. Prepare flight during
a fall or held jump, abort, then retry without permission. Compare with a
control that never requested flight. Verify authorized entry, permission
loss, exit and replay through standalone and integrated motors. In
[NavMotor](../site/guides/NavMotor.md#the-two-phase-frame-contract), show
when the host can observe a committed mode change.

## Phase 7 — Validate grips and mantle exits

- Replace a ladder with a ledge under the same ID, then repeat after restore.
  Spatial `IsCompatibleClimbAffordance` accepts equal IDs early. Compare
  side-view kind and lifetime checks. Distinguish a moving ladder from a
  reused ID and retain a way to use anonymous spatial grips.
- Block the lip, accept early shelf contact and reach the exit without
  support. Spatial `HandleClimbState` can complete on contact or proximity.
  Compare renewed clearance and supported arrival with side-view. Settle
  which evidence spatial hosts must provide. Verify retry, completion once,
  detach, contact loss and replay.

Walk through the blocked ledge in [NavMotor](../site/guides/NavMotor.md#host-authored-traversal-state).
Link the host's clearance and support responsibilities from [Navigator](../site/guides/Navigator.md#climb-a-side-view-ladder).

## Phase 8 — Complete guided actions

- Poll a held Climb instruction through copied leases at its source. Spatial
  A* [`TryAdvanceStep`](../../src/Trailblazer/Pathing/Search/AStar/NavigationGuideLease.cs)
  reports `Stale` where planar returns `Pending`. Review the
  [spatial expectations](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationTransitionGuideTests.cs)
  before aligning valid holds. Distinguish invalidation, disposal, wrong
  instructions and duplicate completion. Accept the exact instruction once.
- Spatial `NavSteering.CompletePendingTransition` updates the query's start
  medium on lease completion and checks actual medium separately. Planar
  also requires accepted arrival and fresh admission. Clip a takeoff, deny
  flight at the destination, then retry with permission. Decide where to
  enforce arrival for spatial callers while preserving direct guide use and
  host-owned trajectories. Check pending stamps, medium, occupancy and save
  boundaries through A* and Flow where supported.

Follow one action from polling to retry and completion in
[Transitions](../site/guides/Transitions.md#guide-completion). Keep
[PathGuides](../site/guides/PathGuides.md#status-and-retry),
[NavSteering](../site/guides/NavSteering.md) and both Navigators consistent.

## Phase 9 — Verify the whole journey

Replay a route that leaves a moving platform, enters water and climbs out.
Include a rejected action, a profile swap and a checkpoint. Compare requested
and accepted motion, events, support and occupancy with uninterrupted play.
Use a swim or flight route for top-down. Repeat with standalone host intent
where applicable. Check that direct pathfinding still needs no controller.

Review the full diff for duplicate state, unused helpers, stale docs, public
API and record changes, and cumulative time or allocation regressions.
Reconcile every phase and review finding before archiving. Link independent
defects to the [issue tracker](issue-tracker.md), measured costs to the
[benchmark backlog](benchmark-signal-hardening-backlog.md) and separate
design work to an active plan. Keep outcomes and reopening evidence here.

## Checks for each phase

**Compare five things.** How does a host configure the feature, compose it
with other modules, use it, change it during play and restore it? Record the
answer, the shared owner, the paths replaced and any intentional difference
in the phase as it lands.

- Start with a failing example or a measured baseline. Exercise the smallest
  shared change through both production callers before expanding it. Review
  independently at that point and before handoff. Verify standalone motors,
  Navigators and the Gravitas all-prepare, one-resolve, all-commit batch
  wherever affected. Keep the host in charge of collision and actions.
- Check exact fixed-point results, rejected and aborted frames, eligibility
  on retry, reset, clock lifetime, two actors using the same tuning and
  transactional load. Replay JSON in both profiles and MemoryPack in Standard.
  Preserve deterministic ordering and warmed allocation gates. Compare
  complete fixed-frame timings with the committed baseline, including the
  [Jump controls](done/benchmark-signal-evidence.md#trb-benchmark-017---settings-only-jump-cost)
  when relevant.
- For runtime changes run focused tests first, then build both target
  frameworks and run Release and ReleaseLean on Windows and Linux with
  `UseLocalLsfStack=true`. Require the raw 100% line, branch and executable
  method gates for core and Gravitas. Review changed complexity above 10.

### Teach each change when it lands

Update the affected [guides](../site/guides/index.md) and public XML in the
same phase as the behavior. Start with a task and one small example. Show
what the host supplies, what the actor actually does and what happens on the
next frame. Reuse verified inputs and outputs. Link to the exact contract
for edge cases. Keep proposed APIs and investigation history in this plan.

Check snippets against public signatures. Put before-and-after calls, rebuild
steps and saved-data requirements in [Migration](../MIGRATION.md#unreleased)
for breaking changes. Build DocFX with warnings as errors, check rendered
links and anchors, and preview changed guides at wide and narrow widths.
