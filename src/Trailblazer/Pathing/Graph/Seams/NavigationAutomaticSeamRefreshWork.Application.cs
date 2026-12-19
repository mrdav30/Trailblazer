//=======================================================================
// NavigationAutomaticSeamRefreshWork.Application.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <content>Applies pair changes to the candidate address and link indexes one bounded step at a time.</content>
internal sealed partial class NavigationAutomaticSeamRefreshWork
{
    private void BeginPairApplication()
    {
        if (_pairEditor == null)
        {
            _complete = true;
            return;
        }
        _pairDeltas = _pairEditor.Seal();
        _pairEditor = null;
        _pairCursor = _pairDeltas.CreateCursor(
            CursorHeight,
            NavigationAutomaticSeamIndex.PairCursorShellBytes);
        _pairCursor.BeginAll(_pairDeltas);
        _indexEditor = _sourceGraph.AutomaticSeams.Edit(_ownershipToken);
        _phase = WorkPhase.ApplyPairs;
    }

    private bool AdvancePairApplication(MaintenanceWorkMeter meter)
    {
        if (_currentPairDelta == null)
        {
            if (!_pairCursor!.HasNext)
            {
                _pairCursor = null;
                SealSecondaryJournals();
                return true;
            }
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            _pairCursor.MoveNext();
            _currentPairKey = _pairCursor.CurrentKey;
            _currentPairDelta = _pairCursor.Current;
            NormalizeCurrentPairDelta();
            _pairApplyStage = 0;
            return true;
        }

        PairDelta delta = _currentPairDelta;
        while (_pairApplyStage < 13)
        {
            switch (_pairApplyStage)
            {
                case 0:
                    if (!_currentGeometryChanged && !_currentActiveChanged)
                    {
                        _pairApplyStage = 13;
                        continue;
                    }
                    if (!meter.TryConsumeDependencyEntries(1))
                        return false;
                    NavigationAutomaticSeamPairRecord? record = delta.FinalPair == null
                        ? null
                        : new NavigationAutomaticSeamPairRecord(delta.FinalPair, delta.FinalActive);
                    _indexEditor!.SetPair(_currentPairKey, record);
                    if (delta.OwnsFinalPair)
                    {
                        _pairDeltaPayloadBytes -= NavigationAutomaticSeamPair.RetainedSize;
                        _pairDeltaPayloadPages--;
                        delta.OwnsFinalPair = false;
                    }
                    _pairApplyStage++;
                    return true;
                case 1:
                case 3:
                    if (!_currentGeometryChanged)
                    {
                        _pairApplyStage = 5;
                        continue;
                    }
                    if (!meter.TryConsumeDependencyEntries(1))
                        return false;
                    TouchAddress(
                        _pairApplyStage == 1 ? _currentPairKey.First : _currentPairKey.Second,
                        dependency: true,
                        active: false);
                    _pairApplyStage++;
                    return true;
                case 2:
                case 4:
                    if (!meter.TryConsumeDependencyEntries(1))
                        return false;
                    if (delta.FinalPair != null)
                        AppendAddressPair(
                            _pairApplyStage == 2 ? _currentPairKey.First : _currentPairKey.Second,
                            delta.FinalPair,
                            active: false);
                    _pairApplyStage++;
                    return true;
                case 5:
                case 7:
                    if (!_currentActiveRowChanged)
                    {
                        _pairApplyStage = 9;
                        continue;
                    }
                    if (!meter.TryConsumeDependencyEntries(1))
                        return false;
                    TouchAddress(
                        _pairApplyStage == 5 ? _currentPairKey.First : _currentPairKey.Second,
                        dependency: false,
                        active: true);
                    _pairApplyStage++;
                    return true;
                case 6:
                case 8:
                    if (!meter.TryConsumeDependencyEntries(1))
                        return false;
                    if (delta.FinalActive)
                        AppendAddressPair(
                            _pairApplyStage == 6 ? _currentPairKey.First : _currentPairKey.Second,
                            delta.FinalPair!,
                            active: true);
                    _pairApplyStage++;
                    return true;
                case 9:
                case 10:
                    if (!_currentActiveRowChanged && !_currentStructuralLinkChanged)
                    {
                        _pairApplyStage = 11;
                        continue;
                    }
                    if (!meter.TryConsumeDependencyEntries(1))
                        return false;
                    bool reverse = _pairApplyStage == 10;
                    NavigationCellAddress endpoint = reverse
                        ? _currentPairKey.Second
                        : _currentPairKey.First;
                    _changedStructuralEndpoints =
                        _changedStructuralEndpoints.Add(endpoint);
                    if (!_currentStructuralLinkChanged)
                    {
                        _pairApplyStage++;
                        return true;
                    }
                    string source = reverse ? _currentPairKey.Second.MapId : _currentPairKey.First.MapId;
                    string destination = reverse ? _currentPairKey.First.MapId : _currentPairKey.Second.MapId;
                    NavigationAutomaticSeamPair? sourcePair = delta.SourceRecord?.Pair;
                    bool sourceActive = delta.SourceRecord?.IsActive ?? false;
                    AddLinkDelta(
                        source,
                        destination,
                        (delta.FinalActive ? 1 : 0) - (sourceActive ? 1 : 0),
                        GetUncertifiedCount(delta.FinalPair, delta.FinalActive)
                            - GetUncertifiedCount(sourcePair, sourceActive));
                    _pairApplyStage++;
                    return true;
                case 11:
                case 12:
                    if (!meter.TryConsumeComponentNodes(1))
                        return false;
                    AddChangedMapId(_pairApplyStage == 11
                        ? _currentPairKey.First.MapId
                        : _currentPairKey.Second.MapId);
                    _pairApplyStage++;
                    return true;
            }
        }
        _currentPairDelta = null;
        return true;
    }

    private void NormalizeCurrentPairDelta()
    {
        PairDelta delta = _currentPairDelta!;
        if (delta.FinalPair != null)
        {
            System.Diagnostics.Debug.Assert(
                _preparedGraph.TryGetMap(delta.FinalPair.First.MapId, out _)
                && _preparedGraph.TryGetMap(delta.FinalPair.Second.MapId, out _),
                "Removed-map modes clear every incident pair before journal normalization.");
        }
        NavigationAutomaticSeamPair? sourcePair = delta.SourceRecord?.Pair;
        _currentGeometryChanged = !ReferenceEquals(sourcePair, delta.FinalPair);
        bool sourceActive = delta.SourceRecord?.IsActive ?? false;
        _currentActiveChanged = sourceActive != delta.FinalActive;
        _currentActiveRowChanged = _currentActiveChanged
            || (_currentGeometryChanged && (sourceActive || delta.FinalActive));
        _currentStructuralLinkChanged = _currentActiveChanged
            || GetUncertifiedCount(sourcePair, sourceActive)
                != GetUncertifiedCount(delta.FinalPair, delta.FinalActive);
        GeometryChanged |= _currentGeometryChanged;
        StructuralLinksChanged |= _currentStructuralLinkChanged;
    }

    private static int GetUncertifiedCount(
        NavigationAutomaticSeamPair? pair,
        bool active) => active
            && pair!.Portal.FaceKind != VoxelContactFaceKind.Vertical
                ? 1
                : 0;

    private void TouchAddress(NavigationCellAddress address, bool dependency, bool active)
    {
        EnsureAddressEditor();
        if (!_addressEditor!.TryGetValue(address, out AddressDelta delta))
        {
            delta = new AddressDelta();
            _addressEditor.Set(address, delta);
            _addressDeltaPayloadBytes = checked(_addressDeltaPayloadBytes + AddressDeltaBytes);
            _addressDeltaPayloadPages++;
        }
        delta.DependencyChanged |= dependency;
        delta.ActiveChanged |= active;
    }

    private void AppendAddressPair(
        NavigationCellAddress address,
        NavigationAutomaticSeamPair pair,
        bool active)
    {
        _addressEditor!.TryGetValue(address, out AddressDelta delta);
        long beforeBytes = delta.RetainedBytes;
        int beforePages = delta.PersistentPageCount;
        if (active)
            delta.AppendActive(pair);
        else
            delta.AppendDependency(pair);
        RecordAddressPayloadChange(delta, beforeBytes, beforePages);
    }

    private void AddLinkDelta(
        string sourceMapId,
        string destinationMapId,
        int countChange,
        int uncertifiedCountChange)
    {
        EnsureLinkEditor();
        var key = new NavigationAutomaticSeamLinkKey(sourceMapId, destinationMapId);
        if (!_linkEditor!.TryGetValue(key, out LinkDelta delta))
        {
            delta = new LinkDelta();
            _linkEditor.Set(key, delta);
            _linkDeltaPayloadBytes = checked(_linkDeltaPayloadBytes + LinkDeltaBytes);
            _linkDeltaPayloadPages++;
        }
        delta.Count = checked(delta.Count + countChange);
        delta.UncertifiedCount = checked(
            delta.UncertifiedCount + uncertifiedCountChange);
        if (delta.Count != 0 || delta.UncertifiedCount != 0)
            return;
        _linkEditor.Remove(key);
        _linkDeltaPayloadBytes -= LinkDeltaBytes;
        _linkDeltaPayloadPages--;
    }

    private void SealSecondaryJournals()
    {
        if (_addressEditor != null)
        {
            _addressDeltas = _addressEditor.Seal();
            _addressEditor = null;
            _addressCursor = _addressDeltas.CreateCursor(
                CursorHeight,
                NavigationAutomaticSeamIndex.AddressCursorShellBytes);
            _addressCursor.BeginAll(_addressDeltas);
        }
        if (_linkEditor != null)
        {
            _linkDeltas = _linkEditor.Seal();
            _linkEditor = null;
            _linkCursor = _linkDeltas.CreateCursor(
                CursorHeight,
                NavigationAutomaticSeamIndex.LinkCursorShellBytes);
            _linkCursor.BeginAll(_linkDeltas);
        }
        _phase = WorkPhase.ApplyAddresses;
    }

    private bool AdvanceAddressApplication(MaintenanceWorkMeter meter)
    {
        if (_addressCursor == null)
        {
            _phase = WorkPhase.ApplyLinks;
            return true;
        }
        if (_currentAddressDelta == null)
        {
            if (!_addressCursor.HasNext)
            {
                _addressCursor = null;
                _addressDeltas = null;
                _addressDeltaPayloadBytes = 0;
                _addressDeltaPayloadPages = 0;
                _phase = WorkPhase.ApplyLinks;
                return true;
            }
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            _addressCursor.MoveNext();
            _currentAddress = _addressCursor.CurrentKey;
            _currentAddressDelta = _addressCursor.Current;
            long beforeBytes = _currentAddressDelta.RetainedBytes;
            int beforePages = _currentAddressDelta.PersistentPageCount;
            _currentAddressDelta.SealAdditions();
            RecordAddressPayloadChange(_currentAddressDelta, beforeBytes, beforePages);
            _addressApplyStage = 0;
            return true;
        }
        if (_addressApplyStage == 0)
        {
            if (!_currentAddressDelta.DependencyChanged)
            {
                _addressApplyStage = 1;
                return true;
            }
            if (_rowKind == RowKind.None)
                BeginRow(RowKind.Dependency, _currentAddressDelta.DependencyAdditions);
            if (!AdvanceRow(meter))
                return false;
            if (_rowKind != RowKind.None)
                return true;
            _addressApplyStage = 1;
            return true;
        }
        if (_addressApplyStage == 1)
        {
            if (!_currentAddressDelta.ActiveChanged)
            {
                _addressApplyStage = 2;
                return true;
            }
            if (_rowKind == RowKind.None)
                BeginRow(RowKind.Active, _currentAddressDelta.ActiveAdditions);
            if (!AdvanceRow(meter))
                return false;
            if (_rowKind != RowKind.None)
                return true;
            _addressApplyStage = 2;
            return true;
        }
        long retained = _currentAddressDelta.RetainedBytes;
        int pages = _currentAddressDelta.PersistentPageCount;
        _currentAddressDelta.ReleaseAdditions();
        RecordAddressPayloadChange(_currentAddressDelta, retained, pages);
        _currentAddressDelta = null;
        return true;
    }

    private void BeginRow(
        RowKind kind,
        NavigationPagedSequence<NavigationAutomaticSeamPair> additions)
    {
        ClearRowEnumeration();
        _rowKind = kind;
        NavigationPagedSequence<NavigationAutomaticSeamPair> source = kind == RowKind.Dependency
            ? _sourceGraph.AutomaticSeams.GetDependencyRow(_currentAddress)
            : _sourceGraph.AutomaticSeams.GetActiveRow(_currentAddress);
        _sourceRow = source.GetEnumerator();
        _additionRow = additions.GetEnumerator();
        _sourceRowComplete = source.Count == 0;
        _additionRowComplete = additions.Count == 0;
        _sourceRowHasNext = false;
        _additionRowHasNext = false;
        _pendingRowOutput = null;
    }

    private bool AdvanceRow(MaintenanceWorkMeter meter)
    {
        if (_pendingRowOutput != null)
        {
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            _rowBuilder ??= new NavigationPagedSequence<NavigationAutomaticSeamPair>.Builder(8);
            _rowBuilder.Append(_pendingRowOutput);
            _pendingRowOutput = null;
            return true;
        }
        if (!_sourceRowHasNext && !_sourceRowComplete)
        {
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            if (!_sourceRow.MoveNext())
            {
                _sourceRowComplete = true;
                return true;
            }
            NavigationAutomaticSeamPair pair = _sourceRow.Current;
            if (ShouldFilterSourcePair(pair, _rowKind))
                return true;
            _sourceRowPair = pair;
            _sourceRowHasNext = true;
            return true;
        }
        if (!_additionRowHasNext && !_additionRowComplete)
        {
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            if (!_additionRow.MoveNext())
            {
                _additionRowComplete = true;
                return true;
            }
            _additionRowPair = _additionRow.Current;
            _additionRowHasNext = true;
            return true;
        }
        if (!_sourceRowHasNext && _sourceRowComplete
            && !_additionRowHasNext && _additionRowComplete)
        {
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            NavigationPagedSequence<NavigationAutomaticSeamPair> result =
                _rowBuilder?.Seal() ?? NavigationPagedSequence<NavigationAutomaticSeamPair>.Empty;
            if (_rowKind == RowKind.Dependency)
                _indexEditor!.SetDependencyRow(_currentAddress, result);
            else
                _indexEditor!.SetActiveRow(_currentAddress, result);
            _rowBuilder = null;
            ClearRowEnumeration();
            _rowKind = RowKind.None;
            return true;
        }
        if (!_sourceRowHasNext)
        {
            _pendingRowOutput = _additionRowPair;
            _additionRowHasNext = false;
            return true;
        }
        if (!_additionRowHasNext)
        {
            _pendingRowOutput = _sourceRowPair;
            _sourceRowHasNext = false;
            return true;
        }
        int comparison = ComparePairs(_sourceRowPair!, _additionRowPair!);
        if (comparison <= 0)
        {
            _pendingRowOutput = _sourceRowPair;
            _sourceRowHasNext = false;
        }
        else
        {
            _pendingRowOutput = _additionRowPair;
            _additionRowHasNext = false;
        }
        return true;
    }

    private bool ShouldFilterSourcePair(NavigationAutomaticSeamPair pair, RowKind kind)
    {
        if (!_pairDeltas!.TryGetValue(
                new NavigationAutomaticSeamPairKey(pair.First, pair.Second),
                out PairDelta delta))
        {
            return false;
        }
        System.Diagnostics.Debug.Assert(delta.SourceRecord != null,
            "A delta reached through a source row retains that row's indexed pair record.");
        NavigationAutomaticSeamPairRecord source = delta.SourceRecord!;
        return ShouldFilterChangedPair(
            kind == RowKind.Dependency,
            !ReferenceEquals(source.Pair, delta.FinalPair),
            source.IsActive,
            delta.FinalActive);
    }

    internal static bool ShouldFilterChangedPair(
        bool dependencyRow,
        bool geometryChanged,
        bool sourceActive,
        bool finalActive) => dependencyRow
        ? geometryChanged
        : geometryChanged || sourceActive != finalActive;

    private bool AdvanceLinkApplication(MaintenanceWorkMeter meter)
    {
        if (_linkCursor == null)
        {
            _phase = WorkPhase.Seal;
            return true;
        }
        if (!_linkDeltaReady && !_linkDeltaComplete)
        {
            if (!_linkCursor.HasNext)
            {
                _linkDeltaComplete = true;
            }
            else
            {
                if (!meter.TryConsumeDependencyEntries(1))
                    return false;
                _linkCursor.MoveNext();
                _currentLinkKey = _linkCursor.CurrentKey;
                _currentLinkDelta = _linkCursor.Current;
                _linkDeltaReady = true;
                return true;
            }
        }
        if (_linkSourceMapId == null)
        {
            if (_linkDeltaComplete)
            {
                _linkCursor = null;
                _linkDeltas = null;
                _currentLinkDelta = null;
                _linkDeltaPayloadBytes = 0;
                _linkDeltaPayloadPages = 0;
                _phase = WorkPhase.Seal;
                return true;
            }
            _linkSourceMapId = _currentLinkKey.SourceMapId;
            NavigationPagedSequence<NavigationStructuralLink> source =
                _sourceGraph.AutomaticSeams.GetStructuralLinks(_linkSourceMapId);
            _sourceLinks = source.GetEnumerator();
            _sourceLinksComplete = source.Count == 0;
            return true;
        }
        if (_pendingLinkOutput.HasValue)
        {
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            _linkBuilder ??= new NavigationPagedSequence<NavigationStructuralLink>.Builder(16);
            _linkBuilder.Append(_pendingLinkOutput.Value);
            _pendingLinkOutput = null;
            return true;
        }
        if (!_sourceLinkReady && !_sourceLinksComplete)
        {
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            if (!_sourceLinks.MoveNext())
            {
                _sourceLinksComplete = true;
                return true;
            }
            _sourceLink = _sourceLinks.Current;
            _sourceLinkReady = true;
            return true;
        }
        bool deltaInGroup = _linkDeltaReady
            && _currentLinkKey.SourceMapId.Equals(_linkSourceMapId, StringComparison.Ordinal);
        if (!_sourceLinkReady && _sourceLinksComplete && !deltaInGroup)
        {
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            NavigationPagedSequence<NavigationStructuralLink> result =
                _linkBuilder?.Seal() ?? NavigationPagedSequence<NavigationStructuralLink>.Empty;
            _indexEditor!.SetStructuralLinks(_linkSourceMapId, result);
            _linkBuilder = null;
            _linkSourceMapId = null;
            _sourceLinks = default;
            _sourceLink = default;
            return true;
        }
        if (!_sourceLinkReady)
        {
            System.Diagnostics.Debug.Assert(_currentLinkDelta!.Count > 0,
                "An unmatched negative link delta requires the source link it removes.");
            _pendingLinkOutput = new NavigationStructuralLink(
                _currentLinkKey.DestinationMapId,
                _currentLinkDelta.Count,
                _currentLinkDelta.UncertifiedCount);
            ConsumeCurrentLinkDelta();
            return true;
        }
        if (!deltaInGroup)
        {
            _pendingLinkOutput = _sourceLink;
            _sourceLinkReady = false;
            _sourceLink = default;
            return true;
        }
        int comparison = string.CompareOrdinal(
            _sourceLink.DestinationMapId,
            _currentLinkKey.DestinationMapId);
        if (comparison < 0)
        {
            _pendingLinkOutput = _sourceLink;
            _sourceLinkReady = false;
            return true;
        }
        if (comparison > 0)
        {
            System.Diagnostics.Debug.Assert(_currentLinkDelta!.Count > 0,
                "A negative link delta must sort with the source link it removes.");
            _pendingLinkOutput = new NavigationStructuralLink(
                _currentLinkKey.DestinationMapId,
                _currentLinkDelta.Count,
                _currentLinkDelta.UncertifiedCount);
            ConsumeCurrentLinkDelta();
            return true;
        }
        int count = checked(_sourceLink.Count + _currentLinkDelta!.Count);
        int uncertifiedCount = checked(
            _sourceLink.UncertifiedCount + _currentLinkDelta.UncertifiedCount);
        if (count > 0)
        {
            _pendingLinkOutput = new NavigationStructuralLink(
                _sourceLink.DestinationMapId,
                count,
                uncertifiedCount);
        }
        _sourceLinkReady = false;
        _sourceLink = default;
        ConsumeCurrentLinkDelta();
        return true;
    }

    private void ConsumeCurrentLinkDelta()
    {
        _currentLinkDelta = null;
        _linkDeltaReady = false;
    }

    private void ClearRowEnumeration()
    {
        _sourceRow = default;
        _additionRow = default;
        _sourceRowPair = null;
        _additionRowPair = null;
        _pendingRowOutput = null;
        _sourceRowHasNext = false;
        _sourceRowComplete = false;
        _additionRowHasNext = false;
        _additionRowComplete = false;
    }

    private void EnsureAddressEditor() =>
        _addressEditor ??= EmptyAddressDeltas.Edit(_ownershipToken);

    private void EnsureLinkEditor() =>
        _linkEditor ??= EmptyLinkDeltas.Edit(_ownershipToken);

    private void AddChangedMapId(string mapId)
    {
        if (!_changedMapIds.ContainsKey(mapId))
            _changedMapIds = _changedMapIds.Set(mapId, true);
    }

    private void RecordAddressPayloadChange(
        AddressDelta delta,
        long beforeBytes,
        int beforePages)
    {
        _addressDeltaPayloadBytes = checked(
            _addressDeltaPayloadBytes - beforeBytes + delta.RetainedBytes);
        _addressDeltaPayloadPages = checked(
            _addressDeltaPayloadPages - beforePages + delta.PersistentPageCount);
    }
}
