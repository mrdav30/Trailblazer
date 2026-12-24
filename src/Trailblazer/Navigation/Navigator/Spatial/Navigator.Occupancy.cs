//=======================================================================
// Navigator.Occupancy.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Grids.Topology;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Registers the accepted pose with GridForge and publishes committed cell changes.</content>
public abstract partial class Navigator
{
    // A grounded root placed exactly at the feet belongs to the body side of the floor.
    // A generic closed-point pick can legitimately select the cell immediately below it.
    internal Vector3d OccupancySample(Vector3d position, NavigationAgentProfile profile) =>
        OccupancySample(position, profile, _frameCondition.Medium);

    private static Vector3d OccupancySample(Vector3d position, NavigationAgentProfile profile, TraversalMedium medium) =>
        profile.Shape.RootToFootOffsetY == Fixed64.Zero && medium == TraversalMedium.Solid
            ? NavigatorOccupancyTracker.AboveFloor(position) : position;

    private void PublishCommittedCell(TraversalMedium medium, bool restoring = false)
    {
        try
        {
            CheckVoxelOccupancy(init: restoring);
        }
        finally
        {
            // A failed registration cannot veto an accepted cell. Re-pick after
            // virtual and GridForge callbacks, which may replace the grid or reset
            // the actor. A restored shell can have a pose without a motor.
            if (_isSet)
                RebuildCommittedCellState(medium, emitChange: !restoring);
        }
    }

    /// <summary>Updates the exact GridForge ticket for the accepted pose, including stationary retries.</summary>
    /// <remarks>
    /// A failed registration retires the exited ticket and warns. It does not undo accepted motion
    /// or suppress committed-cell reporting. Queue host changes until the next command boundary.
    /// Call the base implementation to keep this controller discoverable by spatial steering.
    /// </remarks>
    /// <param name="init">True during initialization or record restoration.</param>
    protected virtual void CheckVoxelOccupancy(bool init = false)
    {
        NavigatorOccupancyTracker.Update(
            RequireContext().World,
            this,
            Position);
    }

    private void RebuildCommittedCellState(TraversalMedium medium, bool emitChange)
    {
        NavigationCommittedCellResolveStatus status = TryResolveCommittedCellState(
            medium, out NavigationCommittedCellState resolved);
        if (status == NavigationCommittedCellResolveStatus.Unavailable)
            return;

        NavigationCommittedCellState? previous = _lastCommittedCell;
        NavigationCommittedCellState? current = status == NavigationCommittedCellResolveStatus.Resolved
            ? resolved
            : null;
        _lastCommittedCell = current;
        _steering?.ConsumePendingCommittedAreaPolicy();

        if (emitChange && CommittedCellChanged != null && !NavigationCommittedCellState.RepresentsSameCellEntry(previous, current))
        {
            var phase = _motionPhase;
            SetMotionPhase(MotionPhase.Committing);
            var motor = Motor;
            if (motor != null)
                motor.NotifyingCell = true;
            try { CommittedCellChanged(current); }
            finally
            {
                if (motor != null)
                    motor.NotifyingCell = false;
                SetMotionPhase(phase);
            }
        }
    }

    private NavigationCommittedCellResolveStatus TryResolveCommittedCellState(
        TraversalMedium medium,
        out NavigationCommittedCellState state)
    {
        TrailblazerWorldContext context = RequireContext();
        var pick = context.World.PickPhysicalCell(OccupancySample(Position, NavigationProfile, medium),
            out var grid, out var voxel);
        if (pick != GridPhysicalPickStatus.Present)
        {
            state = default;
            return pick == GridPhysicalPickStatus.UnsupportedGeometry
                ? NavigationCommittedCellResolveStatus.Unavailable
                : NavigationCommittedCellResolveStatus.NoCell;
        }

        NavigationCommittedCellResolveStatus status = context.Pathing.TryResolveCommittedCell(
            grid!,
            voxel!.WorldIndex,
            out NavigationCellAddress address,
            out NavigationAreaId area,
            out long graphVersion);
        if (status != NavigationCommittedCellResolveStatus.Resolved)
        {
            state = default;
            return status;
        }

        state = new NavigationCommittedCellState(
            address,
            area,
            medium,
            graphVersion,
            _steering?.AreaPolicyForCommit,
            context.FrameCount);
        return NavigationCommittedCellResolveStatus.Resolved;
    }
}
