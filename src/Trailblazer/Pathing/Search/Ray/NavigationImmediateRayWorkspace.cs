//=======================================================================
// NavigationImmediateRayWorkspace.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids;

namespace Trailblazer.Pathing;

/// <summary>Serializes synchronous callers over one fixed navigation-ray workspace.</summary>
internal sealed class NavigationImmediateRayWorkspace
{
    internal NavigationImmediateRayWorkspace(
        int mapCapacity,
        int pageCapacity,
        int componentCapacity,
        int coveredAddressCapacity,
        int traceIntervalCapacity)
    {
        SyncRoot = new object();
        var workspace = new NavigationRayWorkspace(
            mapCapacity,
            pageCapacity,
            componentCapacity,
            coveredAddressCapacity,
            traceIntervalCapacity);
        RayWork = new NavigationRayWork(workspace);
        WorkMeter = new NavigationWorkMeter(default);
        SourceOrdinals = new int[traceIntervalCapacity];
        MappingMemo = new NavigationRayMappingMemo();
        ObserveSlab = slab => RayWork.ObserveDirectSlab(this, slab);
    }

    internal object SyncRoot { get; }

    internal NavigationRayWork RayWork { get; }

    internal NavigationWorkMeter WorkMeter { get; }

    internal int[] SourceOrdinals { get; }

    internal NavigationRayMappingMemo MappingMemo { get; }

    internal NavigationDirectRayMemo DirectMemo { get; } = new();

    internal Func<GridTraceSlab, bool> ObserveSlab { get; }

    internal int UsedOrdinalCount;
    internal bool CertificateArmed;
    internal NavigationRayStatus DeferredStatus;

    internal NavigationGuideStatus RunRay(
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
        NavigationRayEndpointAllowance endpointAllowance = NavigationRayEndpointAllowance.StartPrefix,
        string? preferredMapId = null)
    {
        lock (SyncRoot)
        {
            NavigationWorkMeter rayMeter = WorkMeter;
            rayMeter.ResetForGuideSample(
                meter.GetCurrentNodeLookupAllowance(),
                meter.GetCursorLegScanAllowance(),
                meter.GetPortalCheckAllowance(),
                meter.GetPrismCheckAllowance(),
                meter.GetTraceIntervalAllowance());
            NavigationRayWork ray = RayWork;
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
                ulong sequence = world.ChangeSequence;
                if (endpointAllowance == NavigationRayEndpointAllowance.Motion && medium == TraversalMedium.Solid
                    && constraint.Kind == NavigationRayChainConstraintKind.Unrestricted
                    && ray.CoversInterior(rayMeter, preferredMapId, MappingMemo, sequence))
                    status = NavigationWorldGraphStore.IsSampleEpochCurrent(
                        ReferenceEquals(graph, store.Current), world.ChangeSequence, sequence)
                        ? NavigationRayStatus.Success : NavigationRayStatus.Stale;
                else
                {
                    do
                    {
                        status = ray.Advance(rayMeter);
                    }
                    while (status == NavigationRayStatus.Pending);
                }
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

    internal void ClearDirect()
    {
        Array.Clear(SourceOrdinals, 0, UsedOrdinalCount);
        UsedOrdinalCount = 0;
        CertificateArmed = false;
        DeferredStatus = NavigationRayStatus.Pending;
    }
}
