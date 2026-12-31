//=======================================================================
// TraversalEvaluator.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <summary>Evaluates nodes and native edges against one resolved immutable query profile.</summary>
internal readonly struct TraversalEvaluator
{
    private readonly NavigationWorldGraph _graph;
    private readonly NavigationAgentProfile _profile;
    private readonly NavigationAreaPolicy _areaPolicy;
    private readonly TraversalMedia _medium;
    private readonly TraversalMedium _exactMedium;

    internal TraversalEvaluator(
        NavigationWorldGraph graph,
        NavigationAgentProfile profile,
        NavigationAreaPolicy areaPolicy,
        TraversalMedium medium)
    {
        ChronicleGuard.ThrowIfNull(graph, nameof(graph));
        ChronicleGuard.ThrowIfNull(areaPolicy, nameof(areaPolicy));
        profile.Validate(nameof(profile));
        TraversalMedia resolvedMedium = NavigationCell.ToMedia(medium);
        ChronicleGuard.ThrowIfArgument(
            resolvedMedium == TraversalMedia.None,
            nameof(medium),
            "Traversal medium must resolve to one exact authored medium.");

        _graph = graph;
        _profile = profile;
        _areaPolicy = areaPolicy;
        _medium = resolvedMedium;
        _exactMedium = medium;
    }

    internal NavigationAgentProfile Profile => _profile;

    internal NavigationAreaPolicy AreaPolicy => _areaPolicy;

    internal NavigationWorldGraph Graph => _graph;

    internal bool TryGetPassableNodeState(
        NavigationNodeRef node,
        out NavigationNodeState state) =>
        TryGetPassableNode(node, out state, out _);

    internal TraversalEvaluationStatus EvaluateEdge(
        NavigationNodeRef source,
        in NavigationGraphEdge edge,
        out TraversalEdgeEvidence evidence)
    {
        return edge.Kind switch
        {
            NavigationGraphEdgeKind.Explicit => EvaluateExplicitEdge(
                source,
                edge,
                out evidence),
            NavigationGraphEdgeKind.Seam => EvaluateAutomaticSeam(
                source,
                edge,
                out evidence),
            _ => EvaluateNative(source, edge, out evidence)
        };
    }

    internal TraversalExplicitEdgeStatus BeginExplicitEdge(
        NavigationNodeRef source,
        in NavigationGraphEdge edge,
        out TraversalExplicitEdgeWork work)
    {
        work = default;
        NavigationExplicitConnectionRecord record = edge.ExplicitConnection;
        bool hasSourceAddress = _graph.TryGetNodeAddress(
            source,
            out NavigationCellAddress sourceAddress);
        bool hasTargetAddress = _graph.TryGetNodeAddress(
            edge.Target,
            out NavigationCellAddress targetAddress);
        bool hasSourcePrism = _graph.TryGetSeamPrism(
            sourceAddress,
            out GridCellPrism sourcePrism);
        System.Diagnostics.Debug.Assert(
            record != null
            && record.IsActive
            && edge.Kind == NavigationGraphEdgeKind.Explicit
            && hasSourceAddress
            && hasTargetAddress
            && record.NavigationPortals.Count == record.Definition.Witnesses.Count + 1
            && hasSourcePrism
            && sourceAddress.Equals(record.Source)
            && targetAddress.Equals(record.Destination));
        if (!TryGetPassableNode(source, out NavigationNodeState sourceState, out _)
            || !TryGetPassableNode(
                edge.Target,
                out NavigationNodeState targetState,
                out NavigationAreaRule targetRule))
        {
            return TraversalExplicitEdgeStatus.Impassable;
        }

        KinematicBodyShape shape = _profile.Shape;
        NavigationConnection connection = record.Definition;
        if (shape.Radius > connection.PortalRadiusClearance
            || shape.Height > connection.PortalHeightClearance)
        {
            return TraversalExplicitEdgeStatus.Impassable;
        }

        work = new TraversalExplicitEdgeWork
        {
            Record = record,
            Target = edge.Target,
            Portals = record.NavigationPortals.GetEnumerator(),
            PreviousAddress = sourceAddress,
            PreviousPrism = sourcePrism,
            SourceFootAnchor = sourceState.FootAnchor,
            TargetFootAnchor = targetState.FootAnchor,
            PreviousFootAnchor = sourceState.FootAnchor,
            TargetEnterCost = targetState.Cell.EnterCost,
            TargetAreaEnterCost = targetRule.AdditionalEnterCost
        };
        return TraversalExplicitEdgeStatus.Pending;
    }

    internal TraversalExplicitEdgeStatus AdvanceExplicitEdge(
        ref TraversalExplicitEdgeWork work,
        out TraversalEdgeEvidence evidence)
    {
        evidence = default;
        NavigationExplicitConnectionRecord record = work.Record;
        NavigationConnection connection = record.Definition;
        bool final = work.WitnessIndex >= connection.Witnesses.Count;
        NavigationCellAddress nextAddress = final
            ? record.Destination
            : connection.Witnesses[work.WitnessIndex];
        NavigationNodeRef dependencyNode;
        Vector3d nextFootAnchor;
        if (final)
        {
            dependencyNode = work.Target;
            evidence = new TraversalEdgeEvidence(dependencyNode);
            nextFootAnchor = work.TargetFootAnchor;
        }
        else
        {
            bool hasDependencyNode = _graph.TryGetNodeRef(nextAddress, out dependencyNode);
            System.Diagnostics.Debug.Assert(hasDependencyNode);
            evidence = new TraversalEdgeEvidence(dependencyNode);
            if (!TryGetPassableNode(
                    dependencyNode,
                    out NavigationNodeState nextState,
                    out _))
            {
                return TraversalExplicitEdgeStatus.Impassable;
            }
            nextFootAnchor = nextState.FootAnchor;
        }

        bool hasNextPrism = _graph.TryGetSeamPrism(nextAddress, out GridCellPrism nextPrism);
        bool hasPortal = work.Portals.MoveNext();
        System.Diagnostics.Debug.Assert(hasNextPrism && hasPortal);
        GridNavigationPortal portal = work.Portals.Current;
        KinematicBodyShape shape = _profile.Shape;
        System.Diagnostics.Debug.Assert(portal.IsValid);
        bool resolvedProfile = portal.TryResolveProfile(
            // Replay the corridor priced at publication, even for a point actor.
            connection.PortalRadiusClearance,
            shape.Height,
            out Vector3d sourcePortalAnchor,
            out Vector3d targetPortalAnchor);
        System.Diagnostics.Debug.Assert(resolvedProfile);
        System.Diagnostics.Debug.Assert(
            portal.FaceKind != VoxelContactFaceKind.Horizontal
            || (GridCellGeometry.TryGetNavigationPortalTraversalParameters(
                    work.PreviousPrism,
                    nextPrism,
                    portal,
                    sourcePortalAnchor,
                    targetPortalAnchor,
                    shape.Radius,
                    shape.Height,
                    out Fixed64 sourceParameter,
                    out Fixed64 targetParameter)
                && sourceParameter == Fixed64.Zero
                && targetParameter == Fixed64.One),
            "published explicit corridors retain the exact validated profile crossing");

        TraversalEvaluationStatus vertical = EvaluateVerticalDelta(
            work.PreviousFootAnchor,
            nextFootAnchor);
        if (vertical != TraversalEvaluationStatus.Passable)
            return TraversalExplicitEdgeStatus.Impassable;

        Fixed64 cost = Fixed64.Zero;
        if (final
            && !TryGetExplicitConnectionCost(
                work.SourceFootAnchor,
                connection.EntryAnchor,
                record.CorridorCost,
                connection.ExitAnchor,
                work.TargetFootAnchor,
                connection.AdditionalCost,
                work.TargetEnterCost,
                work.TargetAreaEnterCost,
                out cost))
        {
            return TraversalExplicitEdgeStatus.CostOverflow;
        }

        evidence = new TraversalEdgeEvidence(
            cost,
            portal,
            sourcePortalAnchor,
            targetPortalAnchor,
            work.PreviousAddress,
            nextAddress,
            work.PreviousFootAnchor,
            nextFootAnchor,
            work.PreviousPrism,
            nextPrism,
            dependencyNode);
        work.PreviousAddress = nextAddress;
        work.PreviousPrism = nextPrism;
        work.PreviousFootAnchor = nextFootAnchor;
        if (!final)
            work.WitnessIndex++;
        return final
            ? TraversalExplicitEdgeStatus.Passable
            : TraversalExplicitEdgeStatus.Pending;
    }

    internal TraversalEvaluationStatus EvaluateNativeCost(NavigationNodeRef source,
        in NavigationCellAddress origin, in NavigationGraphEdge edge, in NavigationCellAddress target,
        out Fixed64 cost)
    {
        NavigationMapInstance map = _graph.GetInstance(source.MapOrdinal);
        if (map.Map.GridBinding.Configuration.TopologyKind != GridTopologyKind.RectangularPrism)
        {
            // Hex face positions can round differently at different addresses.
            TraversalEvaluationStatus result = EvaluateNative(source, edge, out var evidence);
            cost = evidence.Cost;
            return result;
        }

        // Rectangular native neighbors share an axis-aligned vertical face. Its
        // clearance and the sum of the two straight half-steps survive translation.
        // Only those facts come from the template. Both cells and the toll are live.
        cost = default;
        ref readonly GridNavigationPortal portal = ref map.Map.GetNativePortalTemplate(edge.NativeDirectionOrdinal);
        if (!FitsPortal(portal)
            || !_graph.TryGetOpenSolidCell(map, source.CellSlot, origin, out var from)
            || !IsCellPassable(from, out _)
            || !_graph.TryGetOpenSolidCell(map, edge.Target.CellSlot, target, out var to)
            || !IsCellPassable(to, out var rule))
            return TraversalEvaluationStatus.Impassable;

        Vector3d delta = portal.SourceToTarget;
        Fixed64 distance = FixedMath.Abs(delta.X != Fixed64.Zero ? delta.X : delta.Z);
        return TryAddEntryCosts(distance, to.EnterCost, rule.AdditionalEnterCost, out cost)
            ? TraversalEvaluationStatus.Passable
            : TraversalEvaluationStatus.CostOverflow;
    }

    // Profiles and compiled faces are already valid here. Cost-only
    // traversal needs the capacities without materializing either foot.
    private bool FitsPortal(in GridNavigationPortal portal) =>
        _profile.Shape.Radius <= portal.MaximumHorizontalRadius
        && _profile.Shape.Height <= portal.MaximumBodyHeight;

    private TraversalEvaluationStatus EvaluateNative(
        NavigationNodeRef source,
        in NavigationGraphEdge edge,
        out TraversalEdgeEvidence evidence)
    {
        evidence = default;
        if (!TryGetPassableNode(
                source,
                out NavigationNodeState sourceState,
                out _,
                out GridCellPrism sourcePrism)
            || !TryGetPassableNode(
                edge.Target,
                out NavigationNodeState targetState,
                out NavigationAreaRule targetRule,
                out GridCellPrism targetPrism))
        {
            return TraversalEvaluationStatus.Impassable;
        }

        bool hasSourceAddress = _graph.TryGetNodeAddress(
            source,
            out NavigationCellAddress sourceAddress);
        bool hasTargetAddress = _graph.TryGetNodeAddress(
            edge.Target,
            out NavigationCellAddress targetAddress);
        System.Diagnostics.Debug.Assert(hasSourceAddress && hasTargetAddress);
        if (!TryResolveNativePortal(sourcePrism, targetPrism, _graph.GetNativePortal(edge), _profile.Shape,
                out GridNavigationPortal portal, out Vector3d sourcePortalFoot, out Vector3d targetPortalFoot))
        {
            return TraversalEvaluationStatus.Impassable;
        }

        if (!TryGetPortalTraversalCost(
                useCeilingDistance: true,
                sourceState.FootAnchor,
                sourcePortalFoot,
                targetPortalFoot,
                targetState.FootAnchor,
                targetState.Cell.EnterCost,
                targetRule.AdditionalEnterCost,
                out Fixed64 total))
        {
            return TraversalEvaluationStatus.CostOverflow;
        }

        evidence = new TraversalEdgeEvidence(
            total,
            portal,
            sourcePortalFoot,
            targetPortalFoot,
            sourceAddress,
            targetAddress,
            sourceState.FootAnchor,
            targetState.FootAnchor,
            sourcePrism,
            targetPrism,
            default);
        return TraversalEvaluationStatus.Passable;
    }

    internal static bool TryResolveNativePortal(
        in GridCellPrism source, in GridCellPrism target, in GridNavigationPortal template,
        KinematicBodyShape shape, out GridNavigationPortal portal,
        out Vector3d sourceFoot, out Vector3d targetFoot)
    {
        if (source.TopologyKind == GridTopologyKind.RectangularPrism
            && target.Center - source.Center == template.SourceToTarget)
        {
            // Matching rectangular spacing certifies an exact translated baked face.
            bool translated = template.TryTranslate(source.Center, out portal);
            System.Diagnostics.Debug.Assert(translated);
        }
        else if (!GridCellGeometry.TryCreateNavigationPortal(source, target, out portal))
        {
            sourceFoot = targetFoot = default;
            return false;
        }
        return portal.TryResolveProfile(shape.Radius, shape.Height, out sourceFoot, out targetFoot);
    }

    private TraversalEvaluationStatus EvaluateExplicitEdge(
        NavigationNodeRef source,
        in NavigationGraphEdge edge,
        out TraversalEdgeEvidence evidence)
    {
        evidence = default;
        Fixed64 cost = Fixed64.Zero;
        TraversalExplicitEdgeStatus status = BeginExplicitEdge(source, edge, out TraversalExplicitEdgeWork work);
        while (status == TraversalExplicitEdgeStatus.Pending)
        {
            status = AdvanceExplicitEdge(ref work, out TraversalEdgeEvidence step);
            cost = step.Cost;
        }
        TraversalEvaluationStatus result = status switch
        {
            TraversalExplicitEdgeStatus.Passable => TraversalEvaluationStatus.Passable,
            TraversalExplicitEdgeStatus.CostOverflow => TraversalEvaluationStatus.CostOverflow,
            _ => TraversalEvaluationStatus.Impassable
        };
        if (result == TraversalEvaluationStatus.Passable)
            evidence = new TraversalEdgeEvidence(
                cost,
                default,
                default,
                default,
                default,
                default,
                default,
                default,
                default,
                default,
                default);
        return result;
    }

    private TraversalEvaluationStatus EvaluateAutomaticSeam(
        NavigationNodeRef source,
        in NavigationGraphEdge edge,
        out TraversalEdgeEvidence evidence)
    {
        evidence = default;
        NavigationAutomaticSeamRef seam = edge.AutomaticSeam;
        bool hasSourceAddress = _graph.TryGetNodeAddress(
            source,
            out NavigationCellAddress sourceAddress);
        bool hasTargetAddress = _graph.TryGetNodeAddress(
            edge.Target,
            out NavigationCellAddress targetAddress);
        System.Diagnostics.Debug.Assert(
            edge.Kind == NavigationGraphEdgeKind.Seam
            && seam.Pair != null
            && _graph.AutomaticSeams.IsActive(seam)
            && hasSourceAddress
            && sourceAddress.Equals(seam.Source)
            && hasTargetAddress
            && targetAddress.Equals(seam.Destination));
        if (!TryGetPassableNode(source, out NavigationNodeState sourceState, out _)
            || !TryGetPassableNode(
                edge.Target,
                out NavigationNodeState targetState,
                out NavigationAreaRule targetRule))
        {
            return TraversalEvaluationStatus.Impassable;
        }

        KinematicBodyShape shape = _profile.Shape;
        GridNavigationPortal retainedPortal = seam.Portal;
        System.Diagnostics.Debug.Assert(retainedPortal.IsValid);
        if (!FitsPortal(retainedPortal))
        {
            return TraversalEvaluationStatus.Impassable;
        }
        bool hasSourcePrism = _graph.TryGetSeamPrism(
            sourceAddress,
            out GridCellPrism sourcePrism);
        bool hasTargetPrism = _graph.TryGetSeamPrism(
            targetAddress,
            out GridCellPrism targetPrism);
        bool createdPortal = GridCellGeometry.TryCreateNavigationPortal(
            sourcePrism,
            targetPrism,
            out GridNavigationPortal portal);
        System.Diagnostics.Debug.Assert(
            hasSourcePrism
            && hasTargetPrism
            && createdPortal
            && retainedPortal.IsValid);
        bool resolvedProfile = portal.TryResolveProfile(
            shape.Radius,
            shape.Height,
            out Vector3d sourcePortalFoot,
            out Vector3d targetPortalFoot);
        System.Diagnostics.Debug.Assert(resolvedProfile);
        TraversalEvaluationStatus vertical = EvaluateVerticalDelta(
            sourceState.FootAnchor,
            targetState.FootAnchor);
        if (vertical != TraversalEvaluationStatus.Passable)
            return vertical;
        if (!TryGetPortalTraversalCost(
                portal.FaceKind == VoxelContactFaceKind.Vertical,
                sourceState.FootAnchor,
                sourcePortalFoot,
                targetPortalFoot,
                targetState.FootAnchor,
                targetState.Cell.EnterCost,
                targetRule.AdditionalEnterCost,
                out Fixed64 total))
        {
            return TraversalEvaluationStatus.CostOverflow;
        }

        evidence = new TraversalEdgeEvidence(
            total,
            portal,
            sourcePortalFoot,
            targetPortalFoot,
            sourceAddress,
            targetAddress,
            sourceState.FootAnchor,
            targetState.FootAnchor,
            sourcePrism,
            targetPrism,
            default);
        return TraversalEvaluationStatus.Passable;
    }

    internal static bool TryGetExplicitConnectionCost(
        Vector3d sourceFootAnchor,
        Vector3d entryAnchor,
        Fixed64 corridorCost,
        Vector3d exitAnchor,
        Vector3d targetFootAnchor,
        Fixed64 additionalCost,
        Fixed64 targetEnterCost,
        Fixed64 targetAreaEnterCost,
        out Fixed64 total)
    {
        total = Fixed64.Zero;
        return Vector3d.TryGetDistance(sourceFootAnchor, entryAnchor, out Fixed64 sourceDistance)
            && Vector3d.TryGetDistance(exitAnchor, targetFootAnchor, out Fixed64 targetDistance)
            && Fixed64.TryAdd(sourceDistance, corridorCost, out total)
            && Fixed64.TryAdd(total, targetDistance, out total)
            && Fixed64.TryAdd(total, additionalCost, out total)
            && TryAddEntryCosts(total, targetEnterCost, targetAreaEnterCost, out total);
    }

    internal static bool TryAddEntryCosts(Fixed64 cost, Fixed64 targetEnterCost, Fixed64 additionalEnterCost,
        out Fixed64 total) => Fixed64.TryAdd(cost, targetEnterCost, out total)
        && Fixed64.TryAdd(total, additionalEnterCost, out total);

    internal static bool TryGetPortalTraversalCost(
        bool useCeilingDistance,
        Vector3d sourceFootAnchor,
        Vector3d sourcePortalFoot,
        Vector3d targetPortalFoot,
        Vector3d targetFootAnchor,
        Fixed64 targetEnterCost,
        Fixed64 targetAreaEnterCost,
        out Fixed64 total)
    {
        total = Fixed64.Zero;
        bool hasSourceDistance = useCeilingDistance
            ? NavigationDistanceMath.TryCeiling(
                sourceFootAnchor,
                sourcePortalFoot,
                out Fixed64 sourceDistance)
            : Vector3d.TryGetDistance(
                sourceFootAnchor,
                sourcePortalFoot,
                out sourceDistance);
        bool hasTargetDistance = useCeilingDistance
            ? NavigationDistanceMath.TryCeiling(
                targetPortalFoot,
                targetFootAnchor,
                out Fixed64 targetDistance)
            : Vector3d.TryGetDistance(
                targetPortalFoot,
                targetFootAnchor,
                out targetDistance);
        return hasSourceDistance
            && hasTargetDistance
            && Fixed64.TryAdd(sourceDistance, targetDistance, out total)
            // A vertical opening can straddle the fixed-point lattice.
            // Horizontal floor transitions retain their existing cost rule.
            && (!useCeilingDistance || sourcePortalFoot == targetPortalFoot
                || (NavigationDistanceMath.TryCeiling(sourcePortalFoot, targetPortalFoot, out Fixed64 crossing)
                    && Fixed64.TryAdd(total, crossing, out total)))
            && TryAddEntryCosts(total, targetEnterCost, targetAreaEnterCost, out total);
    }

    private TraversalEvaluationStatus EvaluateVerticalDelta(
        Vector3d sourceFootAnchor,
        Vector3d targetFootAnchor)
    {
        bool hasVerticalDelta = Fixed64.TrySubtract(
            targetFootAnchor.Y,
            sourceFootAnchor.Y,
            out Fixed64 verticalDelta);
        System.Diagnostics.Debug.Assert(hasVerticalDelta);
        if (verticalDelta > Fixed64.Zero)
        {
            return verticalDelta <= _profile.MaxStepUp
                ? TraversalEvaluationStatus.Passable
                : TraversalEvaluationStatus.Impassable;
        }
        if (verticalDelta >= Fixed64.Zero)
            return TraversalEvaluationStatus.Passable;
        bool hasDrop = Fixed64.TrySubtract(Fixed64.Zero, verticalDelta, out Fixed64 drop);
        System.Diagnostics.Debug.Assert(hasDrop);
        return drop <= _profile.MaxDropDown
            ? TraversalEvaluationStatus.Passable
            : TraversalEvaluationStatus.Impassable;
    }

    internal bool TryGetPassableNode(
        NavigationNodeRef node,
        out NavigationNodeState state,
        out NavigationAreaRule areaRule) =>
        TryGetPassableNode(node, out state, out areaRule, out _);

    internal bool IsCellPassable(in NavigationCell cell, out NavigationAreaRule areaRule)
    {
        areaRule = default;
        return (_profile.AllowedMedia & _medium) == _medium
            && IsCellPassable(cell, _medium, _profile.Capabilities, _profile.Shape.Radius, _areaPolicy, out areaRule)
            && _profile.Shape.Height <= cell.HeightClearance;
    }

    internal static bool IsCellPassable(in NavigationCell cell, TraversalMedia medium,
        TraversalCapability capabilities, Fixed64 radius, NavigationAreaPolicy? policy, out NavigationAreaRule areaRule)
    {
        areaRule = default;
        return (cell.Media & medium) == medium
            && (capabilities & cell.RequiredCapabilities) == cell.RequiredCapabilities
            && (policy == null || (policy.TryGetRule(cell.Area, out areaRule) && areaRule.IsAllowed))
            && radius <= cell.RadiusClearance;
    }

    internal bool TryGetPassableNode(
        NavigationNodeRef node,
        out NavigationNodeState state,
        out NavigationAreaRule areaRule,
        out GridCellPrism prism)
    {
        areaRule = default;
        if (!_graph.TryGetNodeState(node, _exactMedium, out state, out prism)
            || !state.IsPresent
            || state.ObstacleCount != 0
            || !IsCellPassable(state.Cell, out areaRule))
        {
            state = default;
            areaRule = default;
            prism = default;
            return false;
        }

        return true;
    }
}
