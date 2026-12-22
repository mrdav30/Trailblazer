//=======================================================================
// Navigator.ProfileReplacement.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Coordinates validation and application of a navigator profile replacement.</content>
public abstract partial class Navigator
{
    /// <summary>
    /// Attempts to replace the active navigation profile and every dependent
    /// controller value as one synchronous transaction.
    /// </summary>
    /// <remarks>
    /// Call only between fixed frames, after committed motion and before the
    /// next <see cref="Simulate()"/>. The current foot point, physical medium,
    /// stable identity, destination, controller instances, and unrelated
    /// locomotion state are preserved. Expected rejection does not throw,
    /// queue work, or partially mutate the Navigator. State is coherent before
    /// post-commit callbacks run. A host callback exception therefore propagates
    /// after commitment and must not be interpreted as a rejected replacement.
    /// </remarks>
    /// <param name="replacement">The complete immutable replacement profile.</param>
    /// <returns>The exact replacement outcome.</returns>
    public NavigationProfileReplacementStatus TryReplaceNavigationProfile(
        NavigationAgentProfile replacement) => TryReplaceNavigationProfile(replacement, null);

    /// <summary>Runs the normal replacement transaction with an invocation-specific physical commit.</summary>
    /// <param name="replacement">The complete replacement profile.</param>
    /// <param name="commit">The physical commit, or null to use the host override.</param>
    /// <returns>The navigation preflight or physical transaction outcome.</returns>
    protected NavigationProfileReplacementStatus TryReplaceNavigationProfile(NavigationAgentProfile replacement,
        NavigationProfileReplacementCommit<NavigationAgentProfile, Vector3d>? commit)
    {
        if (!IsActive
            || Motor?.IsDispatching == true || _motionPhase != MotionPhase.Idle || HasPreparedFrame
            || _positionDelta != Vector3d.Zero
            || _locomotionDisplacement != Vector3d.Zero
            || _rotationDelta != FixedQuaternion.Identity)
        {
            return NavigationProfileReplacementStatus.UnsafeLifecycle;
        }

        if (!replacement.IsValid)
            return NavigationProfileReplacementStatus.InvalidProfile;

        if (replacement == _navigationProfile)
            return NavigationProfileReplacementStatus.Unchanged;

        if (PendingTransition.HasValue)
            return NavigationProfileReplacementStatus.ActionInProgress;

        if (!TryGetProfileReplacementPositions(
                replacement.Shape.RootToFootOffsetY,
                out Vector3d footPosition,
                out Vector3d replacementPosition,
                out Vector3d replacementLastPosition))
        {
            return NavigationProfileReplacementStatus.FootAnchorUnrepresentable;
        }

        TraversalMedium currentMedium = _frameCondition.Medium;
        TraversalMedia currentMediumFlag = NavigationCell.ToMedia(currentMedium);
        if (currentMediumFlag == TraversalMedia.None
            || (replacement.AllowedMedia & currentMediumFlag) == 0)
        {
            return NavigationProfileReplacementStatus.CurrentMediumNotAllowed;
        }

        PathQuery? replacementQuery = null;
        if (Steering != null && !Steering.TryPrepareProfileReplacement(
                replacement,
                footPosition,
                currentMedium,
                _lastCommittedCell?.Address.MapId,
                out replacementQuery))
        {
            return NavigationProfileReplacementStatus.GuidanceIncompatible;
        }

        if (!HasNavigationClearance(
                replacement,
                footPosition,
                currentMedium,
                replacementQuery))
        {
            return NavigationProfileReplacementStatus.NavigationClearanceRejected;
        }

        if (!NavigatorOccupancyTracker.CanProjectRoot(
                RequireContext().World,
                this,
                OccupancySample(replacementPosition, replacement, currentMedium)))
        {
            return NavigationProfileReplacementStatus.NavigationClearanceRejected;
        }

        return CommitProfileReplacement(replacement, replacementPosition, replacementLastPosition, replacementQuery, commit);
    }

    private NavigationProfileReplacementStatus CommitProfileReplacement(
        NavigationAgentProfile replacement,
        Vector3d position,
        Vector3d lastPosition,
        PathQuery? query,
        NavigationProfileReplacementCommit<NavigationAgentProfile, Vector3d>? commit)
    {
        var publication = new NavigationProfilePublication();
        Exception? navigationFailure = null;
        _motionPhase = MotionPhase.Committing;
        try
        {
            Exception? physicalFailure;
            NavigationProfileReplacementStatus status;
            if (commit != null)
                status = commit(replacement, position, Publish, out physicalFailure);
            else
                status = TryCommitPhysicalProfileReplacement(replacement, position, Publish, out physicalFailure)
                    ? NavigationProfileReplacementStatus.Applied : NavigationProfileReplacementStatus.PhysicalFitRejected;
            return publication.Complete(status, navigationFailure, physicalFailure);
        }
        finally
        {
            publication.Close();
            _motionPhase = MotionPhase.Idle;
        }

        void Publish()
        {
            publication.Publish();
            CommitNavigationProfileReplacement(replacement, position, lastPosition, query, out navigationFailure);
            // Both envelopes are visible. A subsequent physical notification
            // may start another replacement, but cannot reuse this publisher.
            _motionPhase = MotionPhase.Idle;
        }
    }

    /// <summary>
    /// Attempts to commit the host-owned physical envelope for a validated
    /// profile replacement.
    /// </summary>
    /// <remarks>
    /// An override must synchronously return <see langword="true"/> only after
    /// the complete physical shape and root are committed and
    /// <paramref name="publishNavigationState"/> has run exactly once. Invoke
    /// that publisher after the physical state is committed, but before any
    /// physical post-commit host notifications. A rejection must return
    /// <see langword="false"/>, leave host state unchanged, and not invoke the
    /// publisher. The engine-agnostic base has no physical body and therefore
    /// publishes and accepts the replacement. Return post-commit notification
    /// failures separately so all notifications can finish before the caller
    /// rethrows them.
    /// </remarks>
    /// <param name="replacement">The validated replacement profile.</param>
    /// <param name="replacementRootPosition">The root that preserves the current foot point.</param>
    /// <param name="publishNavigationState">
    /// Publishes the already validated Navigator state once physical state is
    /// committed and before physical host notifications run.
    /// </param>
    /// <param name="notificationException">
    /// A host notification failure raised after the physical commit, or
    /// <see langword="null"/>.
    /// </param>
    /// <returns>Whether the host committed the complete physical replacement.</returns>
    protected virtual bool TryCommitPhysicalProfileReplacement(
        NavigationAgentProfile replacement,
        Vector3d replacementRootPosition,
        Action publishNavigationState,
        out Exception? notificationException)
    {
        notificationException = null;
        publishNavigationState();
        return true;
    }

    private void CommitNavigationProfileReplacement(
        NavigationAgentProfile replacement,
        Vector3d replacementPosition,
        Vector3d replacementLastPosition,
        PathQuery? replacementQuery,
        out Exception? navigationFailure)
    {
        NavigationAgentProfile previous = _navigationProfile;
        _navigationProfile = replacement;
        _position = replacementPosition;
        _lastPosition = replacementLastPosition;
        Turning?.UpdateRadius(replacement.Shape.Radius);
        var notifications = Motor?.ApplyNavigationCapabilityLoss(
            previous.Capabilities,
            replacement.Capabilities,
            ref _frameRequest);
        Steering?.CommitProfileReplacement(
            replacementQuery,
            replacementPosition,
            replacement.Shape.Radius);
        // Let the physical host finish its notifications even when a cell
        // or locomotion observer fails after the accepted profile is live.
        navigationFailure = null;
        try
        {
            try { PublishCommittedCell(_frameCondition.Medium); }
            finally { Motor?.Dispatch(notifications.GetValueOrDefault()); }
        }
        catch (Exception failure)
        {
            navigationFailure = failure;
        }
    }

    private bool TryGetProfileReplacementPositions(
        Fixed64 replacementRootToFootOffset,
        out Vector3d footPosition,
        out Vector3d replacementPosition,
        out Vector3d replacementLastPosition)
    {
        bool representable = Fixed64.TrySubtract(
                _position.Y,
                BodyShape.RootToFootOffsetY,
                out Fixed64 footY)
            & Fixed64.TrySubtract(
                _lastPosition.Y,
                BodyShape.RootToFootOffsetY,
                out Fixed64 lastFootY);
        if (!representable
            || !Fixed64.TryAdd(
                footY,
                replacementRootToFootOffset,
                out Fixed64 replacementY)
            || !Fixed64.TryAdd(
                lastFootY,
                replacementRootToFootOffset,
                out Fixed64 replacementLastY))
        {
            footPosition = default;
            replacementPosition = default;
            replacementLastPosition = default;
            return false;
        }

        footPosition = new Vector3d(_position.X, footY, _position.Z);
        replacementPosition = new Vector3d(_position.X, replacementY, _position.Z);
        replacementLastPosition = new Vector3d(
            _lastPosition.X,
            replacementLastY,
            _lastPosition.Z);
        return true;
    }

    private bool HasNavigationClearance(
        NavigationAgentProfile replacement,
        Vector3d footPosition,
        TraversalMedium currentMedium,
        PathQuery? replacementQuery)
    {
        TrailblazerWorldContext context = RequireContext();
        if (!NavigatorOccupancyTracker.TryResolveVoxel(
                context.World,
                currentMedium == TraversalMedium.Solid ? NavigatorOccupancyTracker.AboveFloor(footPosition) : footPosition,
                out VoxelGrid? grid,
                out Voxel? voxel, out bool outside))
        {
            return outside && !replacementQuery.HasValue;
        }

        string? requestedMap = replacementQuery?.Start.MapId;
        NavigationWorldGraph graph = context.Pathing.NavigationGraphStore.Current;
        if (!TrailblazerPathingService.TryGetBoundMap(graph, grid!, out NavigationMapInstance? instance))
        {
            if (NavigationVolumeAnchorEvaluator.MayOverlapSurfaceBody(context.World, replacement, footPosition, footPosition))
                return !replacementQuery.HasValue;
            return requestedMap == null;
        }
        if (!instance!.GridIdentity.Matches(voxel!.WorldIndex.WorldSpawnToken, grid!.GridIndex, grid.SpawnToken))
            return false;
        string mapId = instance.MapId;
        if (requestedMap != null && requestedMap != mapId)
            return false;

        if (!TryGetNavigationCellAtFoot(
                graph,
                grid!,
                voxel!,
                mapId,
                footPosition,
                currentMedium,
                out NavigationGraphCellState state))
        {
            return !replacementQuery.HasValue;
        }

        if (!state.IsPresent || state.IsBlocked)
        {
            return false;
        }

        NavigationCell cell = state.Cell;
        TraversalMedia currentMediumFlag = NavigationCell.ToMedia(currentMedium);
        if ((cell.Media & currentMediumFlag) == 0
            || (replacement.Capabilities & cell.RequiredCapabilities)
                != cell.RequiredCapabilities
            || replacement.Shape.Radius > cell.RadiusClearance
            || replacement.Shape.Height > cell.HeightClearance)
        {
            return false;
        }

        NavigationAreaPolicy? policy = null;
        if (replacementQuery.HasValue && (!graph.AreaCatalog.TryGet(replacementQuery.Value.AreaPolicy, out policy) || !policy!.GetRequiredRule(cell.Area).IsAllowed))
            return false;

        if (NavigationVolumeAnchorEvaluator.MayOverlapSurfaceBody(context.World, replacement, footPosition, footPosition))
            return context.Pathing.HasComposedPlacement(graph, new NavigationCellAddress(mapId, state.Index),
                footPosition, currentMedium, replacement, policy, replacementQuery?.Budget);
        return true;
    }

    private static bool TryGetNavigationCellAtFoot(
        NavigationWorldGraph graph,
        VoxelGrid grid,
        Voxel voxel,
        string mapId,
        Vector3d footPosition,
        TraversalMedium currentMedium,
        out NavigationGraphCellState state)
    {
        grid.Configuration.TryNormalize(out NormalizedGridConfiguration binding);
        VoxelIndex baseIndex = voxel.Index;
        if (TryGetNavigationCellAtExactFloor(
                graph,
                binding,
                mapId,
                baseIndex,
                footPosition.Y,
                out state))
        {
            return true;
        }

        var aboveIndex = new VoxelIndex(
            baseIndex.x,
            baseIndex.y + 1,
            baseIndex.z);
        if (TryGetNavigationCellAtExactFloor(
                graph,
                binding,
                mapId,
                aboveIndex,
                footPosition.Y,
                out state))
        {
            return true;
        }

        if (currentMedium != TraversalMedium.Solid)
        {
            return NavigationGraphRuntime.TryGetCellState(graph,
                mapId,
                baseIndex,
                out state);
        }

        state = default;
        return false;
    }

    private static bool TryGetNavigationCellAtExactFloor(
        NavigationWorldGraph graph,
        NormalizedGridConfiguration binding,
        string mapId,
        VoxelIndex index,
        Fixed64 footY,
        out NavigationGraphCellState state)
    {
        if (binding.TryGetCellPrism(index, out GridCellPrism prism)
            && prism.VerticalMin == footY)
        {
            return NavigationGraphRuntime.TryGetCellState(graph,
                mapId,
                index,
                out state);
        }

        state = default;
        return false;
    }
}
