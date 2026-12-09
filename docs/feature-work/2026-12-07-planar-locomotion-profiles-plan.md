# Planar and Spatial Locomotion Parity

Build a `LocomotionHandler2D` that gives planar callers the same profile-driven
workflow as spatial callers. Hosts can install or replace profiles, configure
supported modules, and rely on the same lifecycle rules. Today spatial
`NavMotor` applies a host-supplied `LocomotionProfile` with per-instance
modules. Planar setup now accepts `LocomotionProfile2D` and gives each
`Navigator2D` its own handler. The existing settings constructor uses the
same setup path.

[Spatial profile setup](../site/guides/NavMotor.md#setup-and-locomotion-profiles) ·
[Planar profile setup](../site/guides/Navigator.md#configure-planar-locomotion) ·
[Original 2D parity contract](done/twoDimensionalNavigationPlan.md#records-proof-identity-and-parity-gates).

## First slice

1. Move the existing planar locomotion policy and live state into
   `LocomotionHandler2D`. `Navigator2D` still coordinates guidance, the
   host's prepare/resolve/commit sequence, and occupancy. Keep native 2D
   movement math and the distinction between top-down and side-view.
2. Provide a setup-time path for a host to supply a planar locomotion profile.
   Preserve the existing settings-based construction path as the default
   behavior. Prove composition with two side-view actors on the same map,
   one with the existing jump behavior and one with jumping disabled by
   its locomotion configuration. Keep movement, gravity, support, and
   platform carry consistent with their existing contracts.
3. Verify ownership with both a host-resolved Navigator and the Gravitas
   adapter. Compare default-profile accepted motion and replay to the
   baseline, cover independent actor state, and verify snapshot continuation
   for active planar locomotion. Verify top-down movement through the
   shared setup boundary.

The first slice gives the planar handler ownership of facing, vertical motion,
jump usage, and support continuation. Planar and spatial jump accounting use
the same launch allowance. Planar launch eligibility, accepted-motion
clipping, gravity, and carrier geometry stay native to 2D. The planar
profile can opt out of native jump input while retaining the same body
capabilities. Effective settings and continuation still use Navigator2D
record schema 2.

The existing settings and new profile constructors match the pre-extraction
32-frame single-jump and extra-jump traces exactly. Host-resolved tests cover
independent jump usage, gravity and carrier motion with jumping disabled,
and active continuation through JSON and MemoryPack. The Gravitas adapter
commits a jumping and a walking actor in one resolve. The warmed host step
still reports zero allocated bytes. `Release` and `ReleaseLean` pass all
tests and the raw coverage gate in Windows package mode and Ubuntu
pinned-source mode.

The `NavigationPlanarFrameBenchmarks` comparison against `7588638` ran in
both orders on the same Ubuntu pinned-source stack. Each revision completed
600 measured operations per scenario across six launches. Open and blocked
top-down motion and side-view support each measured 0 B per pair. The ladder
pair measured 12,560 B on both revisions. Timing varied substantially by
launch, so these runs establish allocation parity and leave timing inconclusive.

## Runtime replacement

`Navigator2D.SetLocomotionProfile` shares the spatial rule that an open motion
frame rejects a profile swap. Planar callers also wait for the navigation
context's late step to finish, so every actor in the batch prepares and commits
under its original tuning. Apply valid tuning synchronously at that boundary.
Keep accepted pose, motion, support, carrier anchors, guidance, and held
authored actions. Side-view launches already spent belong to the actor until its
next grounding, and changing jump speed or limits governs future launches.
Schema 2 records match the installed tuning while validating accepted
continuation independently of current jump settings.

The host-resolved tests reject swaps after clock advance, with a pending target,
after commit before the late step, and during late hooks. A top-down actor uses
the new speed and turn rate on its next frame. Side-view tests preserve attached
carry, a held authored jump, and spent launches across JSON and MemoryPack
restore. Two Gravitas actors swap profiles between shared resolves and commit
their new motion on the next batch. Both build profiles pass the full suites and
raw coverage gate in Windows package mode and Ubuntu pinned-source mode.

The Ubuntu `NavigationPlanarFrameBenchmarks` comparison against `2469b35`
completed 300 measured operations per scenario per revision across three
launches. The three ordinary motion pairs stayed at 0 B per pair and the
ladder pair stayed at 12,560 B. The supported side-view pair's median was
511 µs before and 509 µs after, within the observed launch variation.

## Locomotion module matrix

Spatial profiles require Move, Fall, and Platform. The default also installs
Jump, Slide, Water, Fly, and Climb as optional modules. The planar columns
describe existing behavior or the native behavior a future feature would need.
“N/A” means the spatial behavior has no counterpart in that planar mode.
[Spatial profile and module contracts](../site/guides/NavMotor.md#setup-and-locomotion-profiles).

Both planar modes use an X/Z map layer at a fixed world Y embedding. The host
owns the body's physical world Y. Top-down uses both planar axes for movement
and turns in the plane. Side-view treats planar Y as gameplay height, with
horizontal input and an upright body.

| Module | Spatial behavior | Top-down 2D | Side-view 2D | Reuse |
| --- | --- | --- | --- | --- |
| Move | Directional acceleration, friction, slope projection, and speed limits. | **Native today.** Bounded analog translation and yaw in the plane. | **Native today.** Horizontal input, logical facing, and speed projected along walkable support. | Share units and accepted-motion rules. Keep direction, support math, and each mode's movement response native. |
| Fall | Gravity, terminal speed, landing state, and opt-in controlled descent. | **N/A.** The plane has no elevation axis. | **Native today.** Gravity and accepted vertical continuation through landing and ceiling clips, with opt-in controlled descent during an existing fall. | Share the scalar deceleration and terminal-speed clamp for controlled descent. Keep eligibility, ordinary gravity, and landing native. |
| Platform | Attachment-point carry, orientation change, and configured departure-velocity transfer. | **N/A** for support-based carry. | **Native today.** The carrier's stable ID, lifetime, and local anchor determine carry. The body stays upright. Departure-velocity transfer would be a separate feature. | Share the rule that one accepted support sample drives carry exactly once. Keep anchor transforms, attachment data, and departure policy native. |
| Jump | Launch and hold, cooldown, directed impulses, and special launches from water or climbing. | **N/A** for native jumps. Authored actions can still move an actor across a gap. | **Native today.** A supported launch starts ascent. The configured allowance can permit additional launches during accepted ascent. A launch spends allowance after the host accepts positive ascent. | Already shares `JumpAllowance`. Keep eligibility, impulse or speed, clipping, and launch accounting timing native. |
| Slide | Steep-support sliding with downhill motion, friction, and steering. | **N/A** for slope-driven sliding. | **Native if needed.** Requires downhill tangent motion and explicit contact, braking, and landing rules. Current steep support can fail the grounding test. | Reuse scalar tuning or clamps only when contact and response contracts match. |
| Water | Surface and depth tracking, swimming, buoyancy, drag, and breach. | **N/A** for height-based swimming and buoyancy. A liquid route can use ordinary planar movement. | **Native if needed.** Requires host-supplied water contact and surface state, with planar swim and breach rules. | Water timers or scalar drag are candidates if spatial and side-view behavior agree on activation and exit. |
| Fly | Controlled airborne movement, including ascent, descent, and gravity compensation. | **N/A** for ascent or descent. A gas route can use ordinary planar movement. | **Native if needed.** Requires explicit flight eligibility, in-plane controls, and gravity policy. | Share scalar response rules only after the flight contract is established. Controlled descent belongs to Fall. |
| Climb | Host-probed attachment, climbing, detach, and mantle validation. | **N/A** for vertical attachment and mantling. | **Host action today.** Authored ladders already use the guide action handoff. Continuous climb or mantle would need planar affordances and a native attached-motion lifecycle. | Reuse attachment or cancellation rules once physical state matches. Keep the geometry and authored-action handoff with their existing owners. |

`Navigator2D` binds a navigation medium at construction and samples physical
support separately. Treat liquid and gas route eligibility as routing policy.
Native swimming or flight would need explicit host-supplied physical state.
Likewise, an authored jump or ladder uses the guide's exact action token and the
host's accepted landing before guidance advances. [Planar routing and actions](../site/guides/Pathing.md#retained-top-down-guides) ·
[Side-view guide lifecycle](../site/guides/Navigator.md#following-a-side-view-guide).

Both dimensions already share the closed-motion-frame replacement guard and
jump allowance. Spatial profiles hold mutable module instances. Replacement
clears outgoing module transients and retains unchanged slots. The immutable
planar profile retunes future motion and preserves accepted continuation, spent
launches, and support. Keep sharing at that level. Revisit a common public
contract when concrete planar module slots need matching enable, reset, or
recording behavior. The spatial `LocomotionKind.Core` includes Fall and
Platform, so it cannot describe top-down's active behaviors.
[Spatial lifecycle owner](../../src/Trailblazer/Navigation/Motor/Locomotion/LocomotionHandler.cs) ·
[Planar continuation owner](../../src/Trailblazer/Navigation/Motor/Locomotion/LocomotionHandler2D.cs).

## NavMotor2D extraction

The internal `NavMotor2D` runs the planar motor step for both modes. It
synthesizes native targets from explicit intent, support, carrier displacement,
and timestep, stages frame-local motor state, and reconciles accepted motion.
It uses one `LocomotionHandler2D` for profile and committed motor continuation.
The navigator stores the motor inline, using its existing per-actor handler.
Public standalone use can follow when a host needs the same motor without a
navigation map or guide. [Planar motor](../../src/Trailblazer/Navigation/Motor/NavMotor2D.cs).

`Navigator2D` retains the fixed-frame transaction, host callbacks, guide
selection and proofs, authored-action tokens, accepted pose and velocity
publication, occupancy, and the schema 2 record shell. Pass bounded guided
intent to the motor and preserve the existing treatment of certified side-view
stages and authored action targets. Sample side-view carrier motion once before
the guide check and reuse that displacement in the fallback if the stage
rejects. Stage checked reconciliation before publishing any accepted state.
The host resolves the Gravitas bodies once per batch. `GravitasNavigator2D`
binds each body, verifies the resolve and samples support and carrier identity.
[Planar prepare and commit](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.cs) ·
[Gravitas frame order](../site/guides/Gravitas.md#one-fixed-frame).

### First implementation checks

- Compare exact requested and accepted motion against the committed baseline
  through `Navigator2D` and `GravitasNavigator2D`. Exercise top-down yaw and
  clipping, side-view jump allowance and landing, carrier rebind and carry,
  and guided slope and authored-action motion.
- Verify rejected and stale commits preserve the transaction contract, and
  replay schema 2 continuation through JSON and MemoryPack, including a
  mid-ascent tuning swap. Keep the existing two-actor Gravitas resolve check.
- Keep the warm allocation check and compare the existing
  `NavigationPlanarFrameBenchmarks` before and after. Run the applicable
  `Release` and `ReleaseLean` suites and raw coverage gates.

The extraction matches the existing exact side-view traces and Gravitas
accepted-motion cases. The native target overflow test passes on the baseline
and the extraction, with zero carrier callbacks before rejection. The
accepted-displacement overflow test verifies that failed reconciliation
consumes the prepared result and preserves committed pose, velocity, and
support. Tested JSON and MemoryPack continuation still uses schema 2.
Both build profiles pass the full test suites and raw coverage gates in Windows
package mode and Ubuntu pinned-source mode.

The Ubuntu `NavigationPlanarFrameBenchmarks` comparison against `6a3b03a`
completed 300 measured operations per scenario per revision across three
launches. The three ordinary pairs stayed at 0 B per pair and the ladder pair
stayed at 12,560 B. The supported side-view pair's median was 517 µs before and
467 µs after. This was one before-and-after timing run.

## Side-view controlled descent

Use the parachute case to share the scalar fixed-step response with the spatial
motor. The host opts in through `LocomotionProfile2D.WithControlledDescent`
and holds the request through ordered `NavigationInput2D` values. Side-view
uses committed downward motor velocity and support to admit the request.
Horizontal control, ordinary gravity, and accepted landing stay native to
each dimension. Certified planar guide stages and authored actions keep their
existing motion. Verify both motor callers through the host and Gravitas
entry points, including fixed-point rounding and release and redeployment.

Ordinary planar profiles retain schema 2. Opt-in profiles use schema 3 so
previous readers reject records that require descent tuning. Save and restore
the committed vertical continuation and matching tuning, and replay the host
request as input. [Side-view input and tuning](../site/guides/Navigator.md#prepare-and-commit-side-view-motion) ·
[Planar records](../site/guides/Serialization.md#planar-navigator-records).

The host-resolved tests cover release, redeployment, a fixed-point half-unit
rounding tie, runtime profile disable, and continuation with matching tuning
through JSON and MemoryPack. A Gravitas batch compares exact accepted
controlled and free-fall motion before both actors land. The existing spatial
controlled-descent trace still passes. Windows package mode and Ubuntu
pinned-source mode passed both profiles and the raw coverage gates.

The ordinary planar frame benchmarks against `d50935a` completed 600
measured pairs per scenario per revision across both run orders. The three
ordinary pairs stayed at 0 B and the ladder pair stayed at 12,560 B.
Supported side-view timing moved in opposite directions between run orders,
so these runs establish allocation parity and leave timing inconclusive.

For Slide, Water, Fly, or active Climb, define the gameplay use case and the
authoritative host inputs before adding a planar module.
