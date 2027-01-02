//=======================================================================
// NavigationFlowFieldWork.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids;

namespace Trailblazer.Pathing;

/// <summary>Builds one bounded weighted destination-centric flow-field prefix.</summary>
internal sealed partial class NavigationFlowFieldWork : IDisposable
{
    private enum Stage : byte
    {
        Search = 0,
        CountTransitions = 1,
        ReplayTransitions = 2,
        SortDependencies = 3,
        CaptureDependencies = 4,
        BuildPayload = 5,
        SortPayloadNodes = 6,
        SortPayloadLookup = 7,
        ResetSearch = 8,
        SeedGoals = 9,
        RestoreSearch = 10
    }

    private enum PayloadOrder : byte
    {
        Sort,
        Verify,
        Shared
    }

    private NavigationResolvedPathQuery? _query;
    private GridWorld? _world;
    private NavigationWorldGraph? _graph;
    private readonly NavigationFlowFieldWorkspace _workspace;
    private readonly NavigationWorkMeter _meter;
    private NavigationFlowContinuation? _continuation => _workspace.Continuation;
    private readonly long _maximumPayloadBytes;
    private NavigationFlowFieldOpenHeap _heap;
    private NavigationDependencySortWork _dependencySort;
    private NavigationFlowPayloadSortWork _payloadSort;
    private NavigationDependencyStampWork? _dependencyStamp;
    private NavigationFlowFieldNode[]? _payloadNodes;
    private NavigationTransitionInstruction[]? _payloadTransitionInstructions;
    private int[]? _payloadLookup;
    private NavigationFlowFieldStatus _resultStatus;
    private Stage _stage;
    private int _currentSlot;
    private int _goalSeedOrdinal;
    private int _postNodeOrdinal;
    private int _transitionOrdinal;
    private readonly ulong _worldChangeSequence;
    private bool _hasCurrent;
    private bool _replayActive;
    private bool _originSettled;
    private bool _requiresWorldStamp;
    private PayloadOrder _payloadOrder;
    private Fixed64 _coverageThreshold;

    internal NavigationFlowFieldWork(
        GridWorld world,
        NavigationResolvedPathQuery query,
        NavigationFlowFieldWorkspace workspace,
        long maximumPayloadBytes = long.MaxValue,
        NavigationFlowContinuation? continuation = null,
        NavigationFlowFieldPayload? candidate = null,
        NavigationPlanarFlowContinuation? planar = null)
    {
        ChronicleGuard.ThrowIfNull(world, nameof(world));
        ChronicleGuard.ThrowIfNull(query, nameof(query));
        ChronicleGuard.ThrowIfNull(workspace, nameof(workspace));

        _query = query;
        _world = world;
        _graph = query.Graph;
        _workspace = workspace;
        bool intact = workspace.Continuation == continuation;
        workspace.Continuation = continuation;
        _stage = Stage.ResetSearch;
        _meter = query.Meter;
        _maximumPayloadBytes = maximumPayloadBytes;
        _worldChangeSequence = query.WorldChangeSequence;
        _requiresWorldStamp = query.RequiresWorldStamp
            || query.StartMedium == TraversalMedium.Gas
            || query.StartMedium == TraversalMedium.Liquid;
        _heap = new NavigationFlowFieldOpenHeap(workspace);
        _resultStatus = NavigationFlowFieldStatus.Success;

        if (planar != null && workspace.PlanarContinuation == planar
            && planar.TryResume(query, workspace, out _currentSlot))
        {
            if (_currentSlot < 0)
                Finish(NavigationFlowFieldStatus.Success);
            else
            {
                query.Planar!.BeginEdges(workspace.GetNode(_currentSlot), incoming: true);
                _hasCurrent = true;
                _stage = Stage.Search;
            }
            return;
        }
        planar?.BeginExpansion(_meter);
        workspace.PlanarContinuation = planar;
        if (query.Planar == null)
        {
            _workspace.PrepareSpatialTraversal();
            if (!TryRecordPage(query.Start.Node)
                || !TryRecordPage(query.End.Node))
            {
                Finish(NavigationFlowFieldStatus.CapacityExceeded);
                return;
            }
            if (query.Goals.Count == 0 && !query.Query.AllowTransitions
                && !_graph.AreInSameSurfaceComponent(
                    query.Start.Address,
                    query.StartMedium,
                    query.End.Address,
                    query.StartMedium))
            {
                Finish(NavigationFlowFieldStatus.NoPath);
                return;
            }
        }

        if (continuation != null && intact && continuation.TryResume(query, workspace, candidate)
            && CanExtend(query))
        {
            _stage = Stage.RestoreSearch;
            return;
        }

        int nodeRemaining = 0;
        if (_workspace.AdvanceResetSearch(ref nodeRemaining, continuation, planar))
            TryBeginSearch();
    }

    internal NavigationFlowFieldStatus Status { get; private set; }

    internal NavigationFlowFieldPayload? Result { get; private set; }

    internal NavigationFlowFieldStatus Advance(
        int lookupStepLimit,
        int nodeStepLimit,
        int edgeStepLimit,
        int connectionStepLimit)
    {
        var remaining = new NavigationAcquisitionSlice(lookupStepLimit, 0, nodeStepLimit, edgeStepLimit, connectionStepLimit);
        return Advance(ref remaining);
    }

    internal NavigationFlowFieldStatus Advance(ref NavigationAcquisitionSlice remaining, NavigationFlowFieldPayloadCache? cache = null)
    {
        if (Status != NavigationFlowFieldStatus.Pending)
            return Status;
        ref int lookupRemaining = ref remaining.LookupRemaining;
        ref int nodeRemaining = ref remaining.NodeRemaining;
        ref int edgeRemaining = ref remaining.EdgeRemaining;
        ref int connectionRemaining = ref remaining.ConnectionRemaining;

        while (IsWorldCurrent())
        {
            if (_stage == Stage.RestoreSearch && !RestoreSearch(ref lookupRemaining))
                return Status;
            if (_stage == Stage.ResetSearch)
            {
                if (!_workspace.AdvanceResetSearch(ref nodeRemaining, _continuation, _workspace.PlanarContinuation)
                    || !TryBeginSearch())
                {
                    return Status;
                }
            }
            if (_stage == Stage.SeedGoals)
            {
                var goals = _query!.Goals;
                while (_goalSeedOrdinal < goals.Count)
                {
                    if (nodeRemaining == 0)
                        return Status;
                    nodeRemaining--;
                    if (!TrySeedGoal(goals.Array![goals.Offset + _goalSeedOrdinal++]))
                        return Finish(NavigationFlowFieldStatus.CapacityExceeded);
                }
                _stage = Stage.Search;
            }
            if (_stage == Stage.Search)
            {
                if (!_hasCurrent)
                {
                    if (!TryBeginCurrent(ref nodeRemaining))
                        return Status;
                    if (_stage != Stage.Search)
                        continue;
                }
                NavigationPlanarSearch? planar = _query!.Planar;
                NavigationMediumStateRef predecessor = default;
                Fixed64 cost = default;
                int forwardOrdinal = default;
                NavigationTraversalEdgeKind kind = default;
                NavigationTraversalEdgeAdvanceStatus edgeStatus;
                if (planar == null)
                {
                    edgeStatus = _workspace.Incoming.AdvanceOne(
                        _meter,
                        _workspace.EndpointWorkspace.Dependencies,
                        ref edgeRemaining,
                        ref connectionRemaining,
                        ref lookupRemaining,
                        _workspace.VolumeEdges);
                    CaptureWorldDependency(_workspace.Incoming.RequiresWorldStamp);
                }
                else
                {
                    edgeStatus = planar.AdvanceEdge(ref remaining, out predecessor, out cost, out forwardOrdinal, out kind);
                }
                edgeStatus = ResolvePostEnumerationStatus(
                    IsWorldCurrent(),
                    edgeStatus);
                if (edgeStatus == NavigationTraversalEdgeAdvanceStatus.Pending)
                    continue;
                if (edgeStatus == NavigationTraversalEdgeAdvanceStatus.Complete)
                {
                    _hasCurrent = false;
                    continue;
                }
                if (edgeStatus == NavigationTraversalEdgeAdvanceStatus.Blocked)
                    return Status;
                if (edgeStatus != NavigationTraversalEdgeAdvanceStatus.Edge)
                    return Finish(NavigationGuideStatusMapper.ToFlowField(edgeStatus));
                NavigationFlowFieldStatus applied = planar == null
                    ? ApplyIncoming(_workspace.Incoming.CurrentPredecessor, _workspace.Incoming.CurrentCost,
                        _workspace.Incoming.CurrentOrdinal, _workspace.Incoming.CurrentKind)
                    : ApplyIncoming(predecessor, cost, forwardOrdinal, kind);
                if (applied != NavigationFlowFieldStatus.Pending)
                    return applied;
                continue;
            }

            if (_stage == Stage.CountTransitions)
            {
                while (_postNodeOrdinal < _workspace.SettledCount
                    && nodeRemaining > 0)
                {
                    int slot = _workspace.SettledSlots[_postNodeOrdinal++];
                    if (_workspace.GetRecord(slot).SelectedIsTransition)
                        _transitionOrdinal++;
                    nodeRemaining--;
                }
                if (_postNodeOrdinal < _workspace.SettledCount)
                    return Status;
                _payloadTransitionInstructions = _transitionOrdinal == 0
                    ? Array.Empty<NavigationTransitionInstruction>()
                    : new NavigationTransitionInstruction[_transitionOrdinal];
                _postNodeOrdinal = 0;
                _transitionOrdinal = 0;
                _stage = Stage.ReplayTransitions;
                continue;
            }

            if (_stage == Stage.ReplayTransitions)
            {
                NavigationFlowFieldStatus replay = AdvanceTransitionReplay(
                    ref nodeRemaining,
                    ref edgeRemaining,
                    ref connectionRemaining,
                    ref lookupRemaining);
                if (replay != NavigationFlowFieldStatus.Pending)
                    return replay;
                if (_stage == Stage.ReplayTransitions)
                    return Status;
                continue;
            }

            if (_stage == Stage.SortDependencies)
            {
                int lookupBefore = _meter.LookupProbes;
                bool complete = _dependencySort.Advance(_meter, lookupRemaining);
                lookupRemaining -= _meter.LookupProbes - lookupBefore;
                if (!complete)
                {
                    return _meter.RemainingLookupProbes == 0
                        ? Finish(NavigationFlowFieldStatus.BudgetExceeded)
                        : Status;
                }
                _stage = Stage.CaptureDependencies;
                continue;
            }

            if (_stage == Stage.CaptureDependencies)
            {
                _dependencyStamp ??= new NavigationDependencyStampWork(
                    _graph!,
                    _query!.AreaPolicy,
                    _workspace.DependencyComponents,
                    _workspace.DependencyComponentCount,
                    _workspace.DependencyPages,
                    _workspace.DependencyPageCount,
                    _workspace.EndpointWorkspace.Dependencies
                        .HasTransitionDependency,
                    requireGraphVersion: _query.RequiresGraphVersion,
                    candidate: cache?.PeekStorageCandidate(
                        (long)_workspace.DependencyComponentCount + _workspace.DependencyPageCount)?.Dependencies);
                int lookupBefore = _meter.LookupProbes;
                bool complete = _dependencyStamp.Advance(_meter, lookupRemaining);
                lookupRemaining -= _meter.LookupProbes - lookupBefore;
                if (!complete)
                {
                    return _meter.RemainingLookupProbes == 0
                        ? Finish(NavigationFlowFieldStatus.BudgetExceeded)
                        : Status;
                }
                BeginPayload(cache?.PeekStorageCandidate(_workspace.SettledCount));
                _stage = Stage.BuildPayload;
                continue;
            }

            if (_stage == Stage.BuildPayload)
            {
                if (!AdvancePayloadRows(ref nodeRemaining, ref lookupRemaining))
                    return Status;
                bool ordered = _payloadOrder == PayloadOrder.Verify;
                _payloadSort = new NavigationFlowPayloadSortWork(
                    _payloadNodes!,
                    SortOrdinals,
                    sortByCost: !ordered,
                    sharedNodes: _payloadOrder == PayloadOrder.Shared,
                    copiedRows: ordered ? CopiedRows : 0);
                _stage = ordered ? Stage.SortPayloadLookup : Stage.SortPayloadNodes;
                continue;
            }

            if (_stage == Stage.SortPayloadNodes)
            {
                if (!_payloadSort.Advance(_meter, ref lookupRemaining))
                {
                    return _meter.RemainingLookupProbes == 0
                        ? Finish(NavigationFlowFieldStatus.BudgetExceeded)
                        : Status;
                }
                // A verified match started in canonical cost order. Each
                // address/medium is unique, so the first sort restores identity.
                _payloadSort = new NavigationFlowPayloadSortWork(
                    _payloadNodes!, SortOrdinals, sortByCost: false, copiedRows: CopiedRows);
                _stage = Stage.SortPayloadLookup;
                continue;
            }

            if (!_payloadSort.Advance(_meter, ref lookupRemaining))
            {
                return _meter.RemainingLookupProbes == 0
                    ? Finish(NavigationFlowFieldStatus.BudgetExceeded)
                    : Status;
            }
            NavigationFlowFieldPayload? prefix = _continuation?.Prefix;
            if (prefix != null
                && !_continuation!.Merge.Advance(prefix, _payloadNodes!, _payloadLookup!, _meter, ref lookupRemaining))
                return Status;
            NavigationResolvedPathQuery resolved = _query!;
            // Finalization never changes the open heap. The cheapest remaining
            // cost proves the whole gap above the last settled group without
            // spending another node credit. An exhausted heap covers all costs.
            Fixed64 firstExcludedCost = _heap.TryPeek(out int nextSlot)
                ? _workspace.GetRecord(nextSlot).IntegrationCost
                : Fixed64.Zero;
            // Equal-cost nodes can settle in a different order. Even a
            // private build may match after both metered sorts finish.
            if (_payloadOrder != PayloadOrder.Shared && prefix == null)
                NavigationFlowFieldPayloadCache.ShareStorage(
                    cache?.PeekStorageCandidate(_payloadNodes!.Length), ref _payloadNodes!, ref _payloadLookup!);
            System.Diagnostics.Debug.Assert(SortOrdinals.AsSpan(0, _workspace.SettledCount).SequenceEqual(_payloadLookup));
            Result = new NavigationFlowFieldPayload(
                new NavigationFlowFieldPayloadKey(
                    resolved.Query,
                    resolved.End.Address,
                    resolved.StartMedium,
                    resolved.TargetMedia),
                _payloadNodes!,
                _payloadLookup!,
                _payloadTransitionInstructions!,
                _dependencyStamp!.Result,
                firstExcludedCost,
                _requiresWorldStamp ? _worldChangeSequence : null, _worldChangeSequence, prefix?.Nodes);
            NavigationFlowFieldPayload? result = Result;
            NavigationFlowFieldStatus resultStatus = ResolveFinalPublication(
                IsWorldCurrent(),
                _resultStatus,
                ref result);
            Result = result;
            return Finish(resultStatus);
        }
        return Finish(NavigationFlowFieldStatus.Stale);
    }

    public void Dispose()
    {
        NavigationResolvedPathQuery? query = _query;
        _query = null;
        query?.Dispose();
        ReleaseRuntimeState();
    }

    private void ReleaseRuntimeState()
    {
        if (_graph == null)
            return;
        _graph = null;
        _world = null;
        _workspace.ClearEdges();
        if (_continuation != null)
        {
            _continuation.EndCapture(_workspace.EndpointWorkspace.Dependencies);
            _continuation.Prefix = null;
            if (Status != NavigationFlowFieldStatus.Success)
                _continuation.InvalidateFrontier();
        }
        _dependencySort = default;
        _dependencyStamp = null;
        _payloadNodes = null;
        _payloadTransitionInstructions = null;
        _payloadLookup = null;
        _payloadSort = default;
    }

    private bool TryBeginCurrent(ref int nodeRemaining)
    {
        NavigationResolvedPathQuery query = _query!;
        NavigationPlanarSearch? planar = query.Planar;
        if (!_heap.TryPeek(out int nextSlot))
        {
            if (planar != null)
            {
                Finish(NavigationFlowFieldStatus.NoPath);
                return false;
            }
            _resultStatus = _originSettled
                ? NavigationFlowFieldStatus.Success
                : NavigationFlowFieldStatus.NoPath;
            return TryBeginTransitionCount();
        }
        if (_originSettled
            && _workspace.GetRecord(nextSlot).IntegrationCost > _coverageThreshold)
        {
            _resultStatus = NavigationFlowFieldStatus.Success;
            return TryBeginTransitionCount();
        }
        if (nodeRemaining == 0)
        {
            if (_meter.RemainingExpandedNodes == 0)
                Finish(NavigationFlowFieldStatus.BudgetExceeded);
            return false;
        }
        if (!_meter.TryConsumeExpandedNodes(1))
        {
            Finish(NavigationFlowFieldStatus.BudgetExceeded);
            return false;
        }
        nodeRemaining--;
        _currentSlot = _heap.Pop();
        ref NavigationFlowFieldSearchNode current =
            ref _workspace.GetRecord(_currentSlot);
        current.Closed = true;
        _workspace.SettledSlots[_workspace.SettledCount++] = _currentSlot;
        NavigationMediumStateRef currentState = _workspace.GetNode(_currentSlot);
        bool reached = currentState.Equals(new NavigationMediumStateRef(query.Start.Node, query.StartMedium));
        if (planar != null && (reached || _workspace.PlanarContinuation?.YieldRequested == true))
        {
            _workspace.PlanarContinuation?.Save(_currentSlot, _meter);
            // An unwanted search yields while still pending. Only a real
            // arrival at this reader's start may proceed to extraction.
            if (_workspace.PlanarContinuation?.YieldRequested != true)
                Finish(NavigationFlowFieldStatus.Success);
            return false;
        }
        if (reached)
        {
            if (!Fixed64.TryAdd(
                    current.IntegrationCost,
                    query.Query.FlowField.ExtraIntegrationCost,
                    out _coverageThreshold))
            {
                Finish(NavigationFlowFieldStatus.CostOverflow);
                return false;
            }
            _originSettled = true;
        }
        if (planar == null)
        {
            _workspace.Incoming = new NavigationIncomingTraversalEdgeEnumerator(
                _world!,
                _graph!,
                currentState,
                query.Query.Agent,
                query.AreaPolicy,
                _workspace.RayWorkspace,
                query.Query.AllowTransitions);
        }
        else
        {
            planar.BeginEdges(currentState, incoming: true);
        }
        _hasCurrent = true;
        return true;
    }

    private NavigationFlowFieldStatus ApplyIncoming(NavigationMediumStateRef predecessorState,
        Fixed64 edgeCost, int forwardOrdinal, NavigationTraversalEdgeKind edgeKind)
    {
        if (_query!.Planar == null && !TryRecordStateDependencies(predecessorState))
            return Finish(NavigationFlowFieldStatus.CapacityExceeded);
        ref NavigationFlowFieldSearchNode current =
            ref _workspace.GetRecord(_currentSlot);
        if (!Fixed64.TryAdd(
                current.IntegrationCost,
                edgeCost,
                out Fixed64 candidate))
        {
            return Finish(NavigationFlowFieldStatus.CostOverflow);
        }
        if (!_workspace.TryGetOrAdd(
                predecessorState,
                out int predecessorSlot,
                out bool added))
        {
            return Finish(NavigationFlowFieldStatus.CapacityExceeded);
        }
        ref NavigationFlowFieldSearchNode predecessor =
            ref _workspace.GetRecord(predecessorSlot);
        if (added)
        {
            _graph!.TryGetNodeAddress(predecessorState.Node, out predecessor.Address);
            predecessor.IntegrationCost = candidate;
            SetSelectedEdge(ref predecessor, current, _workspace.GetNode(_currentSlot),
                forwardOrdinal, edgeKind);
            predecessor.HeapIndex = -1;
            _heap.Push(predecessorSlot);
            return Status;
        }
        if (predecessor.Closed)
            return Status;
        if (candidate > predecessor.IntegrationCost)
            return Status;
        if (candidate == predecessor.IntegrationCost)
        {
            if (predecessor.SelectedEdge.IsValid
                && CompareSelectedEdge(
                    CreateSelectedEdge(current.Address, _workspace.GetNode(_currentSlot), forwardOrdinal),
                    predecessor.SelectedEdge) < 0)
            {
                SetSelectedEdge(ref predecessor, current, _workspace.GetNode(_currentSlot),
                    forwardOrdinal, edgeKind);
            }
            return Status;
        }
        predecessor.IntegrationCost = candidate;
        SetSelectedEdge(ref predecessor, current, _workspace.GetNode(_currentSlot),
            forwardOrdinal, edgeKind);
        _heap.DecreaseKey(predecessorSlot);
        return Status;
    }

    private NavigationFlowFieldStatus AdvanceTransitionReplay(
        ref int nodeRemaining,
        ref int edgeRemaining,
        ref int connectionRemaining,
        ref int lookupRemaining)
    {
        while (_postNodeOrdinal < _workspace.SettledCount)
        {
            int slot = _workspace.SettledSlots[_postNodeOrdinal];
            ref NavigationFlowFieldSearchNode record = ref _workspace.GetRecord(slot);
            if (!record.SelectedIsTransition)
            {
                if (nodeRemaining == 0)
                    return Status;
                nodeRemaining--;
                _postNodeOrdinal++;
                continue;
            }
            // Reverse expansion has finished. Reuse its outgoing cursor for
            // forward replay without keeping a second copy across slices.
            ref var replay = ref _workspace.Incoming.Outgoing;
            NavigationMediumStateRef source = _workspace.GetNode(slot);
            if (!_replayActive)
            {
                if (nodeRemaining == 0)
                    return Status;
                nodeRemaining--;
                replay = new NavigationTraversalEdgeEnumerator(
                    _world!,
                    _graph!,
                    source,
                    _query!.Query.Agent,
                    _query.AreaPolicy,
                    _workspace.RayWorkspace,
                    allowTransitions: true,
                    emittedSurfaceOrdinal: -1);
                _replayActive = true;
            }
            NavigationTraversalEdgeAdvanceStatus status = replay.AdvanceOne(
                _meter,
                _workspace.EndpointWorkspace.Dependencies,
                ref edgeRemaining,
                ref connectionRemaining,
                ref lookupRemaining);
            CaptureWorldDependency(replay.RequiresWorldStamp);
            status = ResolvePostEnumerationStatus(IsWorldCurrent(), status);
            if (status == NavigationTraversalEdgeAdvanceStatus.Pending)
                continue;
            if (status == NavigationTraversalEdgeAdvanceStatus.Blocked)
                return Status;
            if (status != NavigationTraversalEdgeAdvanceStatus.Edge)
                return Finish(NavigationGuideStatusMapper.ToFlowField(status));
            int selectedOrdinal = record.SelectedEdge.CanonicalOutgoingOrdinal;
            if (replay.CurrentOrdinal < selectedOrdinal)
                continue;
            NavigationMediumStateRef target = replay.CurrentTarget;
            _payloadTransitionInstructions![_transitionOrdinal++] =
                new NavigationTransitionInstruction(
                    replay.CurrentTransitionIdentityKind,
                    replay.CurrentTransitionOwnerMapId,
                    replay.CurrentTransitionId,
                    replay.CurrentTransitionType,
                    record.Address,
                    record.SelectedEdge.Target,
                    source.Medium,
                    target.Medium,
                    replay.CurrentTransitionSourceAction,
                    replay.CurrentTransitionDestinationAction,
                    replay.CurrentTransitionHints);
            _replayActive = false;
            _postNodeOrdinal++;
        }
        _postNodeOrdinal = 0;
        _transitionOrdinal = 0;
        TryBeginDependencySort();
        return Status;
    }

    internal static NavigationTraversalEdgeAdvanceStatus ResolvePostEnumerationStatus(
        bool worldCurrent,
        NavigationTraversalEdgeAdvanceStatus status) => worldCurrent
        ? status
        : NavigationTraversalEdgeAdvanceStatus.Stale;

    internal static NavigationFlowFieldStatus ResolveFinalPublication(
        bool worldCurrent,
        NavigationFlowFieldStatus status,
        ref NavigationFlowFieldPayload? payload)
    {
        if (worldCurrent)
            return status;
        payload = null;
        return NavigationFlowFieldStatus.Stale;
    }

    private bool TryRecordPage(NavigationNodeRef node)
    {
        _graph!.TryGetNodeAddress(node, out NavigationCellAddress address);
        return _workspace.TryRecordPage(
            address.MapId,
            node.CellSlot / NavigationSemanticPage.SlotCount);
    }

    private bool TryRecordStateDependencies(NavigationMediumStateRef state)
    {
        // Selecting an exit already recorded this state in the current search.
        // Goal seeds have no exit and can still need their page recorded.
        if (_workspace.TryGetSlot(state, out int slot) && _workspace.GetRecord(slot).SelectedEdge.IsValid)
            return true;

        _graph!.TryGetNodeAddress(state.Node, out NavigationCellAddress address);
        if (!_workspace.TryRecordPage(
                address.MapId,
                state.Node.CellSlot / NavigationSemanticPage.SlotCount))
        {
            return false;
        }
        _graph.TryGetSurfaceComponent(
            address,
            state.Medium,
            out NavigationSurfaceComponentKey component,
            out _);
        return _workspace.TryRecordComponent(component);
    }

    private NavigationFlowFieldStatus Finish(NavigationFlowFieldStatus status)
    {
        Status = status;
        _query!.ReleaseLease();
        ReleaseRuntimeState();
        return Status;
    }

    private bool TryBeginTransitionCount()
    {
        if (_continuation != null)
        {
            _continuation.EndCapture(_workspace.EndpointWorkspace.Dependencies);
            if (_heap.TryPeek(out _))
                _continuation.Save(_meter);
        }
        // A field with transitions disabled needs neither the count nor replay pass.
        if (!_query!.Query.AllowTransitions)
        {
            _payloadTransitionInstructions = Array.Empty<NavigationTransitionInstruction>();
            return TryBeginDependencySort();
        }
        _stage = Stage.CountTransitions;
        return true;
    }

    private bool TryBeginDependencySort()
    {
        long maximumRetainedBytes =
            NavigationFlowFieldPayload.GetMaximumRetainedBytes(
                _workspace.SettledCount,
                _payloadTransitionInstructions!.Length,
                _workspace.DependencyComponentCount,
                _workspace.DependencyPageCount);
        if (maximumRetainedBytes > _maximumPayloadBytes)
        {
            Finish(NavigationFlowFieldStatus.CapacityExceeded);
            return false;
        }
        _dependencySort = new NavigationDependencySortWork(
            _workspace.DependencyComponents,
            _workspace.DependencyComponentCount,
            _workspace.DependencyPages,
            _workspace.DependencyPageCount);
        _stage = Stage.SortDependencies;
        return true;
    }

    private static int CompareSelectedEdge(
        NavigationSelectedEdgeRef left,
        NavigationSelectedEdgeRef right) =>
        left.CanonicalOutgoingOrdinal.CompareTo(right.CanonicalOutgoingOrdinal);

    private static NavigationSelectedEdgeRef CreateSelectedEdge(
        NavigationCellAddress target,
        NavigationMediumStateRef targetState,
        int forwardOrdinal) => new(
        target,
        targetState.Medium,
        forwardOrdinal);

    private static void SetSelectedEdge(
        ref NavigationFlowFieldSearchNode record,
        in NavigationFlowFieldSearchNode target,
        NavigationMediumStateRef currentState,
        int forwardOrdinal,
        NavigationTraversalEdgeKind edgeKind)
    {
        record.SelectedEdge = CreateSelectedEdge(target.Address, currentState, forwardOrdinal);
        record.SelectedIsTransition = edgeKind == NavigationTraversalEdgeKind.Transition;
        record.SelectedTargetIsGoal = !target.SelectedEdge.IsValid;
    }

    private bool TryBeginSearch()
    {
        // Capture seed dependencies before the first regional goal, including
        // when seeding spans multiple frames.
        _continuation?.Begin(_query!, _workspace.EndpointWorkspace.Dependencies);
        if (_query!.Goals.Count > 0)
        {
            _stage = Stage.SeedGoals;
            return true;
        }
        if (!TrySeedGoal(_query.End))
        {
            Finish(NavigationFlowFieldStatus.CapacityExceeded);
            return false;
        }
        _stage = Stage.Search;
        return true;
    }

    private bool TrySeedGoal(in NavigationResolvedEndpoint goal) =>
        TrySeedTargetMedium(goal, TraversalMedium.Solid)
        && TrySeedTargetMedium(goal, TraversalMedium.Gas)
        && TrySeedTargetMedium(goal, TraversalMedium.Liquid);

    private bool TrySeedTargetMedium(in NavigationResolvedEndpoint goal, TraversalMedium medium)
    {
        if (medium is TraversalMedium.Gas or TraversalMedium.Liquid)
        {
            if ((_query!.TargetMedia & NavigationCell.ToMedia(medium)) != 0)
                CaptureWorldDependency(true);
        }
        if ((goal.Media & NavigationCell.ToMedia(medium)) == 0)
            return true;
        if (_query!.Planar == null)
        {
            _graph!.TryGetSurfaceComponent(
                goal.Address,
                medium,
                out NavigationSurfaceComponentKey component,
                out _);
            if (!_workspace.TryRecordComponent(component))
                return false;
        }
        var state = new NavigationMediumStateRef(goal.Node, medium);
        if (!_workspace.TryGetOrAdd(state, out int slot, out _))
            return false;
        ref NavigationFlowFieldSearchNode destination =
            ref _workspace.GetRecord(slot);
        destination.Address = goal.Address;
        destination.IntegrationCost = Fixed64.Zero;
        destination.HeapIndex = -1;
        _heap.Push(slot);
        return true;
    }

    private void CaptureWorldDependency(bool requiresWorldStamp)
    {
        if (!requiresWorldStamp)
            return;
        _requiresWorldStamp = true;
        if (_continuation != null && _stage is Stage.Search or Stage.ResetSearch or Stage.SeedGoals)
            _continuation.RequiresWorldStamp = true;
    }

    private bool IsWorldCurrent() =>
        NavigationSearchFinalizationRules.IsWorldProofCurrent(_world!, _worldChangeSequence, _requiresWorldStamp);

}
