//=======================================================================
// NavigationQueryAdmissionWork.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids;

namespace Trailblazer.Pathing;

/// <summary>Resolves one spatial query against an exact leased graph generation.</summary>
internal sealed class NavigationQueryAdmissionWork : IDisposable
{
    private enum Stage : byte
    {
        ResolvePolicy = 0,
        ResolveStart = 1,
        ResolveEnd = 2,
        ReplayRegion = 3
    }

    private readonly NavigationEndpointWorkspace _workspace;
    private readonly GridWorld _world;
    private readonly PathAlgorithm _expectedAlgorithm;
    private readonly NavigationRayWork _rayWork;
    private readonly NavigationEndpointResolutionWork _endpointWork;
    private NavigationWorldGraphLease? _lease;
    private NavigationAreaPolicy? _areaPolicy;
    private PathQuery _query;
    private TraversalMedium _startMedium;
    private TraversalMedia _targetMedia;
    private NavigationResolvedEndpoint _start;
    private Stage _stage;
    private bool _endpointActive;
    private bool _active;
    private ulong _worldChangeSequence;
    private bool _requiresWorldStamp;

    internal NavigationQueryAdmissionWork(
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationEndpointWorkspace workspace,
        NavigationRayWorkspace rayWorkspace,
        PathAlgorithm expectedAlgorithm)
    {
        ChronicleGuard.ThrowIfNull(world, nameof(world));
        ChronicleGuard.ThrowIfNull(store, nameof(store));
        ChronicleGuard.ThrowIfNull(workspace, nameof(workspace));
        ChronicleGuard.ThrowIfNull(rayWorkspace, nameof(rayWorkspace));
        _workspace = workspace;
        _world = world;
        _expectedAlgorithm = expectedAlgorithm;
        _rayWork = new NavigationRayWork(rayWorkspace);
        _endpointWork = new NavigationEndpointResolutionWork(
            world,
            store,
            Meter,
            workspace,
            rayWorkspace,
            _rayWork);
    }

    internal void Begin(
        NavigationWorldGraphLease lease,
        PathQuery query,
        TraversalMedium startMedium,
        TraversalMedia targetMedia)
    {
        ChronicleGuard.ThrowIfNull(lease, nameof(lease));
        ChronicleGuard.ThrowIfTrue(
            _active,
            message: "The query admission work is already active.");
        _active = true;
        _lease = lease;
        _query = query;
        _workspace.Reset();
        Meter.Reset(query.Budget);
        _areaPolicy = null;
        _start = default;
        _worldChangeSequence = _world.ChangeSequence;
        _startMedium = startMedium;
        _targetMedia = targetMedia;
        _stage = Stage.ResolvePolicy;
        _endpointActive = false;
        _requiresWorldStamp = false;
        Status = NavigationQueryAdmissionStatus.Pending;
        if (!query.Agent.IsValid)
            Finish(NavigationQueryAdmissionStatus.InvalidProfile);
        else if (query.Algorithm != _expectedAlgorithm)
            Finish(NavigationQueryAdmissionStatus.Unsupported);
        else if (!NavigationCell.IsKnownMedium(startMedium))
            Finish(NavigationQueryAdmissionStatus.InvalidStart);
        else if (targetMedia == TraversalMedia.None
            || (targetMedia & ~NavigationCell.KnownMedia) != 0)
        {
            Finish(NavigationQueryAdmissionStatus.InvalidEnd);
        }
        else if ((query.Agent.AllowedMedia & NavigationCell.ToMedia(startMedium)) == 0
            || (targetMedia & ~query.Agent.AllowedMedia) != 0)
        {
            Finish(NavigationQueryAdmissionStatus.InvalidProfile);
        }
        else if (!query.AllowTransitions
            && (targetMedia & NavigationCell.ToMedia(startMedium)) == 0)
        {
            Finish(NavigationQueryAdmissionStatus.NoPath);
        }
    }

    internal NavigationQueryAdmissionStatus Status { get; private set; }

    internal NavigationResolvedPathQuery Result => _workspace.Result;

    internal NavigationWorkMeter Meter => _workspace.Meter;

    internal NavigationRayWork RayWork => _rayWork;

    internal NavigationQueryAdmissionStatus Advance(
        int lookupStepLimit,
        int endpointCandidateStepLimit)
    {
        var remaining = new NavigationAcquisitionSlice(lookupStepLimit, endpointCandidateStepLimit);
        return Advance(ref remaining);
    }

    internal NavigationQueryAdmissionStatus Advance(ref NavigationAcquisitionSlice remaining,
        NavigationRegionProof? region = null)
    {
        if (Status != NavigationQueryAdmissionStatus.Pending)
            return Status;

        ref int lookupRemaining = ref remaining.LookupRemaining;
        ref int candidateRemaining = ref remaining.EndpointCandidateRemaining;
        while (Status == NavigationQueryAdmissionStatus.Pending)
        {
            if (_stage == Stage.ResolvePolicy)
            {
                if (lookupRemaining == 0)
                {
                    return Meter.RemainingLookupProbes == 0
                        ? Finish(NavigationQueryAdmissionStatus.BudgetExceeded)
                        : Status;
                }
                if (!Meter.TryConsumeLookupProbes(1))
                    return Finish(NavigationQueryAdmissionStatus.BudgetExceeded);
                lookupRemaining--;
                if (!_lease!.Graph.AreaCatalog.TryGet(
                        _query.AreaPolicy,
                        out NavigationAreaPolicy policy))
                {
                    return Finish(NavigationQueryAdmissionStatus.Stale);
                }
                _areaPolicy = policy;
                _stage = Stage.ResolveStart;
                continue;
            }

            // ResolvePolicy always continues after selecting ResolveStart. Those are the only
            // remaining stages while status is pending, so endpoint work is unconditional here.
            if (!_endpointActive)
            {
                BeginEndpointWork(
                    _stage == Stage.ResolveStart ? _query.Start : _query.End,
                    _stage == Stage.ResolveStart
                        ? NavigationEndpointRole.Start
                        : NavigationEndpointRole.Destination);
                if (_stage == Stage.ResolveEnd && region != null && _endpointWork.BeginRegion(region))
                    _stage = Stage.ReplayRegion;
                _endpointActive = true;
            }
            if (_stage == Stage.ReplayRegion && !_endpointWork.AdvanceReplay(ref lookupRemaining))
                return Status;
            int lookupBefore = Meter.LookupProbes;
            int candidatesBefore = Meter.EndpointCandidates;
            NavigationEndpointResolutionStatus endpointStatus = _endpointWork.Advance(
                lookupRemaining,
                candidateRemaining);
            lookupRemaining = Math.Max(
                0,
                lookupRemaining - (Meter.LookupProbes - lookupBefore));
            candidateRemaining = Math.Max(
                0,
                candidateRemaining - (Meter.EndpointCandidates - candidatesBefore));
            if (endpointStatus == NavigationEndpointResolutionStatus.Pending)
                return Status;
            if (endpointStatus != NavigationEndpointResolutionStatus.Success)
            {
                return Finish(MapEndpointFailure(endpointStatus, _stage));
            }
            _requiresWorldStamp = _requiresWorldStamp
                || _endpointWork.RequiresWorldStamp;
            if (_stage == Stage.ResolveStart)
            {
                _start = _endpointWork.Result;
                _stage = Stage.ResolveEnd;
                _endpointActive = false;
            }
            else
            {
                if (_world.ChangeSequence != _worldChangeSequence)
                    return Finish(NavigationQueryAdmissionStatus.Stale);
                var end = _endpointWork.Result;
                var goals = _endpointWork.TakeGoals(out bool canValidateRegionByPage, ref lookupRemaining);
                _endpointWork.Reset();
                NavigationWorldGraphLease lease = _lease!;
                Result.Bind(
                    lease,
                    _query,
                    _start,
                    end,
                    _areaPolicy!,
                    _startMedium,
                    _targetMedia,
                    Meter,
                    _worldChangeSequence,
                    _requiresWorldStamp,
                    goals,
                    canValidateRegionByPage);
                _lease = null;
                Status = NavigationQueryAdmissionStatus.Success;
                _endpointActive = false;
            }
        }
        return Status;
    }

    // The caller has revalidated this ticket against the new immutable
    // lease. Never borrow another origin's admission or a sorted read set.
    internal bool Restore(NavigationFlowAdmissionProof saved, ref NavigationAcquisitionSlice remaining)
    {
        var proof = saved.Reads;
        NavigationWorldGraphLease lease = _lease!;
        if (_areaPolicy == null)
        {
            if (remaining.LookupRemaining == 0)
                return false;
            remaining.LookupRemaining--;
            bool found = lease.Graph.AreaCatalog.TryGet(_query.AreaPolicy, out _areaPolicy);
            System.Diagnostics.Debug.Assert(found);
        }
        var deps = _workspace.Dependencies;
        while (deps.PageCount < proof.Pages.Length && remaining.LookupRemaining > 0)
        {
            remaining.LookupRemaining--;
            var page = proof.Pages[deps.PageCount];
            deps.TryRecordPage(page.MapId, page.PageIndex);
        }
        while (deps.ComponentCount < proof.Components.Length && remaining.LookupRemaining > 0)
        {
            remaining.LookupRemaining--;
            deps.TryRecordComponent(proof.Components[deps.ComponentCount]);
        }
        if (deps.PageCount < proof.Pages.Length || deps.ComponentCount < proof.Components.Length)
            return false;
        Meter.Reset(proof.Remaining);
        Result.Bind(lease, _query, saved.Start, proof.End, _areaPolicy!, _startMedium,
            _targetMedia, Meter, proof.WorldSequence, proof.RequiresWorldStamp);
        _lease = null;
        Status = NavigationQueryAdmissionStatus.Success;
        return true;
    }

    public void Dispose()
    {
        NavigationWorldGraphLease? lease = _lease;
        _lease = null;
        lease?.Dispose();
        _endpointWork.Reset();
        _areaPolicy = null;
        _query = default;
        _startMedium = default;
        _targetMedia = default;
        _start = default;
        _worldChangeSequence = 0;
        _requiresWorldStamp = false;
        _endpointActive = false;
        _active = false;
    }

    private void BeginEndpointWork(
        NavigationEndpoint endpoint,
        NavigationEndpointRole role)
    {
        NavigationWorldGraph graph = _lease!.Graph;
        TraversalMedia effectiveTargetMedia = _query.AllowTransitions
            ? _targetMedia
            : NavigationCell.ToMedia(_startMedium);
        _endpointWork.Begin(
            graph,
            endpoint,
            role,
            _query.Agent,
            _areaPolicy!,
            role == NavigationEndpointRole.Start
                ? NavigationCell.ToMedia(_startMedium)
                : effectiveTargetMedia,
            role == NavigationEndpointRole.Destination ? _query.ArrivalRadius : null);
    }

    private NavigationQueryAdmissionStatus Finish(
        NavigationQueryAdmissionStatus status)
    {
        Status = status;
        Dispose();
        return Status;
    }

    private static NavigationQueryAdmissionStatus MapEndpointFailure(
        NavigationEndpointResolutionStatus endpointStatus,
        Stage stage)
    {
        if (endpointStatus == NavigationEndpointResolutionStatus.InvalidEndpoint)
        {
            return stage == Stage.ResolveStart
                ? NavigationQueryAdmissionStatus.InvalidStart
                : NavigationQueryAdmissionStatus.InvalidEnd;
        }
        int offset = endpointStatus == NavigationEndpointResolutionStatus.NoMap ? 1 : 4;
        return (NavigationQueryAdmissionStatus)((byte)endpointStatus + offset);
    }

}
