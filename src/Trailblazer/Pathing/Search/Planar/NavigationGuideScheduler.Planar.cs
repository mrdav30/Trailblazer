//=======================================================================
// NavigationGuideScheduler.Planar.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <content>Uses the shared queue and cohort source pin for planar routes.</content>
internal sealed partial class NavigationGuideScheduler
{
    private NavigationPlanarRouteRequest _cohortPlanarQuery;
    private NavigationAgentProfile2D _cohortSideViewProfile;
    private NavigationPlanarRouteWork? _planarWork;
    private NavigationPlanarFlowContinuation? _planarContinuation;
    private long _planarGraphVersion;
    private NavigationPlanarRegionAdmission? _planarGoals;
    private bool _usePlanarGoals;
    private bool _multiplePlanarStarts;
    private bool _clearPlanarRemainder;
    private int _cancelCheck;

    // A region shares admission evidence only. Each builder still has to
    // resolve its own goal set and start a fresh reverse search.
    private bool HasPlanarContinuation => _planarGraphVersion != 0 && _cohortPlanarQuery.ArrivalRadius == 0;
    private NavigationPlanarFlowContinuation? PlanarContinuation =>
        !_flowReuseDisabled && HasPlanarContinuation ? _planarContinuation : null;

    private void ResetPlanarCohort()
    {
        if (HasPlanarContinuation)
        {
            _clearPlanarRemainder = true;
            _planarContinuation!.Reset();
        }
        _planarGraphVersion = 0;
        _usePlanarGoals = false;
    }

    internal NavigationGuideStatus SchedulePlanar(in NavigationPlanarRouteRequest query, PathAlgorithm algorithm,
        out NavigationGuideRequest? request, in NavigationAgentProfile2D sideViewProfile,
        ref NavigationAdmissionAttempt attempt)
    {
        request = null;
        long bytes = query.GetLogicalRetainedBytes(sideViewProfile);
        lock (_sync)
        {
            ChronicleGuard.ThrowIfDisposed(_closed, nameof(TrailblazerWorldContext));
            if (!TryAdmit(bytes, ref attempt))
                return NavigationGuideStatus.CapacityExceeded;
            NavigationGuideRequest candidate = sideViewProfile.Mode == NavigationMode2D.SideView
                ? new NavigationSideViewGuideRequest(this, algorithm, query, sideViewProfile)
                : new NavigationTopDownGuideRequest(this, algorithm, query);
            candidate.IsSteering = attempt.Steering;
            Enqueue(candidate, bytes);
            request = candidate;
            return NavigationGuideStatus.Pending;
        }
    }

    private void ClearPlanarRemainder()
    {
        if (!_clearPlanarRemainder)
            return;
        LastFrameOperationCount++;
        _clearPlanarRemainder = !_context.Pathing.NavigationFlowAdmissionGate.ClearPlanarRemainder(
            _planarContinuation!, ref _frameRemaining.NodeRemaining);
    }

    private void BeginPlanar(NavigationGuideRequest request, INavigationPlanarGuideRequest planar)
    {
        var pathing = _context.Pathing;
        var world = _context.World;
        bool skipped = false;
        if (request.Algorithm == PathAlgorithm.FlowField)
        {
            long mismatch = PlanarMismatchVersion(request, planar);
            _planarWork = pathing.NavigationFlowAdmissionGate.BeginScheduledPlanar(world, planar.PlanarQuery,
                out skipped, planar.SideViewProfile, mismatch);
        }
        else
            _planarWork = pathing.NavigationAStarAdmissionGate.BeginScheduledPlanar(world, planar.PlanarQuery, planar.SideViewProfile);

        if (skipped)
            Complete(request, NavigationGuideStatus.Pending);
        else if (_planarWork == null)
            RejectGraphAdmission(request, NavigationGuideStatus.CapacityExceeded);
        else
        {
            if (_planarWork.Status == NavigationGuideStatus.Pending)
                BindPlanarAdmission(planar, _planarWork.GraphVersion, request.Algorithm);
            SetPhase(NavigationGuideRequestPhase.Admission);
        }
    }

    private void BindPlanarAdmission(INavigationPlanarGuideRequest planar, long graphVersion, PathAlgorithm algorithm)
    {
        _usePlanarGoals = false;
        bool region = planar.PlanarQuery.ArrivalRadius != 0;
        if (_flowReuseDisabled || (region ? _cohortCount < 2 : !_multiplePlanarStarts))
            return;

        // A follower cannot refresh the evidence owned by a previous builder.
        // A new regional builder always checks the entire destination, so it
        // can replace that evidence. An exact search keeps its original frontier.
        if (region && _sharedAdmission)
        {
            _usePlanarGoals = _planarGraphVersion == graphVersion
                && _source.AStar!.Payload.GuidePoints[0].Address.MapId == planar.PlanarQuery.Start.MapId
                && HasPlanarHeadroom(planar, algorithm);
            return;
        }

        if ((!region && _planarGraphVersion != 0 && _planarGraphVersion != graphVersion)
            || (!_sharedAdmission && !HasPlanarHeadroom(planar, algorithm)))
        {
            _flowReuseDisabled = true;
            return;
        }
        _planarGraphVersion = graphVersion;
        if (!region)
            _planarContinuation ??= new NavigationPlanarFlowContinuation();
        else
        {
            _planarGoals ??= new NavigationPlanarRegionAdmission();
            _usePlanarGoals = true;
        }
    }

    // A match and a promotion always re-admit. When the pin fills the
    // last slot, keep ordinary pacing even for a known mismatch.
    private long PlanarMismatchVersion(NavigationGuideRequest request, INavigationPlanarGuideRequest planar) =>
        _sharedAdmission && !_flowReuseDisabled && request.PlanarStartVersion != 0
            && request.PlanarStartVersion == _planarGraphVersion
            && planar.PlanarQuery.Start != _source.AStar!.Payload.GuidePoints[0].Address
            && HasPlanarHeadroom(planar, request.Algorithm)
            ? _planarGraphVersion : 0;

    private bool HasPlanarHeadroom(INavigationPlanarGuideRequest planar, PathAlgorithm algorithm)
    {
        var limits = _context.Settings.QueryLimits;
        int capacity = algorithm == PathAlgorithm.FlowField
            ? limits.FlowWorkspaceNodeCapacity : limits.AStarWorkspaceNodeCapacity;
        int nodes = System.Math.Min(capacity, planar.PlanarQuery.Budget.MaxExpandedNodes);
        // The workspace already bounds twice the node capacity for its index.
        int points = planar.SideViewProfile.Mode == NavigationMode2D.SideView ? checked(nodes * 2 - 1) : nodes;
        var cache = _context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        return nodes > 0 && cache.HasPlanarHeadroom(FrozenReaderCount(),
            NavigationPlanarGuidePayload.MeasureBytes(points, planar.PlanarQuery.AllowTransitions ? nodes - 1 : 0,
                regional: planar.PlanarQuery.ArrivalRadius != 0));
    }

    // Only after a complete fan-out can we account for every reader.
    // Inspect one entry per scheduler operation on cancellation, never
    // scan inside Dispose. The cancelled ticket has dropped its own start.
    private void CheckCancelledPublisher(NavigationPlanarRouteWork work)
    {
        var next = _cohort[_cancelCheck++]!;
        bool pending = next.Status == NavigationGuideStatus.Pending;
        if (pending && ((INavigationPlanarGuideRequest)next).PlanarQuery.Start == work.Start)
        {
            _cancelCheck = 0;
            return;
        }
        if (_cancelCheck < _cohortCount && (!pending || _cohortPending > 1))
            return;

        _cancelCheck = 0;
        var continuation = PlanarContinuation!;
        if (continuation.HasStop)
            ReleaseActiveWork();
        else
            continuation.YieldRequested = true;
    }

    // True means the continuation is still active and may need to yield on a drained slice.
    private bool AdvancePlanar(NavigationGuideRequest request, INavigationPlanarGuideRequest planar)
    {
        var work = _planarWork!;
        if (_cancelCheck != 0)
        {
            CheckCancelledPublisher(work);
            return false;
        }
        if (_phase == NavigationGuideRequestPhase.Publication)
            return PublishPlanar(request, planar, work);
        var continuation = PlanarContinuation;
        work.Advance(ref _frameRemaining, out long blockedBytes, endpointOnly: _sharedAdmission, continuation,
            request.IsSteering ? _context.Pathing.NavigationAStarAdmissionGate.PayloadCache : null,
            _usePlanarGoals ? _planarGoals : null);
        if (continuation?.YieldRequested == true && (continuation.HasStop || work.Status != NavigationGuideStatus.Pending))
        {
            continuation.YieldRequested = false;
            ReleaseActiveWork();
            return false;
        }
        if (work.Status == NavigationGuideStatus.Success)
            SetPhase(NavigationGuideRequestPhase.Publication);
        else if (work.Status != NavigationGuideStatus.Pending)
        {
            FinishPublication(request, work.Status, blockedBytes);
            return false;
        }
        else if (work.AdmissionComplete)
            SetPhase(NavigationGuideRequestPhase.Search);
        return true;
    }

    private bool PublishPlanar(NavigationGuideRequest request, INavigationPlanarGuideRequest planar,
        NavigationPlanarRouteWork work)
    {
        if (_sharedAdmission)
        {
            var checkout = CheckoutPlanar(planar);
            if (checkout == NavigationGuideStatus.Pending)
                request.PlanarStartVersion = work.GraphVersion;
            Complete(request, checkout);
            return false;
        }
        var cache = _context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        bool retain = PlanarContinuation?.HasStop == true && (_cohortPending > 1 || request.Owner != this);
        var status = work.PublishPin(cache, ref _frameRemaining, out var pin, out long blockedBytes, retain);
        if (status == NavigationGuideStatus.Pending)
            return true;
        if (status != NavigationGuideStatus.Success)
        {
            FinishPublication(request, status, blockedBytes);
            return false;
        }
        if (!retain && HasPlanarContinuation)
        {
            _planarContinuation!.Reset();
            _planarGraphVersion = 0;
        }
        _source.AStar = pin;
        PublishLeader(request);
        return false;
    }

    private NavigationGuideStatus CheckoutPlanar(INavigationPlanarGuideRequest request)
    {
        _source.Transfer = _cohortPending == 1;
        var pathing = _context.Pathing;
        var status = pathing.NavigationAStarAdmissionGate.PayloadCache.TryCheckoutPlanarGuide(
            pathing.NavigationGraphStore, _source, request.PlanarQuery.Start, out var guide);
        if (status == NavigationGuideStatus.Success)
            request.PlanarGuide = guide;
        return status;
    }

    internal bool TryTakePlanarGuide<T>(T request, out NavigationGuideLease guide)
        where T : NavigationGuideRequest, INavigationPlanarGuideRequest
    {
        lock (_sync)
        {
            guide = default;
            if (request.Owner != this || request.PlanarGuide is not NavigationGuideLease candidate)
                return false;
            request.Status = IsWorldCurrent(request) ? candidate.Status : NavigationGuideStatus.Stale;
            bool transferred = request.Status == NavigationGuideStatus.Success;
            if (transferred)
            {
                guide = candidate;
                request.PlanarGuide = null;
            }
            Release(request);
            return transferred;
        }
    }
}
