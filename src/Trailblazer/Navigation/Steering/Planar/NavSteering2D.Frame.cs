//=======================================================================
// NavSteering2D.Frame.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Resolves one approved route segment against the host’s actual movement.</content>
public sealed partial class NavSteering2D
{
    private long _frame;
    private object? _clock;
    private ulong _worldReset;
    private Vector2d _target;

    /// <summary>Gets the last committed displacement outcome, independently of the guide status.</summary>
    /// <remarks>An abort preserves this value. A standalone action compares against its instructed landing.</remarks>
    public NavigationStepOutcome LastStepOutcome { get; private set; }

    /// <summary>Whether an accepted result or abort is due for this step.</summary>
    public bool HasPreparedStep { get; private set; }

    internal bool SamplingStep { get; set; }

    internal void BeginGroundStep(TrailblazerWorldContext context)
    {
        EnsureIdle();
        ChronicleGuard.ThrowIfArgument(!ReferenceEquals(context, _context), nameof(context),
            "The steering session and motor must share a world.");
        ChronicleGuard.ThrowIfTrue((CurrentMedium != TraversalMedium.Solid) | _heldTransition.HasValue,
            message: "Use an ordinary Solid step outside of a pending transition.");
        BeginStep();
    }

    internal void SetGroundTarget(Vector2d target) => _target = target;

    /// <summary>Samples one leg and returns the absolute target reachable within maxDistance world units.</summary>
    /// <remarks>Call after Simulate. Zero travel can still expose an aiming direction or accept an
    /// occupied anchor. Supply current flight permission for Gas. For nonzero side-view platform
    /// travel, set carried and resolve that displacement yourself. Commit even when stationary.</remarks>
    public Vector2d Simulate(Fixed64 maxDistance, bool canFly = false, bool carried = false) =>
        Simulate(maxDistance, Vector2d.Zero, canFly, carried);

    /// <summary>Samples a guided leg with optional local steering on ordinary top-down Solid steps.</summary>
    /// <remarks>Supply world units per second. A stationary actor follows the original leg.
    /// Use the distance-only overload to omit local forces. Commit or abort either proposal once.</remarks>
    public Vector2d Simulate(Fixed64 maxDistance, Vector2d velocity, bool canFly = false, bool carried = false)
    {
        EnsureIdle();
        ChronicleGuard.ThrowIfArgumentOutOfRange(maxDistance < Fixed64.Zero, actualValue: null, nameof(maxDistance));
        BeginStep();
        SamplingStep = true;
        try
        {
            return SampleStep(maxDistance, canFly, carried, velocity);
        }
        catch
        {
            // A host body can fail while reading the resident scan. No target was issued.
            ClearStep();
            throw;
        }
        finally
        {
            SamplingStep = false;
        }
    }

    internal Vector2d SampleStep(Fixed64 maxDistance, bool canFly, bool carried, Vector2d velocity)
    {
        AdvanceAcquisition();
        _target = Pose.Center;
        if (_actor.Medium == TraversalMedium.Solid)
        {
            if (HasSolidLeg)
                _target = PrepareSolid(new DistanceLimit(maxDistance), carried, velocity);
        }
        else if (TrySampleVolume(AdmitsVolume(_actor.Medium, canFly), out var step, out var delta, out var length))
        {
            var target = Pose.Center + PlanarMotion.LimitStep(delta, length, maxDistance);
            if (TryProveVolume(step, delta, target))
                _target = target;
        }
        return _target;
    }

    private readonly struct DistanceLimit : IPlanarTravel
    {
        private readonly Fixed64 _limit;
        internal DistanceLimit(Fixed64 limit) => _limit = limit;
        public Fixed64 GetDistance(Vector2d delta, Fixed64 length, Vector2d original) => _limit;
    }

    /// <summary>Commits the accepted pose and support. A blocked step preserves the remaining route.</summary>
    public void LateSimulate(in NavigationMotionResult2D result)
    {
        EnsureStandalone();
        ChronicleGuard.ThrowIfTrue(!HasPreparedStep || !_context.MatchesMotionFrame(_frame, _clock, _worldReset),
            message: "Commit the prepared steering step in its original frame.");
        result.Validate(_binding.Mode);
        ResolveStep(_target, result.Accepted.Center, _frame, out _, out _, out var cell,
            out var map, out var outcome);
        SampleContact(result);
        // A standalone host has no LastCommittedCell. Keep the free-volume
        // source current even after crossing out of a sector that later retires.
        if (_actor.Medium != TraversalMedium.Solid && _binding.Mode == NavigationMode2D.SideView && cell.HasValue)
            _trek.Source = cell.Value.Address;
        AcceptStep(result.Accepted, cell, map, outcome, _wet);
    }

    /// <summary>Discards the proposal. The next fixed step samples again from the accepted pose.</summary>
    public void AbortStep()
    {
        EnsureStandalone();
        ClearStep();
    }

    private void BeginStep()
    {
        _context.CaptureClock(out var frame, out var lifetime);
        ChronicleGuard.ThrowIfTrue(frame == 0 || (frame == _frame && ReferenceEquals(_clock, lifetime)),
            message: "Prepare once after advancing the context frame.");
        _frame = frame;
        _clock = lifetime;
        _worldReset = _context.WorldResetCount;
        BeginProposal();
    }

    internal void BeginProposal()
    {
        HasPreparedStep = true;
        IsActionStep = false;
        _mayAdvance = false;
        _volumePrepared = false;
        _sideViewStagePrepared = false;
        _preparedDestinationMap = null;
        _preparedRegionalMap = null;
        _preparedVisibleAnchor = null;
    }

    internal void ClearStep()
    {
        HasPreparedStep = false;
        PreparedHeading = default;
    }

    /// <summary>Refreshes support or water at the accepted pose without advancing the route.</summary>
    public void RefreshSupport(in NavigationMotionResult2D result)
    {
        EnsureIdle();
        result.ValidateRefresh(_binding.Mode, Pose);
        SampleContact(result);
    }

    internal void SampleContact(in NavigationMotionResult2D result)
    {
        _waterFrame = _context.FrameCount;
        _wet = result.Condition.Water is { IsWet: true };
        SetSupport(result.Condition.HasWalkableSupport(NavigationProfile.MinimumSupportNormalDot), result.Condition.Support);
    }

    internal void SetSupport(bool grounded, NavigationSupport2D? support)
    {
        IsGrounded = grounded;
        _supportPoint = support.GetValueOrDefault().Point;
    }

    // Resolve map identity before publishing either peer. Only the controller registers occupancy.
    internal NavigationCommittedCellResolveStatus ResolveStep(Vector2d requested, Vector2d accepted, long frame,
        out VoxelGrid? grid, out Voxel? voxel, out NavigationCommittedCellState? cell, out string? map,
        out NavigationStepOutcome outcome)
    {
        outcome = MotionAcceptance.Classify(Pose.Center, requested, accepted);
        string? preparedMap = (outcome == NavigationStepOutcome.Accepted ? _preparedDestinationMap : null)
            ?? (outcome != NavigationStepOutcome.Deflected ? _preparedRegionalMap : null);
        string preferred = GetAcceptedActionMap(accepted) ?? preparedMap ?? CurrentMapId;
        return _context.Pathing.ResolvePlanarCommittedCell(_mapId, _binding, accepted, _actor.Medium,
            _guide.HasValue ? _trek.Policy : null, frame, out grid, out voxel, out cell, out map, CurrentMapId, preferred);
    }

    internal void AcceptStep(NavigationPose2D accepted, NavigationCommittedCellState? cell,
        string? map, NavigationStepOutcome outcome, bool canSwim)
    {
        var previous = Pose.Center;
        Pose = accepted;
        LastStepOutcome = outcome;
        CommitActionMotion(cell.HasValue && GetAcceptedActionMap(accepted.Center) != null);
        CommitGuidance(previous, cell?.Address.MapId, canSwim);
        _actor.AcceptedMapId = map ?? _actor.AcceptedMapId;
        ClearStep();
    }
}
