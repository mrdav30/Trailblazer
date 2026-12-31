//=======================================================================
// GravitasNavigator2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler.Diagnostics;
using FixedMathSharp;
using FixedMathSharp.Geometry;
using Gravitas;
using Gravitas.Colliders;
using Gravitas.Queries;
using Gravitas.Support;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>Binds native planar navigation to a host-owned Gravitas kinematic body in the same GridWorld.</summary>
/// <remarks>
/// Advance both contexts, prepare all actors, run Gravitas late simulation once, then commit all actors
/// before Trailblazer late simulation. The host owns successful completion of the Gravitas barrier.
/// A failed commit consumes the prepared request. Restore the host checkpoint before retrying.
/// Physics uses X/Z while preserving the host transform's world Y.
/// </remarks>
public sealed class GravitasNavigator2D : Navigator2D
{
    private readonly TrailblazerWorldContext _navigation;
    private readonly PhysicsLayerMask _supportLayers;
    private readonly Fixed64 _supportProbeDistance;
    private readonly Func<LSCollider2D, (int StableId, long Lifetime)?>? _carrierIdentity;
    private readonly Func<NavigationPose2D, NavigationWaterContact2D?>? _waterContact;
    private ColliderLifetimeToken2D _carrierRegistration;
    private FixedQuaternion _submittedRotation;
    private GravitasMotionFrame _physicsFrame;
    private SupportQueryPolicy _supportQuery;

    /// <summary>Attaches to an active kinematic body with a centered circle or upright capsule.</summary>
    /// <param name="context">The navigation context sharing the body's GridWorld.</param>
    /// <param name="body">The registered body in a pure TwoD Gravitas context with an unparented, unit-planar-scale transform.</param>
    /// <param name="initialMapId">The published planar map matching the profile mode.</param>
    /// <param name="globalId">The host-stable navigator ID.</param>
    /// <param name="profile">The profile matching the native collider dimensions.</param>
    /// <param name="settings">Motor settings. Omit these for host propulsion.</param>
    /// <param name="medium">The initial navigation medium.</param>
    /// <param name="supportLayers">The physics layers to probe for side-view support. Null includes all layers.</param>
    /// <param name="supportProbeDistance">The positive side-view probe travel from the lower cap center.</param>
    /// <param name="carrierIdentity">
    /// Optional lookup of a supporting collider's positive host-stable ID and registration lifetime.
    /// Return null for inert support. Keep both worlds unchanged during lookup, including on refresh.
    /// A previously selected platform that no longer passes the support filters stops carrying the rider.
    /// </param>
    /// <param name="waterContact">Optional deterministic, read-only liquid lookup at the accepted pose on commit or refresh.
    /// Return null when unavailable or <see cref="NavigationWaterContact2D.Dry"/> for a confirmed exit.</param>
    /// <param name="modules">The installed controller modules. Without a motor, supply host movement before resolution.</param>
    public GravitasNavigator2D(TrailblazerWorldContext context, SolidBody2D body, string initialMapId,
        Guid? globalId, NavigationAgentProfile2D profile, NavigationMotorSettings2D settings = default,
        TraversalMedium medium = TraversalMedium.Solid, PhysicsLayerMask? supportLayers = null,
        Fixed64 supportProbeDistance = default, Func<LSCollider2D, (int StableId, long Lifetime)?>? carrierIdentity = null,
        Func<NavigationPose2D, NavigationWaterContact2D?>? waterContact = null,
        NavigatorModules modules = NavigatorModules.All)
        : this((modules & NavigatorModules.Motor) == 0 ? default : new LocomotionProfile2D(settings),
            context, body, initialMapId, globalId, profile, medium,
            supportLayers, supportProbeDistance, carrierIdentity, waterContact, modules)
    { }

    /// <summary>Attaches a planar locomotion profile to an active kinematic body with a centered circle or upright capsule.</summary>
    /// <remarks>
    /// The body shape must match the navigation profile. Side-view bodies need a positive support probe distance.
    /// The optional waterContact lookup samples the accepted pose once per commit or refresh. It must be deterministic
    /// and read-only. Return null for unavailable contact or <see cref="NavigationWaterContact2D.Dry"/> for an exit.
    /// </remarks>
    public GravitasNavigator2D(LocomotionProfile2D locomotionProfile, TrailblazerWorldContext context, SolidBody2D body,
        string initialMapId, Guid? globalId, NavigationAgentProfile2D profile, TraversalMedium medium = TraversalMedium.Solid,
        PhysicsLayerMask? supportLayers = null, Fixed64 supportProbeDistance = default,
        Func<LSCollider2D, (int StableId, long Lifetime)?>? carrierIdentity = null,
        Func<NavigationPose2D, NavigationWaterContact2D?>? waterContact = null,
        NavigatorModules modules = NavigatorModules.All)
        : base(locomotionProfile, context, initialMapId, globalId,
            ValidateBinding(context, body, profile, supportProbeDistance), profile, medium, modules)
    {
        Body = body;
        _navigation = context;
        _supportLayers = supportLayers ?? PhysicsLayerMask.All;
        _supportProbeDistance = supportProbeDistance;
        _carrierIdentity = carrierIdentity;
        _waterContact = waterContact;
    }

    /// <summary>Gets the host-owned kinematic body.</summary>
    public SolidBody2D Body { get; }

    /// <summary>Gets the execution status of the last bounded support probe, if one was issued.</summary>
    public PhysicsQueryExecutionStatus? LastSupportQueryExecutionStatus => _supportQuery.ExecutionStatus;

    /// <summary>Gets the work charged by the last bounded support probe, including incomplete attempts.</summary>
    public PhysicsQueryWork? LastSupportQueryWork => _supportQuery.Work;

    /// <summary>Opts into bounded side-view support probes with caller-owned scratch.</summary>
    /// <remarks>
    /// Call between motion operations. Scratch may be shared across sequential probes.
    /// With Slide enabled, one probe prefers walkable ground over nearer steep support.
    /// Incomplete queries make support unavailable even if they already visited a slope.
    /// </remarks>
    public void ConfigureSupportQueryBudget(PhysicsQueryBudget budget, PhysicsQueryScratch scratch)
    {
        EnsureIdle();
        _supportQuery.Configure(budget, scratch);
    }

    /// <summary>Restores synchronous support sampling and releases the scratch reference.</summary>
    public void ClearSupportQueryBudget()
    {
        EnsureIdle();
        _supportQuery = default;
    }

    /// <inheritdoc/>
    protected override void SubmitMotionTarget(in NavigationMotionRequest2D request)
    {
        var physics = Body.Context;
        ValidateBodyAtNavigationPose();
        _physicsFrame = new GravitasMotionFrame(_navigation, physics, physics.Collisions2D.Version);
        var transform = Body.Agent.Transform;
        var target = request.Target;
        var position = target.Center.ToVector3d(transform.WorldPosition.Y);
        var rotation = EncodeRotation(target.RotationRadians);
        ChronicleGuard.ThrowIfTrue(!transform.TrySetWorldPose(position, rotation),
            message: "The Gravitas host transform cannot represent the planar target.");
        _submittedRotation = transform.WorldRotation;
    }

    // Include the complete quaternion-to-atan2 round trip. A bound on a
    // single sine or cosine misses stalls inside the 0.0001 degree snap band.
    private static readonly Fixed64 SmallStep = FixedMath.DegToRad(Fixed64.FromFraction(1, 10000));

    private FixedQuaternion EncodeRotation(Fixed64 angle)
    {
        var rotation = FixedQuaternion.FromAxisAngle(Vector3d.Up, -angle);
        // A tiny intermediate step can decode back to the same angle indefinitely.
        // Correct the round-trip error once, without accumulating hidden replay
        // state or changing the goal, an authored action, or a stationary pose.
        if (angle != Pose.RotationRadians && PreparedTurnGoal is Fixed64 goal && angle != goal
            && FixedMath.Abs(Wrap(angle - Pose.RotationRadians)) <= SmallStep)
        {
            var error = Wrap(angle - DecodeRotation(rotation.Normalized));
            return FixedQuaternion.FromAxisAngle(Vector3d.Up, -Wrap(angle + error));
        }
        return rotation;
    }

    /// <inheritdoc/>
    protected override bool DetectMotionClipping => true;

    /// <inheritdoc/>
    protected override bool IsRepresentedRotationAccepted(Fixed64 acceptedRotation)
    {
        // SolidBody2D retains its scalar if the submitted orientation still
        // represents that scalar. Otherwise it decodes the submitted world yaw.
        // Use that same comparison for turn completion and collision detection.
        var prior = FixedQuaternion.FromAxisAngle(Vector3d.Up, -Pose.RotationRadians).Normalized;
        if ((_submittedRotation == prior) | (_submittedRotation == -prior))
            return acceptedRotation == Pose.RotationRadians;
        return acceptedRotation == DecodeRotation(_submittedRotation);
    }

    private static Fixed64 DecodeRotation(FixedQuaternion rotation)
    {
        var right = rotation.Rotate(Vector3d.Right);
        return Wrap(FixedMath.Atan2(right.Z, right.X));
    }

    private static Fixed64 Wrap(Fixed64 angle) => new NavigationPose2D(default, angle).RotationRadians;

    /// <inheritdoc/>
    protected override NavigationMotionResult2D ReadAcceptedMotion(NavigationMotionRequest2D? request)
    {
        var physics = Body.Context;
        ValidateBody(_navigation, Body, NavigationProfile);
        if (request.HasValue)
            _physicsFrame.Validate(_navigation, physics, physics.Collisions2D.Version);
        else
            ValidateNavigationPose();

        bool hasLookup = (_carrierIdentity != null) | (_waterContact != null);
        var epoch = hasLookup ? NavigatorFrame.Capture(_navigation) : default;
        var frame = request.HasValue ? _physicsFrame : new GravitasMotionFrame(physics, physics.Collisions2D.Version);
        var sample = SampleContact(out var carrierRegistration);
        // A host lookup can invalidate the physics step. Keep the previous carrier
        // available until all callbacks finish on the expected distribution.
        if (request.HasValue)
            frame.Validate(_navigation, physics, physics.Collisions2D.Version);
        else
            frame.ValidateLookup(physics, physics.Collisions2D.Version);
        if (hasLookup)
            ChronicleGuard.ThrowIfTrue(!epoch.IsCurrent(_navigation) | !Body.IsKinematic
                | (Body.Position != sample.Accepted.Center) | (Body.Rotation != sample.Accepted.RotationRadians),
                message: "A contact lookup changed the navigation step or resolved body.");
        _carrierRegistration = carrierRegistration;
        return sample;
    }

    private NavigationMotionResult2D SampleContact(out ColliderLifetimeToken2D carrierRegistration)
    {
        carrierRegistration = default;
        var accepted = new NavigationPose2D(Body.Position, Body.Rotation);
        NavigationWaterContact2D? water = null;
        if (_waterContact != null)
        {
            var source = new Physics2DSupportState(Body.Collider);
            water = _waterContact(accepted);
            ChronicleGuard.ThrowIfTrue(!source.IsCurrent, message: "Water lookup changed the resolved body.");
        }
        if (NavigationProfile.Mode == NavigationMode2D.TopDown)
            return new NavigationMotionResult2D(accepted, NavigationSupportStatus.NotApplicable, water: water);

        ChronicleGuard.ThrowIfTrue(!FixedSegment2d.TryGetCenteredAxisEndpoint(accepted.Center, Vector2d.Forward,
            NavigationProfile.AxisLength, positive: false, out Vector2d lowerCap),
            message: "The registered capsule must have a representable lower cap.");

        var status = QuerySupport(lowerCap, out var support);
        if (status == NavigationSupportStatus.NoSupport)
            return new NavigationMotionResult2D(accepted, NavigationSupportStatus.NoSupport, water: water);
        if ((status != NavigationSupportStatus.Found) | (support.SampledFrame != Body.Context.FrameCount)
            | !support.IsCurrentLifetime | !support.Hit.TryGetPoint(out Vector2d point))
            return new NavigationMotionResult2D(accepted, NavigationSupportStatus.Unavailable, water: water);

        if (LeavingSupport(accepted, support.Hit))
            return new NavigationMotionResult2D(accepted, NavigationSupportStatus.NoSupport, water: water);

        var collider = support.Hit.Collider;
        NavigationCarrier2D? carrier = null;
        if (_carrierIdentity != null && ResolveCarrier(collider) is { } identity)
        {
            var pose = ReadCarrierPose(collider);
            ChronicleGuard.ThrowIfTrue(!Vector2d.TryInverseTransformScaledPoint(pose.Center, point, Vector2d.One,
                pose.RotationRadians, out Vector2d localAnchor),
                message: "The support witness must fit in the registered carrier's rigid frame.");
            carrier = new NavigationCarrier2D(identity.StableId, identity.Lifetime, pose, localAnchor);
            carrierRegistration = support.Registration;
        }

        return new NavigationMotionResult2D(accepted, NavigationSupportStatus.Found,
            new NavigationSupport2D(point, support.Hit.Normal, support.Material.DynamicFriction, carrier), water);
    }

    // A host-propelled capsule can move out of contact while its downward probe
    // still reaches the floor. Keep a touching carrier and motion along a ramp.
    private bool LeavingSupport(in NavigationPose2D accepted, in Physics2DHit hit) =>
        (Modules & NavigatorModules.Motor) == 0 && hit.Distance > Fixed64.Zero
        && Vector2d.CompareProjection(accepted.Center, Pose.Center, hit.Normal) > 0;

    /// <inheritdoc/>
    protected override bool TryReadCarrierPose(int stableId, long lifetime, out NavigationPose2D pose)
    {
        if (_carrierRegistration.CurrentCollider is { } collider)
        {
            var physics = Body.Context;
            var frame = new GravitasMotionFrame(physics, physics.Collisions2D.Version);
            var identity = ResolveCarrier(collider, previous: true);
            frame.ValidateLookup(physics, physics.Collisions2D.Version);
            if (identity is { } found && ((found.StableId == stableId) & (found.Lifetime == lifetime)))
            {
                pose = ReadCarrierPose(collider);
                return true;
            }
        }
        pose = default;
        return false;
    }

    private (int StableId, long Lifetime)? ResolveCarrier(LSCollider2D collider, bool previous = false)
    {
        var state = new Physics2DSupportState(Body.Collider, collider);
        // A filter can legitimately change between frames. Drop old carry before
        // asking the host for an identity. A change during the lookup is an error.
        if (previous && (!state.IsCurrent | !_supportLayers.Includes(collider.Layer)))
            return null;
        var identity = _carrierIdentity!(collider);
        ChronicleGuard.ThrowIfTrue(!state.IsCurrent, message: "Carrier lookup changed the sampled support.");
        return identity;
    }

    /// <inheritdoc/>
    protected override void ClearHostSupport()
    {
        _carrierRegistration = default;
        _supportQuery.ResetDiagnostics();
    }

    private NavigationSupportStatus QuerySupport(Vector2d lowerCap, out Physics2DSupportHit support)
    {
        // Prefer walkable support at any distance. Slide also accepts upward-facing steep hits.
        var walkable = NavigationProfile.MinimumSupportNormalDot;
        bool slide = Motor?.Handler.Slide?.IsEnabled == true;
        var minimum = slide ? Fixed64.MinIncrement : walkable;
        var probe = new Physics2DSupportQuery(Body.Collider, lowerCap, NavigationProfile.Radius, Vector2d.Forward,
            _supportProbeDistance, minimum, walkable, _supportLayers);
        var query = Body.Context.Query2D;
        if (_supportQuery.Scratch is not { } scratch)
            return query.QuerySupport(probe, out support) switch
            {
                Physics2DSupportQueryStatus.Found => NavigationSupportStatus.Found,
                Physics2DSupportQueryStatus.NoSupport => NavigationSupportStatus.NoSupport,
                _ => NavigationSupportStatus.Unavailable
            };

        var status = query.QuerySupport(probe, _supportQuery.Budget, scratch, out var sampled, out var work);
        return _supportQuery.Complete(status, work, sampled, out support);
    }

    /// <inheritdoc/>
    protected override bool TryCommitPhysicalProfileReplacement(NavigationAgentProfile2D replacement,
        Vector2d replacementCenter, Action publishNavigationState, out Exception? notificationException)
    {
        ValidateBodyAtNavigationPose();
        return Body.TryReconfigureCollider(GetProfileReplacementGeometry(replacement), Vector2d.Zero, replacementCenter,
            out _, out notificationException, publishNavigationState) != ColliderReconfigurationStatus.Blocked;
    }

    /// <summary>Replaces the navigation profile using bounded native physical clearance.</summary>
    /// <remarks>
    /// Call between motion operations with caller-owned scratch. Work covers native detached preparation
    /// and clearance. Navigation preflight, publication, and notifications surround that query.
    /// A nested replacement on this Navigator returns <see cref="NavigationProfileReplacementStatus.UnsafeLifecycle"/>
    /// before clearance, even during contact exit notifications.
    /// An incomplete query preserves state. Notification failures propagate after commitment.
    /// </remarks>
    /// <param name="replacement">The complete immutable replacement profile.</param>
    /// <param name="budget">Native clearance work limits.</param>
    /// <param name="scratch">Scratch reusable across sequential queries.</param>
    /// <param name="clearanceStatus">The native result, or null when rejected before the query.</param>
    /// <param name="work">The native clearance work, including when notifications fail.</param>
    /// <returns>The complete navigation and physical replacement outcome.</returns>
    public NavigationProfileReplacementStatus TryReplaceNavigationProfile(NavigationAgentProfile2D replacement,
        in PhysicsQueryBudget budget, PhysicsQueryScratch scratch,
        out PhysicsQueryExecutionStatus? clearanceStatus, out PhysicsQueryWork work)
    {
        ChronicleGuard.ThrowIfNull(scratch, nameof(scratch));
        PhysicsQueryBudget limits = budget;
        PhysicsQueryExecutionStatus? observedStatus = null;
        PhysicsQueryWork observedWork = default;
        try
        {
            return TryReplaceNavigationProfile(replacement, Commit);
        }
        finally
        {
            clearanceStatus = observedStatus;
            work = observedWork;
        }

        NavigationProfileReplacementStatus Commit(NavigationAgentProfile2D profile, Vector2d position,
            Action publish, out Exception? failure)
        {
            ValidateBodyAtNavigationPose();
            observedStatus = Body.TryReconfigureCollider(GetProfileReplacementGeometry(profile), Vector2d.Zero,
                position, limits, scratch, out var result, out _, out failure, out observedWork, publish);
            return ProfileReplacementQueryResult.Resolve(observedStatus.Value, result);
        }
    }

    private static ColliderShapeDefinition2D GetProfileReplacementGeometry(NavigationAgentProfile2D replacement) =>
        replacement.Mode == NavigationMode2D.TopDown
            ? ColliderShapeDefinition2D.Circle(replacement.Radius)
            : ColliderShapeDefinition2D.Capsule(replacement.Radius, replacement.AxisLength + replacement.Radius * (Fixed64)2);

    private static NavigationPose2D ReadCarrierPose(LSCollider2D collider) => new(collider.Center, collider.Rotation);

    private void ValidateBodyAtNavigationPose()
    {
        ValidateBody(_navigation, Body, NavigationProfile);
        ValidateNavigationPose();
    }

    private void ValidateNavigationPose()
    {
        ChronicleGuard.ThrowIfTrue((Body.Position != Pose.Center) | (Body.Rotation != Pose.RotationRadians),
            message: "The accepted body pose must match the navigator.");
    }

    private static NavigationPose2D ValidateBinding(TrailblazerWorldContext context, SolidBody2D body,
        NavigationAgentProfile2D profile, Fixed64 supportProbeDistance)
    {
        ChronicleGuard.ThrowIfNull(context, nameof(context));
        ChronicleGuard.ThrowIfNull(body, nameof(body));
        ValidateBody(context, body, profile);
        ChronicleGuard.ThrowIfArgument((profile.Mode == NavigationMode2D.SideView) & (supportProbeDistance <= Fixed64.Zero),
            nameof(supportProbeDistance), "Side-view navigation requires a positive support probe distance.");
        return new NavigationPose2D(body.Position, body.Rotation);
    }

    private static void ValidateBody(TrailblazerWorldContext context, SolidBody2D body, NavigationAgentProfile2D profile)
    {
        var physics = body.Context;
        var collider = body.Collider;
        ChronicleGuard.ThrowIfArgument(!ReferenceEquals(context.World, physics.World) | physics.IsDisposed
            | (physics.Settings.RuntimeMode != PhysicsRuntimeMode.TwoD) | !physics.Physics2D.SimulatePhysics
            | !body.Active | !body.IsKinematic | (body.DynamicId < 0) | !physics.Query2D.IsSupportSource(collider)
            | !ReferenceEquals(collider.Body, body), nameof(body),
            "An active native 2D kinematic body in the navigation world is required.");

        bool shapeMatches = profile.Mode == NavigationMode2D.TopDown
            ? collider is LSCircleCollider2D circle && circle.ScaledRadius == profile.Radius
            : collider is LSCapsuleCollider2D capsule && ((capsule.ScaledRadius == profile.Radius)
                & (capsule.AxisLength == profile.AxisLength) & (body.Rotation == Fixed64.Zero));
        var transform = body.Agent.Transform;
        // A root transform keeps target and posture writes exact through Gravitas acceptance.
        ChronicleGuard.ThrowIfArgument(!shapeMatches | (collider.LocalOffset != Vector2d.Zero) | (transform.Parent != null)
            | (transform.LocalScaleXZ != Vector2d.One)
            | !collider.TryGetLocalScale(out var scale) | (scale != Vector2d.One), nameof(body),
            "The centered native collider must match the profile on an unparented unit-planar-scale transform.");
    }
}
