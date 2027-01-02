---
uid: Trailblazer.Navigation
summary: *content
---

Compose host-owned character controllers from `Navigator`, steering, movement
groups, occupancy, motor and turning services, heightmap grounding, and explicit
Chronicler records.

Use `NavigatorModules` to
[choose which peers to install](../guides/Navigator.md#choose-controller-modules)
on a spatial, top-down or side-view actor. Both Navigators keep frame ownership
and cell occupancy even when the host supplies propulsion. With a motor,
[select a guided speed](../guides/Navigator.md#choose-speed-on-a-guided-leg)
before the actor starts its next leg.

To drive your own vehicle, use [standalone steering](../guides/NavSteering.md).
`NavSteering2D` proposes a limited center from the accepted pose. `NavSteering`
reads accepted velocity from an `ISteer` host. To
[discover nearby actors](../guides/NavSteering.md#find-a-nearby-actor),
register an `ISteeringNeighbor` for spatial movement or an
`ISteeringNeighbor2D` for top-down movement. Controllers already manage occupancy.
Use [local steering](../guides/NavSteering.md#movement-groups) for avoidance
or group movement. Top-down sessions start with zero weights. Assign
`GroupBehaviorWeights.Default` to use the spatial mix.

For exclusive destinations, [assign distinct stations](../guides/NavSteering.md#choose-distinct-stations)
with `FormationPlacement` before issuing the final orders. Share
`FormationReservations` to [hold places across orders](../guides/NavSteering.md#hold-stations-across-orders).

[Pair a motor with steering](../guides/NavMotor.md#follow-a-guide-with-independent-modules)
through `PlanarMovement.Simulate` or `SpatialMovement.Simulate`. Use
`MotionAcceptance.Classify` or a controller’s `LastStepOutcome` to distinguish
[blocked, clipped and deflected steps](../guides/NavSteering.md#read-the-result-of-a-step)
from the state of the route. Save
[standalone steering records](../guides/Serialization.md#standalone-steering-records)
between steps. Use the controller record for installed sessions.

`Navigator2D` runs native top-down circle routes through a host-owned prepare,
resolve, and commit barrier. It supports immediate and scheduled guidance,
formation goals, and explicit host actions. The same controller coordinates
manual side-view capsules with native gravity, jumping, logical facing, optional
steep-slope sliding, and fresh support at accepted poses. It follows side-view
routes from canonical support anchors, including directed step waypoints. Both
modes share frame validation and occupancy publication while the host owns
physical motion.

Use [navigation motors](../guides/NavMotor.md) directly when the host supplies
movement input and resolves each fixed frame. `NavMotor2D` supports top-down and
side-view movement, and `NavMotor` handles spatial movement. Side-view and
spatial actors inherit [gravity and fall speed](../guides/Gravity.md) from their
world. Override either value on the actor when needed.

Use [NavTurning](../guides/NavTurning.md) for spatial rotation or
[NavTurning2D](../guides/NavTurning.md#aim-a-top-down-turret) for top-down
angles and upright side-view flips. Neither requires a motor or map.
[Choose immediate, interpolated or angular-speed turning](../guides/NavTurning.md#choose-how-to-turn)
through `TurnSettings`. Side-view flips are immediate. Accept the full step with
`TrySimulateTurn` or pair `Simulate` with `LateSimulate` when a host resolves
the pose. Either Navigator owns these steps for its `Turning` module. Direct
callers can
[combine independent modules](../guides/NavTurning.md#turn-with-planar-motion)
or supply their own orientation. Disable `FaceMovement` to keep aiming
independently of travel. Both modules can
[respond to accepted collision motion](../guides/NavTurning.md#collision-driven-turning)
and let the host defer that response.

The optional `Trailblazer.Gravitas` assembly adds `GravitasNavigator2D` and
`GravitasNavigator3D`. Read the
[Gravitas integration guide](../guides/Gravitas.md) for shared-world ownership,
prepare/resolve/commit ordering, and supported shapes.

Navigator acquisition is Immediate by default. Opt-in Scheduled steering uses
the existing context queue and fair current-foot validation turns while ordinary
motor/gravity/platform and commit processing continues during waiting. A moved
A* origin rejoins its exact ordinary start anchor with an independently owned,
capacity-accounted proof, reproved for every connector heading. Acquisition-mode
changes preserve that adopted connector's validation obligation.

Read the [Navigator guide](../guides/Navigator.md) before integrating controller
lifecycle, the
[NavSteering guide](../guides/NavSteering.md#periodic-line-of-sight-rechecks)
for optional stable periodic direct-LOS alignment, and the
[serialization guide](../guides/Serialization.md) before restoring controller
state.
