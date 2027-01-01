//=======================================================================
// NavigationPlanarGuidePayload.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids;
using Trailblazer.Navigation;

namespace Trailblazer.Pathing;

/// <summary>Retains a selected planar route without pinning its graph generation.</summary>
internal class NavigationPlanarGuidePayload : NavigationAStarPayload
{
    // Graph version, world spawn token and aligned world version.
    private const long SnapshotBytes = 24;
    private readonly long _graphVersion;
    private readonly long _spawn;
    private readonly uint _worldVersion;

    internal NavigationPlanarGuidePayload(NavigationAStarGuidePoint[] points, Fixed64 cost,
        NavigationAreaPolicyKey policy, long graphVersion, (long Spawn, uint Version, ulong Sequence) epoch,
        NavigationTransitionInstruction[]? transitions = null)
        : base(default, points, transitions ?? Array.Empty<NavigationTransitionInstruction>(), cost,
            new GraphDependencyStamp(policy, Array.Empty<GraphComponentDependency>(), Array.Empty<GraphPageDependency>()),
            epoch.Sequence, NavigationSurfaceAStarStatus.Success)
    {
        _graphVersion = graphVersion;
        _spawn = epoch.Spawn;
        _worldVersion = epoch.Version;
    }

    internal override long RetainedBytes => MeasureBytes(GuidePoints.Length, TransitionInstructions.Length);

    // Only the strict interior of one ordinary Solid sweep inherits its proof.
    // Bends, seams and action anchors still require the usual exact acceptance.
    internal bool CanResumeFirstLeg(string mapId, Vector2d accepted)
    {
        if (GuidePoints.Length < 2)
            return false;
        ref readonly var from = ref GuidePoints[0];
        ref readonly var to = ref GuidePoints[1];
        if (from.TransitionOrdinal != NavigationAStarGuidePoint.OrdinaryOrdinal
            || to.TransitionOrdinal != NavigationAStarGuidePoint.OrdinaryOrdinal
            || from.Medium != TraversalMedium.Solid || to.Medium != TraversalMedium.Solid
            || from.Address.MapId != mapId || to.Address.MapId != mapId)
            return false;
        var start = from.Position.ToVector2d();
        var end = to.Position.ToVector2d();
        return accepted != start && accepted != end && PlanarMotion.IsOnSegment(start, end, accepted);
    }

    internal static long MeasureBytes(int points, int transitions = 0, bool regional = false) =>
        GetMaximumRetainedBytes(points, transitions, 0, 0) + SnapshotBytes
        + (regional ? NavigationPlanarRegionGuidePayload.GoalCenterBytes : 0);

    internal bool IsCurrent(GridWorld world, NavigationWorldGraphStore store) =>
        (_spawn, _worldVersion, WorldChangeSequence.GetValueOrDefault()).Equals(
            (world.SpawnToken, world.Version, world.ChangeSequence))
        && _graphVersion == store.Current.GraphVersion;
}
