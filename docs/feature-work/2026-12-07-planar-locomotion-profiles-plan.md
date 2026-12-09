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
clipping, gravity, and carrier geometry stay native to 2D. The setup-only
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

## Remaining shared behavior and parity

Audit both owners for rules that already mean the same thing. Start with the
existing `ILocomotion` lifecycle, module enablement and replacement, transient
reset and synchronization, and profile validation. Share those rules through
the smallest helper or interface that both production paths can use. A
shared base class is an option if the implementations prove they own the
same state and lifecycle. Keep vector math, support geometry, and carrier
transforms in the respective dimensions.

Compare all spatial modules with top-down and side-view needs. Document which
behaviors have direct counterparts, which need native planar implementations,
and which have no meaningful application in a mode. For each counterpart,
test the shared behavior through both dimensions' normal controller and
adapter entry points.

Decide whether the profile types can share a public contract after comparing
the supported module lifecycles. The existing spatial profile holds concrete
spatial modules.
