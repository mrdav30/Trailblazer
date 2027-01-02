//=======================================================================
// NavigationGuideScheduler.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Owns a bounded FIFO and one single-item gate continuation across both search families.</summary>
internal sealed partial class NavigationGuideScheduler
{
    private readonly object _sync = new();
    private readonly TrailblazerWorldContext _context;
    private readonly NavigationSchedulingSettings _settings;
    private NavigationGuideRequest? _first;
    private NavigationGuideRequest? _last;
    private NavigationGuideRequest? _active;
    // First unvisited ticket. Only visited tickets can complete, and Release
    // unlinks a cancelled ticket under the same lock before we can visit it.
    private NavigationGuideRequest? _scan;
    private NavigationAcquisitionSlice _frameRemaining;
    private int _count;
    private long _descriptorBytes;
    private bool _closed;
    private NavigationAStarBatchWork _aStarWork;
    private NavigationFlowBatchWork _flowWork;
    private readonly NavigationGuideRequest?[] _cohort;
    private readonly NavigationCohortSource _source = new();
    private PathQuery _cohortQuery;
    private NavigationGuideRequestFlavor _cohortFlavor;
    private int _cohortCount;
    private int _cohortPending;
    private int _nextBuild;
    private int _fanout;
    private int _clearIndex;
    private bool _grouping;
    private bool _sharing;
    private bool _sharedAdmission;
    private long _submissionSequence;
    private long _freezeSequence;
    private NavigationRegionWindow? _regions;
    private ulong _cohortWorldSequence;
    private NavigationGuideRequestPhase _phase;

    internal NavigationGuideScheduler(TrailblazerWorldContext context)
    {
        _context = context;
        _settings = context.Settings.Scheduling;
        _cohort = new NavigationGuideRequest[_settings.MaxRetainedRequests];
    }

    internal int RetainedRequestCount
    {
        get { lock (_sync) return _count; }
    }

    internal long RetainedDescriptorBytes
    {
        get { lock (_sync) return _descriptorBytes; }
    }

    internal int LastFrameOperationCount { get; private set; }
    internal NavigationAcquisitionSlice LastFrameRemaining => _frameRemaining;
    /// <summary>Counted allowance spent, with lookup overruns saturated; not elapsed time or total atomic lookup probes.</summary>
    internal NavigationAcquisitionSlice LastFrameCountedWork => new(
        _settings.LookupStepLimit - _frameRemaining.LookupRemaining,
        _settings.EndpointCandidateStepLimit - _frameRemaining.EndpointCandidateRemaining,
        _settings.NodeStepLimit - _frameRemaining.NodeRemaining,
        _settings.EdgeStepLimit - _frameRemaining.EdgeRemaining,
        _settings.ConnectionStepLimit - _frameRemaining.ConnectionRemaining);

    internal NavigationGuideStatus Schedule(PathQuery query, out NavigationGuideRequest? request,
        NavigationGuideRequestFlavor flavor = NavigationGuideRequestFlavor.PublicGraph)
    {
        NavigationAdmissionAttempt direct = default;
        return Schedule(query, out request, flavor, ref direct);
    }

    internal NavigationGuideStatus Schedule(PathQuery query, out NavigationGuideRequest? request,
        NavigationGuideRequestFlavor flavor, ref NavigationAdmissionAttempt attempt)
    {
        request = null;
        if (!query.Agent.IsValid)
            return NavigationGuideStatus.InvalidProfile;
        long bytes = PathQueryBatchItem.GetLogicalRetainedBytes(query);
        lock (_sync)
        {
            ChronicleGuard.ThrowIfDisposed(_closed, nameof(TrailblazerWorldContext));
            if (!TryAdmit(bytes, ref attempt))
                return NavigationGuideStatus.CapacityExceeded;
            var candidate = new NavigationGuideRequest(this, query) { Flavor = flavor, IsSteering = attempt.Steering };
            Enqueue(candidate, bytes);
            request = candidate;
            return NavigationGuideStatus.Pending;
        }
    }

    private bool HasRequestCapacity(long bytes) => _count < _settings.MaxRetainedRequests
        && bytes <= _settings.MaxRetainedDescriptorBytes - _descriptorBytes;

    private void Enqueue(NavigationGuideRequest request, long bytes)
    {
        _submissionSequence = NavigationGenerationCounter.Advance(_submissionSequence,
            "The scheduled request sequence is exhausted.");
        request.SubmissionSequence = _submissionSequence;
        request.Previous = _last;
        if (_last == null)
            _first = request;
        else
            _last.Next = request;
        _last = request;
        _scan ??= request;
        _count++;
        _descriptorBytes += bytes;
    }

    internal void Advance()
    {
        lock (_sync)
        {
            _frameRemaining = new NavigationAcquisitionSlice(_settings.LookupStepLimit,
                _settings.EndpointCandidateStepLimit, _settings.NodeStepLimit,
                _settings.EdgeStepLimit, _settings.ConnectionStepLimit);
            LastFrameOperationCount = 0;
            _regions?.CheckPublication(_context);
            GrantValidationTurns();
            GrantAdmissionTurns();
            while (LastFrameOperationCount < _settings.OperationStepLimit)
            {
                if (_grouping && ShouldDiscoverMember())
                {
                    LastFrameOperationCount++;
                    NavigationGuideRequest? candidate = _scan;
                    if (candidate == null || !CanJoin(candidate))
                    {
                        _grouping = false;
                        continue;
                    }
                    _scan = candidate.Next;
                    AddMember(candidate);
                    continue;
                }
                if (_active == null)
                {
                    if (_cohortCount != 0)
                    {
                        LastFrameOperationCount++;
                        if (_sharing && _fanout < _cohortCount && !_source.IsEmpty)
                        {
                            NavigationGuideRequest member = _cohort[_fanout++]!;
                            if (member.Owner == this && member.Status == NavigationGuideStatus.Pending
                                && member.Phase != NavigationGuideRequestPhase.WaitingForCapacity)
                                Activate(member, shared: true);
                            continue;
                        }
                        if (_sharing)
                        {
                            _source.Dispose();
                            _sharing = false;
                        }
                        if (_nextBuild < _cohortCount)
                        {
                            NavigationGuideRequest member = _cohort[_nextBuild++]!;
                            if (member.Owner == this && member.Status == NavigationGuideStatus.Pending
                                && member.Phase != NavigationGuideRequestPhase.WaitingForCapacity)
                                Activate(member);
                            continue;
                        }
                        if (_clearIndex < _cohortCount)
                        {
                            _cohort[_clearIndex]!.InCohort = false;
                            _cohort[_clearIndex++] = null;
                            continue;
                        }
                        ResetCohortState();
                        continue;
                    }
                    if (ProbeCapacity())
                        continue;
                    _checkedFlow = _checkedAStar = false;
                    NavigationGuideRequest? queued = _scan;
                    if (queued == null)
                    {
                        ClearPlanarRemainder();
                        break;
                    }
                    // Every inspected ticket costs one operation. Never restart at a retained prefix.
                    LastFrameOperationCount++;
                    _scan = queued.Next;
                    if (_regions is { Horizon: > 0 } && queued.SubmissionSequence > _regions.Horizon)
                        _regions.Reset();
                    _cohortQuery = queued.Query;
                    if (queued is INavigationPlanarGuideRequest planarQuery)
                    {
                        _cohortPlanarQuery = planarQuery.PlanarQuery;
                        _cohortSideViewProfile = planarQuery.SideViewProfile;
                    }
                    _cohortFlavor = queued.Flavor;
                    _cohortWorldSequence = _context.World.ChangeSequence;
                    _freezeSequence = _submissionSequence;
                    AddMember(queued);
                    // The frozen tail cannot grow. When it starts empty
                    // there is no candidate to inspect on the next turn.
                    _grouping = _scan != null;
                    continue;
                }

                LastFrameOperationCount++;
                NavigationGuideRequest request = _active;
                if (!IsWorldCurrent(request))
                {
                    Complete(request, NavigationGuideStatus.Stale);
                    continue;
                }
                bool flow = request.Algorithm == PathAlgorithm.FlowField;
                NavigationAcquisitionSlice before = _frameRemaining;
                NavigationGuideRequestPhase phase = _phase;
                if (request is INavigationPlanarGuideRequest planar)
                {
                    if (AdvancePlanar(request, planar) && _phase == phase && _frameRemaining.HasSameRemaining(before))
                        break;
                    continue;
                }
                if (phase == NavigationGuideRequestPhase.Direct)
                {
                    NavigationRayStatus direct = (request.Query.Traversal.TargetMedia
                        & NavigationCell.ToMedia(request.Query.Traversal.StartMedium)) == 0
                        ? NavigationRayStatus.Blocked
                        : _context.Guides.TryGetDirectHeading(request.Query, request.Query.Start.Position, out _);
                    if (direct == NavigationRayStatus.Success)
                    {
                        request.MarkDirect();
                        Complete(request, NavigationGuideStatus.Success);
                        continue;
                    }

                    var failure = NavigationGuideStatusMapper.DirectFailure(direct,
                        request.Flavor != NavigationGuideRequestFlavor.NavigatorDirectOnly);
                    if (failure == NavigationGuideStatus.LocalRecoveryRequired)
                        BeginGraph(request);
                    else
                    {
                        if (direct == NavigationRayStatus.CapacityExceeded)
                            request.MarkImpossible();
                        Complete(request, failure);
                    }
                    continue;
                }
                if (phase == NavigationGuideRequestPhase.Admission)
                {
                    if (flow)
                    {
                        _flowWork.AdvanceAdmission(ref _frameRemaining, _regions?.Selected);
                        if (_flowWork.IsAdmissionComplete)
                            SetPhase(NavigationGuideRequestPhase.Search);
                    }
                    else
                    {
                        _aStarWork.AdvanceAdmission(ref _frameRemaining, _regions?.Selected);
                        if (_aStarWork.IsAdmissionComplete)
                            SetPhase(NavigationGuideRequestPhase.Search);
                    }
                }
                else if (phase == NavigationGuideRequestPhase.Search)
                {
                    if (flow)
                    {
                        _flowWork.AdvanceSearch(0, ref _frameRemaining);
                        if (_flowWork.IsReadyToPublish(0))
                            SetPhase(NavigationGuideRequestPhase.Publication);
                    }
                    else
                    {
                        _aStarWork.AdvanceSearch(0, ref _frameRemaining);
                        if (_aStarWork.IsReadyToPublish(0))
                            SetPhase(NavigationGuideRequestPhase.Publication);
                    }
                }
                else
                {
                    Publish(request, flow);
                    continue;
                }
                if (_phase == phase && _frameRemaining.HasSameRemaining(before))
                    break;
            }
            ClearIdleRegions();
        }
    }

    private void ClearIdleRegions()
    {
        if (_scan == null && _cohortPending == 0 && _regions is { Horizon: > 0 })
            _regions.Reset();
    }

    private bool ShouldDiscoverMember()
    {
        // Confirm a follower before starting, and look ahead before the last
        // known reader can take the source pin. Cancellation can remove either.
        if (_cohortPending < 2)
            return true;

        // Keep short waves together even at one operation per frame. Use the
        // minimum cold spatial build (activation, admission, search, publication)
        // as the floor. Gaps can overestimate the tail. Late orders cannot.
        if (_nextBuild == 0)
        {
            const int coldBuildOperations = 4;
            return _scan == null || _freezeSequence - _scan.SubmissionSequence
                < System.Math.Max(coldBuildOperations, _settings.OperationStepLimit);
        }

        // A coverage miss is still pending. Offer the current field to the
        // rest of the frozen cohort before promoting the oldest miss.
        return _sharing && _fanout == _cohortCount && !_source.IsEmpty;
    }

    private bool CanJoin(NavigationGuideRequest candidate) =>
        candidate.SubmissionSequence <= _freezeSequence
        && candidate.Flavor == _cohortFlavor && MatchesCohort(candidate);

    private void Activate(NavigationGuideRequest request, bool shared = false)
    {
        _active = request;
        _sharedAdmission = shared;
        _source.Transfer = _cohortPending == 1;
        if (!IsWorldCurrent(request))
        {
            Complete(request, NavigationGuideStatus.Stale);
            return;
        }
        if (request.Flavor is NavigationGuideRequestFlavor.NavigatorDirectFirst or NavigationGuideRequestFlavor.NavigatorDirectOnly
            && !request.DirectChecked)
        {
            request.DirectChecked = true;
            SetPhase(NavigationGuideRequestPhase.Direct);
            return;
        }
        BeginGraph(request);
    }

    private void BeginGraph(NavigationGuideRequest request)
    {
        if (request is INavigationPlanarGuideRequest planar)
        {
            BeginPlanar(request, planar);
            return;
        }
        if (request.Algorithm == PathAlgorithm.FlowField)
        {
            // A follower only needs its own endpoints to check a published field.
            // A promoted builder needs the full ordered region, even on a cold restart.
            if (!_sharedAdmission && request.Query.ArrivalRadius.HasValue)
                DropProof(request);
            NavigationFlowQueryStatus status = _context.Pathing.NavigationFlowAdmissionGate.Begin(request.Query, out _flowWork,
                scheduled: true, sharedSource: _sharedAdmission ? _source : null,
                ticket: _cohortCount > 1 && !_flowReuseDisabled ? request : null,
                controller: request.IsSteering ? request : null);
            if (status != NavigationFlowQueryStatus.Pending)
            {
                RejectGraphAdmission(request, NavigationGuideStatusMapper.ToPublic(status));
                return;
            }
        }
        else
        {
            NavigationAStarQueryStatus status = _context.Pathing.NavigationAStarAdmissionGate.Begin(request.Query, out _aStarWork,
                _sharedAdmission ? _source : null, request.IsSteering ? request : null);
            if (status != NavigationAStarQueryStatus.Pending)
            {
                RejectGraphAdmission(request, NavigationGuideStatusMapper.ToPublic(status));
                return;
            }
        }
        SelectRegion(request);
        SetPhase(NavigationGuideRequestPhase.Admission);
    }

    private void SelectRegion(NavigationGuideRequest request)
    {
        // Different starts can occupy separate cohorts. Never extend the
        // original submission horizon as later groups reach admission.
        if (request.Query.ArrivalRadius.HasValue && !_resuming
            && request.Query.End.MapId != null && !request.Query.AllowTransitions
            && request.Query.Traversal.StartMedium == TraversalMedium.Solid
            && (_regions is { Horizon: > 0 } window
                ? request.SubmissionSequence <= window.Horizon
                : _scan != null || _cohortPending > 1))
        {
            _regions ??= new NavigationRegionWindow();
            _regions.Select(request.Query, _freezeSequence);
        }
    }

    private void RejectGraphAdmission(NavigationGuideRequest request, NavigationGuideStatus status)
    {
        // A direct ray can run without batch storage. Only diagnose an
        // oversized descriptor when a graph gate actually refused it.
        if (DescriptorBytes(request) > _context.Settings.QueryLimits.MaxBatchDescriptorBytes)
            request.MarkImpossible();
        Complete(request, status);
    }

    private void Publish(NavigationGuideRequest request, bool flow)
    {
        NavigationGuideStatus status;
        if (flow)
        {
            _flowWork.PublishReadyPrefix(1);
            NavigationFlowQueryStatus resultStatus = _flowWork.GetStatus(0);
            status = resultStatus == NavigationFlowQueryStatus.Pending
                ? NavigationGuideStatus.Pending : NavigationGuideStatusMapper.ToPublic(resultStatus);
            if (status == NavigationGuideStatus.Success)
            {
                NavigationFlowQueryResult payload = _flowWork.TakeResult(0);
                if (_sharedAdmission)
                    status = CreateFlowGuide(request, payload);
                else
                {
                    _source.Flow = payload.PayloadLease;
                    _source.HasFlow = true;
                    _source.Origin = payload.ResolvedOrigin;
                }
            }
        }
        else
        {
            _aStarWork.PublishReadyPrefix(1);
            NavigationAStarQueryStatus resultStatus = _aStarWork.GetStatus(0);
            status = resultStatus == NavigationAStarQueryStatus.Pending
                ? NavigationGuideStatus.Pending : NavigationGuideStatusMapper.ToPublic(resultStatus);
            if (status == NavigationGuideStatus.Success)
            {
                NavigationAStarPayloadLease payload = _aStarWork.TakeResult(0);
                if (_sharedAdmission)
                    status = CreateAStarGuide(request, payload);
                else
                    _source.AStar = payload;
            }
        }
        if (!_sharedAdmission && status == NavigationGuideStatus.Success)
        {
            PublishLeader(request);
            return;
        }
        long blocked = status == NavigationGuideStatus.CapacityExceeded
            ? flow ? _flowWork.BlockedReservation : _aStarWork.BlockedPayloadBytes : 0;
        FinishPublication(request, status, blocked);
    }

    private void Complete(NavigationGuideRequest request, NavigationGuideStatus status)
    {
        if (status != NavigationGuideStatus.Pending)
            CompleteMember(request, status);
        ReleaseActiveWork();
    }

    private void CompleteMember(NavigationGuideRequest request, NavigationGuideStatus status)
    {
        if (request.Owner != this)
            return;
        DropProof(request);
        request.Status = status;
        request.Phase = NavigationGuideRequestPhase.Completed;
        _cohortPending--;
    }

    private void PublishLeader(NavigationGuideRequest request)
    {
        // The leader's admitted result is the pin. Finish the gate before follower admission.
        ReleaseActiveWork();
        _sharing = true;
        _fanout = _nextBuild;
        if (request.Owner == this)
            CompleteMember(request, request is INavigationPlanarGuideRequest planar
                ? CheckoutPlanar(planar) : CheckoutSpatialLeader(request));
    }

    private NavigationGuideStatus CheckoutSpatialLeader(NavigationGuideRequest request)
    {
        _source.Transfer = _cohortPending == 1;
        NavigationWorldGraphStore store = _context.Pathing.NavigationGraphStore;
        if (request.Algorithm == PathAlgorithm.FlowField)
        {
            NavigationFlowFieldPayloadCache cache = _context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
            if (_source.Flow.TryGetPayload(out NavigationFlowFieldPayload payload) != NavigationFlowFieldStatus.Success)
                return NavigationGuideStatus.Stale;
            NavigationFlowFieldStatus status = cache.TryCheckoutShared(store, store.Current, payload.Key,
                _source.Origin, _source, null, out NavigationFlowFieldPayloadLease lease, out _, preserveSourceProof: true, transferIfProofFull: request.IsSteering);
            return status == NavigationFlowFieldStatus.Success
                ? CreateFlowGuide(request, new NavigationFlowQueryResult(_source.Origin, lease))
                : NavigationGuideStatusMapper.ToPublic(status);
        }
        NavigationAStarPayloadCache aStarCache = _context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        NavigationAStarQueryStatus aStarStatus = aStarCache.TryCheckoutShared(store, store.Current,
            _source.AStar!.Payload.Key, _source, null, out NavigationAStarPayloadLease? aStarLease, preserveSourceProof: true, transferIfProofFull: request.IsSteering);
        return aStarStatus == NavigationAStarQueryStatus.Success
            ? CreateAStarGuide(request, aStarLease!) : NavigationGuideStatusMapper.ToPublic(aStarStatus);
    }

    private NavigationGuideStatus CreateAStarGuide(NavigationGuideRequest request, NavigationAStarPayloadLease payload)
    {
        // Publication holds the scheduler lock and has retained this Pending owner's interest.
        NavigationGuideStatus status = _context.Pathing.NavigationAStarAdmissionGate.PayloadCache.TryCreatePublicGuide(
            _context.Pathing.NavigationGraphStore, payload, out NavigationGuideLease? lease);
        request.Guide = lease;
        return status;
    }

    private NavigationGuideStatus CreateFlowGuide(NavigationGuideRequest request, NavigationFlowQueryResult payload)
    {
        // Publication holds the scheduler lock and has retained this Pending owner's interest.
        using (payload)
        {
            NavigationGuideStatus status = _context.Pathing.NavigationFlowAdmissionGate.PayloadCache.TryCreateGuide(
                _context.Pathing.NavigationGraphStore, payload, out NavigationFlowFieldLease lease);
            if (status == NavigationGuideStatus.Success)
                request.FlowField = lease;
            return status;
        }
    }

    private void SetPhase(NavigationGuideRequestPhase phase)
    {
        _phase = phase;
        if (_active!.Owner == this)
            _active.Phase = phase;
    }

    private void AddMember(NavigationGuideRequest request)
    {
        if (request.Flavor is NavigationGuideRequestFlavor.TopDown or NavigationGuideRequestFlavor.SideView)
        {
            request.PlanarStartVersion = 0;
            if (!_multiplePlanarStarts && _cohortCount > 0 && request.Algorithm == PathAlgorithm.FlowField)
                _multiplePlanarStarts = ((INavigationPlanarGuideRequest)request).PlanarQuery.Start != _cohortPlanarQuery.Start;
        }
        _cohort[_cohortCount++] = request;
        _cohortPending++;
        request.InCohort = true;
        request.WorldChangeSequence = _cohortWorldSequence;
    }

    private void ClearCohort()
    {
        // The selection scan has already charged each slot; clearing only drops bounded references.
        for (int i = 0; i < _cohortCount; i++)
        {
            if (_cohort[i] != null)
                _cohort[i]!.InCohort = false;
            _cohort[i] = null;
        }
        ResetCohortState();
    }

    private void ResetCohortState()
    {
        _cohortCount = _cohortPending = _nextBuild = _fanout = _clearIndex = 0;
        _flowContinuation?.InvalidateFrontier();
        ResetPlanarCohort();
        _flowReuseDisabled = false;
        if (_proofSlots != null)
            System.Array.Clear(_proofSlots, 0, _proofSlots.Length);
        _cohortQuery = default;
        _multiplePlanarStarts = false;
        _cohortPlanarQuery = default;
        _cohortSideViewProfile = default;
        _grouping = _sharing = _resuming = false;
        _source.Dispose();
    }

    private bool MatchesCohort(NavigationGuideRequest request) =>
        request is INavigationPlanarGuideRequest planar
            ? _cohort[0]!.Algorithm == request.Algorithm
                && _cohortPlanarQuery.Matches(planar.PlanarQuery, requireStart: request.Algorithm == PathAlgorithm.AStar)
                && _cohortSideViewProfile == planar.SideViewProfile
            : _cohortQuery.Matches(request.Query, requireStart: _cohortQuery.Algorithm == PathAlgorithm.AStar);

    private void ReleaseActiveWork()
    {
        _regions?.EndAdmission();
        _aStarWork.Dispose();
        _flowWork.Dispose();
        _aStarWork = default;
        _flowWork = default;
        _planarWork?.Dispose();
        _planarWork = null;
        _cancelCheck = 0;
        _active = null;
    }

    internal bool TryTakeGuide(NavigationGuideRequest request, out NavigationGuideLease? result)
    {
        lock (_sync)
        {
            result = null;
            if (request.Owner != this || !request.Guide.HasValue)
                return false;
            request.Status = request.Guide.Value.Status;
            if (!IsWorldCurrent(request))
                request.Status = NavigationGuideStatus.Stale;
            if (request.Status == NavigationGuideStatus.Success)
            {
                result = request.Guide;
                request.Guide = null;
            }
            Release(request);
            return result.HasValue;
        }
    }

    internal bool TryTakeFlowField(NavigationGuideRequest request, out NavigationFlowFieldLease? result)
    {
        lock (_sync)
        {
            result = null;
            if (request.Owner != this || !request.FlowField.HasValue)
                return false;
            request.Status = request.FlowField.Value.Status;
            if (!IsWorldCurrent(request))
                request.Status = NavigationGuideStatus.Stale;
            if (request.Status == NavigationGuideStatus.Success)
            {
                result = request.FlowField;
                request.FlowField = null;
            }
            Release(request);
            return result.HasValue;
        }
    }

    private static long DescriptorBytes(NavigationGuideRequest request) =>
        request is INavigationPlanarGuideRequest planar
            ? planar.PlanarQuery.GetLogicalRetainedBytes(planar.SideViewProfile)
            : PathQueryBatchItem.GetLogicalRetainedBytes(request.Query);

    internal void Release(NavigationGuideRequest request)
    {
        lock (_sync)
        {
            if (request.Owner != this)
                return;
            if (request.Phase == NavigationGuideRequestPhase.WaitingForCapacity)
                UnlinkBlocked(request);
            else
            {
                Unlink(request, ref _first, ref _last);
                if (request.InCohort && request.Status == NavigationGuideStatus.Pending)
                    _cohortPending--;
            }
            if (_active == request && (_sharedAdmission
                || _phase is NavigationGuideRequestPhase.Direct or NavigationGuideRequestPhase.Admission))
                ReleaseActiveWork();
            else if (_active == request && PlanarContinuation != null && !_grouping && _fanout == _cohortCount)
                _cancelCheck = _nextBuild;
            if (_scan == request)
                _scan = request.Next;
            if (request.Status == NavigationGuideStatus.Pending)
                request.Status = NavigationGuideStatus.Cancelled;
            request.Phase = NavigationGuideRequestPhase.Completed;
            _descriptorBytes -= DescriptorBytes(request);
            request.Guide?.Dispose();
            request.FlowField?.Dispose();
            if (request is INavigationPlanarGuideRequest planar)
            {
                planar.PlanarGuide?.Dispose();
                planar.PlanarGuide = null;
                planar.PlanarQuery = default;
            }

            request.Guide = null;
            request.FlowField = null;
            _count--;
            DropProof(request);
            request.Owner = null;
            request.Previous = null;
            request.Next = null;
            request.Query = default;
            // An unfinished scan may still have a reader for a cancelled
            // leader's build. Otherwise release its gate and pin immediately.
            if (_cohortPending == 0 && (!_grouping || _scan == null || !CanJoin(_scan)))
            {
                ReleaseActiveWork();
                ClearCohort();
            }
            ClearIdleRegions();
        }
    }

    internal void Reset()
    {
        lock (_sync)
        {
            while (_validationFirst != null)
            {
                _validationFirst.ConnectorGuide.Dispose();
                ReleaseValidation(_validationFirst);
            }
            _validationTurn = true;
            while (_admissionFirst != null)
                ReleaseAdmission(_admissionFirst);
            _offeredSlots = 0;
            _offeredBytes = 0;
            _grantFirst = true;
            while (_aStarFirst != null)
                Release(_aStarFirst);
            while (_flowFirst != null)
                Release(_flowFirst);
            _preferFlow = _checkedAStar = _checkedFlow = false;
            for (NavigationGuideRequest? request = _first; request != null; request = _first)
                Release(request);
            ReleaseActiveWork();
            ClearCohort();
            _regions?.Reset();
        }
    }

    internal void Dispose()
    {
        lock (_sync)
        {
            _closed = true;
            Reset();
        }
    }

    private bool IsWorldCurrent(NavigationGuideRequest request) =>
        _context.World.IsActive && _context.World.ChangeSequence == request.WorldChangeSequence;
}
