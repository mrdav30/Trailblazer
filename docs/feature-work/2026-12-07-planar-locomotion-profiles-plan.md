# Planar and Spatial Locomotion Parity

Build a `LocomotionHandler2D` that gives planar callers the same profile-driven
workflow as spatial callers. Hosts can install or replace profiles, configure
supported modules, and rely on the same lifecycle rules. Today spatial
`NavMotor` applies a host-supplied `LocomotionProfile` with per-instance
modules. `Navigator2D` accepts constructor-time `NavigationMotorSettings2D`
and owns the live motor policy and state itself.

[Spatial profile setup](../site/guides/NavMotor.md#setup-and-locomotion-profiles) ·
[Current planar motor](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.Motor.cs) ·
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

## Shared behavior and parity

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

Bring profile replacement up to parity at the fixed-frame boundary. Specify
what replacement preserves or clears for active modules, then verify
replacement, rejected mid-frame changes, and accepted-motion continuation
after restore. Decide whether the profile types can share a public contract
after proving the first slice. The existing spatial profile holds concrete
spatial modules.
