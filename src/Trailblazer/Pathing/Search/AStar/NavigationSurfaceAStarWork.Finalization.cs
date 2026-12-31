//=======================================================================
// NavigationSurfaceAStarWork.Finalization.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Simplifies the selected route, captures dependencies and completes the guide payload.</content>
internal sealed partial class NavigationSurfaceAStarWork
{
    private enum CandidateScan : byte
    {
        None,
        Detour,
        StraightRun
    }

    private void BeginSimplification()
    {
        _simplificationSourcePathOrdinal = 0;
        _simplificationCandidatePathOrdinal = _workspace.PathNodeCount - 1;
        _simplificationWriteOrdinal = 1;
        _transitionBarrierScanOrdinal = 1;
        _nextTransitionPathOrdinal = -1;
        if (!NavigationSearchFinalizationRules.TryAdmitSimplification(
                _workspace.PathNodeCount,
                _meter.RemainingSimplificationRays,
                _workspace.EndpointComponentCount,
                _workspace.EndpointPageCount,
                _meter,
                out _finalizationLookupReservation))
        {
            FinalizeWithoutSimplification();
        }
        else
        {
            _canSeekDetour = IsCardinalRoute();
            _stage = Stage.Simplify;
        }
    }

    private void FinalizeWithoutSimplification()
    {
        _simplificationWriteOrdinal = _workspace.GuidePointCount;
        PrepareDependencyFinalization();
    }

    private bool AdvanceSimplification(
        ref int nodeRemaining,
        ref int lookupRemaining)
    {
        int nodesBefore = nodeRemaining;
        int lookupsBefore = lookupRemaining;
        NavigationSurfaceAStarStatus result =
            NavigationSearchFinalizationRules.ResolveAStarEpochStatus(
                NavigationSurfaceAStarStatus.Pending,
                IsWorldCurrent());
        AdvanceSimplification(result, ref nodeRemaining, ref lookupRemaining);
        // The scheduler cannot see internal stages. Continue through a free switch
        // to copying or sorting so it does not mistake that switch for a stall.
        return _stage != Stage.Simplify
            && nodeRemaining == nodesBefore
            && lookupRemaining == lookupsBefore;
    }

    internal void AdvanceSimplification(
        NavigationSurfaceAStarStatus result, ref int nodeRemaining, ref int lookupRemaining)
    {
        if (result == NavigationSurfaceAStarStatus.Pending)
            result = AdvanceCurrentSimplification(ref nodeRemaining, ref lookupRemaining);
        if (Status == NavigationSurfaceAStarStatus.Pending)
            ApplyTerminalStatus(result);
    }

    private NavigationSurfaceAStarStatus AdvanceCurrentSimplification(
        ref int nodeRemaining,
        ref int lookupRemaining)
    {
        while (_nextTransitionPathOrdinal < 0
            && _transitionBarrierScanOrdinal < _workspace.PathNodeCount)
        {
            if (nodeRemaining == 0)
                return Status;
            // Keep the last-node boundary before the first proof. Once admitted,
            // replay already tells us whether there is an action to find.
            if (_transitionPayloadWrite == 0)
                break;
            nodeRemaining--;
            NavigationMediumStateRef scanned =
                _workspace.PathNodes[_transitionBarrierScanOrdinal];
            _workspace.NodeTable.TryGetSlot(scanned, out int scannedSlot);
            if (_workspace.NodeTable.GetRecord(scannedSlot).ParentEdgeKind
                == NavigationTraversalEdgeKind.Transition)
            {
                _nextTransitionPathOrdinal = _transitionBarrierScanOrdinal;
                break;
            }
            _transitionBarrierScanOrdinal++;
        }
        if (_nextTransitionPathOrdinal < 0)
            _nextTransitionPathOrdinal = int.MaxValue;
        if (_simplificationCandidatePathOrdinal >= _nextTransitionPathOrdinal)
        {
            _simplificationCandidatePathOrdinal =
                _nextTransitionPathOrdinal - 1;
        }
        if (_meter.RemainingSimplificationRays == 0)
        {
            BeginRawCopy(copySuffix: true);
            return Status;
        }
        if (_candidateScan != CandidateScan.None && !AdvanceCandidateScan(ref nodeRemaining))
            return Status;
        if (_simplificationCandidatePathOrdinal <= _simplificationSourcePathOrdinal)
        {
            BeginRawCopy(copySuffix: false);
            return Status;
        }
        if (_simplificationCandidatePathOrdinal == _simplificationSourcePathOrdinal + 1
            && _workspace.PathNodeGuidePointOrdinals[_simplificationCandidatePathOrdinal]
                == _workspace.PathNodeGuidePointOrdinals[_simplificationSourcePathOrdinal] + 1)
        {
            BeginRawCopy(copySuffix: false);
            return Status;
        }
        if (lookupRemaining == 0)
            return Status;
        _meter.TryConsumeSimplificationRays(1);

        int sourcePathOrdinal = _simplificationSourcePathOrdinal;
        int candidatePathOrdinal = _simplificationCandidatePathOrdinal;
        NavigationAStarGuidePoint source = _workspace.GuidePoints[
            _workspace.PathNodeGuidePointOrdinals[sourcePathOrdinal]];
        NavigationAStarGuidePoint candidate = _workspace.GuidePoints[
            _workspace.PathNodeGuidePointOrdinals[candidatePathOrdinal]];
        _rayWork.Begin(new NavigationRayRequest(
            _world,
            _store,
            _graph!,
            _query!.Query.Agent,
            _query.AreaPolicy,
            _workspace.PathNodes[sourcePathOrdinal].Medium,
            source.Position,
            candidate.Position,
            NavigationRayEndpointAllowance.None,
            NavigationRayChainConstraint.SeedAt(source.Address)));
        int lookupBeforeRay = _meter.LookupProbes;
        NavigationRayStatus rayStatus = _rayWork.Advance(_meter);
        NavigationAcquisitionSlice.ConsumeAtomicLookups(ref lookupRemaining, _meter, lookupBeforeRay);
        NavigationSurfaceAStarStatus simplificationStatus =
            rayStatus == NavigationRayStatus.Stale
                ? NavigationSurfaceAStarStatus.Stale
                : NavigationSurfaceAStarStatus.Pending;
        if (simplificationStatus == NavigationSurfaceAStarStatus.Pending
            && rayStatus is not NavigationRayStatus.Success
                and not NavigationRayStatus.Blocked)
        {
            BeginRawCopy(copySuffix: true);
            return Status;
        }

        bool accepted = false;
        if (simplificationStatus == NavigationSurfaceAStarStatus.Pending
            && rayStatus == NavigationRayStatus.Success)
        {
            NavigationRayResult ray = _rayWork.Result;
            NavigationMediumStateRef sourceNode =
                _workspace.PathNodes[sourcePathOrdinal];
            NavigationMediumStateRef candidateNode =
                _workspace.PathNodes[candidatePathOrdinal];
            _workspace.NodeTable.TryGetSlot(sourceNode, out int sourceSlot);
            _workspace.NodeTable.TryGetSlot(candidateNode, out int candidateSlot);
            Fixed64.TrySubtract(
                _workspace.NodeTable.GetRecord(candidateSlot).Cost,
                _workspace.NodeTable.GetRecord(sourceSlot).Cost,
                out Fixed64 rawCost);
            accepted = NavigationSearchFinalizationRules.ShouldAcceptSimplificationRay(
                ray.EndAddress,
                candidate.Address,
                ray.TraversalCost,
                rawCost);
        }

        if (simplificationStatus == NavigationSurfaceAStarStatus.Pending)
        {
            simplificationStatus = NavigationSearchFinalizationRules
                .ResolveAStarEpochStatus(
                    NavigationSurfaceAStarStatus.Pending,
                    IsSimplificationEpochCurrent());
        }
        bool dependenciesMerged = simplificationStatus
                == NavigationSurfaceAStarStatus.Pending
            && TryMergeRayDependencies();
        if (simplificationStatus == NavigationSurfaceAStarStatus.Pending
            && !dependenciesMerged)
        {
            simplificationStatus = NavigationSearchFinalizationRules
                .ResolveAStarEpochStatus(
                    NavigationSurfaceAStarStatus.Pending,
                    IsSimplificationEpochCurrent());
            if (simplificationStatus == NavigationSurfaceAStarStatus.Pending)
            {
                BeginRawCopy(copySuffix: true);
                return Status;
            }
        }
        if (simplificationStatus == NavigationSurfaceAStarStatus.Pending)
        {
            _hasCompletedSimplificationProof = true;
            simplificationStatus = NavigationSearchFinalizationRules
                .ResolveAStarEpochStatus(
                    NavigationSurfaceAStarStatus.Pending,
                    IsWorldCurrent());
        }
        if (simplificationStatus != NavigationSurfaceAStarStatus.Pending)
            return Finish(simplificationStatus);

        var scan = _candidateScan;
        _candidateScan = CandidateScan.None;
        if (!accepted)
        {
            _simplificationCandidatePathOrdinal--;
            if (rayStatus == NavigationRayStatus.Blocked && candidatePathOrdinal == _workspace.PathNodeCount - 1)
                ConsiderDetour();
            return Status;
        }
        _workspace.GuidePoints[_simplificationWriteOrdinal++] = candidate;
        _simplificationSourcePathOrdinal = candidatePathOrdinal;
        _simplificationCandidatePathOrdinal = _workspace.PathNodeCount - 1;
        if (_simplificationSourcePathOrdinal + 1 >= _workspace.PathNodeCount)
            PrepareDependencyFinalization();
        else if (scan == CandidateScan.Detour && _meter.RemainingSimplificationRays > 0)
        {
            // A walker within waypoint tolerance can still be beside the post.
            // Retain the next portal and foot before attempting a longer leg.
            BeginRawCopy(copySuffix: false);
            _candidateScan = CandidateScan.StraightRun;
            _candidateLowerBound = candidatePathOrdinal + 2;
        }
        return Status;
    }

    private bool IsCardinalRoute()
    {
        if (_transitionPayloadWrite != 0 || _crossesMaps
            || _workspace.PathNodes[0].Medium != TraversalMedium.Solid)
            return false;

        // A seam would change maps. An authored connection can skip cells
        // on this same map. Neither belongs in a count of unit grid edges.
        var map = _graph!.GetInstance(_workspace.PathNodes[0].Node.MapOrdinal).Map;
        return map.GridBinding.Configuration.TopologyKind == GridTopologyKind.RectangularPrism
            && _graph.ExplicitConnections.GetSourceOwnerCount(map.MapId) == 0;
    }

    private void ConsiderDetour()
    {
        if (_canSeekDetour && _meter.RemainingSimplificationRays > 0
            && !IsMonotone(_simplificationSourcePathOrdinal, _workspace.PathNodeCount - 1))
        {
            _candidateScan = CandidateScan.Detour;
            _candidateLowerBound = _simplificationSourcePathOrdinal + 1;
        }
    }

    // With only cardinal edges, a suffix stops backtracking exactly when its
    // edge count equals its Manhattan distance. Straight prefixes also form
    // one contiguous range. Visibility is not monotone: always prove the ray.
    private bool AdvanceCandidateScan(ref int nodes)
    {
        ref int low = ref _candidateLowerBound;
        ref int high = ref _simplificationCandidatePathOrdinal;
        while (low < high)
        {
            if (nodes == 0)
                return false;
            nodes--;
            int mid = low + (high - low) / 2;
            bool atOrBeyondTurn = _candidateScan == CandidateScan.Detour
                ? IsMonotone(mid, _workspace.PathNodeCount - 1)
                : !IsStraight(_simplificationSourcePathOrdinal, mid + 1);
            if (atOrBeyondTurn)
                high = mid;
            else
                low = mid + 1;
        }
        return true;
    }

    private VoxelIndex PathIndex(int ordinal) =>
        _workspace.GuidePoints[_workspace.PathNodeGuidePointOrdinals[ordinal]].Address.Index;

    private bool IsMonotone(int from, int to)
    {
        var a = PathIndex(from);
        var b = PathIndex(to);
        return Math.Abs((long)a.x - b.x) + Math.Abs((long)a.z - b.z) == to - from;
    }

    private bool IsStraight(int from, int to)
    {
        var a = PathIndex(from);
        var b = PathIndex(to);
        return a.x == b.x || a.z == b.z;
    }

    private bool TryMergeRayDependencies()
    {
        NavigationDependencyWorkspace target = _workspace.EndpointWorkspace.Dependencies;
        NavigationDependencyWorkspace source = _workspace.RayWorkspace.Dependencies;
        int priorReservation = _finalizationLookupReservation;
        // A terminal ray and both dependency passes are one bounded atomic unit:
        // prove and debit the complete append pass before mutating the target.
        if (!NavigationSearchFinalizationRules.TryPrepareDependencyMerge(
                IsSimplificationEpochCurrent(),
                target,
                source,
                _meter,
                priorReservation,
                out int enlargedReservation))
        {
            return false;
        }
        target.CommitMerge(source);
        _meter.RecordSuccessfulDependencyMerge();
        _finalizationLookupReservation = enlargedReservation;
        return IsSimplificationEpochCurrent();
    }

    private void BeginRawCopy(bool copySuffix)
    {
        _candidateScan = CandidateScan.None;
        _rawCopyOrdinal = _workspace.PathNodeGuidePointOrdinals[
            _simplificationSourcePathOrdinal] + 1;
        // An untouched suffix is already in place. A single raw leg must still
        // advance the anchor so the next leg can try its own shortcuts.
        if (copySuffix && _simplificationWriteOrdinal == _rawCopyOrdinal)
        {
            FinalizeWithoutSimplification();
            return;
        }
        _rawCopyEndOrdinal = copySuffix
            ? _workspace.GuidePointCount - 1
            : _workspace.PathNodeGuidePointOrdinals[_simplificationSourcePathOrdinal + 1];
        _stage = Stage.CopyRaw;
    }

    private void PrepareDependencyFinalization()
    {
        NavigationSurfaceAStarStatus finalizationStatus =
            NavigationSearchFinalizationRules.ResolveAStarEpochStatus(
                NavigationSurfaceAStarStatus.Pending,
                IsWorldCurrent());
        PrepareDependencyFinalization(finalizationStatus);
    }

    internal void PrepareDependencyFinalization(
        NavigationSurfaceAStarStatus finalizationStatus)
    {
        if (finalizationStatus == NavigationSurfaceAStarStatus.Pending)
        {
            _workspace.GuidePointCount = _simplificationWriteOrdinal;
            _meter.ReleaseLookupReservationFloor();
            _finalizationLookupReservation = 0;
            _dependencySort = new NavigationDependencySortWork(_workspace);
            _stage = Stage.SortDependencies;
        }
        ApplyTerminalStatus(finalizationStatus);
    }

    private bool AdvanceDependencyCapture(ref int lookupRemaining, NavigationAStarPayloadCache? cache) =>
        AdvanceDependencyCapture(
            NavigationSearchFinalizationRules.ResolveAStarEpochStatus(
                NavigationSurfaceAStarStatus.Pending,
                IsWorldCurrent()),
            ref lookupRemaining, cache);

    internal bool AdvanceDependencyCapture(
        NavigationSurfaceAStarStatus captureStatus,
        ref int lookupRemaining,
        NavigationAStarPayloadCache? cache = null)
    {
        bool complete = false;
        if (captureStatus == NavigationSurfaceAStarStatus.Pending)
        {
            _dependencyStamp ??= new NavigationDependencyStampWork(
                _graph!,
                _query!.AreaPolicy,
                _workspace.EndpointComponents,
                _workspace.EndpointComponentCount,
                _workspace.EndpointPages,
                _workspace.EndpointPageCount,
                _workspace.EndpointWorkspace.Dependencies.HasTransitionDependency,
                requireGraphVersion: _query.RequiresGraphVersion,
                candidate: cache?.PeekStorageCandidate(
                    (long)_workspace.EndpointComponentCount + _workspace.EndpointPageCount)?.Dependencies);
            int lookupBefore = _meter.LookupProbes;
            complete = _dependencyStamp.Advance(_meter, lookupRemaining);
            lookupRemaining -= _meter.LookupProbes - lookupBefore;
            captureStatus = complete
                ? NavigationSearchFinalizationRules.ResolveAStarEpochStatus(
                    NavigationSurfaceAStarStatus.Pending,
                    IsWorldCurrent())
                : _meter.RemainingLookupProbes == 0
                    ? NavigationSurfaceAStarStatus.BudgetExceeded
                    : NavigationSurfaceAStarStatus.Pending;
        }
        if (captureStatus != NavigationSurfaceAStarStatus.Pending)
        {
            Finish(captureStatus);
            return false;
        }
        return complete;
    }

    internal void CompletePayloadBuild(bool buildEpochCurrent)
    {
        NavigationSurfaceAStarStatus finalStatus =
            NavigationSearchFinalizationRules.ResolveAStarEpochStatus(
                _resultStatus,
                buildEpochCurrent);
        if (buildEpochCurrent)
        {
            NavigationResolvedPathQuery resolved = _query!;
            Fixed64 resultCost = Fixed64.Zero;
            if (_resultStatus == NavigationSurfaceAStarStatus.Success)
            {
                _workspace.NodeTable.TryGetSlot(_goal, out int endSlot);
                resultCost = _workspace.NodeTable.GetRecord(endSlot).Cost;
            }
            Result = new NavigationAStarPayload(
                new NavigationAStarPayloadKey(
                    resolved.Query,
                    resolved.Start.Address,
                    resolved.End.Address,
                    resolved.StartMedium,
                    resolved.TargetMedia),
                _payloadGuidePoints!,
                _payloadTransitionInstructions!,
                resultCost,
                _dependencyStamp!.Result,
                _requiresWorldStamp || _hasCompletedSimplificationProof
                    ? _simplificationWorldChangeSequence
                    : null,
                _resultStatus, _simplificationWorldChangeSequence);
            finalStatus = NavigationSearchFinalizationRules.ResolveAStarEpochStatus(
                _resultStatus,
                IsWorldCurrent());
        }
        ApplyTerminalStatus(finalStatus);
    }

    private bool IsSimplificationEpochCurrent() =>
        NavigationSearchFinalizationRules.IsEpochCurrent(
            epochRequired: true,
            expectedEpoch: _simplificationWorldChangeSequence,
            currentEpoch: _world.ChangeSequence);
}
