//=======================================================================
// NavigationEndpointResolutionWork.cs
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

/// <summary>Resolves one endpoint through bounded GridForge coverage and immutable graph filtering.</summary>
internal sealed class NavigationEndpointResolutionWork
{
    private readonly GridWorld _world;
    private readonly NavigationWorldGraphStore _store;
    private readonly NavigationWorkMeter _meter;
    private readonly NavigationEndpointWorkspace _workspace;
    private readonly NavigationRayWorkspace _rayWorkspace;
    private readonly NavigationRayWork _rayWork;
    private NavigationWorldGraph _graph = null!;
    private NavigationEndpoint _endpoint;
    private TraversalEvaluator _evaluator;
    private NavigationVolumeAnchorEvaluator _volumeEvaluator;
    private TraversalMedia _media;
    private NavigationEndpointRole _role;
    private NavigationResolvedEndpoint _pendingCandidate;
    private int _mapOrdinal;
    private int _generationInputOrdinal;
    private ulong _worldChangeSequence;
    private bool _discoveryComplete;
    private bool _cursorBegun;
    private bool _cursorComplete;
    private bool _requiresWorldStamp;
    private bool _mayOverlap;
    private bool _missingCandidateSlot;
    private Fixed64? _arrivalRadius;
    private int _goalCount;
    private NavigationRegionProof? _region;

    internal NavigationEndpointResolutionWork(
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationWorkMeter meter,
        NavigationEndpointWorkspace workspace,
        NavigationRayWorkspace rayWorkspace,
        NavigationRayWork rayWork)
    {
        ChronicleGuard.ThrowIfNull(world, nameof(world));
        ChronicleGuard.ThrowIfNull(store, nameof(store));
        ChronicleGuard.ThrowIfNull(meter, nameof(meter));
        ChronicleGuard.ThrowIfNull(workspace, nameof(workspace));
        ChronicleGuard.ThrowIfNull(rayWorkspace, nameof(rayWorkspace));
        ChronicleGuard.ThrowIfNull(rayWork, nameof(rayWork));
        _world = world;
        _store = store;
        _meter = meter;
        _workspace = workspace;
        _rayWorkspace = rayWorkspace;
        _rayWork = rayWork;
    }

    internal void Begin(
        NavigationWorldGraph graph,
        NavigationEndpoint endpoint,
        NavigationEndpointRole role,
        NavigationAgentProfile profile,
        NavigationAreaPolicy areaPolicy,
        TraversalMedia media,
        Fixed64? arrivalRadius = null)
    {
        ChronicleGuard.ThrowIfNull(graph, nameof(graph));
        ChronicleGuard.ThrowIfNull(areaPolicy, nameof(areaPolicy));
        ChronicleGuard.ThrowIfArgument(
            role is not NavigationEndpointRole.Start
                and not NavigationEndpointRole.Destination,
            nameof(role),
            "Endpoint role must be start or destination.");
        _graph = graph;
        _endpoint = endpoint;
        _arrivalRadius = arrivalRadius;
        _goalCount = 0;
        _role = role;
        _media = media;
        _evaluator = new TraversalEvaluator(
            graph,
            profile,
            areaPolicy,
            TraversalMedium.Solid);
        _volumeEvaluator = new NavigationVolumeAnchorEvaluator(
            _world,
            graph,
            profile,
            areaPolicy,
            _rayWorkspace);
        _pendingCandidate = default;
        _mapOrdinal = 0;
        _generationInputOrdinal = 0;
        _worldChangeSequence = _world.ChangeSequence;
        // Registration changes advance the world sequence. Finish rejects an
        // obsolete scan, so visibility and clearance can use one overlap check.
        _mayOverlap = _world.MayHaveOverlappingRegistrations;
        _cursorBegun = false;
        _cursorComplete = false;
        _requiresWorldStamp = arrivalRadius.HasValue;
        _missingCandidateSlot = false;
        Result = default;
        _rayWork.Reset();
        _workspace.ResetResolution();
        _discoveryComplete = endpoint.MapId == null && graph.MapCount == 0;
        Status = (endpoint.MapId == null
                && !graph.FitsSpatialMapCapacity(_workspace.CoveredAddressGenerations.Length))
            || (endpoint.MapId != null
                && _workspace.CoveredAddressGenerations.Length == 0)
                ? NavigationEndpointResolutionStatus.CapacityExceeded
                : NavigationEndpointResolutionStatus.Pending;
    }

    internal void Reset()
    {
        if (_goalCount > 0)
            Array.Clear(_workspace.Goals, 0, _goalCount);
        _goalCount = 0;
        _region = null;
        _arrivalRadius = null;
        _graph = null!;
        _endpoint = default;
        _evaluator = default;
        _volumeEvaluator = default;
        _media = default;
        _role = default;
        _pendingCandidate = default;
        _mapOrdinal = 0;
        _generationInputOrdinal = 0;
        _worldChangeSequence = 0;
        _discoveryComplete = false;
        _cursorBegun = false;
        _cursorComplete = false;
        _requiresWorldStamp = false;
        _mayOverlap = false;
        _missingCandidateSlot = false;
        _rayWork.Reset();
        Status = default;
        Result = default;
    }

    internal NavigationEndpointResolutionStatus Status { get; private set; }

    internal NavigationResolvedEndpoint Result { get; private set; }

    internal bool RequiresWorldStamp => _requiresWorldStamp;

    private bool HasStableRegionScope =>
        _endpoint.MapId != null && _media == TraversalMedia.Solid && !_mayOverlap
        && !_graph.HasClosedStructuralScope;

    // A replay borrows the selected buffer until the copy finishes or the request ends.
    internal bool BeginRegion(NavigationRegionProof region)
    {
        if (!HasStableRegionScope)
            return false;

        region.CheckPublication(_graph.GraphVersion, _worldChangeSequence);
        if (!region.HasGoals)
        {
            _region = region;
            region.Begin(_graph.GraphVersion, _worldChangeSequence, _meter);
            return false;
        }

        if (!region.CanReplay(_workspace))
            return false;

        _region = region;
        return true;
    }

    internal bool AdvanceReplay(ref int remaining)
    {
        // Publication clears the scheduler's buffer. Never finish a partial
        // result with evidence from a different graph.
        if (!_region!.HasGoals)
        {
            Finish(NavigationEndpointResolutionStatus.Stale);
            return true;
        }

        if (!_region.Replay(_workspace, ref remaining, ref _goalCount))
            return false;

        // A missing slot is stable for this scan, but a later insertion
        // can add a goal without changing any of the recorded pages.
        _missingCandidateSlot = _region.MissingCandidateSlot;
        _region = null;
        Result = _workspace.Goals[0];
        _cursorComplete = true;
        return true;
    }

    internal ArraySegment<NavigationResolvedEndpoint> TakeGoals(out bool canValidateRegionByPage, ref int remaining)
    {
        canValidateRegionByPage = false;
        if (_goalCount == 0)
            return default;

        // On a single visible Solid grid, every slotted candidate records its
        // page before qualification. Closed components can hide eligible goals.
        canValidateRegionByPage = !_missingCandidateSlot && HasStableRegionScope;
        var goals = new ArraySegment<NavigationResolvedEndpoint>(_workspace.Goals, 0, _goalCount);
        _region?.Save(goals, _missingCandidateSlot, _meter, ref remaining);
        _goalCount = 0;
        return goals;
    }

    internal NavigationEndpointResolutionStatus Advance(
        int lookupStepLimit,
        int endpointCandidateStepLimit)
    {
        ChronicleGuard.ThrowIfNegative(lookupStepLimit, nameof(lookupStepLimit));
        ChronicleGuard.ThrowIfNegative(
            endpointCandidateStepLimit,
            nameof(endpointCandidateStepLimit));
        if (Status != NavigationEndpointResolutionStatus.Pending)
            return Status;

        if (_pendingCandidate.Node.IsValid)
        {
            if (lookupStepLimit == 0)
                return Status;
            NavigationEndpointResolutionStatus candidateStatus = AdvanceCandidateRay();
            if (candidateStatus != NavigationEndpointResolutionStatus.Pending)
                return candidateStatus;
            return Status;
        }
        if (_cursorComplete)
        {
            return Finish(NavigationSearchFinalizationRules.ResolveEndpointCursorStatus(
                Result.Node.IsValid));
        }

        int lookupRemaining = Math.Min(lookupStepLimit, _meter.RemainingLookupProbes);
        int candidateRemaining = Math.Min(
            endpointCandidateStepLimit,
            _meter.RemainingEndpointCandidates);
        if (!_discoveryComplete)
        {
            if (lookupRemaining == 0)
            {
                return _meter.RemainingLookupProbes == 0
                    ? Finish(NavigationEndpointResolutionStatus.BudgetExceeded)
                    : Status;
            }
            DiscoverGeneration();
            _meter.TryConsumeLookupProbes(1);
            lookupRemaining--;
            if (!_discoveryComplete || lookupRemaining == 0)
                return Status;
        }

        if (!_cursorBegun)
        {
            if (_workspace.CoveredAddressGenerationCount == 0)
                return Finish(NavigationEndpointResolutionStatus.NoMap);
            if (!TryGetBounds(out Vector3d minimum, out Vector3d maximum))
                return Finish(NavigationEndpointResolutionStatus.CostOverflow);
            // Generation storage and the cursor are constructed from the same map capacity,
            // and Begin rejects a graph whose count exceeds that storage before discovery.
            Array.Sort(_workspace.CoveredAddressGenerations, 0, _workspace.CoveredAddressGenerationCount);
            _world.TryBeginCoveredAddresses(
                _workspace.CoveredAddressCursor,
                minimum,
                maximum,
                _workspace.CoveredAddressGenerationCount);
            _cursorBegun = true;
        }

        while (lookupRemaining > 0)
        {
            bool binding = _generationInputOrdinal
                < _workspace.CoveredAddressGenerationCount;
            // Never spend the last query lookup buffering an output that
            // this frame cannot accept. If the query itself has no candidates
            // left, a hex cursor can still finish on empty address probes.
            if (candidateRemaining == 0 && _meter.RemainingEndpointCandidates > 0 && !binding)
                return Status;
            ReadOnlySpan<GridCoveredAddressGeneration> input = binding
                ? _workspace.CoveredAddressGenerations.AsSpan(
                    _generationInputOrdinal,
                    _workspace.CoveredAddressGenerationCount - _generationInputOrdinal)
                : ReadOnlySpan<GridCoveredAddressGeneration>.Empty;
            GridCoveredAddressCursorStatus cursorStatus = _world.AdvanceCoveredAddresses(
                _workspace.CoveredAddressCursor,
                input,
                _workspace.CoveredAddressOutput,
                lookupProbeLimit: binding ? lookupRemaining : 0,
                addressProbeLimit: binding ? 0 : lookupRemaining,
                outputLimit: candidateRemaining > 0 ? 1 : 0,
                out int lookupProbes,
                out int addressProbes,
                out int inputsConsumed,
                out int outputCount);
            _cursorComplete = cursorStatus == GridCoveredAddressCursorStatus.Complete;
            int consumedLookup = checked(lookupProbes + addressProbes);
            _meter.TryConsumeLookupProbes(consumedLookup);
            lookupRemaining -= consumedLookup;
            _generationInputOrdinal += inputsConsumed;
            if (cursorStatus == GridCoveredAddressCursorStatus.Stale)
                return Finish(NavigationEndpointResolutionStatus.Stale);
            if (outputCount != 0)
            {
                _meter.TryConsumeEndpointCandidates(1);
                candidateRemaining--;
                int lookupBeforeCandidate = _meter.LookupProbes;
                bool continueCandidates = ConsiderCandidate(_workspace.CoveredAddressOutput[0]);
                NavigationAcquisitionSlice.ConsumeAtomicLookups(ref lookupRemaining, _meter, lookupBeforeCandidate);
                if (!continueCandidates)
                    return Status;
            }
            if (cursorStatus == GridCoveredAddressCursorStatus.Complete)
            {
                return Finish(NavigationSearchFinalizationRules.ResolveEndpointCursorStatus(
                    Result.Node.IsValid));
            }
            // With probes available, only a real pending output can
            // block the cursor. It would exceed the query's total budget.
            if (consumedLookup == 0 && outputCount == 0)
                return Finish(NavigationEndpointResolutionStatus.BudgetExceeded);
        }

        return _meter.RemainingLookupProbes == 0
            ? Finish(NavigationEndpointResolutionStatus.BudgetExceeded)
            : Status;
    }

    private void DiscoverGeneration()
    {
        if (_endpoint.MapId != null)
        {
            if (_graph.TryGetCoveredAddressGeneration(
                    _endpoint.MapId,
                    out GridCoveredAddressGeneration generation, spatialOnly: true))
            {
                _workspace.CoveredAddressGenerations[0] = generation;
                _workspace.CoveredAddressGenerationCount = 1;
            }
            // A named scan binds exactly one generation. Keep its graph
            // ordinal for all of the addresses the cursor will emit.
            _mapOrdinal = _graph.FindMapOrdinal(_endpoint.MapId);
            _discoveryComplete = true;
            return;
        }

        // This method is called only while discovery is incomplete, so the ordinal is in range.
        if (_graph.TryGetCoveredAddressGeneration(
            _mapOrdinal,
            out _,
            out GridCoveredAddressGeneration generationAtOrdinal, spatialOnly: true))
        {
            _workspace.CoveredAddressGenerations[
                _workspace.CoveredAddressGenerationCount++] = generationAtOrdinal;
        }
        _mapOrdinal++;
        _discoveryComplete = _mapOrdinal >= _graph.MapCount;
    }

    internal bool ConsiderCandidate(GridCoveredAddress candidate)
    {
        // A map-qualified spatial request narrows discovery to that generation.
        // The candidate and its body still occupy the world's visible cells.
        if (_mayOverlap)
        {
            var cell = new WorldVoxelIndex(_world.SpawnToken, candidate.GridIndex, candidate.GridSpawnToken, candidate.VoxelIndex);
            var visibility = _world.GetCellVisibility(cell, _meter.RemainingLookupProbes, out int probes);
            _meter.TryConsumeLookupProbes(probes);
            if (visibility == GridCellVisibility.ProbeLimitReached || visibility == GridCellVisibility.Stale)
            {
                Finish(visibility == GridCellVisibility.Stale ? NavigationEndpointResolutionStatus.Stale
                    : NavigationEndpointResolutionStatus.BudgetExceeded);
                return false;
            }
            if (visibility != GridCellVisibility.Visible)
                return true;
        }
        string? mapId = _endpoint.MapId;
        int ordinal = _mapOrdinal;
        if (mapId == null)
        {
            _graph.TryGetMapId(candidate.ConfigurationKey, candidate.GridIndex, candidate.GridSpawnToken, out mapId);
            ordinal = _graph.FindMapOrdinal(mapId);
        }
        if (!_graph.TryGetNodeRef(ordinal, candidate.VoxelIndex, out NavigationNodeRef node))
        {
            // An insertion here could add a goal without touching any recorded page.
            _missingCandidateSlot = true;
            return true;
        }
        int page = node.CellSlot / NavigationSemanticPage.SlotCount;
        if (!_workspace.TryRecordPage(mapId, page))
        {
            Finish(NavigationEndpointResolutionStatus.CapacityExceeded);
            return false;
        }
        // Mirror even rejected reads and identities already seen by this
        // start. Flow's separate search recorder can grow and owns its lifetime.
        if (_region != null && !_region.RecordPage(page))
            _region = null;
        bool consumedVolumeWork = false;
        bool qualified = TryQualifyCandidate(
                node,
                out TraversalMedia qualifyingMedia,
                out TraversalMedium resolutionMedium,
                out Vector3d footAnchor,
                out Fixed64 distance,
                out consumedVolumeWork);
        if (consumedVolumeWork)
            _requiresWorldStamp = true;
        if (!qualified)
            return Status == NavigationEndpointResolutionStatus.Pending
                && !consumedVolumeWork;
        var address = new NavigationCellAddress(mapId, candidate.VoxelIndex);
        var resolved = new NavigationResolvedEndpoint(
            node,
            address,
            qualifyingMedia,
            resolutionMedium,
            footAnchor,
            distance);
        if (_arrivalRadius.HasValue)
        {
            var goals = _workspace.Goals;
            if (_goalCount == goals.Length)
            {
                Finish(NavigationEndpointResolutionStatus.CapacityExceeded);
                return false;
            }
            if (_goalCount == NavigationRegionProof.MaxGoals)
                _region = null;
            if (!TryRecordComponents(resolved))
            {
                Finish(NavigationEndpointResolutionStatus.CapacityExceeded);
                return false;
            }
            goals[_goalCount++] = resolved;
            if (_goalCount == 1)
                Result = resolved;
            return !consumedVolumeWork;
        }
        if (!SelectPreferredCandidate(
                Result.Node.IsValid,
                Result,
                resolved,
                out _))
        {
            return true;
        }
        if (_endpoint.Resolution == EndpointResolutionPolicy.Strict
            || (qualifyingMedia & TraversalMedia.Solid) == 0)
        {
            Result = resolved;
            return _endpoint.Resolution == EndpointResolutionPolicy.Strict
                && resolutionMedium == TraversalMedium.Solid;
        }

        _pendingCandidate = resolved;
        _graph.TryGetNodeState(node, out NavigationNodeState state);
        Vector3d start = _role == NavigationEndpointRole.Start
            ? _endpoint.Position
            : state.FootAnchor;
        Vector3d end = _role == NavigationEndpointRole.Start
            ? state.FootAnchor
            : _endpoint.Position;
        NavigationRayChainConstraint constraint = _role == NavigationEndpointRole.Start
            ? NavigationRayChainConstraint.FinishAt(address)
            : NavigationRayChainConstraint.SeedAt(address);
        _rayWork.Begin(new NavigationRayRequest(
            _world,
            _store,
            _graph,
            _evaluator.Profile,
            _evaluator.AreaPolicy,
            TraversalMedium.Solid,
            start,
            end,
            _role == NavigationEndpointRole.Start
                ? NavigationRayEndpointAllowance.StartPrefix
                : NavigationRayEndpointAllowance.DestinationSuffix,
            constraint));
        return false;
    }

    private NavigationEndpointResolutionStatus AdvanceCandidateRay()
    {
        NavigationRayStatus rayStatus = _rayWork.Advance(_meter);
        if (rayStatus is NavigationRayStatus.Success or NavigationRayStatus.Blocked)
        {
            if (!TryMergeRayDependencies())
                return Finish(NavigationEndpointResolutionStatus.CapacityExceeded);
            if (rayStatus == NavigationRayStatus.Success)
                Result = _pendingCandidate;
            else
                TryAcceptPendingVolumeFallback();
            _pendingCandidate = default;
            _rayWork.Reset();
            return Status;
        }
        return Finish((NavigationEndpointResolutionStatus)((byte)rayStatus + 1));
    }

    private bool TryMergeRayDependencies()
    {
        NavigationDependencyWorkspace dependencies = _rayWorkspace.Dependencies;
        for (int i = 0; i < dependencies.ComponentCount; i++)
        {
            if (!_workspace.TryRecordComponent(dependencies.Components[i]))
                return false;
        }
        for (int i = 0; i < dependencies.PageCount; i++)
        {
            GraphPageDependencyAddress page = dependencies.Pages[i];
            if (!_workspace.TryRecordPage(page.MapId, page.PageIndex))
                return false;
        }
        return true;
    }

    private void TryAcceptPendingVolumeFallback()
    {
        TraversalMedia volumeMedia = _pendingCandidate.Media & TraversalMedia.AnyVolume;
        if (volumeMedia == TraversalMedia.None)
            return;
        _graph.TryGetNodeState(
            _pendingCandidate.Node,
            out NavigationNodeState state);
        state.TryGetCenteredVolumeFootAnchor(
            _evaluator.Profile.Shape.Height,
            out Vector3d footAnchor);
        _ = Vector3d.TryGetDistance(
            _endpoint.Position,
            footAnchor,
            out Fixed64 distance);

        TraversalMedium medium = FirstVolumeMedium(volumeMedia);
        var candidate = new NavigationResolvedEndpoint(
            _pendingCandidate.Node,
            _pendingCandidate.Address,
            volumeMedia,
            medium,
            footAnchor,
            distance);
        SelectPreferredCandidate(
            Result.Node.IsValid,
            Result,
            candidate,
            out NavigationResolvedEndpoint preferred);
        Result = preferred;
    }

    internal static bool SelectPreferredCandidate(
        bool hasCurrent,
        NavigationResolvedEndpoint current,
        NavigationResolvedEndpoint candidate,
        out NavigationResolvedEndpoint preferred)
    {
        bool selectCandidate = !hasCurrent
            || candidate.ResolutionDistance < current.ResolutionDistance
            || (candidate.ResolutionDistance == current.ResolutionDistance
                && candidate.Address.CompareTo(current.Address) < 0);
        preferred = selectCandidate ? candidate : current;
        return selectCandidate;
    }

    private bool TryGetBounds(out Vector3d minimum, out Vector3d maximum)
    {
        if (_arrivalRadius is Fixed64 radius)
        {
            var extent = new Vector3d(radius, radius, radius);
            // Only the candidate box clips to representable space. Admission uses the exact squared distance.
            minimum = _endpoint.Position - extent;
            maximum = _endpoint.Position + extent;
            return true;
        }
        Fixed64 distance = _endpoint.Resolution == EndpointResolutionPolicy.Strict
            ? Fixed64.Zero
            : _endpoint.MaxResolutionDistance;
        Fixed64 minX = default;
        Fixed64 minY = default;
        Fixed64 minZ = default;
        Fixed64 maxX = default;
        Fixed64 maxY = default;
        Fixed64 maxZ = default;
        bool boundsValid = Fixed64.TrySubtract(
                _endpoint.Position.X,
                distance,
                out minX)
            && Fixed64.TrySubtract(_endpoint.Position.Y, distance, out minY)
            && Fixed64.TrySubtract(_endpoint.Position.Z, distance, out minZ)
            && Fixed64.TryAdd(_endpoint.Position.X, distance, out maxX)
            && Fixed64.TryAdd(_endpoint.Position.Y, distance, out maxY)
            && Fixed64.TryAdd(_endpoint.Position.Z, distance, out maxZ);
        if (!boundsValid)
        {
            minimum = default;
            maximum = default;
            return false;
        }
        minimum = new Vector3d(minX, minY, minZ);
        maximum = new Vector3d(maxX, maxY, maxZ);
        return true;
    }

    private NavigationEndpointResolutionStatus Finish(
        NavigationEndpointResolutionStatus status)
    {
        _pendingCandidate = default;
        _rayWork.Reset();
        if (status == NavigationEndpointResolutionStatus.Success
            && !_arrivalRadius.HasValue && !TryRecordComponents(Result))
            status = NavigationEndpointResolutionStatus.CapacityExceeded;
        bool dependenciesWereRead = status == NavigationEndpointResolutionStatus.Success
            || (status == NavigationEndpointResolutionStatus.InvalidEndpoint
                && (_workspace.PageCount != 0 || _workspace.ComponentCount != 0));
        bool epochWasCurrent = NavigationSearchFinalizationRules.IsEpochCurrent(
            epochRequired: true,
            expectedEpoch: _worldChangeSequence,
            currentEpoch: _world.ChangeSequence);
        bool dependenciesAreCurrent = !dependenciesWereRead
            || (epochWasCurrent && AreDependenciesCurrent());
        // Dependency validation can observe several immutable records, so recheck the
        // world epoch before publishing the terminal result.
        bool epochIsCurrent = epochWasCurrent
            && (!_arrivalRadius.HasValue || ReferenceEquals(_graph, _store.Current))
            && NavigationSearchFinalizationRules.IsEpochCurrent(
                epochRequired: true,
                expectedEpoch: _worldChangeSequence,
                currentEpoch: _world.ChangeSequence);
        status = NavigationSearchFinalizationRules.ResolveEndpointStatus(
            status,
            dependenciesWereRead,
            dependenciesAreCurrent,
            epochIsCurrent);
        Status = status;
        if (status != NavigationEndpointResolutionStatus.Success)
            Result = default;
        return Status;
    }

    private bool AreDependenciesCurrent()
    {
        NavigationWorldGraph current = _store.Current;
        NavigationAreaPolicy areaPolicy = _evaluator.AreaPolicy;
        if (_graph.AreaCatalog.TryGet(
                areaPolicy.Key,
                out NavigationAreaPolicy expectedPolicy)
            && (!current.AreaCatalog.TryGet(
                    areaPolicy.Key,
                    out NavigationAreaPolicy currentPolicy)
                || !currentPolicy.ContentEquals(expectedPolicy)))
        {
            return false;
        }
        NavigationDependencyWorkspace dependencies = _workspace.Dependencies;
        for (int i = 0; i < dependencies.ComponentCount; i++)
        {
            NavigationSurfaceComponentKey key = dependencies.Components[i];
            _graph.TryGetComponentDependency(key, out GraphComponentDependency prior);
            if (!current.TryGetComponentDependency(key, out GraphComponentDependency next)
                || !prior.Equals(next))
            {
                return false;
            }
        }
        for (int i = 0; i < dependencies.PageCount; i++)
        {
            GraphPageDependencyAddress address = dependencies.Pages[i];
            _graph.TryGetPageDependency(address, out GraphPageDependency prior);
            if (!current.TryGetPageDependency(address, out GraphPageDependency next)
                || !prior.Equals(next))
            {
                return false;
            }
        }
        return true;
    }

    private bool TryQualifyCandidate(
        NavigationNodeRef node,
        out TraversalMedia qualifyingMedia,
        out TraversalMedium resolutionMedium,
        out Vector3d footAnchor,
        out Fixed64 distance,
        out bool consumedVolumeWork)
    {
        qualifyingMedia = TraversalMedia.None;
        resolutionMedium = default;
        footAnchor = default;
        distance = default;
        consumedVolumeWork = false;
        if ((_media & TraversalMedia.Solid) != 0
            && _evaluator.TryGetPassableNode(node, out var state, out _, out var prism)
            && (!_arrivalRadius.HasValue || GridCellGeometry.IsNavigationBodyAnchorValid(
                prism, state.FootAnchor, _evaluator.Profile.Shape.Radius, _evaluator.Profile.Shape.Height, default)))
        {
            bool available = true;
            if (_mayOverlap)
            {
                var placement = _volumeEvaluator.EvaluateSurfaceSegment(node, node, state.FootAnchor, state.FootAnchor,
                    _meter, _workspace.Dependencies);
                if (placement > NavigationVolumeAnchorStatus.Unavailable)
                {
                    Finish((NavigationEndpointResolutionStatus)((byte)placement + 2));
                    return false;
                }
                available = placement == NavigationVolumeAnchorStatus.Success;
            }
            if (available && !ConsiderSolid(state.FootAnchor, ref qualifyingMedia, ref resolutionMedium, ref footAnchor, ref distance))
                return false;
        }

        TraversalMedia requestedVolume = _media & TraversalMedia.AnyVolume;
        if (requestedVolume != TraversalMedia.None)
        {
            consumedVolumeWork = true;
            NavigationVolumeAnchorStatus volumeStatus = _volumeEvaluator.Evaluate(
                node,
                requestedVolume,
                _meter,
                _workspace.Dependencies,
                out Vector3d volumeFoot,
                out TraversalMedia volumeMedia);
            if (volumeStatus is NavigationVolumeAnchorStatus.BudgetExceeded
                or NavigationVolumeAnchorStatus.CostOverflow
                or NavigationVolumeAnchorStatus.CapacityExceeded
                or NavigationVolumeAnchorStatus.Stale)
            {
                Finish((NavigationEndpointResolutionStatus)((byte)volumeStatus + 2));
                return false;
            }
            for (TraversalMedium medium = TraversalMedium.Gas;
                 medium <= TraversalMedium.Liquid;
                 medium++)
            {
                if ((volumeMedia & NavigationCell.ToMedia(medium)) != 0
                    && !ConsiderMedium(
                        medium,
                        volumeFoot,
                        ref qualifyingMedia,
                        ref resolutionMedium,
                        ref footAnchor,
                        ref distance))
                {
                    Finish(NavigationEndpointResolutionStatus.CostOverflow);
                    return false;
                }
            }
        }
        return qualifyingMedia != TraversalMedia.None;
    }

    private bool ConsiderSolid(Vector3d candidateAnchor, ref TraversalMedia qualifyingMedia,
        ref TraversalMedium resolutionMedium, ref Vector3d footAnchor, ref Fixed64 distance)
    {
        if (ConsiderMedium(TraversalMedium.Solid, candidateAnchor, ref qualifyingMedia, ref resolutionMedium, ref footAnchor, ref distance))
            return true;
        Finish(NavigationEndpointResolutionStatus.CostOverflow);
        return false;
    }

    private bool ConsiderMedium(
        TraversalMedium medium,
        Vector3d anchor,
        ref TraversalMedia qualifyingMedia,
        ref TraversalMedium resolutionMedium,
        ref Vector3d footAnchor,
        ref Fixed64 distance)
    {
        Fixed64 candidateDistance = default;
        if (_arrivalRadius is Fixed64 radius)
        {
            if (Vector3d.CompareDistanceSquared(_endpoint.Position, anchor, Vector3d.Zero,
                new Vector3d(radius, Fixed64.Zero, Fixed64.Zero)) > 0)
                return true;
        }
        else
        {
            if (!Vector3d.TryGetDistance(_endpoint.Position, anchor, out candidateDistance))
                return false;
            if (_endpoint.Resolution == EndpointResolutionPolicy.NearestNavigable
                && candidateDistance > _endpoint.MaxResolutionDistance)
                return true;
        }
        qualifyingMedia |= NavigationCell.ToMedia(medium);
        if (resolutionMedium == TraversalMedium.Unknown
            || candidateDistance < distance
            || (candidateDistance == distance && (int)medium < (int)resolutionMedium))
        {
            resolutionMedium = medium;
            footAnchor = anchor;
            distance = candidateDistance;
        }
        return true;
    }

    private bool TryRecordComponents(in NavigationResolvedEndpoint endpoint)
    {
        for (TraversalMedium medium = TraversalMedium.Solid;
             medium <= TraversalMedium.Liquid;
             medium++)
        {
            if ((endpoint.Media & NavigationCell.ToMedia(medium)) == 0)
                continue;
            _graph.TryGetSurfaceComponent(
                endpoint.Address,
                medium,
                out NavigationSurfaceComponentKey componentKey,
                out _);
            if (_region != null && !_region.RecordComponent(componentKey))
                _region = null;
            if (!_workspace.TryRecordComponent(componentKey))
                return false;
        }
        return true;
    }

    private static TraversalMedium FirstVolumeMedium(TraversalMedia media)
    {
        if ((media & TraversalMedia.Gas) != 0)
            return TraversalMedium.Gas;
        return TraversalMedium.Liquid;
    }

}
