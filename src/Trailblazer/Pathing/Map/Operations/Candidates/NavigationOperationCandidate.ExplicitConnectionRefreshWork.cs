//=======================================================================
// NavigationOperationCandidate.ExplicitConnectionRefreshWork.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <content>Refreshes explicit connections affected by a map change.</content>
internal sealed partial class NavigationOperationCandidate
{
    /// <summary>Rebuilds affected source connection incidence and lookup rows.</summary>
    internal sealed partial class ExplicitConnectionRefreshWork
    {
        private const long BaseRetainedBytes = 792L;

        private readonly NavigationOperationCandidate _candidate;
        private readonly NavigationExplicitConnectionIndex _foldSource;
        private readonly string? _mapId;
        private readonly NavigationOverlayTransaction? _transaction;
        private readonly GridCellPrism[] _corridorPrisms;
        private readonly Vector3d[] _corridorWaypoints;
        private readonly NavigationCellAddress[] _corridorAddresses;
        private readonly NavigationAddressStampSet _corridorAddressSet;
        private PersistentStringMap<PersistentStringMap<bool>> _owners =
            PersistentStringMap<PersistentStringMap<bool>>.Empty;
        private int _stage;
        private int _mapIndex;
        private int _itemIndex;
        private NavigationPagedSequence<NavigationConnectionOwnerKey>.Enumerator
            _incidentOwnerEnumerator;
        private NavigationConnectionOwnerKey _pendingIncidentOwner;
        private bool _incidentOwnerEnumerationStarted;
        private bool _hasPendingIncidentOwner;
        private int _compileMapIndex;
        private int _compileOwnerIndex;
        private NavigationConnectionOwnerKey _currentOwner;
        private MapState? _currentSource;
        private NavigationConnection? _currentDefinition;
        private NavigationExplicitConnectionRecord? _priorRecord;
        private NavigationExplicitConnectionRecord? _preparedRecord;
        private NavigationCell _destinationCell;
        private int _semanticIndex;
        private int _rawAddressIndex;
        private int _distinctAddressCount;
        private int _touchAddressIndex;
        private bool _currentInitialized;
        private bool _selectionCharged;
        private bool _isDormant;
        private bool _incidenceUnchanged;
        private bool _ownerUpdated;
        private bool _componentOwnerJournaled;
        private bool _corridorStarted;
        private GridNavigationCorridorValidationCursor _corridorCursor;
        private NavigationPagedSequence<GridNavigationPortal>.Builder? _portalBuilder;
        private int _portalCopyIndex;
        private PersistentStringMap<PersistentVoxelIndexMap<IncidenceRowDelta>> _rowDeltas =
            PersistentStringMap<PersistentVoxelIndexMap<IncidenceRowDelta>>.Empty;
        private IncidenceOwnerTree _finalOwners;
        private IncidenceOwnerTree.Node? _additionOwner;
        private NavigationConnection? _additionDefinition;
        private int _additionAddressIndex;
        private bool _additionOwnerInitialized;
        private int _rowMapIndex;
        private int _rowAddressIndex;
        private NavigationCellAddress _rowAddress;
        private IncidenceRowDelta? _rowDelta;
        private NavigationPagedSequence<NavigationConnectionOwnerKey>.Enumerator _priorRowOwners;
        private NavigationPagedSequence<NavigationConnectionOwnerKey>.Enumerator _additionRowOwners;
        private NavigationConnectionOwnerKey _priorRowOwner;
        private NavigationConnectionOwnerKey _additionRowOwner;
        private int _priorRowRemaining;
        private int _additionRowRemaining;
        private bool _priorRowOwnerReady;
        private bool _additionRowOwnerReady;
        private NavigationPagedSequence<NavigationConnectionOwnerKey>.Builder? _finalRowBuilder;
        private NavigationPagedSequence<NavigationConnectionOwnerKey>.Builder? _endpointRowBuilder;
        private NavigationConnectionOwnerKey _pendingEndpointOwner;
        private bool _endpointOwnerPending;
        private bool _incidentRowCommitted;
        private bool _rowInitialized;
        private long _rowDeltaInnerBytes;
        private int _rowDeltaInnerPages;
        private long _rowDeltaValueBytes;
        private int _rowDeltaValuePages;
        private long _innerOwnerBytes;
        private int _innerOwnerPages;
        private long _displacedSourcePayloadBytes;
        private int _displacedSourcePayloadPages;

        internal ExplicitConnectionRefreshWork(
            NavigationOperationCandidate candidate,
            NavigationExplicitConnectionIndex foldSource,
            string? mapId,
            NavigationOverlayTransaction? transaction,
            GridCellPrism[] corridorPrisms,
            Vector3d[] corridorWaypoints,
            NavigationCellAddress[] corridorAddresses,
            NavigationAddressStampSet corridorAddressSet)
        {
            _candidate = candidate;
            _foldSource = foldSource;
            _mapId = mapId;
            _transaction = transaction;
            _corridorPrisms = corridorPrisms;
            _corridorWaypoints = corridorWaypoints;
            _corridorAddresses = corridorAddresses;
            _corridorAddressSet = corridorAddressSet;
        }

        internal bool IsValid { get; private set; } = true;

        internal long DisplacedSourcePayloadBytes => _displacedSourcePayloadBytes;

        internal int DisplacedSourcePayloadPages => _displacedSourcePayloadPages;

        internal long RetainedBytes => checked(
            BaseRetainedBytes
            + _owners.RetainedBytes
            + _innerOwnerBytes
            + _rowDeltas.RetainedBytes
            + _rowDeltaInnerBytes
            + _rowDeltaValueBytes
            + _finalOwners.RetainedBytes
            + (_finalRowBuilder?.RetainedBytes ?? 0)
            + (_endpointRowBuilder?.RetainedBytes ?? 0)
            + (_portalBuilder?.RetainedBytes ?? 0)
            + (_ownerUpdated ? 0 : _preparedRecord?.RetainedBytes ?? 0));

        internal int PersistentPageCount => checked(
            1
            + _owners.PersistentNodeCount
            + _innerOwnerPages
            + _rowDeltas.PersistentNodeCount
            + _rowDeltaInnerPages
            + _rowDeltaValuePages
            + _finalOwners.PersistentPageCount
            + (_finalRowBuilder?.PersistentPageCount ?? 0)
            + (_endpointRowBuilder?.PersistentPageCount ?? 0)
            + (_portalBuilder?.PersistentPageCount ?? 0)
            + (_ownerUpdated ? 0 : _preparedRecord?.PersistentPageCount ?? 0));

        internal bool Advance(MaintenanceWorkMeter meter)
        {
            if (_stage < 4 && !AdvanceGather(meter))
                return false;
            while (_compileMapIndex < _owners.Count)
            {
                PersistentStringMap<bool> map = _owners.GetValueAt(_compileMapIndex);
                while (_compileOwnerIndex < map.Count)
                {
                    if (!_currentInitialized)
                        InitializeCurrent(map);
                    if (!AdvanceCompilation(meter))
                        return false;
                    if (!IsValid)
                        return true;
                    if (!_componentOwnerJournaled
                        && HasComponentEdgeChanged(_priorRecord, _preparedRecord))
                    {
                        if (!meter.TryConsumeDependencyEntries(1))
                            return false;
                        _candidate._explicitChangedOwners =
                            _candidate._explicitChangedOwners.Add(_currentOwner);
                        _componentOwnerJournaled = true;
                    }
                    _incidenceUnchanged = _priorRecord != null
                        && _preparedRecord != null
                        && ReferenceEquals(
                            _priorRecord.Definition,
                            _preparedRecord.Definition);
                    if (_incidenceUnchanged)
                        UpdateOwner();
                    if (!_ownerUpdated)
                    {
                        if (!AdvanceDistinctAddresses(_priorRecord?.Definition, meter))
                            return false;
                        if (!AdvanceOldIncidenceTouches(meter))
                            return false;
                        UpdateOwner();
                    }
                    if (!_incidenceUnchanged)
                    {
                        if (_preparedRecord != null)
                        {
                            if (!meter.TryConsumeDependencyEntries(1))
                                return false;
                            _finalOwners.Add(
                                _currentOwner,
                                _candidate._explicitConnections);
                        }
                    }
                    _compileOwnerIndex++;
                    ResetCurrent();
                }
                _compileMapIndex++;
                _compileOwnerIndex = 0;
            }
            if (!AdvanceFinalAdditions(meter))
                return false;
            return AdvanceIncidenceRows(meter);
        }

        private void InitializeCurrent(PersistentStringMap<bool> map)
        {
            _corridorAddressSet.Reset();
            _currentOwner = new NavigationConnectionOwnerKey(
                _owners.GetKeyAt(_compileMapIndex),
                map.GetKeyAt(_compileOwnerIndex));
            if (_candidate.TrySelectConnection(
                    _currentOwner,
                    out MapState source,
                    out NavigationConnection definition))
            {
                _currentSource = source;
                _currentDefinition = definition;
            }
            _candidate._explicitConnections.TryGet(_currentOwner, out _priorRecord!);
            _currentInitialized = true;
        }

        private bool AdvanceCompilation(MaintenanceWorkMeter meter)
        {
            if (_preparedRecord != null)
                return true;
            if (_currentDefinition == null)
            {
                if (_selectionCharged)
                    return true;
                if (!meter.TryConsumeExplicitEdges(1))
                    return false;
                _selectionCharged = true;
                return true;
            }

            int semanticCount = _currentDefinition.Witnesses.Count + 2;
            System.Diagnostics.Debug.Assert(
                _corridorWaypoints.Length / 2 == _corridorPrisms.Length - 1);
            System.Diagnostics.Debug.Assert(semanticCount <= _corridorPrisms.Length);
            while (_semanticIndex < semanticCount)
            {
                if (!meter.TryConsumeExplicitEdges(1))
                    return false;
                if (!CaptureSemanticPrism(_semanticIndex))
                {
                    IsValid = false;
                    return true;
                }
                _semanticIndex++;
            }
            if (_isDormant)
            {
                _preparedRecord = Dormant(_currentOwner, _currentDefinition);
                return true;
            }

            int prismCount = semanticCount;
            if (!_corridorStarted)
            {
                _corridorCursor = new GridNavigationCorridorValidationCursor(
                    prismCount,
                    _currentDefinition.EntryAnchor,
                    _currentDefinition.ExitAnchor,
                    _currentDefinition.PortalRadiusClearance,
                    _currentDefinition.PortalHeightClearance);
                _corridorStarted = true;
            }
            while (_corridorCursor.Status == GridNavigationCorridorValidationStatus.InProgress)
            {
                if (!meter.TryConsumeExplicitEdges(1))
                    return false;
                _corridorCursor.Advance(
                    _corridorPrisms.AsSpan(0, prismCount),
                    _corridorWaypoints.AsSpan(0, (prismCount - 1) * 2),
                    maxWork: 1);
                if (_corridorCursor.TryGetCurrentPortal(out GridNavigationPortal portal))
                {
                    _portalBuilder ??= new NavigationPagedSequence<GridNavigationPortal>.Builder(
                        elementBytes: GridNavigationPortal.SizeInBytes);
                    _portalBuilder.Append(portal);
                    _portalCopyIndex++;
                }
            }
            if (_corridorCursor.Status != GridNavigationCorridorValidationStatus.Complete)
            {
                IsValid = false;
                return true;
            }
            System.Diagnostics.Debug.Assert(_portalCopyIndex == prismCount - 1);
            if (_currentDefinition.IsLowerBoundCertified
                && !ValidateLowerBound(
                    _corridorPrisms[0],
                    _corridorPrisms[prismCount - 1],
                    _destinationCell,
                    _currentDefinition,
                    _corridorCursor.GeometricCost))
            {
                IsValid = false;
                return true;
            }
            // Every valid connection corridor contains source and destination prisms,
            // so successful validation always emits at least one portal.
            System.Diagnostics.Debug.Assert(_portalBuilder != null);
            NavigationPagedSequence<GridNavigationPortal> portals = _portalBuilder!.Seal();
            _portalBuilder = null;
            _preparedRecord = new NavigationExplicitConnectionRecord(
                _currentOwner,
                _currentDefinition,
                isActive: true,
                _corridorCursor.GeometricCost,
                portals,
                isLowerBoundCertified: _currentDefinition.IsLowerBoundCertified);
            return true;
        }

        private bool CaptureSemanticPrism(int semanticIndex)
        {
            NavigationConnection connection = _currentDefinition!;
            if (semanticIndex == 0)
            {
                if (!TryGetEffectiveCell(
                        _currentSource!,
                        connection.SourceIndex,
                        out NavigationCell sourceCell))
                {
                    if (IsKnownSuppressed(_currentSource!, connection.SourceIndex))
                    {
                        _isDormant = true;
                        _corridorPrisms[0] = default;
                        return true;
                    }
                    return false;
                }
                if (connection.PortalRadiusClearance > sourceCell.RadiusClearance
                    || connection.PortalHeightClearance > sourceCell.HeightClearance)
                {
                    return false;
                }
                bool hasPrism = _currentSource!.Map.GridBinding.TryGetCellPrism(
                    connection.SourceIndex,
                    out _corridorPrisms[0]);
                System.Diagnostics.Debug.Assert(hasPrism);
                if (!_corridorPrisms[0].Contains(connection.EntryAnchor))
                    return false;
                return true;
            }

            bool isDestination = semanticIndex == connection.Witnesses.Count + 1;
            NavigationCellAddress address = isDestination
                ? connection.Destination
                : connection.Witnesses[semanticIndex - 1];
            if (!_candidate.TryGetSemanticPrism(
                    address,
                    connection,
                    validateAnchor: isDestination,
                    isDestination ? connection.ExitAnchor : default,
                    out _corridorPrisms[semanticIndex],
                    out NavigationCell cell,
                    out bool dormant))
            {
                return false;
            }
            _isDormant |= dormant;
            if (isDestination && !dormant)
                _destinationCell = cell;
            return true;
        }

        private bool AdvanceDistinctAddresses(
            NavigationConnection? definition,
            MaintenanceWorkMeter meter)
        {
            if (definition == null)
                return true;
            int rawCount = definition.Witnesses.Count + 2;
            while (_rawAddressIndex < rawCount)
            {
                if (!meter.TryConsumeDependencyEntries(1))
                    return false;
                NavigationCellAddress address = GetRawAddress(
                    _currentOwner,
                    definition,
                    _rawAddressIndex++);
                if (_corridorAddressSet.Add(address))
                    _corridorAddresses[_distinctAddressCount++] = address;
            }
            return true;
        }

        private bool AdvanceOldIncidenceTouches(MaintenanceWorkMeter meter)
        {
            if (_priorRecord == null)
                return true;
            while (_touchAddressIndex < _distinctAddressCount)
            {
                if (!meter.TryConsumeDependencyEntries(1))
                    return false;
                NavigationCellAddress address = _corridorAddresses[_touchAddressIndex++];
                IncidenceRowDelta row = GetOrCreateRowDelta(address);
                if (IsEndpoint(address, _currentOwner, _priorRecord.Definition))
                    row.MarkEndpointTouched();
            }
            return true;
        }

        private void UpdateOwner()
        {
            if (_preparedRecord != null)
            {
                _candidate.RecordExplicitRecordOwnership(
                    _currentOwner,
                    _preparedRecord,
                    _foldSource,
                    ref _displacedSourcePayloadBytes,
                    ref _displacedSourcePayloadPages);
                _candidate._explicitConnections = _candidate._explicitConnections.SetOwner(
                    _preparedRecord,
                    out int copiedNodes);
                _candidate.RecordPersistentCopies(copiedNodes);
            }
            else
            {
                _candidate.RecordExplicitRecordOwnership(
                    _currentOwner,
                    next: null,
                    _foldSource,
                    ref _displacedSourcePayloadBytes,
                    ref _displacedSourcePayloadPages);
                _candidate._explicitConnections = _candidate._explicitConnections.RemoveOwner(
                    _currentOwner,
                    out _,
                    out int copiedNodes);
                _candidate.RecordPersistentCopies(copiedNodes);
            }
            _ownerUpdated = true;
        }

        private bool AdvanceFinalAdditions(MaintenanceWorkMeter meter)
        {
            while (_additionOwnerInitialized
                || (_additionOwner = _finalOwners.GetSuccessor(_additionOwner)) != null)
            {
                if (!_additionOwnerInitialized)
                {
                    _currentOwner = _additionOwner!.Owner;
                    _candidate._explicitConnections.TryGet(
                        _currentOwner,
                        out NavigationExplicitConnectionRecord record);
                    _additionDefinition = record.Definition;
                    _corridorAddressSet.Reset();
                    _rawAddressIndex = 0;
                    _distinctAddressCount = 0;
                    _additionAddressIndex = 0;
                    _additionOwnerInitialized = true;
                }
                if (!AdvanceDistinctAddresses(_additionDefinition, meter))
                    return false;
                while (_additionAddressIndex < _distinctAddressCount)
                {
                    if (!meter.TryConsumeDependencyEntries(1))
                        return false;
                    IncidenceRowDelta row = GetOrCreateRowDelta(
                        _corridorAddresses[_additionAddressIndex++]);
                    long priorBytes = row.RetainedBytes;
                    int priorPages = row.PersistentPageCount;
                    row.AppendAddition(_currentOwner);
                    NavigationCellAddress address =
                        _corridorAddresses[_additionAddressIndex - 1];
                    if (IsEndpoint(address, _currentOwner, _additionDefinition!))
                        row.MarkEndpointTouched();
                    _rowDeltaValueBytes = checked(
                        _rowDeltaValueBytes - priorBytes + row.RetainedBytes);
                    _rowDeltaValuePages = checked(
                        _rowDeltaValuePages - priorPages + row.PersistentPageCount);
                }
                _additionOwnerInitialized = false;
            }
            _finalOwners.Clear();
            return true;
        }

        private static bool IsEndpoint(
            NavigationCellAddress address,
            NavigationConnectionOwnerKey owner,
            NavigationConnection definition) =>
                address.Equals(new NavigationCellAddress(owner.MapId, definition.SourceIndex))
                || address.Equals(definition.Destination);

        private static NavigationCellAddress GetRawAddress(
            NavigationConnectionOwnerKey owner,
            NavigationConnection connection,
            int rawIndex)
        {
            if (rawIndex == 0)
                return new NavigationCellAddress(owner.MapId, connection.SourceIndex);
            if (rawIndex == connection.Witnesses.Count + 1)
                return connection.Destination;
            return connection.Witnesses[rawIndex - 1];
        }

        private void ResetCurrent()
        {
            _currentOwner = default;
            _currentSource = null;
            _currentDefinition = null;
            _priorRecord = null;
            _preparedRecord = null;
            _destinationCell = default;
            _semanticIndex = 0;
            _rawAddressIndex = 0;
            _distinctAddressCount = 0;
            _touchAddressIndex = 0;
            _currentInitialized = false;
            _selectionCharged = false;
            _isDormant = false;
            _incidenceUnchanged = false;
            _ownerUpdated = false;
            _componentOwnerJournaled = false;
            _corridorStarted = false;
            _corridorCursor = default;
            _portalBuilder = null;
            _portalCopyIndex = 0;
        }

        private static bool HasComponentEdgeChanged(
            NavigationExplicitConnectionRecord? prior,
            NavigationExplicitConnectionRecord? next)
        {
            bool priorActive = prior?.IsActive ?? false;
            bool nextActive = next?.IsActive ?? false;
            if (priorActive != nextActive)
                return true;
            if (!priorActive)
                return false;
            return prior!.Source != next!.Source
                || prior.Destination != next.Destination
                || prior.IsLowerBoundCertified != next.IsLowerBoundCertified
                || prior.CorridorCost != next.CorridorCost
                || !prior.Definition.Equals(next.Definition)
                || !PortalsEqual(prior.NavigationPortals, next.NavigationPortals);
        }

        private static bool PortalsEqual(
            NavigationPagedSequence<GridNavigationPortal> left,
            NavigationPagedSequence<GridNavigationPortal> right)
        {
            System.Diagnostics.Debug.Assert(left.Count == right.Count);
            NavigationPagedSequence<GridNavigationPortal>.Enumerator leftValues =
                left.GetEnumerator();
            NavigationPagedSequence<GridNavigationPortal>.Enumerator rightValues =
                right.GetEnumerator();
            while (leftValues.MoveNext())
            {
                rightValues.MoveNext();
                if (!PortalEquals(leftValues.Current, rightValues.Current))
                    return false;
            }
            return true;
        }

        private static bool PortalEquals(
            GridNavigationPortal left,
            GridNavigationPortal right) =>
            left.FaceKind == right.FaceKind
            & left.SourceToTarget == right.SourceToTarget
            & left.CanonicalFacePoint == right.CanonicalFacePoint
            & left.MaximumHorizontalRadius == right.MaximumHorizontalRadius
            & left.MaximumBodyHeight == right.MaximumBodyHeight
            & left.VerticalFaceSegmentStart == right.VerticalFaceSegmentStart
            & left.VerticalFaceSegmentEnd == right.VerticalFaceSegmentEnd;

        private bool AdvanceGather(MaintenanceWorkMeter meter)
        {
            if (_transaction != null)
                return AdvanceOverlayGather(meter);
            while (_stage < 4)
            {
                _candidate._maps.TryGetValue(_mapId!, out MapState state);
                int count = _stage switch
                {
                    0 => _candidate._explicitConnections.GetSourceOwnerCount(_mapId!),
                    1 => _candidate._explicitConnections.GetIncidentAddressCount(_mapId!),
                    2 => state == null ? 0 : state.Map.ConnectionSpan.Length,
                    _ => state == null ? 0 : state.Overlay.ConnectionCount
                };
                while (_itemIndex < count)
                {
                    if (_stage == 1)
                    {
                        NavigationCellAddress address = _candidate._explicitConnections
                            .GetIncidentAddressAt(_mapId!, _itemIndex);
                        if (!AdvanceIncidentOwners(address, meter))
                            return false;
                        _itemIndex++;
                        continue;
                    }
                    NavigationConnectionOwnerKey owner = _stage switch
                    {
                        0 => _candidate._explicitConnections
                            .GetSourceOwnerAt(_mapId!, _itemIndex).Owner,
                        2 => new NavigationConnectionOwnerKey(
                            _mapId!,
                            state!.Map.ConnectionSpan[_itemIndex].Id),
                        _ => new NavigationConnectionOwnerKey(
                            _mapId!,
                            state!.Overlay.GetConnectionAt(_itemIndex).Id)
                    };
                    if (!AddOwner(owner, meter))
                        return false;
                    _itemIndex++;
                }
                _stage++;
                _itemIndex = 0;
            }
            return true;
        }

        private bool AdvanceOverlayGather(MaintenanceWorkMeter meter)
        {
            ReadOnlySpan<NavigationMapOverlayDelta> maps = _transaction!.MapSpan;
            while (_mapIndex < maps.Length)
            {
                NavigationMapOverlayDelta map = maps[_mapIndex];
                if (_stage == 0)
                {
                    ReadOnlySpan<NavigationCellOverlayOperation> cells = map.CellSpan;
                    while (_itemIndex < cells.Length)
                    {
                        if (!AdvanceIncidentOwners(
                                new NavigationCellAddress(map.MapId, cells[_itemIndex].Index),
                                meter))
                        {
                            return false;
                        }
                        _itemIndex++;
                    }
                    _stage = 1;
                    _itemIndex = 0;
                }
                ReadOnlySpan<NavigationConnectionOverlayOperation> connections = map.ConnectionSpan;
                while (_itemIndex < connections.Length)
                {
                    if (!AddOwner(
                            new NavigationConnectionOwnerKey(map.MapId, connections[_itemIndex].Id),
                            meter))
                        return false;
                    _itemIndex++;
                }
                _mapIndex++;
                _stage = 0;
                _itemIndex = 0;
            }
            _stage = 4;
            return true;
        }

        private bool AddOwner(NavigationConnectionOwnerKey owner, MaintenanceWorkMeter meter)
        {
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            PersistentStringMap<bool> map = _owners.TryGetValue(
                owner.MapId,
                out PersistentStringMap<bool> existing)
                    ? existing
                    : PersistentStringMap<bool>.Empty;
            if (!map.ContainsKey(owner.ConnectionId))
            {
                long priorBytes = map.RetainedBytes;
                int priorPages = map.PersistentNodeCount;
                map = map.Set(owner.ConnectionId, true);
                _owners = _owners.Set(owner.MapId, map);
                _innerOwnerBytes = checked(
                    _innerOwnerBytes - priorBytes + map.RetainedBytes);
                _innerOwnerPages = checked(
                    _innerOwnerPages - priorPages + map.PersistentNodeCount);
            }
            if (!_candidate._explicitChangedSources.ContainsKey(owner.MapId))
            {
                _candidate._explicitChangedSources =
                    _candidate._explicitChangedSources.Set(owner.MapId, true);
            }
            return true;
        }

        private bool AdvanceIncidentOwners(
            NavigationCellAddress address,
            MaintenanceWorkMeter meter)
        {
            if (!_incidentOwnerEnumerationStarted)
            {
                _incidentOwnerEnumerator =
                    _candidate._explicitConnections.GetIncidentOwnerEnumerator(address);
                _incidentOwnerEnumerationStarted = true;
            }
            while (_hasPendingIncidentOwner || _incidentOwnerEnumerator.MoveNext())
            {
                if (!_hasPendingIncidentOwner)
                {
                    _pendingIncidentOwner = _incidentOwnerEnumerator.Current;
                    _hasPendingIncidentOwner = true;
                }
                if (!AddOwner(_pendingIncidentOwner, meter))
                    return false;
                _hasPendingIncidentOwner = false;
            }
            _incidentOwnerEnumerationStarted = false;
            return true;
        }
    }
}
