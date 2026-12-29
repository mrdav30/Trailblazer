//=======================================================================
// NavigationAutomaticSeamRefreshWork.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <summary>Applies bounded incident automatic-seam changes to one unpublished graph candidate.</summary>
internal sealed partial class NavigationAutomaticSeamRefreshWork
{
    internal const long FixedRetainedBytes = 3_392L;

    private const long EffectiveCursorAdditionalBytes = 280L;
    private const int CursorHeight = 64;
    private const int PairDeltaNodeBytes = 104;
    private const int AddressDeltaNodeBytes = 80;
    private const int LinkDeltaNodeBytes = 72;
    private const long PairDeltaBytes = 40L;
    private const long AddressDeltaBytes = 56L;
    private const long LinkDeltaBytes = 24L;

    private static readonly NavigationSeamEditTree<NavigationAutomaticSeamPairKey, PairDelta>
        EmptyPairDeltas = new(PairDeltaNodeBytes);
    private static readonly NavigationSeamEditTree<NavigationCellAddress, AddressDelta>
        EmptyAddressDeltas = new(AddressDeltaNodeBytes);
    private static readonly NavigationSeamEditTree<NavigationAutomaticSeamLinkKey, LinkDelta>
        EmptyLinkDeltas = new(LinkDeltaNodeBytes);

    private readonly GridWorld _world;
    private readonly NavigationWorldGraph _sourceGraph;
    private readonly NavigationWorldGraph _preparedGraph;
    private readonly NavigationOperationFrameChange[] _changes;
    private readonly int _changeCount;
    private readonly NavigationGridChange[] _gridEvents;
    private readonly int _gridEventCount;
    private readonly PersistentStringMap<bool> _discoveryMapIds;
    private readonly bool _fullRebuild;
    private NavigationSeamEditToken _ownershipToken;
    private GridBoundaryContactCursor _cursor = new();
    private GridBoundaryContactCursor _validatorCursor = new();
    private readonly GridBoundaryContact[] _contact = new GridBoundaryContact[1];
    private NavigationAutomaticSeamIndex _working;
    private PersistentStringMap<bool> _changedMapIds = PersistentStringMap<bool>.Empty;
    private NavigationCellAddressSet _changedStructuralEndpoints =
        NavigationCellAddressSet.Empty;

    private NavigationSeamEditTree<NavigationAutomaticSeamPairKey, PairDelta>.Editor? _pairEditor;
    private NavigationSeamEditTree<NavigationAutomaticSeamPairKey, PairDelta>? _pairDeltas;
    private NavigationSeamEditTree<NavigationAutomaticSeamPairKey, PairDelta>.Cursor? _pairCursor;
    private NavigationSeamEditTree<NavigationCellAddress, AddressDelta>.Editor? _addressEditor;
    private NavigationSeamEditTree<NavigationCellAddress, AddressDelta>? _addressDeltas;
    private NavigationSeamEditTree<NavigationCellAddress, AddressDelta>.Cursor? _addressCursor;
    private NavigationSeamEditTree<NavigationAutomaticSeamLinkKey, LinkDelta>.Editor? _linkEditor;
    private NavigationSeamEditTree<NavigationAutomaticSeamLinkKey, LinkDelta>? _linkDeltas;
    private NavigationSeamEditTree<NavigationAutomaticSeamLinkKey, LinkDelta>.Cursor? _linkCursor;
    private NavigationAutomaticSeamIndex.EditSession? _indexEditor;

    private NavigationSeamEditTree<NavigationCellAddress, NavigationPagedSequence<NavigationAutomaticSeamPair>>.Cursor?
        _dependencyCursor;
    private EndpointEnumerator _dependencyRow;
    private NavigationCellAddress _dependencyAddress;
    private int _dependencyRowRemaining;

    private NavigationAutomaticSeamPair? _pendingPair;
    private MutationKind _pendingMutation;
    private int _mutationStage;
    private bool _pendingPairOwned;

    private PairDelta? _currentPairDelta;
    private NavigationAutomaticSeamPairKey _currentPairKey;
    private int _pairApplyStage;
    private bool _currentGeometryChanged;
    private bool _currentActiveChanged;
    private bool _currentActiveRowChanged;
    private bool _currentStructuralLinkChanged;

    private AddressDelta? _currentAddressDelta;
    private NavigationCellAddress _currentAddress;
    private int _addressApplyStage;
    private RowKind _rowKind;
    private NavigationPagedSequence<NavigationAutomaticSeamPair>.Enumerator _sourceRow;
    private NavigationPagedSequence<NavigationAutomaticSeamPair>.Enumerator _additionRow;
    private bool _sourceRowHasNext;
    private bool _sourceRowComplete;
    private bool _additionRowHasNext;
    private bool _additionRowComplete;
    private NavigationAutomaticSeamPair? _sourceRowPair;
    private NavigationAutomaticSeamPair? _additionRowPair;
    private NavigationAutomaticSeamPair? _pendingRowOutput;
    private NavigationPagedSequence<NavigationAutomaticSeamPair>.Builder? _rowBuilder;

    private NavigationAutomaticSeamLinkKey _currentLinkKey;
    private LinkDelta? _currentLinkDelta;
    private bool _linkDeltaReady;
    private bool _linkDeltaComplete;
    private string? _linkSourceMapId;
    private NavigationPagedSequence<NavigationStructuralLink>.Enumerator _sourceLinks;
    private bool _sourceLinkReady;
    private bool _sourceLinksComplete;
    private NavigationStructuralLink _sourceLink;
    private NavigationStructuralLink? _pendingLinkOutput;
    private NavigationPagedSequence<NavigationStructuralLink>.Builder? _linkBuilder;

    private long _pairDeltaPayloadBytes;
    private int _pairDeltaPayloadPages;
    private long _addressDeltaPayloadBytes;
    private int _addressDeltaPayloadPages;
    private long _linkDeltaPayloadBytes;
    private int _linkDeltaPayloadPages;
    private long _sealedIndexBytes;
    private int _sealedIndexPages;

    private string? _modeMapId;
    private string? _pendingDiscoveryMapId;
    private bool _validatedEffectiveRun;
    private bool _effectiveRun;
    private int _changeIndex;
    private int _overlayMapIndex;
    private int _overlayCellIndex;
    private int _gridEventIndex;
    private int _discoveryMapIndex;
    private int _worldResetMapIndex;
    private int _fullRebuildRemoveMapIndex;
    private int _fullRebuildDiscoverMapIndex;
    private bool _worldResetPending;
    private bool _overlayMapInspected;
    private WorkMode _mode;
    private WorkPhase _phase;
    private GridBoundaryContactRunStamp _runStamp;
    private bool _hasRunStamp;
    private bool _cursorBegun;
    private bool _hasValidatorCursor;
    private bool _complete;

    internal NavigationAutomaticSeamRefreshWork(
        GridWorld world,
        NavigationWorldGraph sourceGraph,
        NavigationWorldGraph preparedGraph,
        NavigationOperationFrameChange[] changes,
        int changeCount)
    {
        _world = world;
        _sourceGraph = sourceGraph;
        _preparedGraph = preparedGraph;
        _changes = changes;
        _changeCount = changeCount;
        _gridEvents = Array.Empty<NavigationGridChange>();
        _gridEventCount = 0;
        _discoveryMapIds = PersistentStringMap<bool>.Empty;
        _fullRebuild = false;
        _working = sourceGraph.AutomaticSeams;
        _ownershipToken = NavigationSeamEditToken.Create();
    }

    internal NavigationAutomaticSeamRefreshWork(
        GridWorld world,
        NavigationWorldGraph sourceGraph,
        NavigationWorldGraph preparedGraph,
        NavigationGridChange[] gridEvents,
        int gridEventCount,
        bool fullRebuild = false)
    {
        _world = world;
        _sourceGraph = sourceGraph;
        _preparedGraph = preparedGraph;
        _changes = Array.Empty<NavigationOperationFrameChange>();
        _changeCount = 0;
        _gridEvents = gridEvents;
        _gridEventCount = gridEventCount;
        _discoveryMapIds = PersistentStringMap<bool>.Empty;
        _fullRebuild = fullRebuild;
        _working = sourceGraph.AutomaticSeams;
        _ownershipToken = NavigationSeamEditToken.Create();
    }

    internal NavigationAutomaticSeamRefreshWork(
        GridWorld world,
        NavigationWorldGraph sourceGraph,
        NavigationWorldGraph preparedGraph,
        PersistentStringMap<bool> discoveryMapIds)
    {
        _world = world;
        _sourceGraph = sourceGraph;
        _preparedGraph = preparedGraph;
        _changes = Array.Empty<NavigationOperationFrameChange>();
        _changeCount = 0;
        _gridEvents = Array.Empty<NavigationGridChange>();
        _gridEventCount = 0;
        _discoveryMapIds = discoveryMapIds;
        _fullRebuild = false;
        _working = sourceGraph.AutomaticSeams;
        _ownershipToken = NavigationSeamEditToken.Create();
    }

    internal NavigationAutomaticSeamIndex Result => _working;

    internal bool IsComplete => _complete;

    internal bool GeometryChanged { get; private set; }

    internal bool StructuralLinksChanged { get; private set; }

    internal long Revision { get; private set; }

    internal int ChangedMapCount => _changedMapIds.Count;

    internal string GetChangedMapIdAt(int ordinal) => _changedMapIds.GetKeyAt(ordinal);

    internal int ChangedStructuralEndpointCount => _changedStructuralEndpoints.Count;

    internal NavigationCellAddress GetChangedStructuralEndpointAt(int ordinal) =>
        _changedStructuralEndpoints.GetAt(ordinal);

    internal bool RevalidateForPublication() => RevalidateCompletedCursor();

    internal long RetainedBytes => checked(
        FixedRetainedBytes
        + (_cursor is GridEffectiveBoundaryContactCursor ? EffectiveCursorAdditionalBytes : 0L)
        + (_validatorCursor is GridEffectiveBoundaryContactCursor ? EffectiveCursorAdditionalBytes : 0L)
        + (ReferenceEquals(_changedMapIds, PersistentStringMap<bool>.Empty)
            ? 0L
            : _changedMapIds.RetainedBytes)
        + (ReferenceEquals(_discoveryMapIds, PersistentStringMap<bool>.Empty)
            ? 0L
            : _discoveryMapIds.RetainedBytes)
        + (ReferenceEquals(_changedStructuralEndpoints, NavigationCellAddressSet.Empty)
            ? 0L
            : _changedStructuralEndpoints.RetainedBytes)
        + (_pendingPairOwned ? NavigationAutomaticSeamPair.RetainedSize : 0L)
        + GetPairJournalBytes()
        + GetAddressJournalBytes()
        + GetLinkJournalBytes()
        + (_dependencyCursor?.RetainedBytes ?? 0L)
        + (_indexEditor?.RetainedBytes ?? _sealedIndexBytes)
        + (_rowBuilder?.RetainedBytes ?? 0L)
        + (_linkBuilder?.RetainedBytes ?? 0L));

    internal int PersistentPageCount => checked(
        4
        + (ReferenceEquals(_changedMapIds, PersistentStringMap<bool>.Empty)
            ? 0
            : 1 + _changedMapIds.PersistentNodeCount)
        + (ReferenceEquals(_discoveryMapIds, PersistentStringMap<bool>.Empty)
            ? 0
            : 1 + _discoveryMapIds.PersistentNodeCount)
        + (ReferenceEquals(_changedStructuralEndpoints, NavigationCellAddressSet.Empty)
            ? 0
            : _changedStructuralEndpoints.PersistentPageCount)
        + (_pendingPairOwned ? 1 : 0)
        + GetPairJournalPages()
        + GetAddressJournalPages()
        + GetLinkJournalPages()
        + (_dependencyCursor?.PersistentPageCount ?? 0)
        + (_indexEditor?.PersistentPageCount ?? _sealedIndexPages)
        + (_rowBuilder?.PersistentPageCount ?? 0)
        + (_linkBuilder?.PersistentPageCount ?? 0));

    internal SeamAdvanceStatus AdvanceOne(MaintenanceWorkMeter meter)
    {
        if (_complete)
            return RevalidateCompletedCursor()
                ? SeamAdvanceStatus.Complete
                : SeamAdvanceStatus.Blocked;
        bool progressed = false;
        switch (_phase)
        {
            case WorkPhase.Gather:
                progressed = AdvanceGather(meter);
                break;
            case WorkPhase.ApplyPairs:
                progressed = AdvancePairApplication(meter);
                break;
            case WorkPhase.ApplyAddresses:
                progressed = AdvanceAddressApplication(meter);
                break;
            case WorkPhase.ApplyLinks:
                progressed = AdvanceLinkApplication(meter);
                break;
            case WorkPhase.Seal:
                progressed = SealResult();
                break;
        }
        if (_complete)
            return SeamAdvanceStatus.Complete;
        return progressed ? SeamAdvanceStatus.Progressed : SeamAdvanceStatus.Blocked;
    }

    private bool SealResult()
    {
        if (!RevalidateCompletedCursor())
            return false;
        _sealedIndexBytes = _indexEditor!.SealedAdditionalRetainedBytes;
        _sealedIndexPages = _indexEditor.SealedAdditionalPersistentPages;
        _working = _indexEditor.Seal();
        _indexEditor = null;
        _pairDeltas = null;
        _pairDeltaPayloadBytes = 0;
        _pairDeltaPayloadPages = 0;
        _complete = true;
        return true;
    }

    private bool RevalidateCompletedCursor()
    {
        if (IsCompletedCursorCurrent())
            return true;
        ResetToSource();
        return false;
    }

    private bool IsCompletedCursorCurrent()
    {
        if (!_hasValidatorCursor)
            return true;
        GridBoundaryContactCursorStatus status = _world.AdvanceBoundaryContacts(
            _validatorCursor,
            _contact.AsSpan(0, 0),
            0,
            0,
            out _,
            out _);
        if (status != GridBoundaryContactCursorStatus.Stale
            && _validatorCursor.RunStamp == _runStamp)
        {
            return true;
        }
        return false;
    }

    private long GetPairJournalBytes() => checked(
        (_pairEditor?.RetainedBytes ?? _pairDeltas?.RetainedBytes ?? 0L)
        + (_pairCursor?.RetainedBytes ?? 0L)
        + _pairDeltaPayloadBytes);

    private int GetPairJournalPages() => checked(
        (_pairEditor?.PersistentPageCount ?? _pairDeltas?.PersistentPageCount ?? 0)
        + (_pairCursor?.PersistentPageCount ?? 0)
        + _pairDeltaPayloadPages);

    private long GetAddressJournalBytes() => checked(
        (_addressEditor?.RetainedBytes ?? _addressDeltas?.RetainedBytes ?? 0L)
        + (_addressCursor?.RetainedBytes ?? 0L)
        + _addressDeltaPayloadBytes);

    private int GetAddressJournalPages() => checked(
        (_addressEditor?.PersistentPageCount ?? _addressDeltas?.PersistentPageCount ?? 0)
        + (_addressCursor?.PersistentPageCount ?? 0)
        + _addressDeltaPayloadPages);

    private long GetLinkJournalBytes() => checked(
        (_linkEditor?.RetainedBytes ?? _linkDeltas?.RetainedBytes ?? 0L)
        + (_linkCursor?.RetainedBytes ?? 0L)
        + _linkDeltaPayloadBytes);

    private int GetLinkJournalPages() => checked(
        (_linkEditor?.PersistentPageCount ?? _linkDeltas?.PersistentPageCount ?? 0)
        + (_linkCursor?.PersistentPageCount ?? 0)
        + _linkDeltaPayloadPages);

    private void ResetToSource()
    {
        _working = _sourceGraph.AutomaticSeams;
        _changedMapIds = PersistentStringMap<bool>.Empty;
        _changedStructuralEndpoints = NavigationCellAddressSet.Empty;
        _pairEditor = null;
        _pairDeltas = null;
        _pairCursor = null;
        _addressEditor = null;
        _addressDeltas = null;
        _addressCursor = null;
        _linkEditor = null;
        _linkDeltas = null;
        _linkCursor = null;
        _indexEditor = null;
        _dependencyCursor = null;
        _dependencyRow = default;
        _pendingPair = null;
        _pendingPairOwned = false;
        _pendingMutation = MutationKind.None;
        _mutationStage = 0;
        _currentPairDelta = null;
        _currentStructuralLinkChanged = false;
        _currentAddressDelta = null;
        _rowBuilder = null;
        _linkBuilder = null;
        _rowKind = RowKind.None;
        ClearRowEnumeration();
        _pendingLinkOutput = null;
        _linkSourceMapId = null;
        _currentLinkDelta = null;
        _linkDeltaReady = false;
        _linkDeltaComplete = false;
        _sourceLinks = default;
        _sourceLink = default;
        _sourceLinkReady = false;
        _sourceLinksComplete = false;
        _modeMapId = null;
        _pendingDiscoveryMapId = null;
        _dependencyRowRemaining = 0;
        _changeIndex = 0;
        _overlayMapIndex = 0;
        _overlayCellIndex = 0;
        _overlayMapInspected = false;
        _gridEventIndex = 0;
        _discoveryMapIndex = 0;
        _worldResetMapIndex = 0;
        _fullRebuildRemoveMapIndex = 0;
        _fullRebuildDiscoverMapIndex = 0;
        _worldResetPending = false;
        _mode = WorkMode.None;
        _phase = WorkPhase.Gather;
        _runStamp = default;
        _hasRunStamp = false;
        _cursorBegun = false;
        _hasValidatorCursor = false;
        _complete = false;
        _pairDeltaPayloadBytes = 0;
        _pairDeltaPayloadPages = 0;
        _addressDeltaPayloadBytes = 0;
        _addressDeltaPayloadPages = 0;
        _linkDeltaPayloadBytes = 0;
        _linkDeltaPayloadPages = 0;
        _sealedIndexBytes = 0;
        _sealedIndexPages = 0;
        GeometryChanged = false;
        StructuralLinksChanged = false;
        Revision++;
        _ownershipToken = NavigationSeamEditToken.Create();
    }

    private static int ComparePairs(
        NavigationAutomaticSeamPair first,
        NavigationAutomaticSeamPair second) =>
        new NavigationAutomaticSeamPairKey(first.First, first.Second).CompareTo(
            new NavigationAutomaticSeamPairKey(second.First, second.Second));

    private sealed class PairDelta
    {
        internal PairDelta(NavigationAutomaticSeamPairRecord? sourceRecord)
        {
            SourceRecord = sourceRecord;
            FinalPair = sourceRecord?.Pair;
            FinalActive = sourceRecord?.IsActive ?? false;
        }

        internal NavigationAutomaticSeamPairRecord? SourceRecord;
        internal NavigationAutomaticSeamPair? FinalPair;
        internal bool FinalActive;
        internal bool OwnsFinalPair;
    }

    private sealed class AddressDelta
    {
        private NavigationPagedSequence<NavigationAutomaticSeamPair>.Builder? _dependencyBuilder;
        private NavigationPagedSequence<NavigationAutomaticSeamPair>.Builder? _activeBuilder;

        internal bool DependencyChanged;
        internal bool ActiveChanged;
        internal NavigationPagedSequence<NavigationAutomaticSeamPair> DependencyAdditions =
            NavigationPagedSequence<NavigationAutomaticSeamPair>.Empty;
        internal NavigationPagedSequence<NavigationAutomaticSeamPair> ActiveAdditions =
            NavigationPagedSequence<NavigationAutomaticSeamPair>.Empty;

        internal long RetainedBytes => checked(
            AddressDeltaBytes
            + (_dependencyBuilder?.RetainedBytes ?? DependencyAdditions.RetainedBytes)
            + (_activeBuilder?.RetainedBytes ?? ActiveAdditions.RetainedBytes));

        internal int PersistentPageCount => checked(
            1
            + (_dependencyBuilder?.PersistentPageCount ?? DependencyAdditions.PersistentPageCount)
            + (_activeBuilder?.PersistentPageCount ?? ActiveAdditions.PersistentPageCount));

        internal void AppendDependency(NavigationAutomaticSeamPair pair)
        {
            _dependencyBuilder ??= new NavigationPagedSequence<NavigationAutomaticSeamPair>.Builder(8);
            _dependencyBuilder.Append(pair);
        }

        internal void AppendActive(NavigationAutomaticSeamPair pair)
        {
            _activeBuilder ??= new NavigationPagedSequence<NavigationAutomaticSeamPair>.Builder(8);
            _activeBuilder.Append(pair);
        }

        internal void SealAdditions()
        {
            if (_dependencyBuilder != null)
            {
                DependencyAdditions = _dependencyBuilder.Seal();
                _dependencyBuilder = null;
            }
            if (_activeBuilder != null)
            {
                ActiveAdditions = _activeBuilder.Seal();
                _activeBuilder = null;
            }
        }

        internal void ReleaseAdditions()
        {
            DependencyAdditions = NavigationPagedSequence<NavigationAutomaticSeamPair>.Empty;
            ActiveAdditions = NavigationPagedSequence<NavigationAutomaticSeamPair>.Empty;
        }
    }

    private sealed class LinkDelta
    {
        internal int Count;
        internal int UncertifiedCount;
    }

    private enum WorkPhase : byte
    {
        Gather,
        ApplyPairs,
        ApplyAddresses,
        ApplyLinks,
        Seal
    }

    private enum WorkMode : byte
    {
        None,
        RemoveMap,
        RevalidateMap,
        RevalidateAddress,
        Discover
    }

    private enum MutationKind : byte
    {
        None,
        Add,
        Remove,
        Revalidate
    }

    private enum RowKind : byte
    {
        None,
        Dependency,
        Active
    }
}
