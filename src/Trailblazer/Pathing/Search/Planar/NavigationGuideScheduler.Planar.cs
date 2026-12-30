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
    private bool _multiplePlanarStarts;
    private bool _clearPlanarRemainder;
    private int _cancelCheck;

    private NavigationPlanarFlowContinuation? PlanarContinuation =>
        _flowReuseDisabled || _planarContinuation?.GraphVersion == 0 ? null : _planarContinuation;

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
            if (_planarWork?.Status == NavigationGuideStatus.Pending)
                BindPlanarContinuation(planar, _planarWork.GraphVersion);
        }
        else
            _planarWork = pathing.NavigationAStarAdmissionGate.BeginScheduledPlanar(world, planar.PlanarQuery, planar.SideViewProfile);

        if (skipped)
            DeferPlanar(request);
        else if (_planarWork == null)
            RejectGraphAdmission(request, NavigationGuideStatus.CapacityExceeded);
        else
            SetPhase(NavigationGuideRequestPhase.Admission);
    }

    private void BindPlanarContinuation(INavigationPlanarGuideRequest planar, long graphVersion)
    {
        if (!_multiplePlanarStarts || _flowReuseDisabled || planar.PlanarQuery.ArrivalRadius != 0)
            return;

        // All admissions in this cohort must describe one publication.
        // Keep a live pin separate from the next builder's headroom check.
        if ((PlanarContinuation is { } existing && existing.GraphVersion != graphVersion)
            || (!_sharedAdmission && !HasPlanarHeadroom(planar)))
        {
            _flowReuseDisabled = true;
            return;
        }
        _planarContinuation ??= new NavigationPlanarFlowContinuation();
        _planarContinuation.GraphVersion = graphVersion;
    }

    // A match and a promotion always re-admit. When the pin fills the
    // last slot, keep ordinary pacing even for a known mismatch.
    private long PlanarMismatchVersion(NavigationGuideRequest request, INavigationPlanarGuideRequest planar) =>
        _sharedAdmission && request.PlanarStartAdmitted && PlanarContinuation is { } continuation
            && planar.PlanarQuery.Start != _source.AStar!.Payload.GuidePoints[0].Address && HasPlanarHeadroom(planar)
            ? continuation.GraphVersion : 0;

    private bool HasPlanarHeadroom(INavigationPlanarGuideRequest planar)
    {
        int nodes = System.Math.Min(_context.Settings.QueryLimits.FlowWorkspaceNodeCapacity,
            planar.PlanarQuery.Budget.MaxExpandedNodes);
        // The workspace already bounds twice the node capacity for its index.
        int points = planar.SideViewProfile.Mode == NavigationMode2D.SideView ? checked(nodes * 2 - 1) : nodes;
        var cache = _context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        return nodes > 0 && cache.HasPlanarHeadroom(FrozenReaderCount(),
            NavigationPlanarGuidePayload.MeasureBytes(points, planar.PlanarQuery.AllowTransitions ? nodes - 1 : 0));
    }

    private void DeferPlanar(NavigationGuideRequest request)
    {
        request.PlanarStartAdmitted = true;
        Complete(request, NavigationGuideStatus.Pending);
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
            request.IsSteering ? _context.Pathing.NavigationAStarAdmissionGate.PayloadCache : null);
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
                DeferPlanar(request);
            else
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
        if (!retain)
            _planarContinuation?.Reset();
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
