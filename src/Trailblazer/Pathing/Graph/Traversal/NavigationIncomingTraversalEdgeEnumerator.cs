//=======================================================================
// NavigationIncomingTraversalEdgeEnumerator.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Grids;

namespace Trailblazer.Pathing;

/// <summary>Discovers incoming candidates and recovers their exact forward edge.</summary>
internal struct NavigationIncomingTraversalEdgeEnumerator
{
    private readonly GridWorld _world;
    private readonly NavigationWorldGraph? _graph;
    private readonly NavigationMediumStateRef _destination;
    private readonly NavigationAgentProfile _profile;
    private readonly NavigationAreaPolicy _areaPolicy;
    private readonly NavigationRayWorkspace _workspace;
    private readonly bool _allowTransitions;
    private NavigationIncomingSurfaceEdgeEnumerator _surfaceIncoming;
    private EndpointEnumerator _volumeSeams;
    private NavigationAutomaticSeamRef _volumeSeamLookahead;
    private NavigationTransitionPage.Enumerator _definitions;
    private NavigationPublishedTransition _definitionLookahead;
    // Flow can reuse this storage for replay after the last incoming edge.
    internal NavigationTraversalEdgeEnumerator Outgoing;
    private NavigationMediumStateRef _candidateSource;
    private NavigationTraversalEdgeKind _candidateTraversalKind;
    private NavigationGraphEdge _candidateSurfaceEdge;
    private TraversalTransitionType _candidateType;
    private NavigationTransitionIdentityKind _candidateKind;
    private string _candidateOwnerMapId;
    private string _candidateId;
    private NavigationCellAddress _lastRuleSourceAddress;
    private TraversalMedium _lastRuleSourceMedium;
    private TraversalTransitionType _lastRuleType;
    private string _lastRuleId;
    private TraversalTransitionRule _scannedRule;
    private NavigationMediumStateRef _scannedRuleSource;
    private NavigationCellAddress _scannedRuleAddress;
    private int _ruleScanIndex;
    private int _ruleContactDirection;
    private bool _started;
    private bool _definitionsComplete;
    private bool _hasDefinitionLookahead;
    private bool _definitionNeedsDebit;
    private bool _hasLastRule;
    private bool _rescanActive;
    private bool _ruleScanActive;
    private bool _hasScannedRule;
    private bool _hasVolumeSeamLookahead;
    private bool _volumeSeamsComplete;
    private bool _baseComplete;
    private uint _visitedVolumeDirections;

    internal NavigationIncomingTraversalEdgeEnumerator(
        GridWorld world,
        NavigationWorldGraph graph,
        NavigationMediumStateRef destination,
        NavigationAgentProfile profile,
        NavigationAreaPolicy areaPolicy,
        NavigationRayWorkspace workspace,
        bool allowTransitions)
    {
        ChronicleGuard.ThrowIfNull(world, nameof(world));
        ChronicleGuard.ThrowIfNull(graph, nameof(graph));
        ChronicleGuard.ThrowIfNull(areaPolicy, nameof(areaPolicy));
        ChronicleGuard.ThrowIfNull(workspace, nameof(workspace));
        bool foundDestinationAddress = graph.TryGetNodeAddress(
            destination.Node,
            out NavigationCellAddress destinationAddress);
        System.Diagnostics.Debug.Assert(
            destination.IsValid && foundDestinationAddress,
            "Incoming traversal enumerators own a valid destination from their immutable graph.");
        _world = world;
        _graph = graph;
        _destination = destination;
        _profile = profile;
        _areaPolicy = areaPolicy;
        _workspace = workspace;
        _allowTransitions = allowTransitions;
        _surfaceIncoming = destination.Medium == TraversalMedium.Solid
            ? graph.EnumerateIncomingSurfaceEdges(destination.Node)
            : default;
        _volumeSeams = (destination.Medium == TraversalMedium.Gas
                || destination.Medium == TraversalMedium.Liquid)
                ? graph.AutomaticSeams.GetActiveEndpointEnumerator(destinationAddress)
                : default;
        _volumeSeamLookahead = default;
        _definitions = allowTransitions
            ? graph.EnumerateIncomingTransitionCandidates(destination)
            : default;
        _definitionLookahead = default;
        Outgoing = default;
        _candidateSource = default;
        _candidateTraversalKind = default;
        _candidateSurfaceEdge = default;
        _candidateType = default;
        _candidateKind = default;
        _candidateOwnerMapId = string.Empty;
        _candidateId = string.Empty;
        _lastRuleSourceAddress = default;
        _lastRuleSourceMedium = default;
        _lastRuleType = default;
        _lastRuleId = string.Empty;
        _scannedRule = default;
        _scannedRuleSource = default;
        _scannedRuleAddress = default;
        _ruleScanIndex = 0;
        _ruleContactDirection = -1;
        _started = false;
        _definitionsComplete = !allowTransitions;
        _hasDefinitionLookahead = false;
        _definitionNeedsDebit = false;
        _hasLastRule = false;
        _rescanActive = false;
        _ruleScanActive = false;
        _hasScannedRule = false;
        _hasVolumeSeamLookahead = false;
        _volumeSeamsComplete = destination.Medium != TraversalMedium.Gas
            && destination.Medium != TraversalMedium.Liquid;
        _baseComplete = false;
        _visitedVolumeDirections = 0;
        CurrentPredecessor = default;
        CurrentKind = default;
        CurrentOrdinal = -1;
        CurrentCost = default;
        CurrentTransitionId = string.Empty;
        CurrentTransitionOwnerMapId = string.Empty;
        CurrentTransitionType = default;
        CurrentTransitionHints = default;
        CurrentTransitionIdentityKind = default;
        RequiresWorldStamp = destination.Medium == TraversalMedium.Gas
            || destination.Medium == TraversalMedium.Liquid;
    }

    internal NavigationMediumStateRef CurrentPredecessor { get; private set; }

    internal NavigationTraversalEdgeKind CurrentKind { get; private set; }

    internal int CurrentOrdinal { get; private set; }

    internal Fixed64 CurrentCost { get; private set; }

    internal string CurrentTransitionId { get; private set; }

    internal string CurrentTransitionOwnerMapId { get; private set; }

    internal TraversalTransitionType CurrentTransitionType { get; private set; }

    internal TraversalTransitionLocomotionHints CurrentTransitionHints { get; private set; }

    internal NavigationTransitionIdentityKind CurrentTransitionIdentityKind { get; private set; }

    internal bool RequiresWorldStamp { get; private set; }

    internal Vector3d CurrentTransitionSourceAction =>
        CurrentKind == NavigationTraversalEdgeKind.Transition
            ? Outgoing.CurrentTransitionSourceAction
            : default;

    internal Vector3d CurrentTransitionDestinationAction =>
        CurrentKind == NavigationTraversalEdgeKind.Transition
            ? Outgoing.CurrentTransitionDestinationAction
            : default;

    internal NavigationTraversalEdgeAdvanceStatus AdvanceOne(
        NavigationWorkMeter meter,
        NavigationDependencyWorkspace dependencies,
        ref int edgeStepRemaining,
        ref int connectionStepRemaining)
    {
        int lookupRemaining = int.MaxValue;
        return AdvanceOne(meter, dependencies, ref edgeStepRemaining, ref connectionStepRemaining, ref lookupRemaining);
    }

    internal NavigationTraversalEdgeAdvanceStatus AdvanceOne(
        NavigationWorkMeter meter, NavigationDependencyWorkspace dependencies,
        ref int edgeStepRemaining, ref int connectionStepRemaining, ref int lookupRemaining,
        NavigationVolumeEdgeCache? volumeEdges = null)
    {
        ChronicleGuard.ThrowIfNull(meter, nameof(meter));
        ChronicleGuard.ThrowIfNull(dependencies, nameof(dependencies));
        ChronicleGuard.ThrowIfNegative(edgeStepRemaining, nameof(edgeStepRemaining));
        ChronicleGuard.ThrowIfNegative(lookupRemaining, nameof(lookupRemaining));
        ChronicleGuard.ThrowIfNegative(
            connectionStepRemaining,
            nameof(connectionStepRemaining));
        System.Diagnostics.Debug.Assert(_graph != null,
            "Incoming traversal enumerators must be initialized with an immutable graph destination.");
        if (!_started && _allowTransitions)
        {
            dependencies.RecordTransitionDependency();
            bool found = _graph.TryGetNodeAddress(
                _destination.Node,
                out NavigationCellAddress address);
            System.Diagnostics.Debug.Assert(found,
                "Incoming traversal starts from a published destination state.");
            if (!dependencies.TryRecordPage(
                    address.MapId,
                    _destination.Node.CellSlot / NavigationSemanticPage.SlotCount))
            {
                return NavigationTraversalEdgeAdvanceStatus.CapacityExceeded;
            }
            _started = true;
        }

        while (lookupRemaining != 0)
        {
            if (!_rescanActive)
            {
                if (!_baseComplete)
                {
                    NavigationTraversalEdgeAdvanceStatus baseStatus = PrepareBaseCandidate(
                        meter,
                        ref edgeStepRemaining);
                    if (baseStatus != NavigationTraversalEdgeAdvanceStatus.Complete)
                        return baseStatus;
                    _baseComplete = true;
                }
                if (!_allowTransitions)
                    return Complete();
                NavigationTraversalEdgeAdvanceStatus prepared = PrepareCandidate(
                    meter,
                    ref edgeStepRemaining);
                if (prepared != NavigationTraversalEdgeAdvanceStatus.Pending
                    || !_rescanActive)
                {
                    return prepared;
                }
                return NavigationTraversalEdgeAdvanceStatus.Pending;
            }

            NavigationTraversalEdgeAdvanceStatus status = Outgoing.AdvanceOne(
                meter,
                dependencies,
                ref edgeStepRemaining,
                ref connectionStepRemaining,
                ref lookupRemaining,
                volumeEdges: volumeEdges);
            if (Outgoing.RequiresWorldStamp)
                RequiresWorldStamp = true;
            if (status == NavigationTraversalEdgeAdvanceStatus.Complete)
            {
                _rescanActive = false;
                continue;
            }
            if (status != NavigationTraversalEdgeAdvanceStatus.Edge)
                return status;
            if (!MatchesCandidate())
            {
                continue;
            }

            CurrentPredecessor = _candidateSource;
            CurrentKind = Outgoing.CurrentKind;
            CurrentOrdinal = Outgoing.CurrentOrdinal;
            CurrentCost = Outgoing.CurrentCost;
            CurrentTransitionId = Outgoing.CurrentTransitionId;
            CurrentTransitionOwnerMapId = Outgoing.CurrentTransitionOwnerMapId;
            CurrentTransitionType = Outgoing.CurrentTransitionType;
            CurrentTransitionHints = Outgoing.CurrentTransitionHints;
            CurrentTransitionIdentityKind = Outgoing.CurrentTransitionIdentityKind;
            _rescanActive = false;
            return NavigationTraversalEdgeAdvanceStatus.Edge;
        }
        return NavigationTraversalEdgeAdvanceStatus.Blocked;
    }

    private NavigationTraversalEdgeAdvanceStatus PrepareBaseCandidate(
        NavigationWorkMeter meter,
        ref int edgeStepRemaining)
    {
        if (_destination.Medium == TraversalMedium.Solid)
        {
            NavigationSurfaceEdgeAdvanceStatus status = _surfaceIncoming.AdvanceOne(
                meter,
                ref edgeStepRemaining);
            if (status == NavigationSurfaceEdgeAdvanceStatus.Complete)
                return NavigationTraversalEdgeAdvanceStatus.Complete;
            if (status == NavigationSurfaceEdgeAdvanceStatus.Blocked)
            {
                return meter.RemainingEvaluatedEdges == 0
                    ? NavigationTraversalEdgeAdvanceStatus.BudgetExceeded
                    : NavigationTraversalEdgeAdvanceStatus.Blocked;
            }
            if (status != NavigationSurfaceEdgeAdvanceStatus.Edge)
                return NavigationTraversalEdgeAdvanceStatus.Pending;
            NavigationIncomingSurfaceEdge candidate = _surfaceIncoming.Current;
            _candidateSource = new NavigationMediumStateRef(
                candidate.Predecessor,
                TraversalMedium.Solid);
            _candidateTraversalKind = NavigationTraversalEdgeKind.Surface;
            _candidateSurfaceEdge = candidate.ForwardEdge;
            BeginOutgoingRescan();
            return NavigationTraversalEdgeAdvanceStatus.Pending;
        }
        int selectedDirection = -1;
        NavigationMediumStateRef selected = default;
        NavigationCellAddress selectedAddress = default;
        int count = _graph!.GetCompleteDirectionCount(_destination.Node);
        for (int direction = 0; direction < count; direction++)
        {
            if ((_visitedVolumeDirections & (1U << direction)) != 0)
                continue;
            if (!_graph.TryGetCompleteNeighbor(
                    _destination.Node,
                    direction,
                    out NavigationNodeRef candidateNode,
                    out _))
                continue;
            bool found = _graph.TryGetNodeAddress(
                candidateNode,
                out NavigationCellAddress candidateAddress);
            System.Diagnostics.Debug.Assert(found,
                "Topology neighbors belong to the same published graph.");
            if (selectedDirection >= 0
                && selectedAddress.CompareTo(candidateAddress) <= 0)
                continue;
            selectedDirection = direction;
            selected = new NavigationMediumStateRef(
                candidateNode,
                _destination.Medium);
            selectedAddress = candidateAddress;
        }
        bool selectedSeam = false;
        if (!_hasVolumeSeamLookahead && !_volumeSeamsComplete)
        {
            if (_volumeSeams.MoveNext())
            {
                _volumeSeamLookahead = _volumeSeams.Current;
                _hasVolumeSeamLookahead = true;
            }
            else
            {
                _volumeSeamsComplete = true;
            }
        }
        if (_hasVolumeSeamLookahead)
        {
            bool found = _graph.TryGetNodeRef(
                _volumeSeamLookahead.Destination,
                out NavigationNodeRef seamSource);
            System.Diagnostics.Debug.Assert(found,
                "Active seam rows reference published graph nodes.");
            if (selectedDirection < 0
                || _volumeSeamLookahead.Destination.CompareTo(selectedAddress) < 0)
            {
                selectedDirection = 0;
                selected = new NavigationMediumStateRef(
                    seamSource,
                    _destination.Medium);
                selectedAddress = _volumeSeamLookahead.Destination;
                selectedSeam = true;
            }
        }
        if (selectedDirection < 0)
            return NavigationTraversalEdgeAdvanceStatus.Complete;
        if (edgeStepRemaining == 0)
        {
            return meter.RemainingEvaluatedEdges == 0
                ? NavigationTraversalEdgeAdvanceStatus.BudgetExceeded
                : NavigationTraversalEdgeAdvanceStatus.Blocked;
        }
        if (!meter.TryConsumeEvaluatedEdges(1))
            return NavigationTraversalEdgeAdvanceStatus.BudgetExceeded;
        edgeStepRemaining--;
        if (selectedSeam)
        {
            _volumeSeamLookahead = default;
            _hasVolumeSeamLookahead = false;
        }
        else
        {
            _visitedVolumeDirections |= 1U << selectedDirection;
        }
        _candidateSource = selected;
        _candidateTraversalKind = NavigationTraversalEdgeKind.Volume;
        _candidateSurfaceEdge = default;
        BeginOutgoingRescan();
        return NavigationTraversalEdgeAdvanceStatus.Pending;
    }

    private void BeginOutgoingRescan()
    {
        if (_candidateSource.Medium == TraversalMedium.Gas
            || _candidateSource.Medium == TraversalMedium.Liquid)
        {
            RequiresWorldStamp = true;
        }
        Outgoing = new NavigationTraversalEdgeEnumerator(
            _world,
            _graph!,
            _candidateSource,
            _profile,
            _areaPolicy,
            _workspace,
            _allowTransitions,
            emittedSurfaceOrdinal: -1);
        _rescanActive = true;
    }

    private bool MatchesCandidate()
    {
        if (Outgoing.CurrentKind != _candidateTraversalKind
            || !Outgoing.CurrentTarget.Equals(_destination))
        {
            return false;
        }
        if (_candidateTraversalKind == NavigationTraversalEdgeKind.Volume)
            return true;
        if (_candidateTraversalKind == NavigationTraversalEdgeKind.Surface)
            return MatchesSurfaceEdge(
                _candidateSurfaceEdge,
                Outgoing.CurrentSurfaceEdge);
        return Outgoing.CurrentTransitionIdentityKind == _candidateKind
            && Outgoing.CurrentTransitionType == _candidateType
            && string.Equals(
                Outgoing.CurrentTransitionOwnerMapId,
                _candidateOwnerMapId,
                System.StringComparison.Ordinal)
            && string.Equals(
                Outgoing.CurrentTransitionId,
                _candidateId,
                System.StringComparison.Ordinal);
    }

    private static bool MatchesSurfaceEdge(
        NavigationGraphEdge candidate,
        NavigationGraphEdge forward)
    {
        if (candidate.Kind != forward.Kind || !candidate.Target.Equals(forward.Target))
            return false;
        return candidate.Kind switch
        {
            NavigationGraphEdgeKind.Explicit => ReferenceEquals(
                candidate.ExplicitConnection,
                forward.ExplicitConnection),
            NavigationGraphEdgeKind.Seam => ReferenceEquals(
                candidate.AutomaticSeam.Pair,
                forward.AutomaticSeam.Pair),
            _ => true
        };
    }

    private NavigationTraversalEdgeAdvanceStatus PrepareCandidate(
        NavigationWorkMeter meter,
        ref int edgeStepRemaining)
    {
        bool hasDefinition = _hasDefinitionLookahead;
        NavigationPublishedTransition definition = _definitionLookahead;
        NavigationMediumStateRef definitionSource = default;
        if (!hasDefinition && !_definitionsComplete)
        {
            if (_definitions.MoveNext())
            {
                _definitionLookahead = _definitions.Current;
                _hasDefinitionLookahead = true;
                _definitionNeedsDebit = true;
                hasDefinition = true;
                definition = _definitionLookahead;
            }
            else
            {
                _definitionsComplete = true;
            }
        }
        if (_definitionNeedsDebit)
        {
            if (!NavigationTraversalEdgeEnumerator.TryConsumeTransitionCandidate(
                    meter,
                    ref edgeStepRemaining,
                    out NavigationTraversalEdgeAdvanceStatus blocked))
            {
                return blocked;
            }
            _definitionNeedsDebit = false;
        }
        if (hasDefinition)
        {
            bool foundDefinitionSource = _graph!.TryGetNodeRef(
                definition.SourceAddress,
                out NavigationNodeRef definitionSourceNode);
            System.Diagnostics.Debug.Assert(foundDefinitionSource,
                "Published incoming transition definitions retain their source map node.");
            definitionSource = new NavigationMediumStateRef(
                definitionSourceNode,
                definition.Definition.SourceMedium);
        }

        if (!_ruleScanActive)
        {
            _ruleScanActive = true;
            _ruleScanIndex = 0;
            _hasScannedRule = false;
            _scannedRule = default;
            _scannedRuleSource = default;
            _scannedRuleAddress = default;
            _ruleContactDirection = -1;
        }
        while (_ruleScanIndex < _graph!.TransitionRules.Count)
        {
            TraversalTransitionRule rule = _graph.TransitionRules[_ruleScanIndex];
            if (_ruleContactDirection < 0)
            {
                if (!NavigationTraversalEdgeEnumerator.TryConsumeTransitionCandidate(
                        meter,
                        ref edgeStepRemaining,
                        out NavigationTraversalEdgeAdvanceStatus blocked))
                {
                    return blocked;
                }
                if (rule.DestinationMedium != _destination.Medium)
                {
                    CompleteRuleContactScan();
                    continue;
                }
                _ruleContactDirection = 0;
            }
            if (rule.Scope == TraversalTransitionRuleScope.SameCell)
            {
                if (!NavigationTraversalEdgeEnumerator.TryConsumeTransitionCandidate(
                        meter,
                        ref edgeStepRemaining,
                        out NavigationTraversalEdgeAdvanceStatus blocked))
                {
                    return blocked;
                }
                bool foundSource = _graph.TryGetNodeAddress(
                    _destination.Node,
                    out NavigationCellAddress sourceAddress);
                System.Diagnostics.Debug.Assert(foundSource,
                    "Same-cell rules reuse the published destination node.");
                ConsiderRule(
                    rule,
                    new NavigationMediumStateRef(
                        _destination.Node,
                        rule.SourceMedium),
                    sourceAddress,
                    ref _hasScannedRule,
                    ref _scannedRule,
                    ref _scannedRuleSource,
                    ref _scannedRuleAddress);
                CompleteRuleContactScan();
                continue;
            }
            int primaryCount = _graph.GetPrimaryDirectionCount(_destination.Node);
            if (_ruleContactDirection < primaryCount)
            {
                if (!NavigationTraversalEdgeEnumerator.TryConsumeTransitionCandidate(
                        meter,
                        ref edgeStepRemaining,
                        out NavigationTraversalEdgeAdvanceStatus blocked))
                {
                    return blocked;
                }
                int direction = _ruleContactDirection++;
                if (_graph.TryGetPrimaryNeighbor(
                        _destination.Node,
                        direction,
                        out NavigationNodeRef sourceNode))
                {
                    bool foundSource = _graph.TryGetNodeAddress(
                        sourceNode,
                        out NavigationCellAddress sourceAddress);
                    System.Diagnostics.Debug.Assert(foundSource,
                        "Topology neighbors belong to the same published graph.");
                    ConsiderRule(
                        rule,
                        new NavigationMediumStateRef(
                            sourceNode,
                            rule.SourceMedium),
                        sourceAddress,
                        ref _hasScannedRule,
                        ref _scannedRule,
                        ref _scannedRuleSource,
                        ref _scannedRuleAddress);
                }
                continue;
            }
            if (_ruleContactDirection == primaryCount)
            {
                bool foundDestination = _graph.TryGetNodeAddress(
                    _destination.Node,
                    out NavigationCellAddress seamDestinationAddress);
                System.Diagnostics.Debug.Assert(foundDestination,
                    "Volume rule scans start from a published destination node.");
                _volumeSeams = _graph.AutomaticSeams.GetActiveEndpointEnumerator(
                    seamDestinationAddress);
                _volumeSeamLookahead = default;
                _hasVolumeSeamLookahead = false;
                _volumeSeamsComplete = false;
                _ruleContactDirection++;
            }
            System.Diagnostics.Debug.Assert(!_volumeSeamsComplete,
                "Completed volume-seam contact scans advance to the next transition rule immediately.");
            if (edgeStepRemaining == 0)
                return NavigationTraversalEdgeAdvanceStatus.Blocked;
            if (!_volumeSeams.MoveNext())
            {
                _volumeSeamsComplete = true;
                CompleteRuleContactScan();
                continue;
            }
            if (!NavigationTraversalEdgeEnumerator.TryConsumeTransitionCandidate(
                    meter,
                    ref edgeStepRemaining,
                    out NavigationTraversalEdgeAdvanceStatus seamBlocked))
            {
                return seamBlocked;
            }
            NavigationAutomaticSeamRef seam = _volumeSeams.Current;
            bool found = _graph.TryGetNodeRef(
                seam.Destination,
                out NavigationNodeRef seamSource);
            System.Diagnostics.Debug.Assert(found,
                "Active seam rows reference published graph nodes.");
            ConsiderRule(
                rule,
                new NavigationMediumStateRef(
                    seamSource,
                    rule.SourceMedium),
                seam.Destination,
                ref _hasScannedRule,
                ref _scannedRule,
                ref _scannedRuleSource,
                ref _scannedRuleAddress);
        }

        bool hasRule = _hasScannedRule;
        TraversalTransitionRule selectedRule = _scannedRule;
        NavigationMediumStateRef selectedRuleSource = _scannedRuleSource;
        NavigationCellAddress selectedRuleAddress = _scannedRuleAddress;
        _ruleScanActive = false;
        _ruleScanIndex = 0;
        _ruleContactDirection = -1;
        _hasScannedRule = false;
        _scannedRule = default;
        _scannedRuleSource = default;
        _scannedRuleAddress = default;

        NavigationCellAddress definitionAddress = hasDefinition
            ? definition.SourceAddress
            : default;
        bool selectRule = hasRule && (!hasDefinition
            || NavigationTraversalEdgeEnumerator.CompareTransitionKey(
                selectedRuleAddress,
                selectedRule.SourceMedium,
                selectedRule.Type,
                NavigationTransitionIdentityKind.Rule,
                selectedRule.Id,
                definitionAddress,
                definition.Definition.SourceMedium,
                definition.Definition.Type,
                NavigationTransitionIdentityKind.Definition,
                definition.Owner.TransitionId) < 0);
        if (!hasDefinition && !hasRule)
            return Complete();

        if (selectRule)
        {
            _candidateSource = selectedRuleSource;
            _candidateTraversalKind = NavigationTraversalEdgeKind.Transition;
            _candidateType = selectedRule.Type;
            _candidateKind = NavigationTransitionIdentityKind.Rule;
            _candidateOwnerMapId = string.Empty;
            _candidateId = selectedRule.Id;
            _hasLastRule = true;
            _lastRuleSourceAddress = selectedRuleAddress;
            _lastRuleSourceMedium = selectedRule.SourceMedium;
            _lastRuleType = selectedRule.Type;
            _lastRuleId = selectedRule.Id;
        }
        else
        {
            _candidateSource = definitionSource;
            _candidateTraversalKind = NavigationTraversalEdgeKind.Transition;
            _candidateType = definition.Definition.Type;
            _candidateKind = NavigationTransitionIdentityKind.Definition;
            _candidateOwnerMapId = definition.Owner.MapId;
            _candidateId = definition.Owner.TransitionId;
            _definitionLookahead = default;
            _hasDefinitionLookahead = false;
        }
        BeginOutgoingRescan();
        return NavigationTraversalEdgeAdvanceStatus.Pending;
    }

    private void CompleteRuleContactScan()
    {
        _ruleScanIndex++;
        _ruleContactDirection = -1;
        _volumeSeamLookahead = default;
        _hasVolumeSeamLookahead = false;
        _volumeSeamsComplete = true;
    }

    private void ConsiderRule(
        TraversalTransitionRule rule,
        NavigationMediumStateRef source,
        NavigationCellAddress sourceAddress,
        ref bool hasRule,
        ref TraversalTransitionRule selectedRule,
        ref NavigationMediumStateRef selectedSource,
        ref NavigationCellAddress selectedAddress)
    {
        if ((_hasLastRule
                && NavigationTraversalEdgeEnumerator.CompareTransitionKey(
                    _lastRuleSourceAddress,
                    _lastRuleSourceMedium,
                    _lastRuleType,
                    NavigationTransitionIdentityKind.Rule,
                    _lastRuleId,
                    sourceAddress,
                    rule.SourceMedium,
                    rule.Type,
                    NavigationTransitionIdentityKind.Rule,
                    rule.Id) >= 0)
            || (hasRule
                && NavigationTraversalEdgeEnumerator.CompareTransitionKey(
                    selectedAddress,
                    selectedRule.SourceMedium,
                    selectedRule.Type,
                    NavigationTransitionIdentityKind.Rule,
                    selectedRule.Id,
                    sourceAddress,
                    rule.SourceMedium,
                    rule.Type,
                    NavigationTransitionIdentityKind.Rule,
                    rule.Id) <= 0))
        {
            return;
        }
        hasRule = true;
        selectedRule = rule;
        selectedSource = source;
        selectedAddress = sourceAddress;
    }

    private NavigationTraversalEdgeAdvanceStatus Complete()
    {
        CurrentPredecessor = default;
        CurrentKind = default;
        CurrentOrdinal = -1;
        CurrentCost = default;
        CurrentTransitionId = string.Empty;
        CurrentTransitionOwnerMapId = string.Empty;
        CurrentTransitionType = default;
        CurrentTransitionHints = default;
        CurrentTransitionIdentityKind = default;
        return NavigationTraversalEdgeAdvanceStatus.Complete;
    }
}
