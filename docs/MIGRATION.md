# Trailblazer Migration Guide

## Unreleased

### Recreate walking checkpoints

A walker saved between anchors can now [continue along a fresh segment](site/guides/Serialization.md#resume-a-walk-between-anchors)
after loading. Upgrade peers together. JSON and MemoryPack readers reject
earlier versions of the affected records before changing the live actor.

- `Navigator2D` (8) and standalone `NavSteering2D` (2) now require version 5
  when a `Trek` is present. Saves without a trek keep their current format.
- Spatial `Navigator` requires version 14 and standalone `NavSteering`
  requires version 3. Standalone path queries and path sessions stay at 2.

Recreate checkpoints by replaying orders on the new build. Alternatively,
read the old save with its original build, transfer the accepted pose and
host state, then issue a fresh order. A fresh order can require a return
to its source. Do not infer `ResumeLeg` from position alone or simply
increment the version.

### Rebuild early formation placement callers

If you built against the earlier development version of
`FormationPlacement.ForTopDown` or `ForSpatial`, rebuild the caller.
Both factories now accept an optional final `FormationReservations`
argument. Existing calls can omit it for batch-only assignment. To
[hold stations across orders](site/guides/NavSteering.md#hold-stations-across-orders),
share one table and claim the assigned places explicitly. Reservations
remain host-owned across saves.

Replay placement orders with matching builds on every peer. Equal-sized
crews now skip posts that stay blocked across exchanges, so `Advance`
can succeed in an earlier frame. A deferred pathing reset makes the old
batch stale immediately. Keep existing claims and rebuild the batch on
the new graph before requesting more. Neither change alters save data.

### Check spatial footing at the Move limit

`NavMotor.IsOnSlope(angle)` now stops at the same walkable cutoff as
`IsTooSteep(angle)`. At the default 45° limit, a 45° ramp returns false
from `IsOnSlope` and true from `IsTooSteep` on Solid. Use `IsGrounded`
for actual footing, including flat ground. See [spatial slopes](site/guides/NavMotor.md#check-a-spatial-slope).
Update peers together if host logic branches on this result. Speed
curves and saved data are unchanged.

### Keep carrier and water callbacks read-only

Rebuild the adapter against the matching Gravitas update. Move platform
edits out of the identity lookup and change frame rates between complete
steps. Both adapters now reject changes to the prepared rate,
sampled registrations or contact data during a lookup. Side-view riders
also drop prior carry when a platform becomes ineligible between frames.
Follow the [retry and rollback rules](site/guides/Gravitas.md#keep-contact-lookups-read-only)
before resuming a failed frame.

Custom adapters can capture `NavigatorFrame.Capture(context)` before a
lookup and check `frame.IsCurrent(context)` before publishing. Keep this
value local to the operation. Upgrade peers together for replay. Existing
save layouts are unchanged.

### Let walkers collide with their floor

Rebuild `Trailblazer.Gravitas` with the matching Gravitas update. Check the
actor and floor ignore masks, layer matrix and support mask together.
`GravitasNavigator3D` now requires an active registered collider and a
probe radius in (0, 4,096]. Use a generic sweep for sensors. Walkable
surfaces take priority over steep ones, with live registration order
breaking distance ties. Both adapters use the selected part's friction.

Check [`SupportStatus`](site/guides/Gravitas.md#opt-into-bounded-support-sampling)
before using contact. A synchronous spatial probe with an unrepresentable
point now reports `Unavailable`. A completed miss clears old ground and
carrier data. Upgrade lockstep peers together and regenerate motion
baselines. Save layouts are unchanged.

### Keep reporting side-view contact after a map edit

A grounded walker between support anchors can now resume its current
order after publication. Give `NavSteering2D` or `Navigator2D` the actual
support point on commit, even on a waiting frame. Allow a [checked return
to the anchor](site/guides/Navigator.md#side-view-navigator2d) before
forward motion. Update all peers together for matching replays. Public
signatures and save records are unchanged.

### Check your crowd settings before resuming lockstep

The [default world](site/guides/Pathing.md#sizing-a-crowd) now has 65
Scheduled tickets, 128 KiB for descriptors and 128 active slots per pool.
Each pool can grow to 80 MiB of active data. The scheduler can check 32
endpoint candidates and perform 96 counted operations per frame. More
walkers can start together. Recheck peak frame costs and replay timings.
The [default search capacity](site/guides/Pathing.md#sizing-concurrent-acquisitions)
drops from eight slots to two. This still allows one A* and one Flow
request in flight together across all dimensions. Hosts that read
`NavigationQueryLimits.Default.MaxConcurrentNavigationQueries` now see
`2`. The eight snapshot checkouts and cache limits are unchanged.

`TrailblazerWorldContext.CreateOwned()` and the static `Default` properties
use the loaded library's settings. C# embeds omitted optional arguments
at the call site. Rebuild callers of `new NavigationSchedulingSettings(...)`
to adopt the new defaults. Roll out matching builds and settings to all
peers. Saves need no conversion.

To keep the previous limits, use the
[host helper](site/guides/Pathing.md#sizing-a-crowd) with these inputs.

```csharp
var previous = SizeForCrowd(
    readersPerPool: 8,
    activeBytesPerPool: 4L * 1024 * 1024,
    scheduling: new NavigationSchedulingSettings(
        maxRetainedRequests: 8, maxRetainedDescriptorBytes: 65_536,
        endpointCandidateStepLimit: 1, operationStepLimit: 64),
    concurrentQueries: 8);
using var world = TrailblazerWorldContext.CreateOwned(settings: previous);
```

### Collect scheduled guides independently

In a long queue, the first scheduled A* or Flow guide can now arrive
before the scheduler finishes scanning compatible orders. Poll each
request after `context.Simulate()` and take or dispose each result once.
For compatible spatial Flow orders, a later walker can also reuse
endpoint work and continue a reverse search after the first field is
delivered. [Top-down and side-view Flow](site/guides/Pathing.md#planar-scheduling-rules)
can also continue a search for an exact destination. Keep one request per
walker and budget each for its whole route.

Scheduled steering now gives waiting walkers turns to submit and keeps
their tickets through temporary guide shortages. Issue the trek once
and keep stepping. Use `NavSteering2D.IsAwaitingGuidance` as in 3D to
distinguish a pending order from a terminal capacity refusal. Release
finished guides before asking for more.
[Direct ticket callers](site/guides/Pathing.md#when-a-walker-has-to-wait)
still handle refusals explicitly. A ticket may be unavailable during a
frame because a waiting walker has first use. Check fixed workspace
limits if an order stops with `CapacityExceeded`.

Earlier delivery can change formation targets, cancellation timing and
which requests find a free lease. Use the same build, settings and command
order on all lockstep peers. Existing callers and saves need no conversion. See
[scheduled ordering](site/guides/Pathing.md#ordering-capacity-and-latency).

### Release guides when retiring a world

After context disposal, an outstanding spatial A* guide now reports
`NavigationGuideStatus.Stale` where it could report `CapacityExceeded`.
Dispose the lease even if the context has already shut down. Retry only
in a live world against its current maps. Temporary capacity pressure
in a live world still reports `CapacityExceeded`. No save conversion
is needed. See [guide ownership](site/guides/PathGuides.md#lifetime).

### Rebuild spatial hex routes

Upgrade GridForge and Trailblazer together on all lockstep peers and
rebuild navigation maps from host inputs. Positive-radius walkers can
now use previously rejected sloping hex faces. Costs, step counts and
route choices can change. Direct A* callers should follow [each reported
step](site/guides/PathGuides.md#a-steps), including a short crossing
between adjacent positions. Controller records need no conversion.

### Rebuild with GridForge layouts

Upgrade GridForge, Trailblazer, Gravitas (if used) and all lockstep peers
together. Two-corner grids keep their dense defaults. Replace separate
`scanCellSize` and `storageKind` arguments with a [grid layout](site/guides/NavigationMaps.md#choose-a-grid-layout).
For a sparse grid that used 4 for both scans and storage, pass
`layout: new GridLayout(new GridDimensions(4), GridStorageKind.Sparse, sparseBlockSize: 4)`.
Omitting the sparse block size selects 8. Read `configuration.Layout.StorageKind`
and `grid.ScanCellDimensions`. Configurations now contain a managed reference.

Recreate older GridForge JSON and MemoryPack configurations and registrations
from host inputs. Preserve sparse addresses separately and version the host
save. Restore the grids before maps and controllers. Trailblazer controller
records need no conversion for this change.

Grid changes now take less buffer space. If overflow and resnapshot timing
matter, set `MaxIngressEntries` to the previous effective capacity and keep
enough room in `MaxIngressBytes`. With default settings on .NET 10 x64,
the queue now fits 13,434 changes, up from 13,097.

### Replay close passes

Spatial and opt-in top-down [guided avoidance](site/guides/NavSteering.md#passing-a-close-neighbor)
now uses the route heading and limits the effect of overlapping bodies.
Replay crowds and check arrival timing. If you relied on overlap for a
sharper turn, tune `BehaviorWeights.Avoidance` explicitly.
`ComputeCombinedSteering` still samples accepted velocity.

Allow room in `GuideSampleWorkBudget` for the [turn back toward a direct goal](site/guides/NavSteering.md#read-the-result-of-a-step)
near a spatial departure. Check `LastMovementStatus` for `BudgetExceeded`.
When a Scheduled direct request completes after a push,
`NavSteering.CurrentQuery.Start` now reflects the foot that passed the
visibility check. Keep the original order separately if you need it.
Upgrade all lockstep peers together. No API or saved-data conversion
is required.

### Replay pushes during guided travel

A displaced spatial Flow actor can turn toward a covered cell's anchor
sooner. A top-down actor using lookahead can continue toward the next
center after a sideways push. Check [recovery and arrival timing](site/guides/NavSteering.md#read-the-result-of-a-step)
and upgrade all lockstep peers together. Existing calls and saved data
need no changes.

### Replay flights and swims near gaps

Spatial A* and Flow can now [route around missing navigation cells](site/guides/Pathing.md#traversal-families-inside-the-graph)
on a current map. An order that repeatedly returned `Stale` may start
moving or report `NoPath` if the endpoints are disconnected. Check any
host retry logic and upgrade lockstep peers together. No API changes
or saved-data conversion are required.

### Replay pushes near spatial A* bends

After a blocked step, a displaced walker can [line up before a corner or rejoin the route beyond it](site/guides/NavSteering.md#rejoining-a-walking-route).
Check hosts that interpret every `NavSteering.ApproachTarget` as a stored
waypoint. Use the accepted pose for the next sample and expect temporary
targets and arrival frames to change. Upgrade lockstep peers together.
No API changes or saved-data conversion are required.

### Replay spatial A* detours

Walkers can now take [shorter guides around walls](site/guides/PathGuides.md#going-around-a-wall).
Waypoint counts, heading changes and Scheduled readiness can change.
Rebuild all lockstep peers with the same version. To compare a replay,
start each build from the same snapshot and inputs. Check any orders
that rely on specific waypoints or arrival frames. To keep the steps
selected by the current search, pass
`maxSimplificationRays: 0` when constructing `NavigationWorkBudget`.
No API or saved-data changes are required.

### Replay spatial routes with authored connections

A straight route can now use an [aligned connection](site/guides/NavigationMaps.md)
even when a rounded portal point falls off the line. On stacked cells,
check that the next entry never sends the walker back past the previous
exit. Replay affected orders and upgrade lockstep peers together.
No API or saved-data changes are required.

### Recheck diagonal routes on rectangular floors

Spatial walkers can now cross an [open four-cell corner](site/guides/PathGuides.md#crossing-a-corner-on-an-open-floor)
on a level map or pass beside it across two distinct faces. Even if
the crossing times round to the same value, the route pays for the
cell the center enters. A* may return fewer points, and steering can
choose a direct heading where it previously requested a guide.
Check movement replays on the new build. Upgrade lockstep peers together.
No API or saved-data conversion is needed.

### Replay spatial formation finishes

Within one body radius, spatial steering still prefers to finish the
current leg. Farther out, a walker on a direct leg can now decline a
[turn back to a different endpoint](site/guides/NavSteering.md#check-what-the-route-guarantees).
Replay group orders and check both arrival frames and final positions.
Upgrade lockstep peers together. No API or saved-data conversion is needed.

### Replay scheduled routes on matching builds

Spatial A* now skips redundant work when finishing a guide. A scheduled
request can become ready earlier, leaving more frame credits for other
requests in the shared queue. That can change movement and crowd
interactions. Upgrade lockstep peers together and replay old inputs on
the original build. Keep polling after each fixed step. This scheduling
change requires no API or saved-data conversion.

### Recreate group checkpoints

Rebuild hosts and adapters together. Recreate spatial `Navigator` records
(12 → 13), standalone `NavSteering` records (1 → 2) and planar `Trek` records
(3 → 4) in either `Navigator2D` or standalone `NavSteering2D`. The planar
outer versions remain 8 and 2. Older records lack the
[formation choice](site/guides/Serialization.md#standalone-steering-records).
Restore the actors in the original build and finish their journeys before
exporting host state, or resubmit orders from accepted poses in the new
build and save fresh checkpoints. A resubmitted squad can choose new places.
Prewarm all members in stable order before anyone moves.

Recheck formations far from the origin. An overflowing sum could send
compact groups to the shared goal or freeze the wrong slots. The fix
adds no record version. Existing slots remain frozen. To calculate fresh
slots, cancel the affected group's orders together, then reissue them in
the original actor order. Upgrade lockstep peers together.

Rebuild with a FixedMathSharp version that provides the three-argument
`Vector3d.CompareMagnitudeSquared` overload. Formation checks now compare the
spacing and goal limits before rounding squared distances. Groups at a rounding
boundary or beyond the squared range of `Fixed64` can choose different targets.
The same reissue procedure applies.

Spatial groups now use feet consistently across late joins and profile
changes. Ranged actors in either mode stay out of the formation center.
A compact group can still try its offsets at the exact edge of its spread.
Replacing a top-down profile rechecks the chosen cell with the new shape.
For top-down local steering, allow up to three evaluated edges and enough
lookup and sweep work for a dodge, its path back to the waypoint and a
straight retry. A tight budget can now hold a step with `BudgetExceeded`.

### Check guided travel after steering

Spatial walkers can now pass a visible gate where another grid used to
exhaust the step budget. Recheck [overlapping registrations](site/guides/NavigationMaps.md#binding-named-registrations)
and replay tight routes with the same build on every peer. Arrival frames
can change. No API or saved-data migration is needed for this fix.

Upgrade lockstep peers together and regenerate movement replays.
A spatial walker straddling an open cell face can now keep a direct leg
where it previously switched to a graph guide. This also applies after
restoring a group checkpoint. Walkers already following a valid graph
guide still wait until their body clears the face to switch to a shortcut.
The [direct check](site/guides/NavSteering.md#direct-travel) can spend
additional lookup probes on the starting footprint. The fix requires
no further record version change.

`Navigator` and `Navigator2D` can now take a checked
straight step when a dodge would clip a wall. Spatial guidance can hold
propulsion if the body or the selected Flow passage cannot admit the step.
Spatial walkers now recheck a failed direct leg on the next eligible sample.
For Solid A* movement, allow enough `GuideSampleBudget` for a dodge, a
check of up to one body diameter toward the waypoint and a straight retry.
A tight allowance can produce `BudgetExceeded` even when the first step fits.
These changes can alter crowd arrival order. No new settings or records
are required.

Standalone spatial hosts can opt into the same [bounded step](site/guides/NavSteering.md#check-the-next-step).
After sampling an ordinary heading, replace the static distance helper with
`steering.SuggestDisplacement(maxDistance)`, or replace the motor call that
passes `ApproachTarget` with `SpatialMovement.Simulate(motor, steering, request,
out var travel, out var carry, out var rotationDelta)`. Pass the sampled foot
and direction. Allow trace, lookup and geometry work in `GuideSampleBudget`.
Check `LastMovementStatus` separately from acquisition. A displaced Flow actor can now
return to the anchor of its own cell before following the next edge.
During recovery, use `NavigationFlowSample.Target` as the braking point.
It now reports the exact rejoin point even when the selected edge ends
farther away.

### Enable top-down local steering

Rebuild hosts and adapters together. Top-down guidance keeps zero local
weights by default. To opt into the spatial mix, set `BehaviorWeights` on
`NavSteering2D` or `Navigator2D.Steering` to `GroupBehaviorWeights.Default`.
For standalone steering, replace `Simulate(distance)` with
`Simulate(distance, acceptedVelocity)` on guided Solid legs. Pass world units
per second. If an old call passed an untyped `default` as the second
argument, use `canFly: false` to select the distance-only overload.
`PlanarMovement` and `Navigator2D` supply this velocity already.
Keep manual adjustments [explicit](site/guides/NavSteering.md#apply-a-manual-adjustment-once).

Upgrade lockstep peers together. Spatial guidance now keeps the original
heading when local forces would turn it sideways or backwards. At large
world coordinates, cohesion now averages nearby positions relative to a
local origin so their sum can no longer saturate just because the group
is far from zero. Regenerate affected replays. Spatial steering records
retain their format. For both planar modes, [recreate older saves](#recreate-or-migrate-planar-navigator-saves)
even if you leave the new weights at zero.

### Check steering registrations and group membership

Use [FindNearestNeighbor](site/guides/NavSteering.md#find-a-nearby-actor)
to query nearby bodies. Existing top-down routes need no opt-in or new
registration. A spatial `Navigator.CheckVoxelOccupancy` override must call
the base implementation for built-in discovery. If you own registration
instead, publish a separate `ISteeringNeighbor` body with the actor's ID.

Spatial group members must agree on the destination map ID as well as
position. Prewarm both actors after joining or a pause. Run group samples
serially in a stable actor order before committing anyone's movement.
Upgrade lockstep peers together and regenerate replays that depended on
expired membership, different destination maps, duplicate contributions
or replaced controller tickets. The spatial record format is unchanged.

### Split spatial route input from neighbor discovery

Replace `INavigate` parameters with `ISteer` for route following or
`ISteeringNeighbor` for GridForge scans. Use `Navigator` if you need the
controller's `LastPosition`, `Rotation` or `Forward`. It implements both
roles directly. In a subclass, replace writes to `_velocity` and `_speed`
with one assignment to `Velocity`. Read `Velocity` and `Speed` through
their properties. Rebuild custom hosts and the Gravitas adapter together.

`ISteer.Speed` was removed. Read `actor.Velocity.Magnitude` or use the
cached `Navigator.Speed`. Supply accepted velocity even when a collision
prevents a requested move. To match the controller's recovery policy,
[store the threshold at commit](site/guides/NavSteering.md#drive-a-spatial-actor).

Upgrade lockstep peers together. Regenerate replays that relied on a
separate speed, stale motion after pooling, or group forces on an idle
actor when a peer targeted the origin. The record layout is unchanged.
Loading rebuilds speed from saved velocity. Recreate any snapshot that
already captured another actor's acceleration or stuck threshold.

### Replay spatial formation travel

Spatial `NavSteering` and `Navigator` now verify a formation offset within
the direct check's remaining budget. An unproven offset can leave multiple
actors heading for the same goal. Follow [the selected leg](site/guides/NavSteering.md#movement-groups)
through `ApproachTarget` and keep resolving collisions. Upgrade lockstep
peers together and regenerate affected replays. The API and save format
are unchanged.

### Replay spatial avoidance ties consistently

`NavSteering.ComputeCombinedSteering` and spatial Navigator now break
equal-distance avoidance ties by the lowest `GlobalId` in `Guid.CompareTo`
order. Previously the first neighbor scanned won. A tied dodge can change
the rest of a replay. Update lockstep peers together, preserve each body's
unique ID and regenerate affected replay expectations. Existing saves
need no conversion.

### Align MemoryPack in Standard builds

If your host pins MemoryPack 1.21.4, update it to 1.22.0 or remove the direct
pin before restoring. Rebuild hosts and adapters with the same runtime. This
dependency update introduces no Trailblazer record changes. Lean continues to
omit the binary transport.

### Configure Move speeds as a set

Rebuild hosts, subclasses, adapters and lockstep peers together. Use one
[order](site/guides/NavMotor.md#configure-move-speeds) across actors. A named
order follows the active module's tuning. For a fixed escort pace, pass
`TrekSpeed.FromUnitsPerSecond(Fixed64.FromFraction(7, 2))`. The active module
caps this at Fast before the actor's effect.

| Previous call or member                                               | Current equivalent                                                   |
| --------------------------------------------------------------------- | -------------------------------------------------------------------- |
| `request.Rate = TrekRate.Moderate`                                    | `request.Speed = TrekSpeed.Moderate`                                 |
| `input.WithRate(TrekRate.Fast)`                                       | `input.WithSpeed(TrekSpeed.Fast)`                                    |
| `ApplyGuidedTrekRequest(query, rate: TrekRate.Slow)`                  | `ApplyGuidedTrekRequest(query, speed: TrekSpeed.Slow)`               |
| `SetGuidedTrekRate`, `SelectGuidedRate`                               | `SetGuidedTrekSpeed`, `SelectGuidedSpeed` on either controller       |
| Separate `MaxSlowSpeed`, `MaxModerateSpeed` and `MaxFastSpeed` writes | `move.Speeds = new TrekSpeeds(Fixed64.Two, (Fixed64)5, (Fixed64)9);` |
| `move.MoveSpeedMultiplier = Fixed64.Half;`                            | `motor.SpeedMultiplier = Fixed64.Half;` for all voluntary movement   |
| `move.WaterDragFactor`                                                | `water.WaterDragFactor`                                              |
| `MaxHoritzontalSpeedInDirection`                                      | `GetHorizontalTargetSpeed` with local input and a speed order        |

Import `Trailblazer.Navigation.Motor`. Named speeds are static properties.
Replace enum switch labels with comparisons such as `speed == TrekSpeed.Fast`.
Spatial Move, Water and Fly directional limits are now nonnegative properties.
Set them between traversals and remove any `ref` access.

Supply nonnegative, ordered speeds. Read the walk defaults from
`TrekSpeeds.Default`. Keep the single-maximum planar setup or use
`TopDownWithSpeeds` and `SideViewWithSpeeds`. Replace Water, Fly and Climb
maximum speed properties with `Speeds`. A single climb speed uses equal presets.
To preserve custom ratios, set the module's speeds explicitly, for example
`water.Speeds = move.Speeds.ScaleTo((Fixed64)18);` during setup. Later walk
changes leave swimming alone. Review flight axis limits and combined inputs.
They share one speed budget. A zero preset now stops voluntary travel even in
reverse. Recheck waypoint, braking and arrival frames before comparing replays.

Recheck
[acceleration and braking](site/guides/NavMotor.md#one-step-corrections-and-gradual-response)
in lockstep replays. Spatial steering checks the rounded change across all axes.
Flight caps the local horizontal target before the actor's speed effect. Extreme
velocity changes that cannot be represented throw `OverflowException` during
preparation. A clipped climb can also change the next step in side-view and
spatial play. These corrections require no additional save conversion.

An omitted spatial speed remains Stationary. Planar free input defaults to Fast.
Omit a planar frame override to keep the trek order. Without a motor, supply a
travel distance and omit speed orders. Replace spatial `IsLockedOn` with host
policy. Disable `FaceMovement` to suppress automatic travel turns and supply
explicit aim. Pause `Turning.CanTurn` to hold a queued turn. Fast has no special
facing behavior.

Recreate [checkpoints](site/guides/Serialization.md) containing these records.
Spatial Navigator requires schema 14, spatial motor and request records require
version 1 and preset records use `SpeedSchema` 2. Planar Navigator uses version
8, its trek version 5 and its motor version 18. Match planar presets to the
restore shell. To carry progress forward, read the old save with the old build,
transfer host state and tuning, then capture a fresh checkpoint. Rebind
selectors and target tracking in the host.

### Defer posture changes requested by contact exit listeners

Spatial `Navigator.TryReplaceNavigationProfile` now matches `Navigator2D`. If a
posture change triggers a
[contact exit](site/guides/Gravitas.md#change-posture-and-restore-state), a
second replacement on the same controller during that callback returns
`UnsafeLifecycle`. Move the follow-up call out of the listener. Record the
desired profile in the host and submit it after the first call returns, before
the next frame. Defer motion, reset and save or load operations until then as
well.

Upgrade lockstep peers together if a listener previously changed posture. No
signatures or saved records changed.

### Check direct-only steering hosts

With `NavSteering.CanPathfind = false`, Immediate steering now honors the same
[stuck recovery rules](site/guides/NavSteering.md#when-a-clear-route-is-physically-blocked)
as Scheduled after a clear ray. Standalone hosts that supply a positive
`ISteer.StuckThresholdSpeed` can now receive `OnIsStuck` and `OnStopMove` after
repeated rejected steps. Supply zero if your host owns stopping. Upgrade
lockstep peers together because the retry and stop frames can change. This fix
requires no saved-data conversion.

### Schedule controllers and standalone modules

Rebuild hosts, custom subclasses and the Gravitas adapter together. Update
overrides and calls in the same change. Call each installed controller once per
phase. Schedule individual modules only for actors you compose yourself.

| Previous call                                                       | Current call                                                                             |
| ------------------------------------------------------------------- | ---------------------------------------------------------------------------------------- |
| `Navigator2D.PrepareFrameMotion` or `NavMotor2D.PrepareFrameMotion` | `Simulate` with the same input                                                           |
| `PrepareHostFrameMotion(distance, …)`                               | `Simulate(distance, …)`                                                                  |
| `PrepareActionFrameMotion(instruction, pose)`                       | `Simulate(instruction, pose)`                                                            |
| `CommitFrameMotion` including adapter overrides                     | `LateSimulate` with the same accepted evidence                                           |
| `NavMotor.TryTraversal` and `FinalizeTraversal`                     | `Simulate` and `LateSimulate`. Check the Boolean before resolving.                       |
| `PrepareTurn` and `CommitTurn`                                      | `Simulate` and `LateSimulate`. The immediate shortcut `TrySimulateTurn` stays available. |
| `NavSteering.GetHeading`                                            | `Simulate(actor, out var action)`. The next sample observes accepted motion.             |
| `NavSteering2D.PrepareStep`, `PrepareActionStep` and `CommitStep`   | `Simulate(distance)`, `Simulate(instruction)` and `LateSimulate(result)`                 |

Replace `HostDisplacement` with `SelectHostDisplacement`. Both callbacks now
receive **displacement**, including spatial hosts that previously received a
direction. Move the speed calculation into
`actor.Simulate(speed * context.DeltaTime)`. Return the suggested travel or
adjust it once. Omitting the budget gives zero suggested travel. The host checks
clearance for spatial motion and deviations from a certified planar leg. Pass a
typed distance such as `Fixed64.Zero` to distinguish overloads.

For standalone Solid guidance, replace the separate planar steering and motor
preparations with
[one shared step](site/guides/NavMotor.md#follow-a-guide-with-independent-modules).
Spatial motors accept an optional `approachTarget` from the same steering
sample. Both controllers can submit
[held actions](site/guides/Navigator.md#submit-a-held-action). Recheck
permission after a blocked departure. Upgrade replay peers together.

### Reserve actor IDs and opt into discovery

- Check `Modules` or the nullable peer properties. Planar access to an omitted
  peer now returns null. In spatial subclasses read `GlobalId` and `IsActive`
  instead of changing `_globalId`, `_isSet` or `_isInitialized`. Call `Setup`
  before `Initialize` or population. After `Reset`, install the actor again.
- Use one [ID per live actor](site/guides/NavSteering.md#reserve-one-actor-id).
  Planar constructors now take `Guid?`. Pass null to generate an ID. Dispose or
  reset the previous owner before restoring that ID in the same world. Duplicate
  IDs reject before taking another actor's route. These changes add no record
  fields. Existing same-version saves with unique IDs need no conversion. Assign
  distinct IDs to duplicates before saving.
- `ISteer` no longer extends `IVoxelOccupant`. Read geometry from
  `NavigationProfile.Shape`. For a discoverable spatial body implement
  `ISteeringNeighbor` and register the body with GridForge. Change neighbor
  scans from `ISteer` to `ISteeringNeighbor`. `Navigator` provides both views.

### Upgrade a turning actor

Rebuild hosts and the Gravitas adapter against the same core, then upgrade all
lockstep peers together. Start a fresh replay. For a host moving from 2.0.0,
recreate snapshots with spatial turns or planar controllers. The table describes
the current records. Earlier development builds that already write these
versions need no further schema change for the final turning fixes.

| Owner                | What to restore                                                                                                                                                     |
| -------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Standalone turn      | Version 2 for the same dimension and mode, plus the host's accepted pose and clock.                                                                                 |
| Spatial `Navigator`  | Controller version 14. A supplied `Turning` child must be version 2. A partial load can omit it.                                                                    |
| Planar `Navigator2D` | Controller version 8 with the same installed modules. Supply `FaceMovement` and turn version 2 when Turning is installed, motor version 18 when Motor is installed. |
| Direct `NavMotor2D`  | Version 18. Save a separate turn only if the host uses one.                                                                                                         |

Save after committing or aborting. A spatial Navigator now rejects a save during
a prepared frame even without Turning. The same applies to a spatial motor and
handler during traversal. Restore a controller once through its
[owning shell](site/guides/Serialization.md#match-the-controller-installation).

- **Spatial subclasses.** Replace reads of `_steering`, `_turning` and `_motor`
  with `Steering`, `Turning` and `Motor`. Replace field assignments with
  [module selection](#choose-which-controller-modules-to-install). To share
  tuning, copy `Turning!.Settings = other.Turning!.Settings` between actors that
  have Turning installed. Each keeps its own queue.
- **Full acceptance.** When `NavTurning.TrySimulateTurn` returns false, the
  output now keeps the input rotation. Replace any identity sentinel check with
  the returned boolean.
- **Lossy transforms.** Direct top-down and spatial hosts can now pass
  [proof of unchanged acceptance](site/guides/NavTurning.md#when-the-host-rounds-rotations)
  to `LateSimulate`. Keep the single-argument call for a deflected pose.
- **Replay order.** An interpolated turn can now finish the final 0.0001° when
  its positive step fraction produces a zero increment. A parented Gravitas body
  can also finish a turn after a world-to-local rounding change. Either fix can
  release a queued successor that previously waited indefinitely.

### Choose speed from the current guided heading

A selector changes one frame. To wait for alignment at a corner, set
[`SelectGuidedSpeed`](site/guides/NavTurning.md#turn-before-moving) on either
Navigator instead of calling steering a second time. Rebuild hosts using the new
property. Restore this binding locally.

For nonzero directions, spatial `NavTurning.IsAligned` and `NeedsTurn` now
reject a negative tolerance with `ArgumentException`, matching top-down turning.
Replace a negative value with zero for an exact comparison or omit the argument
for the normal turn threshold. Keep peers on the same build.

### Report the movement accepted during a collision

Rebuild hosts and the Gravitas adapter together. Replace
`navigator.Turning!.NotifyCollision()` with `navigator.NotifyCollision()` after
commit. The parameterless module call now requires standalone spatial turning.
For an exact push use `NotifyCollision(acceptedPush)` in either dimension.
Supply displacement in world units, excluding platform carry. A standalone turn
radius must be nonnegative.

[Collision turns](site/guides/NavTurning.md#collision-driven-turning) can change
replay. Both Gravitas adapters report clipping, ignore landing-only corrections
on walkers and retain the reported direction through vetoes. Spatial controllers
now subtract carry from the accepted frame and compare travel against the exact
fixed-point threshold. Use the same build on all peers. To keep a deliberate
strafe through a wall slide, set `CanTurnOnCollision` on the installed turn or
cancel the report.

Current version 2 turn saves need no conversion. Older saves lack the last carry
or planar movement sample. Resume at the next fixed step before issuing a new
parameterless controller report. An older armed spatial signal still uses the
supplied position history. Older readers cannot reproduce the new deferred
displacement.

### Choose which controller modules to install

Rebuild hosts and both adapters together. Existing source calls still install
`NavigatorModules.All`. If you override spatial `Activate` or `Initialize`,
append `NavigatorModules modules = NavigatorModules.All` and forward it to the
base method. Planar base constructors and `GravitasNavigator2D` take the same
final argument. The added parameter changes binary signatures.

For example, a spatial host that used `actor.Initialize(condition)` and disabled
movement can now call
`actor.Initialize(condition, NavigatorModules.Steering | NavigatorModules.Turning)`
and supply `actor.SelectHostDisplacement`. A planar vehicle can pass
`modules: NavigatorModules.Steering` at construction and replace `Simulate()`
with `Simulate(speed * context.DeltaTime)`. See
[module choices and callback units](site/guides/Navigator.md#choose-controller-modules).
Keep a paused module installed to preserve its state. Read `Modules` before
accessing optional peers.

No conversion is needed for current full-controller saves. Missing `Modules`
means `All`.
[Match the installation](site/guides/Serialization.md#match-the-controller-installation)
on restore. Older readers cannot safely resume subset saves. Keep replay peers
on the same build. Both Gravitas adapters now enforce
[one resolution pass](site/guides/Gravitas.md#one-fixed-frame) per submission.
Resolve the shared batch before committing any actor. Motorless bodies moving
away from a floor can lose support while still inside probe range.

### Give each actor its own steering session

Rebuild hosts and adapters together. If you used an installed spatial
`NavSteering` with another actor in `Simulate` or `PrewarmMovementGroup`, or
rebound it to another context with `BindContext`, those calls now throw. Create
`new NavSteering(context)` per independent actor, call
`ApplyGuidedTrekRequest(query, vessel, medium)` and call `StopMove()` before
teardown. Keep integrated trek commands on the owning Navigator.

A spatial action now stays live while waiting at its source, including at one
tick per second. Cancelling from a traversal callback suppresses the cancelled
instruction. Keep all peers on the same build for replay. Planar hosts can now
[follow a route directly](site/guides/NavSteering.md) or inspect
`Navigator2D.Steering`. Spatial routes recheck visibility on resume, so budget
for fresh acquisition even with unphased Immediate steering.

For
[standalone checkpoints](site/guides/Serialization.md#standalone-steering-records),
use schema 2 for planar steering and schema 3 for spatial steering.
Spatial records before version 2 lack actor and journey information.
Version 2 includes both but cannot distinguish a new order from a walker
past the source. [Recreate these checkpoints](#recreate-walking-checkpoints)
with the restored vessel and settings.

Check the return from `ApplyGuidedTrekRequest` and
`ApplySideViewGuidedTrekRequest`. Planar admission failures now preserve an
existing journey. To drop it unconditionally, call `CancelGuidance()` first. A
scheduled `Pending` accepts the replacement even if search later fails.

Use `steering.ApproachTarget` for the current spatial foot target. This replaces
the development build's `TransitionApproachTarget` and includes ordinary
waypoints. A fast actor can now stop at a bend instead of repeatedly crossing
it. Read `PendingTransition` to decide when to execute an action. The Navigator
and its steering session now expose the same instruction.

Finish or abort prepared motion before another installed heading read, a new
trek, a group change or reconfiguring acquisition and rechecks. `StopMove()` and
`Arrive()` still end a spatial trek. After an abort, cancelling the trek clears
the discarded heading. Calling `Initialize` again retires the old spatial
steering session and clears the request. Read `Navigator.Steering` again before
issuing commands.

Planar callers must dispose the previous session before reusing its ID in the
same world, including when switching between standalone and integrated control.
Recompile calls to `NavSteering2D.Simulate` for the optional `carried` argument.
A stationary side-view rider can now face an adopted connector after a
successful validation turn. Unrepresentable flight and swim legs report
`CostOverflow` in either planar entry point.

### Choose a turning mode

Rebuild hosts and adapters together. Use the same
[turning settings](site/guides/NavTurning.md#choose-how-to-turn) on all peers.
These assignments replace the old tuning members.

| Previous code                                       | Replacement                                                  |
| --------------------------------------------------- | ------------------------------------------------------------ |
| `turn.TurnRate = rate`                              | `turn.Settings = TurnSettings.Interpolated(rate)`            |
| `NavTurning.DefaultTurnRate`                        | `Fixed64.One / 8` for the default spatial interpolation rate |
| `turret.TurnRateRadians = speed`                    | `turret.Settings = TurnSettings.AngularSpeed(speed)`         |
| `turn.TurnRate = context.FrameRate` for a full step | `turn.Settings = TurnSettings.Immediate`                     |

Read `Settings.Mode` before interpreting `Settings.Rate`. Standalone side-view
turns always use `Immediate`. Omit zero or negative spatial interpolation
overrides on `RequestTurnDirection` and `RetargetTurnDirection`. Explicit
nonpositive overrides now throw.

Recreate snapshots containing `NavTurning` or `NavTurning2D`, including a
Navigator's `Turning` child. Their version 2 records require a mode and rate.
Older turn records are rejected. Start a new replay after upgrading. Exact half
turns now follow the same arc for either quaternion sign, zero steps hold their
pose and rejecting a small final step can delay a successor.
`GravitasNavigator3D` ignores quaternion sign changes when detecting deflection.

### Compose planar turning with movement

For a 2.0.0 top-down actor, replace
`new NavigationMotorSettings2D(speed, turnRateRadians, Fixed64.Zero, Fixed64.Zero)`
with `NavigationMotorSettings2D.TopDown(speed)`. Move the old `TurnRateRadians`
value to the actor's turn after construction. Side-view actors
[use their own factory](#check-falling-speed-and-replay) and flip immediately.

- **Navigator or Gravitas.** Set
  `navigator.Turning.Settings = TurnSettings.AngularSpeed(turnRateRadians)`.
  Send `TrekRequest2D.Facing` to track a moving target. Travel can continue.
  Automatic facing waits for active and buffered goals to finish.
- **Motor alone.** Resolve orientation in the host. Top-down holds its angle
  until the accepted pose changes. Side-view keeps its sign unless a grip takes
  control or you call `LateSimulate(result, acceptedFacing)`.
- **Motor and turn.** Create a separate `new NavTurning2D(context, mode)`. Set
  its top-down speed with `TurnSettings.AngularSpeed(turnRateRadians)`.
  [Prepare both, resolve once and commit both](site/guides/NavTurning.md#turn-with-planar-motion).
  Pass `input.Facing` and `motor.PreparedTravelHeading` to `Simulate`. Omit the
  heading to disable automatic travel turns.

For development builds that used `TopDown(speed, turnRateRadians)`, remove the
second argument. Move `motor.Turning` and `motor.FaceMovement` to the Navigator
or manage them in the host. To match the former profile-free motor, use
`TurnSettings.AngularSpeed(Fixed64.One)`. The default top-down rate is zero.

Rebuild all peers and adapters together. Regenerate replay baselines. In both
dimensions a zero-rate frame aim now preserves active and buffered requests.
Discard outstanding proposals after a world reset, even if the frame number
still matches.

Use the [record for the installed modules](#upgrade-a-turning-actor). Save and
restore the controller once, or save standalone peers separately at the same
fixed-frame boundary.

### Aim a planar actor without a controller

For independent aiming, replace a host-written angle update with
[`Simulate` and `LateSimulate`](site/guides/NavTurning.md#aim-a-top-down-turret)
or use `TrySimulateTurn` for full acceptance. Rebuild callers that adopt the
API. Save the module separately alongside its accepted orientation. Its new
planar turn record requires the same mode on restore.

### Commit the accepted spatial rotation

Rebuild controllers and adapters together and upgrade all lockstep peers. A
blocked final turn now retries before its queued successor. This can change
replay order. The turn record migration above applies.

- Move reads of `Navigator.Rotation`, `Forward` and turn completion from
  immediately after `Simulate()` to after `LateSimulate()`. Commit or abort each
  preparation once. Use the Navigator to step, bind and restore its `Turning`
  module.
- Custom spatial adapters should submit `GetPendingFrameRotation()` in place of
  `Rotation`. Replace a pose overwrite and `CommitResolvedMotion(root, carry)`
  with `CommitResolvedMotion(root, carry, acceptedRotation, notifyCollision)`.
  Report a collision at commit or afterward. Call `AbortFrameMotion()` if
  submission fails. Recompile even if already using that overload. Its new
  optional `acceptedTurnProposal` argument defaults to false. Only
  [lossy pose adapters](site/guides/Navigator.md#resolve-a-spatial-turn) need to
  supply it. `GravitasNavigator3D` already handles these steps.
- Standalone hosts can keep `TrySimulateTurn` for full acceptance. Supply a
  nonzero pose, using `FixedQuaternion.Identity` for no rotation. For partial
  acceptance,
  [prepare and commit](site/guides/NavTurning.md#when-a-host-can-block-a-turn)
  the resolved pose. Finish the proposal before saving or editing requests.

### Keep a spatial turn sequence or track the latest target

The spatial turn record stores each request's interpolation separately. A
missing optional `Turning` child preserves the configured shell. Pause with
`turning.CanTurn = false`.

Keep `turning.RequestTurnDirection(forward, target, fraction)` to buffer one
successor. Its fraction no longer changes the turn in progress. For continuous
tracking replace that call with
`turning.RetargetTurnDirection(forward, target, fraction)`. Replace any
zero-vector shortcut for positive Z with `Vector3d.Forward`. Angle checks
compare directions directly, so a change in roll alone cannot start a turn.

On a spatial Navigator, explicit input facing now tracks the latest target.
Ordinary travel suggests a direction only when the module is enabled and idle
with no pending turn. Set `navigator.FaceMovement = false` to keep control after
arrival. Expect replay trajectories to change for these inputs. Upgrade all
peers together and restart affected replays from a fresh checkpoint. See
[NavTurning](site/guides/NavTurning.md).

### Restore complete actors and read the accepted drop

Rebuild hosts and adapters together. Replace reads of spatial
`FallLocomotion.FallHeight` and `FallEnd` with a subscription to
`motor.Events.OnStopFall`. Its argument is the completed drop in world units.
Read the accepted pose for landing elevation. The motor clears the active fall
before calling the listener.

Restore a standalone motor or the owning Navigator instead of populating an
installed module. A supplied spatial motor record needs every installed child
and valid contact media. An embedded motor must be initialized. Regenerate
incomplete saves. Complete records need no conversion for this change. The
unused `FallEnd` value is ignored. See
[transactional load](site/guides/Serialization.md#transactional-load) and the
schema requirements below.

Update all peers together. An early moving-deck refresh now preserves the
rider's offset through retries. Walkable refresh ends a fall silently. Missing
contact no longer restores a spent jump or prevents the next confirmed landing
from restoring it.

### Check occupancy after accepted motion

Keep calling `LateSimulate()` once per fixed frame, including at rest.
Previously a spatial move into a full voxel left the actor registered at its old
address. Planar movement released the old ticket silently. Both controllers now
release it, warn and retry registration on the next commit. Use
[the destination ticket](site/guides/Navigator.md#heightmaps-and-occupancy) for
presence in GridForge. A cell event alone cannot confirm registration.

Spatial occupancy overrides now see finalized motor motion. A blocked or full
destination without an existing ticket can reject a spatial restore before it
changes the live shell. Free capacity and retry. Same-ID loads preserve
independent host registrations. Queue writes from removal callbacks until after
spatial reset or identity replacement to avoid an exception. See
[transactional load](site/guides/Serialization.md#transactional-load). No
signature, binary rebuild or saved-record conversion is required for this
change. Update every peer together.

### Renew mantle clearance at each step

Rebuild hosts and adapters. The `ClimbLocomotion2D` constructor adds a trailing
optional `validateActiveMantleWithHost` parameter. Existing source keeps
resolver-only checks. To require a separate veto, pass `true` and implement
`IActiveMantleValidator2D` on the same resolver. In 3D the resolver and policy
at the start of the sample govern the whole proposal. A throwing climb probe
leaves no mantle proposal to commit. See
[retrying a blocked ledge](site/guides/NavMotor.md#retry-a-blocked-ledge).

- **Planar.** Recreate standalone and nested motor records for schema 18. Match
  `ValidateActiveMantleWithHost` on the restore shell when Climb is installed.
  If a renewed climb has no resolver, handle `OnClimbSlip` before `OnStopClimb`.
- **Spatial.** Recreate records containing Climb, including default-profile
  motors and Navigators. Older records could omit `IsMantling` or
  `ValidateActiveMantleWithHost` when false. Both flags are now required so a
  missing value cannot unpin an exit or bypass a host check.
- Bind a resolver to each new actor or replacement module. Restore grip
  generations and renew clearance before resuming travel.

### Observe committed motion in both dimensions

Rebuild hosts and adapters together. Subscribe to `motor.Events.OnStartJump` and
the other [movement callbacks](site/guides/NavMotor.md#events) on each
initialized motor. Replace assignments to the spatial `motor.Events` field with
subscriptions on the actor's read-only container. Use `+=` and `-=` between
steps.

Cell callbacks run first. Motor callbacks now see the committed pose, contact
and platform attachment. Use the height passed to `OnStopFall` after the motor
clears its fall state. Queue changes for the next frame. If a callback throws,
continue with the next step without aborting, resetting or replaying the
accepted one.

Recheck spatial replay baselines for airborne corrections and mid-fall profile
swaps. Fall starts use accepted vertical speed in Gas. Replacing an enabled Fall
with another enabled Fall preserves the drop origin. Replacing Move while
falling keeps accepted velocity.

Match `Fall.MaxFallHeight` when creating the side-view restore shell.
`Fall.TrackingFall` and `Fall.FallStart` preserve a drop in progress.
Subscriptions stay on the live actor and never enter a save.

### Read contact history through the motor

Rebuild hosts and adapters together. Move planar reads of `SupportStatus`,
`Support`, `IsGrounded` and `WaterContact` from `motor.Handler` to
`motor.CurrentState`. Keep using the handler to inspect installed modules.

Replace spatial `motor.CurrentState.Update(...)` with
`motor.SyncTraversalState(condition)` on a standalone motor. On a Navigator use
`SetTrekCondition(..., updateMotorState: true)` before preparation. To compare
two detached samples use `new TransitState(current, previous)`. Refresh
preserves the previous observation. Only accepted steps advance it. See
[contact history](site/guides/NavMotor.md#read-the-last-accepted-contact).

Spatial swimmers no longer attach to submerged decks, including `PermaLocked`
platforms. Regenerate replays that relied on submerged carry. The record format
is unchanged.
[Resample planar contacts after loading](site/guides/Serialization.md#restore-contact-history).

### Update motor calls and swimming rates

Rebuild hosts, subclasses and adapters together. Both motor families now expose
their modules through `Handler`. Import `Trailblazer.Navigation.Motor` for
`TrekRequest2D` and `TrekCondition2D`. Update planar calls before running the
next fixed step.

| Previous                                                 | Current                                                                                |
| -------------------------------------------------------- | -------------------------------------------------------------------------------------- |
| `new NavigationInput2D(move, false)`                     | `new TrekRequest2D(move, false)`                                                       |
| `motor.Locomotion`                                       | `motor.Handler`                                                                        |
| `navigator2D.Locomotion`                                 | `navigator2D.Motor.Handler`                                                            |
| `result.SupportStatus`, `result.Support`, `result.Water` | `result.Condition.SupportStatus`, `result.Condition.Support`, `result.Condition.Water` |

The existing `NavigationMotionResult2D(pose, status, support, water)`
constructor still works. You can also pass a `TrekCondition2D` sampled at that
pose. Use a named status such as `NavigationSupportStatus.NotApplicable` in
place of an untyped `default` second argument.

- **Planar speed.** Existing movement keeps full speed. Use
  `request.WithSpeed(TrekSpeed.Moderate)` for the Moderate preset. Leave Move
  absent to retain guidance. See
  [motor inputs](site/guides/NavMotor.md#drive-a-planar-motor-directly).
- **Spatial swimming.** Set `request.Speed = TrekSpeed.Fast` if you relied on
  full swim speed. Stationary now stops voluntary ascent and descent too. Slow
  and Moderate use the Water presets. Check breach timing and regenerate replays
  that depend on the old behavior. The spatial `GetHorizontalTargetSpeed` query
  returns zero for Stationary even in reverse.
- **Controller ownership.** Read `navigator.Motor` in spatial subclasses and
  override `CreateLocomotionProfile()` for initial tuning. The backing field is
  no longer available to external subclasses. Drive, refresh and restore a
  composed actor through its Navigator. Use
  `navigator2D.SetLocomotionProfile(profile)` between frames for planar
  replacement. Direct lifecycle calls and loading into the owned motor throw
  `InvalidOperationException`. Recover a failed spatial frame through controller
  reset and initialization or a valid host checkpoint. Standalone motors retain
  their abort operations.

This change requires no saved-record conversion. Restore the complete
controller, including its nested motor, to preserve frame ownership.

### Commit a guided landing before completing the action

Rebuild hosts and adapters together. Move spatial
`navigator.CompletePendingTransition(action)` from before
`navigator.LateSimulate()` to after it. Resolve the accepted root and report
contact before commit. Match the exact destination foot and medium. Solid needs
walkable support. Gas and Liquid need the corresponding Fly or Swim capability
and an enabled, permitted Fly or Water module.

- On `InvalidEnd`, keep the same instruction. Commit a corrected landing or
  restore permission and retry. Avoid repeating one-time gameplay effects.
- Direct spatial A* callers now get `Pending` from `guide.TryAdvanceStep()` at a
  held action. Keep the lease instead of treating this as `Stale`. Direct
  callers still verify arrival themselves.
- No record conversion is required for this change. Pending instructions remain
  transient. Regenerate replays that relied on early completion or reacquired a
  lease on a valid hold. See the
  [host loop](site/guides/Navigator.md#pending-transition).

### Commit spatial grips and renew mantle clearance

Rebuild hosts and adapters together. `ClimbAffordanceSnapshot` and
`ActiveMantleState` now take a trailing optional `long lifetime = 0`. Keep it
nonnegative and change it when reusing an ID. A change of kind, ID or lifetime
ends the old grip.

- During motion resolution read `NavMotor.HasPendingClimb`. Read `IsClimbing`
  after commit. Climb notifications now follow acceptance. Set permissions
  before preparing the step. A stop observer can affect the next step.
- Keep sending climb input and resolving the same cleared root target during a
  [mantle](site/guides/NavMotor.md#retry-a-blocked-ledge). If you enable host
  validation, implement `IActiveMantleValidator`. Only walkable support at the
  exact exit completes the move.
- Regenerate spatial records containing Climb and affected replays. Old records
  lack the required `Lifetime`. Restore the host's generations and rebind the
  resolver after load or compatible profile replacement. Climbs now accelerate
  from accepted forward speed. Mantles follow the cleared step independently of
  ladder gravity compensation.

### Commit flight after resolving motion

If you read `NavMotor.IsFlying` or `FlyLocomotion.IsFlying` during `Simulate` or
`Navigator.Simulate`, switch to
[`NavMotor.HasPendingFlight`](site/guides/NavMotor.md#controlled-flight) for the
proposed step. Read `IsFlying` and `LocomotionHandler.IsInControl` after
finalization for the accepted frame.

- Call `SyncTraversalState` and use `updateMotorState: true` only before
  preparation. During resolution supply contact to `LateSimulate` or use the
  Navigator contact setters with their default deferred update. Change Fly
  enablement and load its record between traversals.
- Remove workarounds for lost flight velocity on compatible retuning and for
  [near-floor takeoff](site/guides/Gravitas.md#fly-clear-of-a-nearby-floor) in
  Gravitas. Rebuild hosts and adapters together.

The record layout is unchanged. Regenerate affected replays, including aborted
flight, corrected floor motion and clipped takeoffs. An earlier snapshot cannot
recover a fall or jump hold already lost to a discarded proposal.

### Enter a pool and breach the surface

Rebuild hosts and adapters together. `GravitasNavigator3D` adds an optional
trailing `waterSurface` argument. Existing source calls remain valid. Pass a
[pool lookup](site/guides/Gravitas.md#resolve-a-swimmer-under-a-ceiling) for 3D
swimming. Leaving it out keeps the ground and air behavior.

- Supply the accepted root as `TrekRequest.Origin` and the water height as
  `TrekCondition.SurfaceLevel`. Replace a jump from depth with upward swim
  input, then press Jump at the surface. Report Gas only on an actual exit. Use
  [the breach event](site/guides/Navigator.md#breach-the-surface-in-3d) to
  confirm success.
- Remove manual restoration of entry velocity. In 3D, enabled Water uses
  `MaxSwimAcceleration` for passive braking too. Top-down swimmers brake
  gradually from excess speed. Re-entry preserves a running jump cooldown.
- Enable or disable spatial Water and populate installed Water, Jump or Platform
  modules between traversals. Aborting before acceptance discards the proposed
  swim mode.

The record format is unchanged from the platform update below. Regenerate
replays that cross water and start new checkpoints before affected entries. A
snapshot made after losing entry speed or retaining a rejected impulse cannot
recover the intended velocity.

### Carry platform motion through takeoff

Rebuild hosts and adapters, recreate spatial motor and Navigator snapshots, and
regenerate movement replays. Spatial records require the Platform child and its
horizontal `FramePlatformVelocity`, including zero.

- Apply both outputs of `NavMotor.Simulate` once, including on a jump proposal.
  Remove any manual carry you added for blocked jumps.
- Set `GroundCondition.MotionTransferState` on the grounded sample. An airborne
  refresh can clear the carrier. A retained launch contact is no longer needed
  to transfer speed.
- For `PermaTransfer`, remove any repeated host impulse. Read
  `Handler.Platform.FramePlatformVelocity` for inherited horizontal speed and
  `Navigator.Velocity` for accepted world velocity. Move now excludes attached
  carry and persistent drift.
- [Gravitas riders](site/guides/Gravitas.md#contacts-and-moving-platforms) can
  opt in with `navigator.PlatformTransfer = MotionTransfer.PermaTransfer;`
  before sampling the carrier. The default remains `None`.

See [the ferry example](site/guides/NavMotor.md#leaving-the-platform) for
takeoff, clipping and landing.

### Separate spatial jump presses from holds

Rebuild hosts and adapters together. Code that sends a jump request every frame
can spend a second launch. For a spatial Navigator, split the input into a press
and continued holds (host fragment).

```csharp
// Previously
navigator.ApplyInputTrekRequest(isRequestingJump: down);

// Now
navigator.ApplyInputTrekRequest(
    isRequestingJump: pressedThisFrame,
    isHoldingJump: down && !pressedThisFrame);
```

Update overrides of `ApplyInputTrekRequest` and `ApplyGuidedTrekRequest` to
accept and forward the new trailing `bool isHoldingJump = false`.
`TrekRequest.SetRequest` has the same new argument. Direct motors use
`IsRequestingJump` for a press and `IsHoldingJump` for continuation.
[Guided callers](site/guides/Navigator.md#manual-input) use
`ToggleGuidedJumpHold(true)` on each held frame.

Read `Handler.JumpCount` even with Jump absent. Profile changes keep spent
launches and accepted jump velocity. Extra launches require ascent. Changing
extra height affects the next launch. A zero cooldown is immediately idle.
Recreate previous spatial handler, motor and Navigator snapshots and regenerate
input replays. The handler now requires `JumpCount` and Jump schema 2 records
the [captured hold](site/guides/Serialization.md). Planar record layouts are
unchanged.

### Commit jumps after resolving motion

Rebuild hosts and adapters together. Spatial `OnStartJump` and
`OnStartWaterBreach` now run in `LateSimulate`. Move takeoff effects to those
notifications. If you used the event to skip grounding during resolution, check
`motor.HasPendingLaunch` and test actual separation instead. A nearby floor can
still support a blocked actor.

The optional final argument of `NavMotor.LateSimulate` is now
`Vector3d? acceptedExternalDisplacement`. Omitting it lets the motor infer
carrier travel when the full step succeeds. Pass `Vector3d.Zero` when the host
blocked all external motion. A descending lift and a jump can cancel out at the
same position, so the final pose alone cannot tell the two cases apart. Here is
the change for a lift (host fragment).

```csharp
// Previously
motor.LateSimulate(position, previous, rotation, contact, foot);

// Supply the accepted part of the lift movement.
motor.LateSimulate(position, previous, rotation, contact, foot,
    acceptedExternalDisplacement: liftTravel);
```

Spatial Navigator adapters that put the entire resolved movement in
`_positionDelta` should instead call
`CommitResolvedMotion(position, liftTravel, acceptedRotation)` in their commit
override. See
[committed motion](site/guides/Navigator.md#committed-motion-and-locomotion-state).

A rejected jump no longer spends a spatial launch. Settings-only side-view jumps
now also require ascent beyond the previous arc. The
[force changes](#check-falling-speed-and-replay) below require new snapshots.
Update all lockstep peers together and regenerate replays that rely on the
previous launch decisions.

### Give each motor its own locomotion modules

Rebuild hosts and adapters together. Use
[`template.CreateForActor()`](site/guides/NavMotor.md#share-tuning-across-actors)
for each actor in both dimensions. Installing even one module already owned by
another handler throws `InvalidOperationException`. A copy of a
`LocomotionProfile2D` still refers to the same live modules.

Spatial Move now owns its slope curve. Editing
`MoveLocomotion.DefaultSlopeSpeedModifier.Keyframes` no longer changes the
defaults for new actors. Set `template.Move.SlopeSpeedMultiplier` before calling
`CreateForActor()` to give each actor a copy of your curve.

Planar Move is always present. Check `Move.IsGradual` for rate limits and
`Jump?.UsesImpulse == true` for tuned launches. A positive jump speed installs
Jump even for settings-only motion. Use `WithoutJump()` to remove it or
`Jump.IsEnabled = false` to suspend it.

Spatial `Move.IsEnabled = false` now suppresses ordinary ground and air input.
Enable Move if you relied on steering while disabled. Recapture spatial saves
made with Move disabled for exact velocity replay.

### Defer spatial module changes until traversal closes

Move profile changes and direct `NavMotor.Handler` composition edits out of
traversal callbacks. Apply them after `LateSimulate()` or
`Navigator.LateSimulate()` returns. Direct motor and handler loads also require
a closed traversal. These operations now throw `InvalidOperationException` while
traversal is open. The host can abort an unaccepted standalone traversal after a
preparation callback fails. Movement observers run after the frame closes. This
guard needs no saved-data conversion.

### Check falling speed and replay

Rebuild the host and adapters and update all lockstep peers together. Move each
write to `LocomotionForces.GlobalForces` onto the intended world's
`context.Forces`. Writes publish together on the next `context.Simulate()`. Use
[actor overrides](site/guides/Gravity.md#override-one-motor) for exceptions.

Replace `new NavigationMotorSettings2D(...)` with the factory for the actor's
plane. For example, migrate a side-view actor with speed 2, gravity 10, jump
speed 4 and no fall limit as follows (host fragment).

```csharp
// Previously
var oldSettings = new NavigationMotorSettings2D(
    moveSpeed: (Fixed64)2, turnRateRadians: Fixed64.Zero,
    gravity: (Fixed64)10, jumpSpeed: (Fixed64)4);

// Now, pass these settings to the motor or Navigator.
var settings = NavigationMotorSettings2D.SideView(
    moveSpeed: (Fixed64)2, jumpSpeed: (Fixed64)4);

// After construction
navigator.Motor.Handler.Forces.GravityForce = (Fixed64)10;
navigator.Motor.Handler.Forces.TerminalVelocity = null;
```

- Use `NavigationMotorSettings2D.TopDown(moveSpeed)` for top-down actors.
  [Configure turning separately](#compose-planar-turning-with-movement). They
  have no vertical gravity.
- Omit both overrides to inherit the world defaults of about 9.8 units/s² and 53
  units/s. Replace `WithFall(speed)` or `new FallLocomotion2D(speed)` with
  assignment to `TerminalVelocity`. Fall now owns braking and reporting.
- Spatial actors still use `motor.Handler.Forces`. `TerminalVelocity` is now
  nullable. Zero stops ordinary descent, `null` removes the limit, and negative
  gravity or limits now throw. Clear an override to resume inheritance.
- Recheck falls and regenerate affected replay baselines. Lowering the cap now
  limits speed after jump hold compensation. Clipping a downward step reduces
  the next step's starting speed in both dimensions.

Recreate earlier motor and controller snapshots. Save
[`context.Forces` alongside the clock](site/guides/Serialization.md#restore-the-environment-before-actors).
Spatial motors require `Handler.Forces` with explicit override choices. A
partial spatial Navigator payload can still omit the entire motor. Planar motor
schema 18 uses `Forces` in place of the old gravity and Fall limit fields,
including in nested records.

### Check side-view platform settings

Side-view now installs `LocomotionKind.Core` (Move, Platform, and Fall). Update
code that checks exact module lists or masks. Existing profiles keep one-time
carry. Use
[`LocomotionProfile2D.WithPlatform()`](site/guides/Navigator.md#jump-from-a-moving-carrier)
to inherit horizontal anchor speed on a jump. Remove any equivalent host impulse
before enabling it. Top-down has no Platform module.

### Retune spatial sliding

[Spatial Slide](site/guides/NavMotor.md#slide-on-steep-ground) now applies
`SlideLocomotion.SlidingSpeed` along the downhill tangent even at rest. Remove
host corrections for the old unit-speed drift or missing descent. Recheck
braking and lateral steering on high-friction surfaces. Disabling Move
suppresses steering, while disabling Slide removes passive sliding. Slide and
Fall now use the slope accepted at commit, so landing on walkable ground can
allow a jump one frame earlier. `NavMotor.IsTooSteep(0)` now returns false even
with a zero slope limit. Spatial Slide records are unchanged. Upgrade peers
together and regenerate affected movement replays.

### Opt into side-view sliding

Existing profiles keep ordinary airborne motion on steep slopes. Use
[`WithSlide()`](site/guides/Navigator.md#slide-down-a-steep-ramp) to add
`SlideLocomotion2D`. Return a fresh upward-facing steep witness only when there
is no walkable support. The Gravitas adapter now selects both in one query. Keep
existing budgets or retune them using `LastSupportQueryWork`. A budget that
previously ran out during the second pass can now return support or a confirmed
miss. Regenerate affected replays. The save format is unchanged.

Rebuild the adapter with a matching Gravitas build that provides
`Physics2DSupportQuery.PreferredNormalDot`. Until that API ships, use the
[coordinated source build](../CONTRIBUTING.md#coordinated-source-development-and-ide-restore).
Refresh support after loading.

### Opt into planar flight

Install [`WithFly()`](site/guides/Navigator.md#fly-in-either-planar-mode), give
the body `TraversalCapability.Fly`, and send direction and a fresh host grant
with `TrekRequest2D.WithFlight` each manual step. Existing profiles keep
ordinary movement. Admitted manual flight replaces the current guide without
completing a held action.

### Supply physical water contact for swimming

Install [`WithWater()`](site/guides/Navigator.md#swim-in-either-planar-mode),
grant `TraversalCapability.Swim` and send `TrekRequest2D.WithSwim` for active
control. Return a `NavigationWaterContact2D` on each accepted
`NavigationMotionResult2D`, or supply the `waterContact` lookup when
constructing `GravitasNavigator2D`. A missing sample suspends exposure. Return
`Dry` to confirm an exit. Refresh contact after loading.

Rebuild core and adapter consumers together. The planar input and result structs
grew and the result and Gravitas constructor signatures changed. Existing source
calls can omit the optional arguments.

### Bind side-view climb probes per actor

For [manual climbing](site/guides/Navigator.md#climb-a-side-view-ladder),
install `WithClimb()`, grant `TraversalCapability.Climb`, and bind
`ClimbLocomotion2D.ClimbResolver` on each actor. Rebuild consumers of
`TrekRequest2D` for its new signed axis. Existing authored ladder actions keep
their completion workflow. Sending `WithClimb` and successfully grabbing the
ladder cancels that action.

### Guide planar actors across media

Rebuild callers of `Navigator2D.ApplyGuidedTrekRequest` and
`ApplySideViewGuidedTrekRequest`. The extended overloads now take an optional
`destinationMedium` that defaults to `CurrentMedium`. To enter water, for
example, author a swim entry, include Liquid in `AllowedMedia`, enable swimming
as above and pass
`allowTransitions: true, destinationMedium: TraversalMedium.Liquid`. Even a
Solid-to-Solid trek can now use authored detours through media the profile
permits. Restrict `AllowedMedia` to Solid for ground-only routes.

For guided flight, supply `WithFlightPermission(true)` each permitted frame and
let the guide choose the direction. Pass `canFly: true` to `Simulate` when
leaving Gas and to `CompletePendingTransition` when entering Gas. Liquid
requires fresh water contact. Side-view Solid requires walkable support. Only
completion of the exact accepted action changes `CurrentMedium` during
traversal.

Passive water now pauses a Solid trek. Call `CancelGuidance()` to abandon it
explicitly. Expect gravity and buoyancy on horizontal guided legs and
[return to the source](site/guides/Navigator.md#guide-a-swimmer-or-flyer) before
starting a displaced action. Update peers together and regenerate affected
replays. These guidance corrections require no new record fields.

Direct guide callers can pass a `NavigationAgentProfile2D`, `startMedium` and
`endMedium` to `RequestTopDownGuide`, `ScheduleTopDownGuide`,
`RequestSideViewGuide` or `ScheduleSideViewGuide`. Set `allowTransitions: true`
to permit authored handoffs and read `CurrentMedium` on the lease. Existing
single-medium overloads keep their original routing scope.

### Recreate or migrate planar Navigator saves

`Navigator2D` requires schema 8 and standalone `NavSteering2D` requires
schema 2. The optional `Trek` uses schema 5. Both readers reject older
records, including controller schema 7 and standalone steering schema 1,
before changing live state. This applies to JSON and Standard MemoryPack.

When converting a record with steering, initialize `BehaviorWeights` to
zero, `GroupFactor` to 10 and `AvoidFactor` to 3 to keep local steering off.
For a standalone session, restore the accepted pose and profile, resubmit
the trek and save a new checkpoint. Keep the host's velocity with its own
state. Prewarm the group before resuming local steering.

Keep a compatible older Trailblazer build available to open old saves. To
restart from an old save on the current version, export the host state with that
build, then recreate the body and `Navigator2D` with the original map binding,
identity, pose, and effective profile. If exact in-progress motor continuation
is required, implement and verify a host-owned conversion to the new record
format. Write a new save with the current build before sharing it. Keep separate
copies for hosts that still use the older format.

Keep using Chronicler with `Navigator2D`. Save inspectors and converters should
read motion under `Motor`, the committed route medium under `Medium`, and the
requested medium under `Trek.DestinationMedium`. For a converted single-medium
trek, set the destination medium to the recorded current medium. Restore fresh
support, water contact or flight permission before resuming guidance.

Both standalone and nested `NavMotor2D` records now require motor schema 18.
Recreate development snapshots that used motor schemas 1 through 17. Restore the
same `InstalledKinds` and matching Move, Jump, Fall, Platform, and optional
Slide, Fly, Water and Climb tuning. The side-view `Platform` child stores the
transfer policy, enablement, and inherited speed. Save inspectors should read
controlled descent under the side-view `Fall` child. The motor requires
`Center`, `Velocity` and `VerticalVelocity` even at rest.

For the previous settings-only jump arc, preserve gravity and the fall limit.
Opt into [tuned side-view jumps](site/guides/Navigator.md#tune-side-view-jumps)
with `LocomotionProfile2D.WithJump()`. These apply the impulse after gravity.
Send `JumpRequested` on each new press and use `WithJumpHeld()` for subsequent
held frames. Restore the captured simulation clock before resuming a hold.

Existing motor settings keep immediate movement. Opt into
[gradual movement](site/guides/Navigator.md#tune-planar-movement) with
`LocomotionProfile2D.WithMove()`. Existing calls to
`WithControlledDescent(terminalSpeed, deceleration)` keep full steering. Pass a
third argument from zero to one to limit manual speed while descending.
[Planar Navigator records](site/guides/Serialization.md#planar-navigator-records)

## Trailblazer v2.0.0

### Update the dependency set

Choose Standard or Lean for the full LSF dependency graph. Keep the Trailblazer
core and optional Gravitas adapter on the same release version.

| Dependency              | Standard                                                       | Lean                                                                                    |
| ----------------------- | -------------------------------------------------------------- | --------------------------------------------------------------------------------------- |
| Trailblazer             | `Trailblazer` and optional `Trailblazer.Gravitas` 2.0.0        | `Trailblazer.Lean` and optional `Trailblazer.Gravitas.Lean` 2.0.0                       |
| Chronicler              | `Chronicler.Core` and `Chronicler.Diagnostics` 2.0.0           | `Chronicler.Core.Lean`, `Chronicler.Diagnostics`, and `Chronicler.MemoryPackShim` 2.0.0 |
| FixedMathSharp          | `FixedMathSharp` and `FixedMathSharp.Chronicler` 9.1.1         | Matching Lean packages at 9.1.1                                                         |
| SwiftCollections        | `SwiftCollections` and `SwiftCollections.FixedMathSharp` 9.1.0 | Matching Lean packages at 9.1.0                                                         |
| GridForge               | `GridForge` 12.0.0                                             | `GridForge.Lean` 12.0.0                                                                 |
| Gravitas (adapter only) | `Gravitas` 3.0.0                                               | `Gravitas.Lean` 3.0.0                                                                   |

The published SwiftCollections.FixedMathSharp, GridForge, and Gravitas packages
require FixedMathSharp 9.1.1. Update direct references to that patch, including
the corresponding `FixedMathSharp.FluentAssertions` package in tests. Rebuild
Trailblazer hosts and adapters together for .NET Standard 2.1 or .NET 10. Hosts
that bundle DLLs should replace the entire output for their target and profile,
including the Standard MemoryPack runtime or Lean shim.

### Replace removed diagnostic guards

Chronicler 2.0.0 removes `ChronicleGuard.ThrowIfArrayIndexInvalid`. For an
existing element, use `ThrowIfElementIndexInvalid(index, count)`. For a copy
start, use `ThrowIfCopyOffsetInvalid(offset, length)`. A zero-length copy may
start at the end of the buffer. Check that the requested length fits after the
offset.

```csharp
ChronicleGuard.ThrowIfElementIndexInvalid(index, items.Length);

ChronicleGuard.ThrowIfCopyOffsetInvalid(offset, destination.Length);
if (count < 0 || count > destination.Length - offset)
    throw new ArgumentOutOfRangeException(nameof(count));
```

Rebuild every assembly that calls the removed guard to avoid
`MissingMethodException`. The guard change requires no saved-data conversion.
[Chronicler migration](https://github.com/mrdav30/Chronicler/blob/v2.0.0/docs/MIGRATION.md#migrating-to-v200)

### Upgrade directly persisted provider data

The dependency pin update adds no Trailblazer record fields. Apply the
Trailblazer v2 record migrations below and rerun save/load and replay checks
with the new dependency set. Upstream math, spatial queries, and collision fixes
can change replay outcomes. Seed `DeterministicRandom` before bounded draws if
your host calls it directly.
[FixedMathSharp migration](https://github.com/mrdav30/FixedMathSharp/blob/v9.1.1/docs/MIGRATION.md)

If your host writes SwiftCollections comparer-owning collections directly,
upgrade JSON and Standard MemoryPack readers and writers together. The new owner
format keeps comparer identity and rejects old state-only owner records.
Register codecs and reconstruction factories for custom comparers. For direct
BVH users, insertion now updates an existing key and returns `false`, returns
`true` for a new key, and rejects a null key before mutation.

For host-owned GridForge partitions, use the live voxel's
`TryAddPartition(partition)` to attach and reconstruct the partition during
restore. Read `WorldIndex` and `IsPartitioned` after attachment and remove via
`TryRemovePartition<T>()`. For direct Gravitas users, check the managed
`PhysicsLayer` layout and migration for old nullable or raw binary payloads.
[SwiftCollections migration](https://github.com/mrdav30/SwiftCollections/blob/v9.1.0/docs/MIGRATION.md)
·
[GridForge migration](https://github.com/mrdav30/GridForge/blob/v12.0.0/docs/MIGRATION.md)
·
[Gravitas migration](https://github.com/mrdav30/Gravitas/blob/v3.0.0/docs/MIGRATION.md)

### Match named GridForge registrations

For worlds with multiple grids of identical normalized geometry, give each
GridForge registration a stable name and use
`new NavigationMapBuilder(mapId, gridConfiguration).BindGridName(gridName)`.
Restore the named registrations before restoring maps, overlays, or guided
Navigators. Geometry-only map bindings require unique geometry in the world.
Keep the host's map IDs and registration names stable across the restored world
and any replay that refers to them.

### Zero spatial rotations

Use `FixedQuaternion.Identity` for an unchanged orientation. Omit the starting
rotation to select identity. `Navigator.Setup` and `Activate` reject an explicit
zero quaternion, and `ApplyRotationDelta` rejects a zero delta.
`TrekRequest.Rotation` is now a property. A default request uses identity and an
assignment of zero is rejected. Rebuild callers and replace ref access to the
old field with reading or assigning the property.

Spatial Navigator schema 14 rejects an explicit zero pose rotation. Use identity
for an unrotated pose. Read older saves with their original build before
transferring state. Replays that used zero poses can continue differently
because rotation deltas now compose with identity.

### Request-level arrival range

Remove the arrival-radius constructor argument from navigation profiles. Pass
`arrivalRadius` on each `PathQuery` or planar route, guide, or trek request that
allows a reachable approach inside a positive range. Omit the argument or pass
zero for exact arrival at the resolved endpoint.

Re-record spatial Navigator schema 9 and standalone query or trek records from
before this change. The current spatial Navigator uses schema 14, spatial
queries and path sessions use schema 2, and the
[planar Navigator](#recreate-or-migrate-planar-navigator-saves) uses schema 8
with trek schema 5. Spatial Navigator schemas 13 and earlier and retired
query or trek schemas reject before population.

### Shared diagnostics extraction

Shared logging and exception guards now come from the independent
`Chronicler.Diagnostics` package in both Standard and Lean builds. Replace
imports of `SwiftCollections.Diagnostics` for shared types with
`Chronicler.Diagnostics`. Rename `SwiftThrowHelper` to `ChronicleGuard` and
`SwiftThrowInterpolatedStringHandler` to `ThrowInterpolatedStringHandler`.
`SwiftCollections.Diagnostics.SwiftCollectionDiagnostics.Shared` stays in
SwiftCollections; library-specific logger facades and channel names stay intact.

Rebuild consumers and adapters together: moved types have new CLR identities,
including types exposed in logger signatures. There are no forwarding wrappers.
This extraction does not change recorded fields or record-hash identities.

## Migrating From Trailblazer v1.x To v2.x

Trailblazer v2 replaces the mutable, ambient v1 pathing model with one explicit,
context-owned navigation graph. The cutover is intentionally breaking:
Trailblazer does not ship compatibility adapters, forwarding overloads, or
fallback readers for retired request records.

Use this guide when upgrading from any v1.x package.

### v2 Upgrade Checklist

- Update package references to `Trailblazer` v2.x, or `Trailblazer.Lean` v2.x
  when the rest of the LSF dependency stack uses Lean packages.
- Follow the
  [Chronicler v1.0.0 migration guide](https://github.com/mrdav30/Chronicler/blob/v2.0.0/docs/MIGRATION.md#migrating-to-v100)
  for `Chronicler.Serialization` imports and typed payload-editor calls.
- Replace ambient pathing ownership with one `TrailblazerWorldContext` per
  active GridForge `GridWorld`.
- Replace mutable charts and world-position authoring with immutable
  `NavigationMap` values bound to normalized GridForge configurations.
- Publish maps, overlays, removals, and exact area-policy revisions through
  `context.Pathing`, then advance publication with `context.Simulate()`.
- Replace every legacy request family with one complete `PathQuery`.
- Replace old guide factories and pooled guide interfaces with disposable A* or
  Flow leases from `context.Guides`.
- Treat every transition as an explicit host-owned action and complete the exact
  `NavigationTransitionInstruction` supplied by its lease.
- Restore grids, maps, policies, and overlays before populating guided
  Navigators.
- Supply an explicit world-space surface normal whenever reporting ground
  contact. Platform orientation is no longer treated as collision geometry.
- Replace assignments to the writable `PathRecheckCooldownFrames` field with
  `ConfigurePathRechecks(...)`; the interval and optional phase observations are
  read-only.
- Re-record deterministic replays and serialized fixtures that depended on v1
  request, guide, map, or controller schemas.
- Run both `Release` and `ReleaseLean` validation after the source migration
  compiles.

## Required Host Changes

1. Create or attach one `TrailblazerWorldContext` for each active `GridWorld`.
2. Build one immutable `NavigationMap` per normalized GridForge configuration.
3. Publish maps and exact `NavigationAreaPolicy` revisions through
   `context.Pathing.Admit(...)`.
4. Represent runtime mining, media, connection, and explicit-action changes as
   addressed `NavigationOverlayTransaction` values.
5. Persist and replay those overlay operations before restoring guided
   Navigators.
6. Replace every old request with one immutable `PathQuery` carrying explicit
   agent geometry, start medium, target media, policy, algorithm, work budget,
   and transition permission.
7. Consume `NavigationGuideLease` or `NavigationFlowFieldLease` and explicitly
   complete every selected `NavigationTransitionInstruction`.

## Simulation Timing

Use `long` for absolute frame stamps: context `FrameCount`, operation
`EffectiveFrame`, receipt `PublishedFrame`, and committed-cell
`SimulationFrame`. Do not cast them back to int. Bounded counts, rates, and work
budgets remain int where appropriate.

Replace `TotalTime` with `Chronicler.Timing.ChronicleTimestamp ElapsedTime`.
`JumpLocomotion.JumpStartTime` uses the same wide timestamp contract. Subtract
timestamps first and convert only the resulting bounded duration through
`FixedChronicleTime` when Fixed64 arithmetic is needed. Integration still uses
Fixed64 `DeltaTime` and `InvDeltaTime`.

Replace `GetFrameFromTime` with `GetFrameCountForDuration`. The result is a long
count of complete steps at the current represented timestep, not a historical
frame index. Negative durations reject. Rate changes preserve elapsed history.

The v2.0.0 spatial Navigator and jump schema 1 require wide timing records.
Re-record pre-v2 saves and replay fixtures on the current schemas. Unversioned
or narrow jump records reject before live Navigator mutation. A context reset
starts a new lifetime. Discard previously prepared motion even when the numeric
frame matches.

Gravitas and Trailblazer still own independent clocks. Hosts configure matching
steps and advance each once; the adapter never advances a shared clock twice.

## Removed And Replaced

| Removed model                                                                                             | Current model                                                                                                   |
| --------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------- |
| `NavigationChart`, its cell/update/registration types, overlap priority, and diagnostic extensions        | immutable `NavigationMap`, complete `NavigationCell`, addressed overlays, and `GetNavigationGraphDiagnostics()` |
| World-position, scalar interval, and dense `[y,x,z]` authoring APIs                                       | stable map ID plus topology-local GridForge `VoxelIndex` under a normalized configuration binding               |
| Ambient `PathManager`, `PathingWorldState`, and thread-local state swapping                               | explicit `TrailblazerWorldContext.Pathing` ownership                                                            |
| `SolidChartPartition` and `VolumeChartPartition`                                                          | one medium-state graph keyed by address plus exact `TraversalMedium`                                            |
| `TrailblazerGridCompatibility` and external grid-bridge requests                                          | direct committed-change integration from the context-bound `GridWorld`                                          |
| `TrailblazerWorldContext.VoxelSize`                                                                       | per-grid GridForge metrics and explicit world-unit controller settings                                          |
| Scalar agent size, mutable foot adjustment, and request unit size                                         | required `KinematicBodyShape` inside `NavigationAgentProfile`                                                   |
| `MaxPathSearchRange`, heuristic choice, and straight/diagonal constants                                   | finite multi-counter `NavigationWorkBudget` and certified fixed-point geometry                                  |
| Old endpoint finder families and public endpoint-policy helpers                                           | `NavigationEndpoint`, `EndpointResolutionPolicy`, and bounded graph admission                                   |
| Mutable `AStarPathRequest`, `FlowFieldPathRequest`, `VolumePathRequest`, and `HybridPathRequest` families | one immutable `PathQuery`                                                                                       |
| Separate volume routing, generated transition registry, and runtime medium rules                          | `NavigationCell.Media`, explicit definitions/rules, and unified A*/Flow traversal                               |
| Old guide factories, pooled guide interfaces, and request cache keys                                      | context-owned `TrailblazerGuideService` and immutable dependency-stamped payload leases                         |
| Old serialized request/session fields                                                                     | required current schemas; incompatible records reject transactionally                                           |

## Map Identity And Overlays

A map ID is stable host identity, but one map also binds exactly one normalized
GridForge configuration. Addresses are `NavigationCellAddress` values containing
that map ID and a topology-local `VoxelIndex`; they are not world-space or
array-coordinate aliases.

The map bake is immutable baseline truth. Runtime changes use one atomic
`NavigationOverlayCommitOperation` containing addressed map deltas. Each cell
operation carries a complete semantic payload or an explicit suppress/revert
decision. Connections and explicit transition definitions have equivalent
upsert/suppress/revert operations.

When replacing a bake, `PreserveAndRevalidate` keeps the exact overlay and
dynamic-address set and rejects the replacement if the recomposed candidate is
invalid. `Clear` discards that runtime set atomically.

## Query And Guide Cutover

The host must now provide exact physical intent. `TraversalIntent.StartMedium`
is one of Solid, Gas, or Liquid; `TargetMedia` is a nonempty subset of the
profile's allowed media. Disabling transitions excludes every semantic action,
including same-medium Jump or Climb.

Guide payloads are immutable, while cursor and pending-action state belong to
one lease. A transition instruction cannot be reconstructed or completed through
another acquisition. Move to its source action position, perform the host action
once, retry transient completion without repeating the action, and reacquire if
publication returns `Stale`.

## Serialization Cutover

`PathQueryRecord` round-trips an exact standalone query. Navigator persistence
stores durable session intent and rebuilds start position/medium from the
restored controller shell. Neither record embeds maps, policies, overlays, graph
payloads, guide cursors, dependencies, pending actions, or committed-cell
metadata.

Restore GridForge grids first, then publish maps and policies, replay overlays
in deterministic order, and only then populate guided Navigators. Old field
names and schema versions are rejected; there is no fallback reader.

## Final Public Name Cleanup

The same major version corrects misleading motion names and removes misspellings
and redundant controller accessors:

| Removed name                                                                 | Current name or access                                                              |
| ---------------------------------------------------------------------------- | ----------------------------------------------------------------------------------- |
| `Navigator.IsGuideded`                                                       | `Navigator.IsGuided`                                                                |
| `Navigator.AddVelocityDelta(...)`                                            | `Navigator.AddLocomotionDisplacement(...)`                                          |
| protected `Navigator._velocityDelta`                                         | protected `Navigator._locomotionDisplacement`                                       |
| `NavMotor.TryTraversal(...)` output `velocityDelta`                          | `locomotionDisplacement`                                                            |
| `NavMotor.TryTraversal(...)` output `positionDelta`                          | `platformDisplacement`                                                              |
| `NavMotor.TryTraversal(...)` output `rotationDelta`                          | `platformRotationDelta`                                                             |
| `PlatformLocomotion.InteriaApplied`                                          | `PlatformLocomotion.InertiaApplied`                                                 |
| `WaterLocomotion.DefaultBouyancyFactor`                                      | `WaterLocomotion.DefaultBuoyancyFactor`                                             |
| public `TrailblazerWorldContext.Navigation` / `TrailblazerNavigationService` | no host-facing service; bind and drive `Navigator` directly                         |
| component `Context` getters                                                  | context binding remains constructor/Navigator owned                                 |
| public NavMotor module aliases                                               | `Handler.Move`, `Handler.Jump`, `Handler.Water`, `Handler.Fly`, and `Handler.Climb` |
| `LocomotionProfile.CreateBuilder(...)`                                       | `new LocomotionProfileBuilder(...)`                                                 |
| `GroundCondition.GroundNormal` derived from `Platform.Transform.Up`          | explicit serialized `GroundCondition.SurfaceNormal`                                 |

Update method calls, overrides, protected-field references, and named arguments
to the corrected motion names. These are naming-only changes: locomotion and
platform outputs remain displacements in world units, with the fixed timestep
already applied. Do not multiply them by time again. `TryTraversal(...)` keeps
its name and its existing finalization/abort lifecycle; no forwarding aliases
are provided.

`Navigator.SetGroundContact(...)` now requires `surfaceNormal`. Supply
`Vector3d.Up` for flat ground, the exact host-provided world-space contact
normal for slopes, or `Vector3d.Zero` when no normal was sampled. Keep
`PlatformSnapshot.Transform` as the carrier transform; do not rotate it merely
to encode collision geometry.

### Steering range validation

`NavSteering.GroupFactor` and `AvoidFactor` are now guarded properties instead
of public fields. Ordinary reads, assignments, compound assignments, and object
initializers keep their syntax. Field-specific `ref`/`out` access and reflection
must be updated; existing compiled consumers must be rebuilt.

Both factors must be non-negative. Negative assignments throw
`ArgumentOutOfRangeException` without changing the previous value. Zero remains
valid and disables the corresponding local steering forces. Defaults remain 10
for grouping and 3 for avoidance. `ComputeCombinedSteering(...)` also rejects a
negative body radius, even when speed is nonpositive; zero radius remains valid.
No clamping or signed-radius compatibility path is provided.

Serialized field names and defaults are unchanged, so this correction does not
require a schema change. Negative saved factors reject rather than entering live
steering, and failed Navigator population remains transactional.

### Periodic line-of-sight rechecks

The v2 source workstream intentionally replaces the writable cooldown field with
one atomic configuration method. There is no setter or forwarding alias. These
host fragments assume an initialized Navigator with a configured, non-null
steering controller.

Obsolete host fragment (does not compile against the current API):

```csharp
navigator.Steering!.PathRecheckCooldownFrames = 16;
```

Current host fragment preserving the old unphased countdown:

```csharp
navigator.Steering!.ConfigurePathRechecks(16);
```

Optional host fragment enabling stable fixed-frame alignment:

```csharp
navigator.Steering!.ConfigurePathRechecks(16, phase: stableHostOrdinal % 16);
```

Use a stable, nonnegative host ordinal. See the evergreen
[periodic line-of-sight timing guide](site/guides/NavSteering.md#periodic-line-of-sight-rechecks)
for disabled countdown behavior, phase boundaries, lifecycle resets, and burst
caveats.

The spatial Navigator writes [schema 14](#zero-spatial-rotations), which retains
the explicit support normal, controlled descent, periodic direct line-of-sight
interval and phase, and durable acquisition mode. It also preserves active and
buffered turning, including target rotation and completion, pending target,
interpolation factor, and the collision auto-turn signal.

Population no longer resets turning to idle. Restore the authoritative rotation
and resume with the same deterministic timestep. Context bindings, body-radius
thresholds, and host `CanTurnOnCollision` callbacks still belong to the
initialized shell, not the record; guide leases, pending navigation actions, and
acquisition requests remain transient. See
[serialization](site/guides/Serialization.md).

Immediate acquisition remains the default. Opt in per Navigator using
`navigator.Steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled)`.
Keep calling motor/host motion and commit while `IsAwaitingGuidance`; waiting
means zero new guided heading, not a frozen physical body. Moved-origin A*
adoption rejoins the exact ordinary start anchor and reproves that connector
every heading under the same scheduler allowance. Changing mode does not bypass
an adopted connector. Active A* byte limits include connector proofs;
`TotalCost` remains the original route cost. Requests, proofs, validation turns
and queue position are not saved. See
[steering acquisition](site/guides/NavSteering.md#scheduled-acquisition-and-moving-origins).

## Current v2 Guides

- [Getting started](site/guides/GettingStarted.md)
- [Navigation maps](site/guides/NavigationMaps.md)
- [Map authoring](site/guides/MapAuthoring.md)
- [Map publication](site/guides/MapPublication.md)
- [Pathing](site/guides/Pathing.md)
- [Path guides](site/guides/PathGuides.md)
- [NavSteering](site/guides/NavSteering.md)
- [Serialization](site/guides/Serialization.md)
- [Troubleshooting](site/guides/Troubleshooting.md)
