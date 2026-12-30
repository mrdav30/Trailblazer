//=======================================================================
// TrailblazerGuideService.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <summary>
/// Context-owned API for actionable A* and flow-field guide acquisition.
/// </summary>
public sealed partial class TrailblazerGuideService
{
    private readonly TrailblazerWorldContext _context;
    private readonly NavigationGuideScheduler _scheduler;
    internal TrailblazerGuideService(TrailblazerWorldContext context)
    {
        _context = context;
        _scheduler = new NavigationGuideScheduler(context);
    }

    /// <summary>Queues immutable query intent for deterministic frame-spread acquisition.</summary>
    /// <remarks>Pending means accepted. Dispose the returned request or take its successful typed lease.
    /// Each context Simulate advances FIFO acquisition before host hooks, sharing counted-work and operation
    /// allowances across phases and requests. Several requests can complete in one frame.
    /// Contiguous compatible requests form a frozen cohort. Builds remain oldest-first; covered followers
    /// can complete before earlier uncovered members. Each result owns independent cursor and endpoint proof.
    /// Cancelling a building member preserves its original work while another frozen member remains interested.
    /// Queued intent observes the graph when activated. Any raw GridWorld change between activation and transfer
    /// makes the entire activated cohort stale. Completed unclaimed requests retain capacity; counted slices do not promise
    /// elapsed-time deadlines. An active acquisition holds its algorithm's gate, so a synchronous request of the
    /// same family can return CapacityExceeded until the scheduled acquisition completes or is disposed.</remarks>
    public NavigationGuideStatus Schedule(PathQuery query, out NavigationGuideRequest? request)
    {
        EnsureUsable();
        return _scheduler.Schedule(query, out request);
    }

    internal void AdvanceScheduled() => _scheduler.Advance();
    internal void ResetScheduled() => _scheduler.Reset();
    internal void DisposeScheduled() => _scheduler.Dispose();
    internal NavigationGuideScheduler Scheduler => _scheduler;

    internal bool IsAStarGoalFootValid(in PathQuery query, in NavigationGuideStep step, Vector3d foot)
    {
        var pathing = _context.Pathing;
        NavigationWorldGraphStore store = pathing.NavigationGraphStore;
        using var lease = store.TryAcquire();
        if (lease == null || !lease.Graph.TryGetSeamPrism(step.Address, out var prism))
            return false;
        if (step.Medium == TraversalMedium.Solid)
            return prism.Contains(foot) && GridCellGeometry.IsNavigationBodyAnchorValid(prism, foot, query.Agent.Shape.Radius,
                query.Agent.Shape.Height, default);
        if (!lease.Graph.AreaCatalog.TryGet(query.AreaPolicy, out NavigationAreaPolicy policy))
            return false;

        var meter = new GuideSampleWorkMeter(_context.Settings.GuideSampleBudget);
        return pathing.ImmediateRayWorkspace.RunRay(_context.World, store, lease.Graph, query.Agent,
            policy, step.Medium, foot, step.Position, NavigationRayChainConstraint.SourceOnly(step.Address),
            ref meter, NavigationRayEndpointAllowance.None)
            == NavigationGuideStatus.Success;
    }

    /// <summary>Proves one cost-neutral graph-direct surface heading.</summary>
    internal NavigationRayStatus TryGetDirectHeading(
        PathQuery query,
        Vector3d actualFoot,
        out Vector3d heading) =>
        TryGetDirectHeading(query, actualFoot, query.End.Position, out _, out heading);

    /// <summary>Proves the requested leg and selects an optional preferred endpoint within the same budget.</summary>
    internal NavigationRayStatus TryGetDirectHeading(
        PathQuery query,
        Vector3d actualFoot,
        Vector3d preferredTarget,
        out Vector3d target,
        out Vector3d heading,
        bool replacingGuide = false)
    {
        EnsureUsable();
        target = query.End.Position;
        heading = Vector3d.Zero;
        if (query.ArrivalRadius.HasValue)
            return NavigationRayStatus.Blocked;
        NavigationImmediateRayWorkspace immediate = _context.Pathing.ImmediateRayWorkspace;
        lock (immediate.SyncRoot)
        {
            NavigationWorldGraphStore store = _context.Pathing.NavigationGraphStore;
            using NavigationWorldGraphLease? lease = store.TryAcquire();
            // A later turn can borrow a snapshot. Repeating the same trace
            // cannot enlarge its fixed workspace.
            if (lease == null)
                return NavigationRayStatus.SnapshotUnavailable;
            NavigationWorldGraph graph = lease.Graph;
            if (graph.IsPlanarMap(query.Start.MapId) || graph.IsPlanarMap(query.End.MapId))
                return NavigationRayStatus.Blocked;
            if (!graph.AreaCatalog.TryGet(
                    query.AreaPolicy,
                    out NavigationAreaPolicy areaPolicy))
            {
                return NavigationRayStatus.Stale;
            }

            // An optional formation leg cannot establish reachability of the requested goal.
            // Prove the goal first, then spend only the remaining allowance on the offset.
            immediate.WorkMeter.Reset(query.Budget);
            ulong sequence = _context.World.ChangeSequence;
            NavigationRayStatus status = TraceDirectGoal(immediate, Request(target), sequence, query.Budget);
            if (status != NavigationRayStatus.Success)
                return status;
            if (preferredTarget != target)
            {
                status = TraceDirect(immediate, Request(preferredTarget));
                // A fallback is safe only while the snapshot that proved it is current.
                if (_context.World.ChangeSequence != sequence || !ReferenceEquals(graph, store.Current))
                    status = NavigationRayStatus.Stale;
                if (status == NavigationRayStatus.Stale)
                    return NavigationRayStatus.Stale;
                if (status == NavigationRayStatus.Success)
                    target = preferredTarget;
            }
            return ResolveDirectHeading(target, actualFoot, out heading);

            NavigationRayRequest Request(Vector3d end) => new(
                _context.World, store, graph, query.Agent, areaPolicy, query.Traversal.StartMedium,
                actualFoot, end, replacingGuide
                    ? NavigationRayEndpointAllowance.None
                    : NavigationRayEndpointAllowance.DirectStart);
        }
    }

    private static NavigationRayStatus TraceDirectGoal(NavigationImmediateRayWorkspace immediate,
        in NavigationRayRequest request, ulong sequence, in NavigationWorkBudget budget)
    {
        if (request.Medium != TraversalMedium.Solid)
            return TraceDirect(immediate, request);

        var memo = immediate.DirectMemo;
        if (memo.TryReuse(request, sequence, budget, immediate.WorkMeter))
            return NavigationRayStatus.Success;

        var status = TraceDirect(immediate, request);
        if (status == NavigationRayStatus.Success)
            memo.Remember(request, immediate.WorkMeter);
        return status;
    }

    private static NavigationRayStatus TraceDirect(NavigationImmediateRayWorkspace immediate, in NavigationRayRequest request)
    {
        NavigationRayWork ray = immediate.RayWork;
        ray.Begin(request);
        try
        {
            NavigationRayStatus status;
            do
            {
                status = ray.AdvanceDirect(immediate);
            }
            while (status == NavigationRayStatus.Pending);

            if (status == NavigationRayStatus.CertifiedObstruction)
                return NavigationRayStatus.Blocked;
            if (status == NavigationRayStatus.Success && !ray.Result.IsSemanticCostNeutral)
                return NavigationRayStatus.Blocked;
            return status;
        }
        finally
        {
            ray.Reset();
        }
    }

    /// <summary>
    /// Requests one graph-backed A* guide for immutable query intent.
    /// </summary>
    public NavigationGuideStatus RequestGuide(
        PathQuery query,
        out NavigationGuideLease? result)
    {
        EnsureUsable();
        result = null;

        if (query.Algorithm != PathAlgorithm.AStar)
        {
            return NavigationGuideStatus.Unsupported;
        }

        NavigationAStarAdmissionGate gate = _context.Pathing.NavigationAStarAdmissionGate;
        NavigationAStarQueryStatus beginStatus = gate.Begin(query, out NavigationAStarBatchWork work);
        if (beginStatus != NavigationAStarQueryStatus.Pending)
            return NavigationGuideStatusMapper.ToPublic(beginStatus);

        using (work)
        {
            while (!work.IsAdmissionComplete)
            {
                work.AdvanceAdmission(
                    query.Budget.MaxLookupProbes,
                    query.Budget.MaxEndpointCandidates);
            }

            while (!work.IsReadyToPublish(inputIndex: 0))
            {
                work.AdvanceSearch(
                    inputIndex: 0,
                    query.Budget.MaxLookupProbes,
                    nodeStepLimit: int.MaxValue,
                    query.Budget.MaxEvaluatedEdges,
                    query.Budget.MaxConnectionLegs);
            }

            work.PublishReadyPrefix(maximumCount: 1);
            NavigationAStarQueryStatus status = work.GetStatus(inputIndex: 0);
            if (status != NavigationAStarQueryStatus.Success)
                return NavigationGuideStatusMapper.ToPublic(status);

            NavigationAStarPayloadLease payloadLease = work.TakeResult(inputIndex: 0);
            return gate.PayloadCache.TryCreatePublicGuide(
                _context.Pathing.NavigationGraphStore,
                payloadLease,
                out result);
        }
    }

    /// <summary>
    /// Requests one graph-backed destination-centric flow field for immutable query intent.
    /// </summary>
    public NavigationGuideStatus RequestFlowField(
        PathQuery query,
        out NavigationFlowFieldLease? result)
    {
        EnsureUsable();
        result = null;

        if (!query.Agent.IsValid)
            return NavigationGuideStatus.InvalidProfile;
        if (query.Algorithm != PathAlgorithm.FlowField)
        {
            return NavigationGuideStatus.Unsupported;
        }

        NavigationFlowAdmissionGate gate = _context.Pathing.NavigationFlowAdmissionGate;
        NavigationFlowQueryStatus beginStatus = gate.Begin(query, out NavigationFlowBatchWork work);
        if (beginStatus != NavigationFlowQueryStatus.Pending)
            return NavigationGuideStatusMapper.ToPublic(beginStatus);

        using (work)
        {
            while (!work.IsAdmissionComplete)
            {
                work.AdvanceAdmission(
                    query.Budget.MaxLookupProbes,
                    query.Budget.MaxEndpointCandidates);
            }

            while (!work.IsReadyToPublish(inputIndex: 0))
            {
                work.AdvanceSearch(
                    inputIndex: 0,
                    query.Budget.MaxLookupProbes,
                    nodeStepLimit: int.MaxValue,
                    query.Budget.MaxEvaluatedEdges,
                    query.Budget.MaxConnectionLegs);
            }

            work.PublishReadyPrefix(maximumCount: 1);
            NavigationFlowQueryStatus status = work.GetStatus(inputIndex: 0);
            if (status != NavigationFlowQueryStatus.Success)
                return NavigationGuideStatusMapper.ToPublic(status);

            using NavigationFlowQueryResult flowResult = work.TakeResult(inputIndex: 0);
            NavigationGuideStatus guideStatus = gate.PayloadCache.TryCreateGuide(
                _context.Pathing.NavigationGraphStore,
                flowResult,
                out NavigationFlowFieldLease guide);
            if (guideStatus != NavigationGuideStatus.Success)
                return guideStatus;

            result = guide;
            return NavigationGuideStatus.Success;
        }
    }

    private void EnsureUsable()
    {
        if (_context.IsDisposed)
            throw new ObjectDisposedException(nameof(TrailblazerWorldContext));
        ChronicleGuard.ThrowIfTrue(
            !_context.World.IsActive,
            message: "TrailblazerGuideService is bound to an inactive GridWorld.");
    }

    internal static NavigationRayStatus ResolveDirectHeading(
        Vector3d destination,
        Vector3d actualFoot,
        out Vector3d heading)
    {
        heading = Vector3d.Zero;
        if (!Vector3d.TrySubtract(destination, actualFoot, out Vector3d delta))
            return NavigationRayStatus.CostOverflow;
        if (delta != Vector3d.Zero)
            heading = delta.Normalized;
        return NavigationRayStatus.Success;
    }

}
