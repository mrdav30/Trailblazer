//=======================================================================
// NavigationSelectedEdgeProgressWork.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Grids;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <summary>Evaluates whether a position can advance along a flow field's selected edge.</summary>
internal static partial class NavigationSelectedEdgeProgressWork
{
    internal static NavigationGuideStatus MapNodeLookupStatus(
        NavigationFlowNodeLookupStatus status,
        bool required) => status switch
        {
            NavigationFlowNodeLookupStatus.Success => NavigationGuideStatus.Success,
            NavigationFlowNodeLookupStatus.BudgetExceeded =>
                NavigationGuideStatus.BudgetExceeded,
            _ => required ? NavigationGuideStatus.Stale : NavigationGuideStatus.Success
        };

    internal static NavigationGuideStatus MapStructuralEdgeStatus(
        NavigationSurfaceEdgeAdvanceStatus status) => status switch
        {
            NavigationSurfaceEdgeAdvanceStatus.Pending => NavigationGuideStatus.Success,
            NavigationSurfaceEdgeAdvanceStatus.Edge => NavigationGuideStatus.Success,
            NavigationSurfaceEdgeAdvanceStatus.Blocked => NavigationGuideStatus.BudgetExceeded,
            _ => NavigationGuideStatus.Stale
        };

    internal static NavigationGuideStatus TrySample(
        bool dependencyCurrent,
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationWorldGraph graph,
        NavigationFlowFieldPayload payload,
        NavigationCellAddress sourceAddress,
        TraversalMedium medium,
        Vector3d actualFootPosition,
        ref GuideSampleWorkMeter meter,
        ref NavigationSelectedEdgeResolver selectedEdgeResolver,
        GridCoveredAddressCursor coveredAddressCursor,
        GridCoveredAddressGeneration[] coveredAddressGenerations,
        GridCoveredAddress[] coveredAddressOutput,
        NavigationImmediateRayWorkspace immediateRayWorkspace,
        out NavigationFlowFieldNode currentNode,
        out NavigationCellAddress nextSourceAddress,
        out Vector3d target,
        out Vector3d heading,
        out bool isGoalApproach,
        out bool isGoalReached)
    {
        currentNode = default;
        nextSourceAddress = sourceAddress;
        target = default;
        heading = Vector3d.Zero;
        isGoalApproach = false;
        isGoalReached = false;
        if (!dependencyCurrent)
            return NavigationGuideStatus.Stale;
        if (medium is TraversalMedium.Gas or TraversalMedium.Liquid)
        {
            return TrySampleVolume(
                world,
                store,
                graph,
                payload,
                sourceAddress,
                medium,
                actualFootPosition,
                ref meter,
                immediateRayWorkspace,
                out currentNode,
                out nextSourceAddress,
                out target,
                out heading,
                out isGoalApproach,
                out isGoalReached);
        }
        NavigationCellAddress currentSource = sourceAddress;
        bool allowRecovery = true;
        NavigationFlowNodeLookupStatus lookup;
        bool reuseNode;
        for (int initialNodeAllowance = meter.GetCurrentNodeLookupAllowance();
            (reuseNode = selectedEdgeResolver.TryGetNode(
                graph, currentSource, ref meter, out NavigationFlowFieldNode node, out NavigationNodeRef sourceRef))
            || (lookup = TryGetNode(payload, currentSource, medium, ref meter, out node))
                == NavigationFlowNodeLookupStatus.Success;
            initialNodeAllowance = meter.GetCurrentNodeLookupAllowance())
        {
            isGoalApproach = false;
            isGoalReached = false;
            currentNode = node;
            if (node.TransitionInstructionOrdinal >= 0)
            {
                nextSourceAddress = currentSource;
                return NavigationGuideStatus.Success;
            }
            if (!reuseNode)
                graph.TryGetNodeRef(currentSource, out sourceRef);
            bool reuseNodeStates = selectedEdgeResolver.TryGetSourceState(
                graph,
                sourceRef,
                node.SelectedEdge.CanonicalOutgoingOrdinal,
                out NavigationNodeState sourceState,
                out GridCellPrism sourcePrism);
            if (!reuseNodeStates)
            {
                graph.TryGetNodeState(sourceRef, medium, out sourceState, out sourcePrism);
            }
            if (!meter.TryConsumePrismChecks(1))
                return NavigationGuideStatus.BudgetExceeded;
            bool sourceContains = sourcePrism.Contains(actualFootPosition);
            target = sourceState.FootAnchor;
            if (!node.SelectedEdge.IsValid)
            {
                if (sourceContains
                    && GridCellGeometry.IsNavigationBodyAnchorValid(
                        sourcePrism,
                        actualFootPosition,
                        payload.Key.Agent.Shape.Radius,
                        payload.Key.Agent.Shape.Height,
                        default))
                {
                    nextSourceAddress = currentSource;
                    isGoalApproach = true;
                    if (IsGoalReached(payload, actualFootPosition, sourceState.FootAnchor))
                    {
                        isGoalReached = true;
                        heading = Vector3d.Zero;
                        return NavigationGuideStatus.Success;
                    }
                    return TrySetHeading(
                        actualFootPosition,
                        sourceState.FootAnchor,
                        ref meter,
                        out heading);
                }
                NavigationGuideStatus destinationRecovery = TryAdvanceRecovery(
                    world,
                    store,
                    graph,
                    payload,
                    medium,
                    actualFootPosition,
                    ref meter,
                    coveredAddressCursor,
                    coveredAddressGenerations,
                    coveredAddressOutput,
                    immediateRayWorkspace,
                    currentSource,
                    sourceState,
                    default,
                    Vector3d.Zero,
                    default,
                    hasSelectedEdge: false,
                    allowRecovery,
                    out currentSource,
                    out Vector3d destinationRejoinHeading,
                    out bool destinationRejoined);
                if (destinationRecovery != NavigationGuideStatus.Success)
                    return destinationRecovery;
                if (destinationRejoined)
                {
                    nextSourceAddress = sourceAddress;
                    heading = destinationRejoinHeading;
                    return NavigationGuideStatus.Success;
                }
                allowRecovery = false;
                continue;
            }

            NavigationGuideStatus edgeStatus = selectedEdgeResolver.TryResolve(
                graph,
                sourceRef,
                node.SelectedEdge.CanonicalOutgoingOrdinal,
                ref meter,
                out NavigationGraphEdge edge);
            if (edgeStatus != NavigationGuideStatus.Success)
                return edgeStatus;
            NavigationNodeState targetState;
            GridCellPrism targetPrism;
            if (reuseNodeStates)
            {
                selectedEdgeResolver.GetTargetState(out targetState, out targetPrism);
            }
            else
            {
                graph.TryGetNodeState(edge.Target, medium, out targetState, out targetPrism);
                if (edge.Kind == NavigationGraphEdgeKind.Native)
                {
                    selectedEdgeResolver.RememberNodeStates(
                        node, initialNodeAllowance - meter.GetCurrentNodeLookupAllowance(),
                        sourceState, sourcePrism, targetState, targetPrism);
                }
            }
            if (!meter.TryConsumePrismChecks(1))
                return NavigationGuideStatus.BudgetExceeded;
            bool targetContains = targetPrism.Contains(actualFootPosition);
            target = targetState.FootAnchor;

            if (edge.Kind == NavigationGraphEdgeKind.Explicit)
            {
                NavigationGuideStatus explicitStatus = TrySampleExplicit(
                    graph,
                    edge.ExplicitConnection,
                    currentSource,
                    sourceState,
                    sourcePrism,
                    targetState,
                    targetPrism,
                    sourceContains,
                    targetContains,
                    actualFootPosition,
                    payload,
                    node.SelectedTargetIsGoal,
                    ref meter,
                    out NavigationCellAddress explicitSource,
                    out target,
                    out heading,
                    out isGoalApproach,
                    out isGoalReached);
                if (explicitStatus == NavigationGuideStatus.LocalRecoveryRequired)
                {
                    NavigationGuideStatus recovery = TryAdvanceRecovery(
                        world,
                        store,
                        graph,
                        payload,
                        medium,
                        actualFootPosition,
                        ref meter,
                        coveredAddressCursor,
                        coveredAddressGenerations,
                        coveredAddressOutput,
                        immediateRayWorkspace,
                        currentSource,
                        sourceState,
                        node.SelectedEdge,
                        edge.ExplicitConnection.Definition.ExitAnchor,
                        targetState,
                        hasSelectedEdge: true,
                        allowRecovery,
                        out currentSource,
                        out Vector3d rejoinHeading,
                        out bool rejoined);
                    if (recovery != NavigationGuideStatus.Success)
                        return recovery;
                    if (rejoined)
                    {
                        nextSourceAddress = sourceAddress;
                        heading = rejoinHeading;
                        return NavigationGuideStatus.Success;
                    }
                    allowRecovery = false;
                    continue;
                }
                if (explicitStatus != NavigationGuideStatus.Success
                    || explicitSource == currentSource)
                {
                    nextSourceAddress = currentSource;
                    return explicitStatus;
                }
                currentSource = explicitSource;
                continue;
            }

            NavigationGuideStatus portalStatus = TryResolvePortal(
                edge,
                sourceState,
                payload.Key.Agent.Shape,
                ref meter,
                out GridNavigationPortal selectedPortal,
                out Vector3d sourcePortal,
                out Vector3d targetPortal);
            if (portalStatus != NavigationGuideStatus.Success)
                return portalStatus;
            bool sourceBodyValid = sourceContains
                && GridCellGeometry.IsNavigationBodyAnchorValid(
                    sourcePrism,
                    actualFootPosition,
                    payload.Key.Agent.Shape.Radius,
                    payload.Key.Agent.Shape.Height,
                    selectedPortal);
            bool targetBodyValid = targetContains
                && GridCellGeometry.IsNavigationBodyAnchorValid(
                    targetPrism,
                    actualFootPosition,
                    payload.Key.Agent.Shape.Radius,
                    payload.Key.Agent.Shape.Height,
                    selectedPortal);
            if (!sourceBodyValid && !targetBodyValid)
            {
                NavigationGuideStatus recovery = TryAdvanceRecovery(
                    world,
                    store,
                    graph,
                    payload,
                    medium,
                    actualFootPosition,
                    ref meter,
                    coveredAddressCursor,
                    coveredAddressGenerations,
                    coveredAddressOutput,
                    immediateRayWorkspace,
                    currentSource,
                    sourceState,
                    node.SelectedEdge,
                    targetPortal,
                    targetState,
                    hasSelectedEdge: true,
                    allowRecovery,
                    out currentSource,
                    out Vector3d rejoinHeading,
                    out bool rejoined);
                if (recovery != NavigationGuideStatus.Success)
                    return recovery;
                if (rejoined)
                {
                    nextSourceAddress = sourceAddress;
                    heading = rejoinHeading;
                    return NavigationGuideStatus.Success;
                }
                allowRecovery = false;
                continue;
            }
            if (node.SelectedTargetIsGoal && targetBodyValid && actualFootPosition == targetState.FootAnchor)
            {
                isGoalApproach = true;
                isGoalReached = true;
                nextSourceAddress = currentSource;
                return NavigationGuideStatus.Success;
            }
            if (sourceBodyValid)
            {
                nextSourceAddress = currentSource;
                return TrySampleDirectedLeg(
                    sourceState.FootAnchor,
                    sourcePortal,
                    targetPortal,
                    targetState.FootAnchor,
                    actualFootPosition,
                    ref meter,
                    out heading);
            }

            bool approachesGoal = node.SelectedTargetIsGoal;
            NavigationGuideStatus targetProgress = HasReachedOrPassed(
                targetPortal,
                targetState.FootAnchor,
                actualFootPosition,
                out bool passedTarget,
                exact: approachesGoal);
            if (targetProgress != NavigationGuideStatus.Success)
                return targetProgress;
            if (!passedTarget)
            {
                if (approachesGoal && targetContains
                    && GridCellGeometry.IsNavigationBodyAnchorValid(targetPrism, actualFootPosition,
                        payload.Key.Agent.Shape.Radius, payload.Key.Agent.Shape.Height, default)
                    && IsGoalReached(payload, actualFootPosition, targetState.FootAnchor))
                {
                    isGoalApproach = true;
                    isGoalReached = true;
                    nextSourceAddress = currentSource;
                    return NavigationGuideStatus.Success;
                }
                isGoalApproach = approachesGoal;
                nextSourceAddress = currentSource;
                return TrySetHeading(
                    actualFootPosition,
                    targetState.FootAnchor,
                    ref meter,
                    out heading);
            }
            if (!meter.TryConsumeCursorRebases(1))
                return NavigationGuideStatus.BudgetExceeded;
            currentSource = node.SelectedEdge.Target;
        }
        isGoalApproach = false;
        isGoalReached = false;
        return MapNodeLookupStatus(lookup, required: true);
    }

    private static NavigationGuideStatus TrySampleVolume(
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationWorldGraph graph,
        NavigationFlowFieldPayload payload,
        NavigationCellAddress sourceAddress,
        TraversalMedium medium,
        Vector3d actualFootPosition,
        ref GuideSampleWorkMeter meter,
        NavigationImmediateRayWorkspace immediateRayWorkspace,
        out NavigationFlowFieldNode currentNode,
        out NavigationCellAddress nextSourceAddress,
        out Vector3d target,
        out Vector3d heading,
        out bool isGoalApproach,
        out bool isGoalReached)
    {
        currentNode = default;
        nextSourceAddress = sourceAddress;
        target = default;
        heading = Vector3d.Zero;
        isGoalApproach = false;
        isGoalReached = false;
        NavigationCellAddress currentSource = sourceAddress;
        graph.AreaCatalog.TryGet(
            payload.Key.AreaPolicy,
            out NavigationAreaPolicy areaPolicy);
        NavigationFlowNodeLookupStatus lookup;
        while ((lookup = TryGetNode(payload, currentSource, medium, ref meter, out NavigationFlowFieldNode node))
            == NavigationFlowNodeLookupStatus.Success)
        {
            currentNode = node;
            if (node.TransitionInstructionOrdinal >= 0)
            {
                nextSourceAddress = currentSource;
                return NavigationGuideStatus.Success;
            }
            if (!node.SelectedEdge.IsValid)
            {
                graph.TryGetNodeRef(currentSource, out NavigationNodeRef sourceRef);
                graph.TryGetNodeState(sourceRef, medium, out NavigationNodeState sourceState);
                sourceState.TryGetCenteredVolumeFootAnchor(payload.Key.Agent.Shape.Height, out Vector3d sourceAnchor);
                target = sourceAnchor;
                nextSourceAddress = currentSource;
                bool reachesGoal = IsGoalReached(payload, actualFootPosition, sourceAnchor);
                NavigationGuideStatus destination = RunRay(
                    world,
                    store,
                    graph,
                    payload.Key.Agent,
                    areaPolicy,
                    medium,
                    actualFootPosition,
                    sourceAnchor,
                    NavigationRayChainConstraint.SourceOnly(currentSource),
                    ref meter,
                    immediateRayWorkspace,
                    reachesGoal && payload.Key.HasGoalRegion
                        ? NavigationRayEndpointAllowance.None
                        : NavigationRayEndpointAllowance.StartPrefix);
                if (destination != NavigationGuideStatus.Success)
                    return destination;
                isGoalApproach = true;
                if (reachesGoal)
                {
                    isGoalReached = true;
                    heading = Vector3d.Zero;
                    return NavigationGuideStatus.Success;
                }
                return TrySetHeadingUnchecked(actualFootPosition, sourceAnchor, out heading);
            }
            graph.TryGetNodeRef(
                node.SelectedEdge.Target,
                out NavigationNodeRef targetRef);
            graph.TryGetNodeState(
                targetRef,
                medium,
                out NavigationNodeState targetState,
                out GridCellPrism targetPrism);
            targetState.TryGetCenteredVolumeFootAnchor(
                payload.Key.Agent.Shape.Height,
                out Vector3d targetAnchor);
            if (!NavigationVolumeAnchorEvaluator.TryGetBodyCenter(actualFootPosition, payload.Key.Agent.Shape.Height,
                out Vector3d actualCenter))
            {
                return NavigationGuideStatus.CostOverflow;
            }
            target = targetAnchor;
            if (actualFootPosition == targetAnchor)
            {
                NavigationGuideStatus arrived = RunRay(
                    world,
                    store,
                    graph,
                    payload.Key.Agent,
                    areaPolicy,
                    medium,
                    actualFootPosition,
                    actualFootPosition,
                    NavigationRayChainConstraint.SourceOnly(node.SelectedEdge.Target),
                    ref meter,
                    immediateRayWorkspace);
                if (arrived != NavigationGuideStatus.Success)
                    return arrived;
                if (!meter.TryConsumeCursorRebases(1))
                    return NavigationGuideStatus.BudgetExceeded;
                currentSource = node.SelectedEdge.Target;
                nextSourceAddress = currentSource;
                continue;
            }

            // A body centered in the next cell cannot seed a ray on the preceding edge's source.
            if (node.SelectedTargetIsGoal && payload.Key.HasGoalRegion
                && IsGoalReached(payload, actualFootPosition, targetAnchor))
            {
                if (!meter.TryConsumePrismChecks(1))
                    return NavigationGuideStatus.BudgetExceeded;
                if (targetPrism.Contains(actualCenter))
                {
                    NavigationGuideStatus arrival = RunRay(
                        world,
                        store,
                        graph,
                        payload.Key.Agent,
                        areaPolicy,
                        medium,
                        actualFootPosition,
                        targetAnchor,
                        NavigationRayChainConstraint.SourceOnly(node.SelectedEdge.Target),
                        ref meter,
                        immediateRayWorkspace,
                        NavigationRayEndpointAllowance.None);
                    if (arrival == NavigationGuideStatus.Success)
                    {
                        nextSourceAddress = currentSource;
                        isGoalApproach = true;
                        isGoalReached = true;
                        return NavigationGuideStatus.Success;
                    }
                    if (arrival != NavigationGuideStatus.LocalRecoveryRequired)
                        return arrival;
                }
            }

            NavigationGuideStatus status = RunRay(
                world,
                store,
                graph,
                payload.Key.Agent,
                areaPolicy,
                medium,
                actualFootPosition,
                targetAnchor,
                NavigationRayChainConstraint.SelectedEdge(
                    currentSource,
                    node.SelectedEdge.Target,
                    node.SelectedEdge.CanonicalOutgoingOrdinal),
                ref meter,
                immediateRayWorkspace);
            if (status != NavigationGuideStatus.Success)
                return status;
            nextSourceAddress = currentSource;
            isGoalApproach = node.SelectedTargetIsGoal;
            return TrySetHeadingUnchecked(actualFootPosition, targetAnchor, out heading);
        }
        return MapNodeLookupStatus(lookup, required: true);
    }

    private static bool IsGoalReached(NavigationFlowFieldPayload payload, Vector3d actual, Vector3d anchor) =>
        actual == anchor || (payload.Key.HasGoalRegion
            && Vector3d.CompareDistanceSquared(actual, payload.Key.Destination.Position, Vector3d.Zero,
                new Vector3d(payload.Key.ArrivalRadius, Fixed64.Zero, Fixed64.Zero)) <= 0);

    internal static NavigationGuideStatus TrySampleTransitionApproach(
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationWorldGraph graph,
        NavigationFlowFieldPayload payload,
        NavigationCellAddress source,
        TraversalMedium medium,
        Vector3d actualFootPosition,
        Vector3d actionPosition,
        ref GuideSampleWorkMeter meter,
        NavigationImmediateRayWorkspace immediateRayWorkspace,
        out Vector3d heading)
    {
        heading = Vector3d.Zero;
        bool alreadyAtAction = actualFootPosition == actionPosition;
        graph.AreaCatalog.TryGet(
            payload.Key.AreaPolicy,
            out NavigationAreaPolicy areaPolicy);
        NavigationGuideStatus status = RunRay(
            world,
            store,
            graph,
            payload.Key.Agent,
            areaPolicy,
            medium,
            actualFootPosition,
            actionPosition,
            NavigationRayChainConstraint.SourceOnly(source),
            ref meter,
            immediateRayWorkspace);
        if (alreadyAtAction && status == NavigationGuideStatus.LocalRecoveryRequired)
            return NavigationGuideStatus.Success;
        return status == NavigationGuideStatus.Success
            ? TrySetHeadingUnchecked(actualFootPosition, actionPosition, out heading)
            : status;
    }

    internal static NavigationGuideStatus RunRay(
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationWorldGraph graph,
        NavigationAgentProfile agent,
        NavigationAreaPolicy areaPolicy,
        TraversalMedium medium,
        Vector3d start,
        Vector3d end,
        NavigationRayChainConstraint constraint,
        ref GuideSampleWorkMeter meter,
        NavigationImmediateRayWorkspace immediateRayWorkspace,
        NavigationRayEndpointAllowance endpointAllowance = NavigationRayEndpointAllowance.StartPrefix)
    {
        lock (immediateRayWorkspace.SyncRoot)
        {
            NavigationWorkMeter rayMeter = immediateRayWorkspace.WorkMeter;
            rayMeter.ResetForGuideSample(
                meter.GetCurrentNodeLookupAllowance(),
                meter.GetCursorLegScanAllowance(),
                meter.GetPortalCheckAllowance(),
                meter.GetPrismCheckAllowance(),
                meter.GetTraceIntervalAllowance());
            NavigationRayWork ray = immediateRayWorkspace.RayWork;
            ray.Begin(new NavigationRayRequest(
                world,
                store,
                graph,
                agent,
                areaPolicy,
                medium,
                start,
                end,
                endpointAllowance,
                constraint));
            NavigationRayStatus status;
            try
            {
                do
                {
                    status = ray.Advance(rayMeter);
                }
                while (status == NavigationRayStatus.Pending);
            }
            finally
            {
                ray.Reset();
            }
            meter.TryConsumeCurrentNodeLookupProbes(
                checked(rayMeter.LookupProbes + rayMeter.CoveredVoxelIntervals));
            meter.TryConsumeCursorLegScans(
                checked(rayMeter.EvaluatedEdges + rayMeter.ConnectionLegs));
            meter.TryConsumePortalChecks(rayMeter.GuidePortalChecks);
            meter.TryConsumePrismChecks(rayMeter.GuidePrismChecks);
            meter.TryConsumeTraceIntervals(rayMeter.TraceIntervals);
            return status == NavigationRayStatus.Success
                ? NavigationGuideStatus.Success
                : NavigationGuideStatusMapper.ToPublic(status);
        }
    }

    private static NavigationFlowNodeLookupStatus TryGetNode(
        NavigationFlowFieldPayload payload,
        NavigationCellAddress address,
        TraversalMedium medium,
        ref GuideSampleWorkMeter meter,
        out NavigationFlowFieldNode node)
    {
        int low = 0;
        int high = payload.AddressLookupOrdinals.Length - 1;
        while (low <= high)
        {
            if (!meter.TryConsumeCurrentNodeLookupProbes(1))
            {
                node = default;
                return NavigationFlowNodeLookupStatus.BudgetExceeded;
            }
            int middle = low + ((high - low) >> 1);
            NavigationFlowFieldNode candidate =
                payload.Nodes[payload.AddressLookupOrdinals[middle]];
            int comparison = candidate.Address.CompareTo(address);
            if (comparison == 0)
                comparison = ((int)candidate.Medium).CompareTo((int)medium);
            if (comparison == 0)
            {
                node = candidate;
                return NavigationFlowNodeLookupStatus.Success;
            }
            if (comparison < 0)
                low = middle + 1;
            else
                high = middle - 1;
        }
        node = default;
        return NavigationFlowNodeLookupStatus.NotFound;
    }

    internal static NavigationGuideStatus TrySetHeading(
        Vector3d actualFootPosition,
        Vector3d target,
        ref GuideSampleWorkMeter meter,
        out Vector3d heading)
    {
        if (!meter.TryConsumeCursorLegScans(1)
            || !meter.TryConsumeTraceIntervals(1))
        {
            heading = Vector3d.Zero;
            return NavigationGuideStatus.BudgetExceeded;
        }
        return TrySetHeadingUnchecked(actualFootPosition, target, out heading);
    }

    private static NavigationGuideStatus TrySetHeadingUnchecked(
        Vector3d actualFootPosition,
        Vector3d target,
        out Vector3d heading)
    {
        heading = Vector3d.Zero;
        if (!Vector3d.TrySubtract(target, actualFootPosition, out Vector3d delta))
            return NavigationGuideStatus.CostOverflow;
        if (delta != Vector3d.Zero)
            heading = delta.Normalized;
        return NavigationGuideStatus.Success;
    }

    internal static NavigationGuideStatus HasReachedOrPassed(
        Vector3d start,
        Vector3d end,
        Vector3d actual,
        out bool passed,
        bool exact = false)
    {
        passed = false;
        if (start == end)
        {
            passed = true;
            return NavigationGuideStatus.Success;
        }
        if (!Vector3d.TrySubtract(end, start, out Vector3d direction)
            || !Vector3d.TrySubtract(actual, end, out Vector3d beyond)
            || !Vector3d.TryDot(beyond, direction, out Fixed64 projection))
        {
            return NavigationGuideStatus.CostOverflow;
        }
        passed = projection > Fixed64.Zero
            || (projection == Fixed64.Zero && (!exact || Vector3d.CompareProjection(actual, end, direction) >= 0));
        return NavigationGuideStatus.Success;
    }
}
