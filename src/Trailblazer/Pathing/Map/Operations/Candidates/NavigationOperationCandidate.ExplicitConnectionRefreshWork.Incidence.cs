//=======================================================================
// NavigationOperationCandidate.ExplicitConnectionRefreshWork.Incidence.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <content>Merges changed connection owners into the affected incidence rows.</content>
internal sealed partial class NavigationOperationCandidate
{
    internal sealed partial class ExplicitConnectionRefreshWork
    {
        private bool AdvanceIncidenceRows(MaintenanceWorkMeter meter)
        {
            while (_rowMapIndex < _rowDeltas.Count)
            {
                PersistentVoxelIndexMap<IncidenceRowDelta> map =
                    _rowDeltas.GetValueAt(_rowMapIndex);
                while (_rowAddressIndex < map.Count)
                {
                    if (!_rowInitialized)
                        InitializeRow(map);
                    if (!AdvancePriorRowFilter(meter))
                        return false;
                    if (!AdvanceRowMerge(meter))
                        return false;
                    if (!_incidentRowCommitted)
                    {
                        if (!meter.TryConsumeDependencyEntries(1))
                            return false;
                        NavigationPagedSequence<NavigationConnectionOwnerKey> next =
                            _finalRowBuilder?.Seal()
                                ?? NavigationPagedSequence<NavigationConnectionOwnerKey>.Empty;
                        _finalRowBuilder = null;
                        NavigationPagedSequence<NavigationConnectionOwnerKey> prior =
                            _candidate._explicitConnections.GetIncidentOwnerRow(_rowAddress);
                        _candidate.RecordExplicitIncidenceOwnership(
                            _rowAddress,
                            next,
                            _foldSource,
                            ref _displacedSourcePayloadBytes,
                            ref _displacedSourcePayloadPages);
                        _candidate._explicitConnections =
                            _candidate._explicitConnections.SetIncidentRow(
                                _rowAddress,
                                prior,
                                next,
                                out int copiedNodes);
                        _candidate.RecordPersistentCopies(copiedNodes);
                        _incidentRowCommitted = true;
                    }
                    if (_rowDelta!.EndpointTouched)
                    {
                        if (!meter.TryConsumeDependencyEntries(1))
                            return false;
                        NavigationPagedSequence<NavigationConnectionOwnerKey> next =
                            _endpointRowBuilder?.Seal()
                                ?? NavigationPagedSequence<NavigationConnectionOwnerKey>.Empty;
                        _endpointRowBuilder = null;
                        NavigationPagedSequence<NavigationConnectionOwnerKey> prior =
                            _candidate._explicitConnections.GetEndpointOwnerRow(_rowAddress);
                        _candidate.RecordExplicitEndpointOwnership(
                            _rowAddress,
                            next,
                            _foldSource,
                            ref _displacedSourcePayloadBytes,
                            ref _displacedSourcePayloadPages);
                        _candidate._explicitConnections =
                            _candidate._explicitConnections.SetEndpointRow(
                                _rowAddress,
                                prior,
                                next,
                                out int copiedNodes);
                        _candidate.RecordPersistentCopies(copiedNodes);
                    }
                    ReleaseCurrentRow();
                    _rowAddressIndex++;
                }
                _rowMapIndex++;
                _rowAddressIndex = 0;
            }
            _rowDeltas =
                PersistentStringMap<PersistentVoxelIndexMap<IncidenceRowDelta>>.Empty;
            _rowDeltaInnerBytes = 0;
            _rowDeltaInnerPages = 0;
            _rowDeltaValueBytes = 0;
            _rowDeltaValuePages = 0;
            return true;
        }

        private void InitializeRow(PersistentVoxelIndexMap<IncidenceRowDelta> map)
        {
            _rowAddress = new NavigationCellAddress(
                _rowDeltas.GetKeyAt(_rowMapIndex),
                map.GetKeyAt(_rowAddressIndex));
            _rowDelta = map.GetValueAt(_rowAddressIndex);
            long priorBytes = _rowDelta.RetainedBytes;
            int priorPages = _rowDelta.PersistentPageCount;
            NavigationPagedSequence<NavigationConnectionOwnerKey> additions =
                _rowDelta.SealAdditions();
            _rowDeltaValueBytes = checked(
                _rowDeltaValueBytes - priorBytes + _rowDelta.RetainedBytes);
            _rowDeltaValuePages = checked(
                _rowDeltaValuePages - priorPages + _rowDelta.PersistentPageCount);
            NavigationPagedSequence<NavigationConnectionOwnerKey> prior =
                _candidate._explicitConnections.GetIncidentOwnerRow(_rowAddress);
            _priorRowOwners = prior.GetEnumerator();
            _priorRowRemaining = prior.Count;
            _additionRowOwners = additions.GetEnumerator();
            _additionRowRemaining = additions.Count;
            _rowInitialized = true;
        }

        private bool AdvancePriorRowFilter(MaintenanceWorkMeter meter)
        {
            while (!_priorRowOwnerReady && _priorRowRemaining != 0)
            {
                if (!meter.TryConsumeDependencyEntries(1))
                    return false;
                _priorRowOwners.MoveNext();
                _priorRowOwner = _priorRowOwners.Current;
                _priorRowRemaining--;
                if (!IsIncidenceChanged(_priorRowOwner))
                    _priorRowOwnerReady = true;
            }
            return true;
        }

        private bool AdvanceRowMerge(MaintenanceWorkMeter meter)
        {
            while (_priorRowOwnerReady || _priorRowRemaining != 0
                || _additionRowOwnerReady || _additionRowRemaining != 0
                || _endpointOwnerPending)
            {
                if (_endpointOwnerPending)
                {
                    if (!meter.TryConsumeDependencyEntries(1))
                        return false;
                    _endpointRowBuilder ??=
                        new NavigationPagedSequence<NavigationConnectionOwnerKey>.Builder(16);
                    _endpointRowBuilder.Append(_pendingEndpointOwner);
                    _endpointOwnerPending = false;
                    continue;
                }
                if (!_priorRowOwnerReady && !AdvancePriorRowFilter(meter))
                    return false;
                if (!_additionRowOwnerReady && _additionRowRemaining != 0)
                {
                    _additionRowOwners.MoveNext();
                    _additionRowOwner = _additionRowOwners.Current;
                    _additionRowRemaining--;
                    _additionRowOwnerReady = true;
                }
                if (!_priorRowOwnerReady && !_additionRowOwnerReady)
                    return true;
                if (!meter.TryConsumeDependencyEntries(1))
                    return false;
                NavigationConnectionOwnerKey next;
                if (!_priorRowOwnerReady)
                {
                    next = _additionRowOwner;
                    _additionRowOwnerReady = false;
                }
                else if (!_additionRowOwnerReady)
                {
                    next = _priorRowOwner;
                    _priorRowOwnerReady = false;
                }
                else if (_candidate._explicitConnections.CompareOwners(
                             _priorRowOwner,
                             _additionRowOwner) <= 0)
                {
                    next = _priorRowOwner;
                    _priorRowOwnerReady = false;
                }
                else
                {
                    next = _additionRowOwner;
                    _additionRowOwnerReady = false;
                }
                _finalRowBuilder ??=
                    new NavigationPagedSequence<NavigationConnectionOwnerKey>.Builder(16);
                _finalRowBuilder.Append(next);
                bool hasFinalRecord = _candidate._explicitConnections.TryGet(
                    next,
                    out NavigationExplicitConnectionRecord record);
                System.Diagnostics.Debug.Assert(hasFinalRecord);
                if (_rowDelta!.EndpointTouched
                    && IsEndpoint(_rowAddress, next, record.Definition))
                {
                    _pendingEndpointOwner = next;
                    _endpointOwnerPending = true;
                }
            }
            return true;
        }

        private bool IsIncidenceChanged(NavigationConnectionOwnerKey owner)
        {
            if (!_owners.TryGetValue(owner.MapId, out PersistentStringMap<bool> map)
                || !map.ContainsKey(owner.ConnectionId))
            {
                return false;
            }
            bool hadPrior = _foldSource.TryGet(
                owner,
                out NavigationExplicitConnectionRecord prior);
            bool hasFinal = _candidate._explicitConnections.TryGet(
                owner,
                out NavigationExplicitConnectionRecord final);
            System.Diagnostics.Debug.Assert(hadPrior);
            return !hasFinal || !ReferenceEquals(prior.Definition, final.Definition);
        }

        private IncidenceRowDelta GetOrCreateRowDelta(NavigationCellAddress address)
        {
            bool hadMap = _rowDeltas.TryGetValue(
                address.MapId,
                out PersistentVoxelIndexMap<IncidenceRowDelta> existing);
            PersistentVoxelIndexMap<IncidenceRowDelta> map = hadMap
                ? existing
                : PersistentVoxelIndexMap<IncidenceRowDelta>.Empty;
            if (map.TryGetValue(address.Index, out IncidenceRowDelta delta))
                return delta;
            delta = new IncidenceRowDelta();
            long priorMapBytes = hadMap ? map.RetainedBytes : 0;
            int priorMapPages = hadMap ? map.PersistentNodeCount : 0;
            map = map.Set(address.Index, delta);
            _rowDeltas = _rowDeltas.Set(address.MapId, map);
            _rowDeltaInnerBytes = checked(
                _rowDeltaInnerBytes - priorMapBytes + map.RetainedBytes);
            _rowDeltaInnerPages = checked(
                _rowDeltaInnerPages - priorMapPages + map.PersistentNodeCount);
            _rowDeltaValueBytes = checked(_rowDeltaValueBytes + delta.RetainedBytes);
            _rowDeltaValuePages = checked(
                _rowDeltaValuePages + delta.PersistentPageCount);
            return delta;
        }

        private void ReleaseCurrentRow()
        {
            long priorBytes = _rowDelta!.RetainedBytes;
            int priorPages = _rowDelta.PersistentPageCount;
            _rowDelta.ReleaseAdditions();
            _rowDeltaValueBytes = checked(
                _rowDeltaValueBytes - priorBytes + _rowDelta.RetainedBytes);
            _rowDeltaValuePages = checked(
                _rowDeltaValuePages - priorPages + _rowDelta.PersistentPageCount);
            _rowDelta = null;
            _priorRowOwners = default;
            _additionRowOwners = default;
            _priorRowRemaining = 0;
            _additionRowRemaining = 0;
            _priorRowOwnerReady = false;
            _additionRowOwnerReady = false;
            _endpointRowBuilder = null;
            _pendingEndpointOwner = default;
            _endpointOwnerPending = false;
            _incidentRowCommitted = false;
            _rowInitialized = false;
        }

        private sealed class IncidenceRowDelta
        {
            private NavigationPagedSequence<NavigationConnectionOwnerKey>.Builder?
                _additionBuilder;
            private NavigationPagedSequence<NavigationConnectionOwnerKey>? _additions;

            internal long RetainedBytes => checked(
                40L
                + (_additionBuilder?.RetainedBytes ?? _additions?.RetainedBytes ?? 0));

            internal int PersistentPageCount => checked(
                1
                + (_additionBuilder?.PersistentPageCount
                    ?? _additions?.PersistentPageCount
                    ?? 0));

            internal void AppendAddition(NavigationConnectionOwnerKey owner)
            {
                _additionBuilder ??=
                    new NavigationPagedSequence<NavigationConnectionOwnerKey>.Builder(16);
                _additionBuilder.Append(owner);
            }

            internal bool EndpointTouched { get; private set; }

            internal void MarkEndpointTouched() => EndpointTouched = true;

            internal NavigationPagedSequence<NavigationConnectionOwnerKey> SealAdditions()
            {
                _additions = _additionBuilder?.Seal()
                    ?? NavigationPagedSequence<NavigationConnectionOwnerKey>.Empty;
                _additionBuilder = null;
                return _additions;
            }

            internal void ReleaseAdditions()
            {
                _additionBuilder = null;
                _additions = null;
            }
        }

        private partial struct IncidenceOwnerTree
        {
            private Node? _root;
            private int _count;

            internal long RetainedBytes => checked((long)_count * 64L);

            internal int PersistentPageCount => _count;

            internal void Add(
                NavigationConnectionOwnerKey owner,
                NavigationExplicitConnectionIndex index)
            {
                if (_root == null)
                {
                    _root = new Node(owner, null);
                    _count = 1;
                    return;
                }
                Node? current = _root;
                Node parent;
                int comparison;
                do
                {
                    parent = current;
                    comparison = index.CompareOwners(owner, parent.Owner);
                    System.Diagnostics.Debug.Assert(comparison != 0);
                    current = comparison < 0 ? parent.Left : parent.Right;
                }
                while (current != null);

                var inserted = new Node(owner, parent);
                if (comparison < 0)
                    parent.Left = inserted;
                else
                    parent.Right = inserted;
                _count++;
                Rebalance(parent);
            }

            internal Node? GetSuccessor(Node? current)
            {
                if (current == null)
                    return Minimum(_root);
                if (current.Right != null)
                    return Minimum(current.Right);
                Node child = current;
                Node? parent = current.Parent;
                while (parent != null && ReferenceEquals(parent.Right, child))
                {
                    child = parent;
                    parent = parent.Parent;
                }
                return parent;
            }

            internal void Clear()
            {
                _root = null;
                _count = 0;
            }

            private static Node? Minimum(Node? node)
            {
                while (node?.Left != null)
                    node = node.Left;
                return node;
            }

            private void Rebalance(Node? node)
            {
                while (node != null)
                {
                    UpdateHeight(node);
                    int balance = Height(node.Left) - Height(node.Right);
                    if (balance > 1)
                    {
                        if (Height(node.Left!.Left) < Height(node.Left.Right))
                            RotateLeft(node.Left);
                        node = RotateRight(node);
                    }
                    else if (balance < -1)
                    {
                        if (Height(node.Right!.Right) < Height(node.Right.Left))
                            RotateRight(node.Right);
                        node = RotateLeft(node);
                    }
                    node = node.Parent;
                }
            }

            private Node RotateLeft(Node node)
            {
                Node pivot = node.Right!;
                ReplaceParentLink(node, pivot);
                node.Right = pivot.Left;
                if (node.Right != null)
                    node.Right.Parent = node;
                pivot.Left = node;
                node.Parent = pivot;
                UpdateHeight(node);
                UpdateHeight(pivot);
                return pivot;
            }

            private Node RotateRight(Node node)
            {
                Node pivot = node.Left!;
                ReplaceParentLink(node, pivot);
                node.Left = pivot.Right;
                if (node.Left != null)
                    node.Left.Parent = node;
                pivot.Right = node;
                node.Parent = pivot;
                UpdateHeight(node);
                UpdateHeight(pivot);
                return pivot;
            }

            private void ReplaceParentLink(Node node, Node replacement)
            {
                Node? parent = node.Parent;
                replacement.Parent = parent;
                if (parent == null)
                    _root = replacement;
                else if (ReferenceEquals(parent.Left, node))
                    parent.Left = replacement;
                else
                    parent.Right = replacement;
            }

            private static int Height(Node? node) => node?.Height ?? 0;

            private static void UpdateHeight(Node node) =>
                node.Height = 1 + Math.Max(Height(node.Left), Height(node.Right));
        }
    }
}
