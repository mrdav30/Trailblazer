//=======================================================================
// NavigationAutomaticSeamRefreshWork.Discovery.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Selects affected maps and addresses, advances contact discovery and queues pair changes.</content>
internal sealed partial class NavigationAutomaticSeamRefreshWork
{
    private bool AdvanceGather(MaintenanceWorkMeter meter)
    {
        if (_pendingPair != null)
            return AdvanceQueuedMutation(meter);
        if (_mode != WorkMode.None)
            return AdvanceMode(meter);
        if (TrySetupNextMode(meter))
            return true;
        if ((!_fullRebuild && _worldResetPending)
            || (_fullRebuild
                && (_fullRebuildRemoveMapIndex < _sourceGraph.MapCount
                    || _fullRebuildDiscoverMapIndex < _preparedGraph.MapCount))
            || (!_fullRebuild && _gridEventIndex < _gridEventCount)
            || _discoveryMapIndex < _discoveryMapIds.Count
            || _changeIndex < _changeCount)
            return false;
        if (!RevalidateCompletedCursor())
            return false;
        BeginPairApplication();
        return true;
    }

    private bool TrySetupNextMode(MaintenanceWorkMeter meter)
    {
        if (_fullRebuild)
        {
            if (TrySetupFullRebuildMode(meter))
                return true;
            if (_fullRebuildRemoveMapIndex < _sourceGraph.MapCount
                || _fullRebuildDiscoverMapIndex < _preparedGraph.MapCount)
            {
                return false;
            }
        }
        else if (TrySetupNextGridEventMode(meter))
        {
            return true;
        }
        while (_discoveryMapIndex < _discoveryMapIds.Count)
        {
            if (!meter.TryConsumeComponentNodes(1))
                return false;
            string mapId = _discoveryMapIds.GetKeyAt(_discoveryMapIndex++);
            if (_preparedGraph.TryGetMap(mapId, out NavigationMapInstance instance))
            {
                _pendingDiscoveryMapId = instance.MapId;
                BeginMapMode(mapId, WorkMode.RevalidateMap);
                return true;
            }
        }
        while (_changeIndex < _changeCount)
        {
            NavigationOperationFrameChange change = _changes[_changeIndex];
            if (change.Kind == NavigationOperationFrameChangeKind.MapCommit)
            {
                if (!meter.TryConsumeComponentNodes(1))
                    return false;
                _changeIndex++;
                string mapId = change.MapId!;
                _sourceGraph.TryGetMap(mapId, out NavigationMapInstance? prior);
                _preparedGraph.TryGetMap(mapId, out NavigationMapInstance? next);
                if (next == null)
                    continue;
                if (prior == null)
                {
                    BeginDiscovery(next.MapId);
                    return true;
                }
                if (!prior.Map.BindingKey.Equals(next.Map.BindingKey))
                {
                    _pendingDiscoveryMapId = next.MapId;
                    BeginMapMode(mapId, WorkMode.RemoveMap);
                    return true;
                }
                BeginMapMode(mapId, WorkMode.RevalidateMap);
                return true;
            }
            if (change.Kind == NavigationOperationFrameChangeKind.MapRemove)
            {
                if (!meter.TryConsumeComponentNodes(1))
                    return false;
                _changeIndex++;
                BeginMapMode(change.MapId!, WorkMode.RemoveMap);
                return true;
            }

            ReadOnlySpan<NavigationMapOverlayDelta> maps =
                change.PreparedOverlay!.Transaction.MapSpan;
            while (_overlayMapIndex < maps.Length)
            {
                if (!_overlayMapInspected)
                {
                    if (!meter.TryConsumeComponentNodes(1))
                        return false;
                    _overlayMapInspected = true;
                }
                ReadOnlySpan<NavigationCellOverlayOperation> cells = maps[_overlayMapIndex].CellSpan;
                if (_overlayCellIndex < cells.Length)
                {
                    if (!meter.TryConsumeDependencyEntries(1))
                        return false;
                    NavigationCellAddress address = new(
                        maps[_overlayMapIndex].MapId,
                        cells[_overlayCellIndex++].Index);
                    BeginAddressMode(address);
                    return true;
                }
                _overlayMapIndex++;
                _overlayCellIndex = 0;
                _overlayMapInspected = false;
            }
            _overlayMapIndex = 0;
            _overlayMapInspected = false;
            _changeIndex++;
        }
        return false;
    }

    private bool TrySetupFullRebuildMode(MaintenanceWorkMeter meter)
    {
        if (_fullRebuildRemoveMapIndex < _sourceGraph.MapCount)
        {
            if (!meter.TryConsumeComponentNodes(1))
                return false;
            BeginMapMode(
                _sourceGraph.GetInstance(_fullRebuildRemoveMapIndex++).MapId,
                WorkMode.RemoveMap);
            return true;
        }
        if (_fullRebuildDiscoverMapIndex < _preparedGraph.MapCount)
        {
            if (!meter.TryConsumeComponentNodes(1))
                return false;
            BeginDiscovery(
                _preparedGraph.GetInstance(_fullRebuildDiscoverMapIndex++)
                    .MapId);
            return true;
        }
        return false;
    }

    private bool TrySetupNextGridEventMode(MaintenanceWorkMeter meter)
    {
        while (_worldResetPending || _gridEventIndex < _gridEventCount)
        {
            if (_worldResetPending)
            {
                if (_worldResetMapIndex < _sourceGraph.MapCount)
                {
                    if (!meter.TryConsumeComponentNodes(1))
                        return false;
                    BeginMapMode(
                        _sourceGraph.GetInstance(_worldResetMapIndex++).MapId,
                        WorkMode.RemoveMap);
                    return true;
                }
                _worldResetPending = false;
                _worldResetMapIndex = 0;
                _gridEventIndex++;
                return true;
            }

            if (!meter.TryConsumeComponentNodes(1))
                return false;
            NavigationGridChange eventInfo = _gridEvents[_gridEventIndex];
            switch (eventInfo.ChangeKind)
            {
                case GridEventKind.GridRemoved:
                    _gridEventIndex++;
                    if (_sourceGraph.TryGetMapId(eventInfo, out string removedMapId))
                    {
                        BeginMapMode(removedMapId, WorkMode.RemoveMap);
                        return true;
                    }
                    break;
                case GridEventKind.GridAdded:
                    _gridEventIndex++;
                    if (_preparedGraph.TryGetMapId(eventInfo, out string addedMapId))
                    {
                        BeginDiscovery(addedMapId);
                        return true;
                    }
                    break;
                case GridEventKind.WorldReset:
                    _worldResetPending = true;
                    _worldResetMapIndex = 0;
                    return true;
                default:
                    _gridEventIndex++;
                    break;
            }
            return true;
        }
        return false;
    }

    private bool AdvanceMode(MaintenanceWorkMeter meter)
    {
        if (_mode == WorkMode.Discover)
            return AdvanceDiscovery(meter);
        if (_dependencyRowRemaining > 0)
        {
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            _dependencyRow.MoveNext();
            NavigationAutomaticSeamPair pair = _dependencyRow.Current.Pair;
            _dependencyRowRemaining--;
            QueueMutation(
                pair,
                _mode == WorkMode.RemoveMap ? MutationKind.Remove : MutationKind.Revalidate);
            return true;
        }
        if (_mode == WorkMode.RevalidateAddress)
        {
            FinishMode();
            return true;
        }
        if (!_dependencyCursor!.HasNext)
            return CompleteMapMode();
        if (!meter.TryConsumeDependencyEntries(1))
            return false;
        _dependencyCursor.MoveNext();
        NavigationCellAddress address = _dependencyCursor.CurrentKey;
        if (!address.MapId.Equals(_modeMapId, StringComparison.Ordinal))
            return CompleteMapMode();
        _dependencyAddress = address;
        NavigationPagedSequence<NavigationAutomaticSeamPair> row =
            _sourceGraph.AutomaticSeams.GetDependencyRow(address);
        _dependencyRow = new EndpointEnumerator(address, row);
        _dependencyRowRemaining = row.Count;
        return true;
    }

    private bool CompleteMapMode()
    {
        System.Diagnostics.Debug.Assert(
            _pendingDiscoveryMapId == null
                || _mode is WorkMode.RemoveMap or WorkMode.RevalidateMap,
            "A queued discovery is owned by the map mode that must complete before it begins.");
        FinishMode();
        if (_pendingDiscoveryMapId is string mapId)
        {
            _pendingDiscoveryMapId = null;
            BeginDiscovery(mapId);
        }
        return true;
    }

    private bool AdvanceDiscovery(MaintenanceWorkMeter meter)
    {
        if (!_cursorBegun)
        {
            if (!RevalidateCompletedCursor())
                return false;
            uint version = _world.Version;
            _effectiveRun = _world.MayHaveOverlappingRegistrations;
            bool began = TryBeginContactCursor();
            bool scopeCurrent = version == _world.Version;
            bool completedCursorCurrent = true;
            if (!began)
                completedCursorCurrent = IsCompletedCursorCurrent();
            return AdvanceDiscoveryAfterCursorStart(
                meter,
                began,
                completedCursorCurrent,
                _hasRunStamp,
                _cursor.RunStamp == _runStamp,
                scopeCurrent);
        }

        return AdvanceBegunDiscovery(meter);
    }

    private bool TryBeginContactCursor()
    {
        bool found = _preparedGraph.TryGetMap(_pendingDiscoveryMapId!, out NavigationMapInstance instance);
        System.Diagnostics.Debug.Assert(found);
        GridConfigurationKey key = instance.Map.GridBinding.Key;
        if (_effectiveRun)
        {
            if (_cursor is not GridEffectiveBoundaryContactCursor effective)
                _cursor = effective = new GridEffectiveBoundaryContactCursor();
            if (instance.Map.GridName == null)
                return _world.TryBeginEffectiveBoundaryContacts(key, effective);
            if (!instance.Map.TryCaptureBaseline(_world, ReadOnlySpan<VoxelIndex>.Empty, out GridNavigationBaseline? baseline))
                return false;
            var generation = new GridCoveredAddressGeneration(key, baseline!.GridIndex, baseline.GridSpawnToken, baseline.GridLastChangeSequence);
            return _world.TryBeginEffectiveBoundaryContacts(generation, baseline.WorldSpawnToken, effective);
        }
        if (instance.Map.GridName is string required
            && (!_world.TryGetNamedGrid(required, out VoxelGrid? named) || !named!.Configuration.ToGridKey().Equals(key)))
            return false;
        return _world.TryBeginBoundaryContacts(key, _cursor);
    }

    internal bool AdvanceDiscoveryAfterCursorStart(
        MaintenanceWorkMeter meter,
        bool began,
        bool completedCursorCurrent,
        bool hadRunStamp,
        bool runStampMatches,
        bool scopeCurrent = true)
    {
        if (!scopeCurrent)
            return RestartDiscoveryAfterInvalidation();
        if (!began)
        {
            if (!completedCursorCurrent)
                return RestartDiscoveryAfterInvalidation();
            _pendingDiscoveryMapId = null;
            FinishMode();
            return true;
        }
        if (hadRunStamp && !runStampMatches)
            return RestartDiscoveryAfterInvalidation();
        _runStamp = _cursor.RunStamp;
        _hasRunStamp = true;
        _cursorBegun = true;
        return AdvanceBegunDiscovery(meter);
    }

    private bool AdvanceBegunDiscovery(MaintenanceWorkMeter meter)
    {
        GridBoundaryContactCursorStatus status = _world.AdvanceBoundaryContacts(
            _cursor,
            _contact,
            meter.RemainingSeamCandidateProbes,
            outputLimit: 1,
            out int consumed,
            out int outputCount);
        meter.TryConsumeSeamCandidateProbes(consumed);
        if (status == GridBoundaryContactCursorStatus.Stale
            || _cursor.RunStamp != _runStamp)
        {
            return RestartDiscoveryAfterInvalidation();
        }
        if (status == GridBoundaryContactCursorStatus.UnsupportedGeometry)
        {
            // A supported prefix cannot certify an entire filtered run. Nothing from its first pass was queued.
            CompleteDiscovery();
            return true;
        }
        bool firstPass = _effectiveRun && !_validatedEffectiveRun;
        if (firstPass && status == GridBoundaryContactCursorStatus.Complete)
        {
            RetainCompletedCursor();
            _validatedEffectiveRun = true;
            return true;
        }
        if (!firstPass && outputCount != 0)
            PrepareDiscoveredPair(_contact[0]);
        System.Diagnostics.Debug.Assert(
            status != GridBoundaryContactCursorStatus.Complete || outputCount == 0,
            "A one-output boundary-contact advance returns More as soon as it emits that output.");
        if (status == GridBoundaryContactCursorStatus.Complete)
            CompleteDiscovery();
        return outputCount != 0 || consumed != 0
            || status == GridBoundaryContactCursorStatus.Complete;
    }

    private void CompleteDiscovery()
    {
        RetainCompletedCursor();
        _pendingDiscoveryMapId = null;
        FinishMode();
    }

    private void RetainCompletedCursor()
    {
        GridBoundaryContactCursor previousValidator = _validatorCursor;
        _validatorCursor = _cursor;
        _cursor = previousValidator;
        _hasValidatorCursor = true;
        _cursorBegun = false;
    }

    internal bool TryResolveContactMap(WorldVoxelIndex address, out string mapId)
    {
        mapId = string.Empty;
        return _world.TryGetGrid(address, out VoxelGrid? grid)
            && _preparedGraph.TryGetMapId(grid!, out mapId) && !_preparedGraph.IsPlanarMap(mapId);
    }

    private void PrepareDiscoveredPair(GridBoundaryContact contact)
    {
        if (!TryResolveContactMap(contact.Contact.Source, out string sourceMapId)
            || !TryResolveContactMap(contact.Contact.Target, out string targetMapId))
        {
            return;
        }
        NavigationCellAddress first = new(sourceMapId, contact.Contact.Source.VoxelIndex);
        NavigationCellAddress second = new(targetMapId, contact.Contact.Target.VoxelIndex);
        var key = new NavigationAutomaticSeamPairKey(first, second);
        if (TryGetCurrentPair(key, out NavigationAutomaticSeamPair existing))
        {
            QueueMutation(existing, MutationKind.Revalidate);
            return;
        }
        bool foundFirstPrism = _preparedGraph.TryGetSeamPrism(
            key.First,
            out GridCellPrism firstPrism);
        bool foundSecondPrism = _preparedGraph.TryGetSeamPrism(
            key.Second,
            out GridCellPrism secondPrism);
        System.Diagnostics.Debug.Assert(foundFirstPrism && foundSecondPrism,
            "Boundary contacts resolved through the same normalized map bindings own both cell prisms.");
        if (!GridCellGeometry.TryCreateNavigationPortal(
                firstPrism,
                secondPrism,
                out GridNavigationPortal portal))
        {
            return;
        }
        QueueMutation(
            new NavigationAutomaticSeamPair(key.First, key.Second, portal),
            MutationKind.Add,
            ownsPair: true);
    }

    private bool AdvanceQueuedMutation(MaintenanceWorkMeter meter)
    {
        if (_mutationStage < 2)
        {
            if (!meter.TryConsumeExplicitEdges(1))
                return false;
            _mutationStage++;
            return true;
        }
        if (!meter.TryConsumeDependencyEntries(1))
            return false;
        _mutationStage++;
        if (_mutationStage == 4)
            CoalescePendingMutation();
        return true;
    }

    private void CoalescePendingMutation()
    {
        NavigationAutomaticSeamPair pair = _pendingPair!;
        var key = new NavigationAutomaticSeamPairKey(pair.First, pair.Second);
        EnsurePairEditor();
        if (!_pairEditor!.TryGetValue(key, out PairDelta delta))
        {
            _sourceGraph.AutomaticSeams.TryGetPairRecord(key, out NavigationAutomaticSeamPairRecord source);
            delta = new PairDelta(source);
            _pairEditor.Set(key, delta);
            _pairDeltaPayloadBytes = checked(_pairDeltaPayloadBytes + PairDeltaBytes);
            _pairDeltaPayloadPages++;
        }
        NavigationAutomaticSeamPair? prior = delta.FinalPair;
        if (_pendingMutation == MutationKind.Remove)
            delta.FinalPair = null;
        else if (_pendingMutation == MutationKind.Add)
        {
            System.Diagnostics.Debug.Assert(_pendingPairOwned,
                "Only newly discovered seam geometry enters the add mutation.");
            System.Diagnostics.Debug.Assert(delta.FinalPair == null,
                "Discovery queues an add only after the current seam pair is absent.");
            System.Diagnostics.Debug.Assert(!ReferenceEquals(prior, pair));
            delta.FinalPair = pair;
            _pairDeltaPayloadBytes = checked(
                _pairDeltaPayloadBytes + NavigationAutomaticSeamPair.RetainedSize);
            _pairDeltaPayloadPages++;
            delta.OwnsFinalPair = true;
            _pendingPairOwned = false;
        }
        else
        {
            System.Diagnostics.Debug.Assert(_pendingMutation == MutationKind.Revalidate);
            System.Diagnostics.Debug.Assert(!_pendingPairOwned);
        }
        delta.FinalActive = delta.FinalPair != null
            && _preparedGraph.HasEffectiveCell(delta.FinalPair.First)
            && _preparedGraph.HasEffectiveCell(delta.FinalPair.Second);
        _pendingPair = null;
        _pendingPairOwned = false;
        _pendingMutation = MutationKind.None;
        _mutationStage = 0;
    }

    private bool RestartDiscoveryAfterInvalidation()
    {
        ResetToSource();
        return false;
    }

    private void BeginMapMode(string mapId, WorkMode mode)
    {
        _modeMapId = mapId;
        _dependencyCursor = _sourceGraph.AutomaticSeams.CreateDependencyCursor(CursorHeight);
        _sourceGraph.AutomaticSeams.BeginDependencyRange(_dependencyCursor, mapId);
        _dependencyRowRemaining = 0;
        _mode = mode;
    }

    private void BeginAddressMode(NavigationCellAddress address)
    {
        _modeMapId = address.MapId;
        _dependencyAddress = address;
        NavigationPagedSequence<NavigationAutomaticSeamPair> row =
            _sourceGraph.AutomaticSeams.GetDependencyRow(address);
        _dependencyRow = new EndpointEnumerator(address, row);
        _dependencyRowRemaining = row.Count;
        _mode = WorkMode.RevalidateAddress;
    }

    private void BeginDiscovery(string mapId)
    {
        if (_preparedGraph.IsPlanarMap(mapId))
            return;
        _pendingDiscoveryMapId = mapId;
        _validatedEffectiveRun = false;
        _cursorBegun = false;
        _mode = WorkMode.Discover;
    }

    private void QueueMutation(
        NavigationAutomaticSeamPair pair,
        MutationKind mutation,
        bool ownsPair = false)
    {
        _pendingPair = pair;
        _pendingMutation = mutation;
        _pendingPairOwned = ownsPair;
        _mutationStage = 0;
    }

    private void FinishMode()
    {
        _mode = WorkMode.None;
        _modeMapId = null;
        _dependencyCursor = null;
        _dependencyRow = default;
        _dependencyRowRemaining = 0;
    }

    private bool TryGetCurrentPair(
        NavigationAutomaticSeamPairKey key,
        out NavigationAutomaticSeamPair pair)
    {
        if (_pairEditor != null && _pairEditor.TryGetValue(key, out PairDelta delta))
        {
            if (delta.FinalPair != null)
            {
                pair = delta.FinalPair;
                return true;
            }
            pair = null!;
            return false;
        }
        return _sourceGraph.AutomaticSeams.TryGetPair(key.First, key.Second, out pair);
    }

    private void EnsurePairEditor() =>
        _pairEditor ??= EmptyPairDeltas.Edit(_ownershipToken);
}
