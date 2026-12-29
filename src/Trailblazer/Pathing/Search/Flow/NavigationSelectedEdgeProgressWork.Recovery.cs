//=======================================================================
// NavigationSelectedEdgeProgressWork.Recovery.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Finds a reachable rejoin target and rebases the cursor when the actor leaves its selected edge.</content>
internal static partial class NavigationSelectedEdgeProgressWork
{
    internal static bool TryGetRejoinTarget(
        NavigationCellAddress sourceAddress,
        NavigationNodeState sourceState,
        NavigationNodeState targetState,
        NavigationSelectedEdgeRef selected,
        Vector3d selectedExitTarget,
        int targetOrdinal,
        out NavigationFlowRejoinTarget target)
    {
        ChronicleGuard.ThrowIfNegative(targetOrdinal, nameof(targetOrdinal));
        target = default;
        if (targetOrdinal == 0)
        {
            target = new NavigationFlowRejoinTarget(
                sourceState.FootAnchor,
                NavigationRayChainConstraint.SourceOnly(sourceAddress));
            return true;
        }

        NavigationRayChainConstraint constraint =
            NavigationRayChainConstraint.SelectedEdge(
                sourceAddress,
                selected.Target,
                selected.CanonicalOutgoingOrdinal);
        if (targetOrdinal == 1)
        {
            target = new NavigationFlowRejoinTarget(selectedExitTarget, constraint);
            return true;
        }
        if (targetOrdinal == 2)
        {
            target = new NavigationFlowRejoinTarget(targetState.FootAnchor, constraint);
            return true;
        }
        return false;
    }

    private enum RecoveryMode : byte { Disabled, Locate, ReturnToAnchor }

    private static RecoveryMode WithoutAnchorReturn(RecoveryMode mode) =>
        mode == RecoveryMode.Locate ? mode : RecoveryMode.Disabled;

    private static NavigationGuideStatus TryAdvanceRecovery(
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationWorldGraph graph,
        NavigationFlowFieldPayload payload,
        TraversalMedium medium,
        Vector3d actualFootPosition,
        ref GuideSampleWorkMeter meter,
        GridCoveredAddressCursor coveredAddressCursor,
        GridCoveredAddressGeneration[] coveredAddressGenerations,
        GridCoveredAddress[] coveredAddressOutput,
        NavigationImmediateRayWorkspace immediateRayWorkspace,
        NavigationCellAddress sourceAddress,
        NavigationNodeState sourceState,
        NavigationSelectedEdgeRef selected,
        Vector3d selectedExitTarget,
        NavigationNodeState targetState,
        bool hasSelectedEdge,
        RecoveryMode mode,
        out NavigationCellAddress rebased,
        out Vector3d heading,
        out Vector3d? rejoinTarget)
    {
        heading = Vector3d.Zero;
        rejoinTarget = null;
        rebased = sourceAddress;
        if (mode == RecoveryMode.Disabled)
            return NavigationGuideStatus.LocalRecoveryRequired;

        // A foot may straddle an open face other than the selected exit.
        // Try the covered cell's passage first. If that fails, finish this
        // attempt at its anchor without searching for another cell.
        var rebase = mode == RecoveryMode.ReturnToAnchor ? NavigationGuideStatus.Success : TryRebase(
            world, graph, payload, medium, actualFootPosition, ref meter,
            coveredAddressCursor, coveredAddressGenerations, coveredAddressOutput, out rebased);
        if (rebase == NavigationGuideStatus.Success && rebased == sourceAddress)
        {
            graph.AreaCatalog.TryGet(payload.Key.AreaPolicy, out var policy);
            var proof = immediateRayWorkspace.RunRay(world, store, graph, payload.Key.Agent, policy, medium,
                actualFootPosition, sourceState.FootAnchor, NavigationRayChainConstraint.SourceOnly(sourceAddress),
                ref meter, NavigationRayEndpointAllowance.Motion);
            if (proof != NavigationGuideStatus.Success)
                return proof;
            rejoinTarget = sourceState.FootAnchor;
            return TrySetHeadingUnchecked(actualFootPosition, sourceState.FootAnchor, out heading);
        }
        if (rebase != NavigationGuideStatus.LocalRecoveryRequired)
            return rebase;
        return TryRejoin(
            world,
            store,
            graph,
            payload,
            medium,
            sourceAddress,
            sourceState,
            selected,
            selectedExitTarget,
            targetState,
            hasSelectedEdge,
            actualFootPosition,
            ref meter,
            immediateRayWorkspace,
            out heading,
            out rejoinTarget);
    }

    private static NavigationGuideStatus TryRejoin(
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationWorldGraph graph,
        NavigationFlowFieldPayload payload,
        TraversalMedium medium,
        NavigationCellAddress sourceAddress,
        NavigationNodeState sourceState,
        NavigationSelectedEdgeRef selected,
        Vector3d selectedExitTarget,
        NavigationNodeState targetState,
        bool hasSelectedEdge,
        Vector3d actualFootPosition,
        ref GuideSampleWorkMeter meter,
        NavigationImmediateRayWorkspace immediateRayWorkspace,
        out Vector3d heading,
        out Vector3d? rejoinTarget)
    {
        heading = Vector3d.Zero;
        rejoinTarget = null;
        graph.AreaCatalog.TryGet(
            payload.Key.AreaPolicy,
            out NavigationAreaPolicy areaPolicy);
        lock (immediateRayWorkspace.SyncRoot)
        {
            NavigationRayWork ray = immediateRayWorkspace.RayWork;
            // Try the source anchor first, then both targets along a selected edge.
            int targetCount = hasSelectedEdge ? 3 : 1;
            for (int targetOrdinal = 0; targetOrdinal < targetCount; targetOrdinal++)
            {
                TryGetRejoinTarget(
                    sourceAddress,
                    sourceState,
                    targetState,
                    selected,
                    selectedExitTarget,
                    targetOrdinal,
                    out NavigationFlowRejoinTarget target);

                ray.Begin(new NavigationRayRequest(
                    world,
                    store,
                    graph,
                    payload.Key.Agent,
                    areaPolicy,
                    medium,
                    actualFootPosition,
                    target.Position,
                    NavigationRayEndpointAllowance.StartPrefix,
                    target.Constraint));
                NavigationRayStatus status;
                NavigationRayResult result;
                try
                {
                    do
                    {
                        status = ray.Advance(ref meter);
                    }
                    while (status == NavigationRayStatus.Pending);
                    result = ray.Result;
                }
                finally
                {
                    ray.Reset();
                }
                if (status == NavigationRayStatus.Blocked
                    || (status == NavigationRayStatus.Success
                        && !result.IsSemanticCostNeutral
                        && target.Constraint.Kind
                            != NavigationRayChainConstraintKind.SelectedEdge))
                {
                    continue;
                }
                if (status != NavigationRayStatus.Success)
                    return NavigationGuideStatusMapper.ToPublic(status);
                // The motor must brake at the point this ray actually proved.
                rejoinTarget = target.Position;
                return TrySetHeadingUnchecked(
                    actualFootPosition,
                    target.Position,
                    out heading);
            }
        }
        return NavigationGuideStatus.LocalRecoveryRequired;
    }

    private static NavigationGuideStatus TryRebase(
        GridWorld world,
        NavigationWorldGraph graph,
        NavigationFlowFieldPayload payload,
        TraversalMedium medium,
        Vector3d actualFootPosition,
        ref GuideSampleWorkMeter meter,
        GridCoveredAddressCursor cursor,
        GridCoveredAddressGeneration[] generations,
        GridCoveredAddress[] output,
        out NavigationCellAddress rebased)
    {
        rebased = default;
        if (!meter.TryConsumeLocalRecoveryAttempts(1)
            || !meter.TryConsumeCursorRebases(1))
        {
            return NavigationGuideStatus.BudgetExceeded;
        }
        int generationCount = 0;
        for (int i = 0; i < graph.MapCount; i++)
        {
            if (!meter.TryConsumeCurrentNodeLookupProbes(1))
                return NavigationGuideStatus.BudgetExceeded;
            if (!graph.TryGetCoveredAddressGeneration(i, out _, out var generation, spatialOnly: true))
                continue;
            if (generationCount == generations.Length)
                return NavigationGuideStatus.CapacityExceeded;
            generations[generationCount++] = generation;
        }
        Array.Sort(generations, 0, generationCount);
        bool began = world.TryBeginCoveredAddresses(
            cursor,
            actualFootPosition,
            actualFootPosition,
            generationCount);
        System.Diagnostics.Debug.Assert(began);

        int inputOrdinal = 0;
        bool hasCandidate = false;
        Fixed64 bestDistance = Fixed64.Zero;
        NavigationCellAddress best = default;
        GridCoveredAddressCursorStatus addressStatus = GridCoveredAddressCursorStatus.More;
        while (addressStatus == GridCoveredAddressCursorStatus.More)
        {
            if (inputOrdinal < generationCount)
            {
                int available = meter.GetCurrentNodeLookupAllowance();
                if (available == 0)
                    return NavigationGuideStatus.BudgetExceeded;
                GridCoveredAddressCursorStatus bindStatus = world.AdvanceCoveredAddresses(
                    cursor,
                    generations.AsSpan(inputOrdinal, generationCount - inputOrdinal),
                    output,
                    lookupProbeLimit: available,
                    addressProbeLimit: 0,
                    outputLimit: 0,
                    out int lookupProbes,
                    out int addressProbes,
                    out int inputsConsumed,
                    out int outputCount);
                meter.TryConsumeCurrentNodeLookupProbes(
                    checked(lookupProbes + addressProbes + outputCount));
                inputOrdinal += inputsConsumed;
                if (bindStatus == GridCoveredAddressCursorStatus.Stale)
                    return NavigationGuideStatus.Stale;
                continue;
            }

            int outputBudget = meter.GetCurrentNodeLookupAllowance() > 0 ? 1 : 0;
            GridCoveredAddressCursorStatus flushStatus = world.AdvanceCoveredAddresses(
                cursor,
                ReadOnlySpan<GridCoveredAddressGeneration>.Empty,
                output,
                lookupProbeLimit: 0,
                addressProbeLimit: 0,
                outputLimit: outputBudget,
                out int flushLookups,
                out int flushAddresses,
                out _,
                out int flushed);
            meter.TryConsumeCurrentNodeLookupProbes(
                checked(flushLookups + flushAddresses + flushed));
            if (flushed != 0)
            {
                System.Diagnostics.Debug.Assert(
                    flushStatus != GridCoveredAddressCursorStatus.Stale,
                    "a stale covered-address cursor cannot publish output");
                NavigationGuideStatus candidateStatus = ConsiderCandidate(
                    world, graph,
                    payload,
                    medium,
                    actualFootPosition,
                    output[0],
                    ref meter,
                    ref hasCandidate,
                    ref bestDistance,
                    ref best);
                if (candidateStatus != NavigationGuideStatus.Success)
                    return candidateStatus;
                continue;
            }
            if (TryResolveRebaseCursorStatus(
                    flushStatus,
                    hasCandidate,
                    best,
                    out NavigationGuideStatus flushResult,
                    out rebased))
            {
                return flushResult;
            }

            int addressBudget = meter.GetCurrentNodeLookupAllowance();
            if (addressBudget == 0)
                return NavigationGuideStatus.BudgetExceeded;
            addressStatus = world.AdvanceCoveredAddresses(
                cursor,
                ReadOnlySpan<GridCoveredAddressGeneration>.Empty,
                output,
                lookupProbeLimit: 0,
                addressProbeLimit: addressBudget,
                outputLimit: 0,
                out int addressLookups,
                out int enumeratedAddresses,
                out _,
                out int addressOutputs);
            meter.TryConsumeCurrentNodeLookupProbes(
                checked(addressLookups + enumeratedAddresses + addressOutputs));
        }
        TryResolveRebaseCursorStatus(
            addressStatus,
            hasCandidate,
            best,
            out NavigationGuideStatus addressResult,
            out rebased);
        return addressResult;
    }

    internal static bool TryResolveRebaseCursorStatus(
        GridCoveredAddressCursorStatus cursorStatus,
        bool hasCandidate,
        NavigationCellAddress best,
        out NavigationGuideStatus status,
        out NavigationCellAddress rebased)
    {
        if (cursorStatus == GridCoveredAddressCursorStatus.Stale)
        {
            status = NavigationGuideStatus.Stale;
            rebased = default;
            return true;
        }
        if (cursorStatus == GridCoveredAddressCursorStatus.Complete)
        {
            status = hasCandidate
                ? NavigationGuideStatus.Success
                : NavigationGuideStatus.LocalRecoveryRequired;
            rebased = best;
            return true;
        }
        status = NavigationGuideStatus.Success;
        rebased = default;
        return false;
    }

    internal static NavigationGuideStatus ConsiderCandidate(
        GridWorld world, NavigationWorldGraph graph,
        NavigationFlowFieldPayload payload,
        TraversalMedium medium,
        Vector3d actualFootPosition,
        GridCoveredAddress candidate,
        ref GuideSampleWorkMeter meter,
        ref bool hasCandidate,
        ref Fixed64 bestDistance,
        ref NavigationCellAddress best)
    {
        // Covered generations originate from this graph's configuration index.
        if (world.MayHaveOverlappingRegistrations)
        {
            var cell = new WorldVoxelIndex(world.SpawnToken, candidate.GridIndex, candidate.GridSpawnToken, candidate.VoxelIndex);
            var visibility = world.GetCellVisibility(cell, meter.GetCurrentNodeLookupAllowance(), out int probes);
            meter.TryConsumeCurrentNodeLookupProbes(probes);
            if (visibility == GridCellVisibility.ProbeLimitReached)
                return NavigationGuideStatus.BudgetExceeded;
            if (visibility == GridCellVisibility.Stale)
                return NavigationGuideStatus.Stale;
            if (visibility != GridCellVisibility.Visible)
                return NavigationGuideStatus.Success;
        }
        bool bound = graph.TryGetMapId(candidate.ConfigurationKey, candidate.GridIndex, candidate.GridSpawnToken, out string mapId);
        System.Diagnostics.Debug.Assert(bound, "The covered generation came from this immutable graph.");
        var address = new NavigationCellAddress(mapId, candidate.VoxelIndex);
        return ConsiderCandidateAddress(
            graph,
            payload,
            medium,
            actualFootPosition,
            address,
            ref meter,
            ref hasCandidate,
            ref bestDistance,
            ref best);
    }

    internal static NavigationGuideStatus ConsiderCandidateAddress(
        NavigationWorldGraph graph,
        NavigationFlowFieldPayload payload,
        TraversalMedium medium,
        Vector3d actualFootPosition,
        NavigationCellAddress address,
        ref GuideSampleWorkMeter meter,
        ref bool hasCandidate,
        ref Fixed64 bestDistance,
        ref NavigationCellAddress best)
    {
        if (!meter.TryConsumePrismChecks(1))
            return NavigationGuideStatus.BudgetExceeded;
        bool foundPrism = graph.TryGetSeamPrism(address, out GridCellPrism prism);
        System.Diagnostics.Debug.Assert(foundPrism,
            "covered-address candidates retain their graph-owned configuration prism");
        if (!prism.Contains(actualFootPosition)
            || !graph.TryGetNodeRef(address, out NavigationNodeRef node)
            || !graph.TryGetNodeState(node, medium, out NavigationNodeState state)
            || !state.IsPresent)
        {
            return NavigationGuideStatus.Success;
        }
        NavigationFlowNodeLookupStatus lookup = TryGetNode(
            payload,
            address,
            medium,
            ref meter,
            out _);
        if (lookup != NavigationFlowNodeLookupStatus.Success)
        {
            return MapNodeLookupStatus(lookup, required: false);
        }
        if (!Vector3d.TryGetDistance(
                actualFootPosition,
                state.FootAnchor,
                out Fixed64 distance))
        {
            return NavigationGuideStatus.CostOverflow;
        }
        SelectNearestCandidate(
            distance,
            address,
            ref hasCandidate,
            ref bestDistance,
            ref best);
        return NavigationGuideStatus.Success;
    }

    internal static void SelectNearestCandidate(
        Fixed64 candidateDistance,
        NavigationCellAddress candidate,
        ref bool hasCandidate,
        ref Fixed64 bestDistance,
        ref NavigationCellAddress best)
    {
        if (!hasCandidate
            || candidateDistance < bestDistance
            || (candidateDistance == bestDistance && candidate.CompareTo(best) < 0))
        {
            hasCandidate = true;
            bestDistance = candidateDistance;
            best = candidate;
        }
    }
}
