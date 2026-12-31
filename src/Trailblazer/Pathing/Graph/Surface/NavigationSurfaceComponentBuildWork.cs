//=======================================================================
// NavigationSurfaceComponentBuildWork.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>Builds exact weak surface components with bounded node and edge progress.</summary>
internal sealed class NavigationSurfaceComponentBuildWork
{
    private const int NavigationCellAddressBytes = 24;
    private const int MaximumUnmeteredRootProbes = 1_024;

    private readonly NavigationWorldGraph _graph;
    private readonly NavigationWorldGraph _previousGraph;
    private readonly NavigationSurfaceComponentKeySet _affectedKeys;
    private readonly NavigationCellAddressSet _seedAddresses;
    private readonly NavigationCellAddress[] _roots;
    private readonly int[] _rootBuckets;
    private readonly TraversalMedia[] _remainingMedia;
    private readonly int[] _queue;
    private NavigationPagedSequence<NavigationCellAddress>.Builder? _memberBuilder;
    private NavigationSurfaceComponent? _sealingComponent;
    private NavigationSurfaceComponentIndex _result = NavigationSurfaceComponentIndex.Empty;
    private NavigationSurfaceEdgeEnumerator _outgoing;
    private NavigationIncomingSurfaceEdgeEnumerator _incoming;
    private EndpointEnumerator _volumeSeams;
    private int _queueRead;
    private int _queueWrite;
    private NavigationCellAddress _representative;
    private bool _componentActive;
    private bool _nodeActive;
    private bool _outgoingComplete;
    private int _primaryDirectionOrdinal;
    private int _primaryDirectionCount;
    private TraversalMedium _medium = TraversalMedium.Solid;
    private bool _certified = true;
    private int _affectedKeyOrdinal;
    private NavigationSurfaceComponentKeySet.Enumerator _affectedKeyEnumerator;
    private int _seedOrdinal;
    private int _rootCount;
    private int _rootOrdinal;
    private NavigationSurfaceComponent? _removedComponent;
    private NavigationPagedSequence<NavigationCellAddress>.Enumerator _removedMembers;
    private NavigationCellAddress _pendingRemovedMember;
    private bool _hasPendingRemovedMember;
    private bool _removedRecord;
    private bool _incrementalPreparationComplete;
    private int _copiedPersistentNodes;
    private long _newComponentPayloadBytes;
    private int _newComponentPayloadPages;
    private bool _ownsResultRoot;
    private bool _sealingRecordAdded;

    internal NavigationSurfaceComponentBuildWork(
        NavigationWorldGraph graph,
        NavigationWorldGraph previousGraph,
        NavigationSurfaceComponentKeySet affectedKeys,
        NavigationCellAddressSet seedAddresses,
        int affectedAddressCapacity)
    {
        ChronicleGuard.ThrowIfNull(graph, nameof(graph));
        ChronicleGuard.ThrowIfNull(previousGraph, nameof(previousGraph));
        ChronicleGuard.ThrowIfNull(affectedKeys, nameof(affectedKeys));
        ChronicleGuard.ThrowIfNull(seedAddresses, nameof(seedAddresses));
        _graph = graph;
        _previousGraph = previousGraph;
        _affectedKeys = affectedKeys;
        _affectedKeyEnumerator = affectedKeys.GetEnumerator();
        _seedAddresses = seedAddresses;
        ChronicleGuard.ThrowIfArgumentOutOfRange(
            affectedAddressCapacity < seedAddresses.Count,
            affectedAddressCapacity,
            nameof(affectedAddressCapacity));
        int capacity = affectedAddressCapacity;
        int buckets = 1;
        int required = checked(capacity * 2);
        while (buckets < required)
            buckets = checked(buckets * 2);
        _rootBuckets = new int[buckets];
        _roots = capacity == 0 ? Array.Empty<NavigationCellAddress>() : new NavigationCellAddress[capacity];
        _remainingMedia = capacity == 0 ? Array.Empty<TraversalMedia>() : new TraversalMedia[capacity];
        _queue = capacity == 0 ? Array.Empty<int>() : new int[capacity];
        _result = previousGraph.SurfaceComponents;
    }

    internal bool IsComplete { get; private set; }

    internal NavigationSurfaceComponentIndex Result => _result;

    internal long RetainedBytes => checked(
        152L
        + GetArrayBytes(_roots.Length, NavigationCellAddressBytes)
        + GetArrayBytes(_rootBuckets.Length, sizeof(int))
        + GetArrayBytes(_remainingMedia.Length, sizeof(int))
        + GetArrayBytes(_queue.Length, sizeof(int))
        + (_memberBuilder?.RetainedBytes ?? 0L)
        + (_ownsResultRoot ? 64L : 0L)
        + ((long)GetRetainedCopiedPersistentNodes() * 64L)
        + _newComponentPayloadBytes);

    internal int PersistentPageCount => checked(
        1
        + (_memberBuilder?.PersistentPageCount ?? 0)
        + (_ownsResultRoot ? 1 : 0)
        + GetRetainedCopiedPersistentNodes()
        + _newComponentPayloadPages);

    internal bool Advance(MaintenanceWorkMeter meter)
    {
        ChronicleGuard.ThrowIfNull(meter, nameof(meter));
        if (IsComplete)
            return true;

        if (!_incrementalPreparationComplete
            && !AdvanceIncrementalPreparation(meter))
        {
            return false;
        }

        int unmeteredRootProbes = 0;
        while (!IsComplete)
        {
            if (_sealingComponent != null)
            {
                if (!AdvanceSealComponent(meter))
                    return false;
                continue;
            }
            if (!_componentActive)
            {
                if (!TryBeginNextComponent(ref unmeteredRootProbes))
                    return IsComplete;
            }

            if (!_nodeActive)
            {
                if (_queueRead == _queueWrite)
                {
                    BeginSealComponent();
                    continue;
                }
                if (!meter.TryConsumeComponentNodes(1))
                    return false;
                NavigationCellAddress currentAddress = _roots[_queue[_queueRead++]];
                _memberBuilder!.Append(currentAddress);
                if (_queueRead == 1 || currentAddress.CompareTo(_representative) < 0)
                    _representative = currentAddress;
                bool found = _graph.TryGetNodeRef(currentAddress, out NavigationNodeRef current);
                System.Diagnostics.Debug.Assert(found);
                if (_medium != TraversalMedium.Solid)
                {
                    _primaryDirectionOrdinal = 0;
                    _primaryDirectionCount = _graph.GetPrimaryDirectionCount(current);
                    _volumeSeams = _graph.AutomaticSeams.GetActiveEndpointEnumerator(
                        currentAddress);
                    _nodeActive = true;
                    continue;
                }
                _outgoing = _graph.EnumerateStructuralSurfaceEdges(current);
                _incoming = _graph.EnumerateIncomingStructuralSurfaceEdges(current);
                _outgoingComplete = false;
                _nodeActive = true;
            }

            if (_medium != TraversalMedium.Solid)
            {
                if (!AdvanceVolumeNode(meter))
                    return false;
                continue;
            }

            int remainingEdges = meter.RemainingSurfaceComponentEdges;
            if (!_outgoingComplete)
            {
                NavigationSurfaceEdgeAdvanceStatus status =
                    _outgoing.AdvanceOne(meter, ref remainingEdges);
                if (status == NavigationSurfaceEdgeAdvanceStatus.Blocked)
                    return false;
                if (status == NavigationSurfaceEdgeAdvanceStatus.Pending)
                    continue;
                if (status == NavigationSurfaceEdgeAdvanceStatus.Edge)
                {
                    NavigationGraphEdge edge = _outgoing.Current;
                    if (edge.Kind == NavigationGraphEdgeKind.Explicit)
                    {
                        _certified &= edge.ExplicitConnection.IsLowerBoundCertified;
                    }
                    else if (edge.Kind == NavigationGraphEdgeKind.Seam)
                    {
                        _certified &= edge.AutomaticSeam.Portal.FaceKind
                            == GridForge.Grids.Topology.VoxelContactFaceKind.Vertical;
                    }
                    AddNeighbor(_outgoing.CurrentEndpoint);
                    continue;
                }
                _outgoingComplete = true;
            }

            NavigationSurfaceEdgeAdvanceStatus incomingStatus =
                _incoming.AdvanceOne(meter, ref remainingEdges);
            if (incomingStatus == NavigationSurfaceEdgeAdvanceStatus.Blocked)
                return false;
            if (incomingStatus == NavigationSurfaceEdgeAdvanceStatus.Pending)
                continue;
            if (incomingStatus == NavigationSurfaceEdgeAdvanceStatus.Edge)
            {
                NavigationIncomingSurfaceEdge edge = _incoming.Current;
                if (edge.ForwardEdge.Kind == NavigationGraphEdgeKind.Explicit)
                {
                    _certified &= edge.ForwardEdge.ExplicitConnection.IsLowerBoundCertified;
                }
                else if (edge.ForwardEdge.Kind == NavigationGraphEdgeKind.Seam)
                {
                    _certified &= edge.ForwardEdge.AutomaticSeam.Portal.FaceKind
                        == GridForge.Grids.Topology.VoxelContactFaceKind.Vertical;
                }
                AddNeighbor(_incoming.CurrentEndpoint);
                continue;
            }
            _outgoing = default;
            _incoming = default;
            _nodeActive = false;
        }
        return true;
    }

    private bool TryBeginNextComponent(ref int unmeteredRootProbes)
    {
        for (TraversalMedium medium = _medium; medium <= TraversalMedium.Liquid; medium++)
        {
            if (medium != _medium)
            {
                _medium = medium;
                _rootOrdinal = 0;
                unmeteredRootProbes = 0;
            }
            while (_rootOrdinal < _rootCount)
            {
                if (unmeteredRootProbes++ == MaximumUnmeteredRootProbes)
                    return false;
                int root = _rootOrdinal++;
                NavigationCellAddress address = _roots[root];
                // A split can reuse the old representative for its first fragment.
                // Only the previous snapshot can identify unaffected roots.
                if ((_remainingMedia[root] & NavigationCell.ToMedia(_medium)) == 0
                    || (_previousGraph.SurfaceComponents.TryGetMembership(address, _medium, out var prior)
                        && !_affectedKeys.Contains(prior)))
                {
                    continue;
                }
                _queueRead = 0;
                _queueWrite = 0;
                _memberBuilder = new NavigationPagedSequence<NavigationCellAddress>.Builder(
                    NavigationCellAddressBytes);
                _certified = true;
                Enqueue(root);
                _componentActive = true;
                return true;
            }
        }
        IsComplete = true;
        return false;
    }

    private void Enqueue(int root)
    {
        // Each address can be visited once per medium. Clearing on enqueue
        // prevents duplicate incoming and outgoing edges from filling the queue.
        _remainingMedia[root] &= ~NavigationCell.ToMedia(_medium);
        _queue[_queueWrite++] = root;
    }

    private void AddNeighbor(NavigationCellAddress address)
    {
        int root = _rootBuckets[FindBucket(address)] - 1;
        if (root < 0)
        {
            // A structural edge may lead to a cell supporting only another medium.
            ChronicleGuard.ThrowIfTrue(
                _graph.TryGetStructuralMediumStateRef(address, _medium, out _),
                message: _medium == TraversalMedium.Solid
                    ? "Surface-component closure omitted a structurally adjacent prior component."
                    : "Medium-component closure omitted a positive-face neighbor.");
            return;
        }
        if ((_remainingMedia[root] & NavigationCell.ToMedia(_medium)) != 0)
            Enqueue(root);
    }

    private bool AdvanceVolumeNode(MaintenanceWorkMeter meter)
    {
        while (_primaryDirectionOrdinal < _primaryDirectionCount)
        {
            if (!meter.TryConsumeSurfaceComponentEdges(1))
                return false;
            int ordinal = _primaryDirectionOrdinal++;
            NavigationCellAddress current = _roots[_queue[_queueRead - 1]];
            bool found = _graph.TryGetStructuralMediumStateRef(
                current,
                _medium,
                out NavigationMediumStateRef source);
            System.Diagnostics.Debug.Assert(found);
            if (_graph.TryGetStructuralPrimaryMediumNeighbor(
                    source,
                    ordinal,
                    out NavigationMediumStateRef neighbor))
            {
                found = _graph.TryGetNodeAddress(
                    neighbor.Node,
                    out NavigationCellAddress address);
                System.Diagnostics.Debug.Assert(found);
                AddNeighbor(address);
            }
        }

        while (meter.RemainingSurfaceComponentEdges > 0)
        {
            if (!_volumeSeams.MoveNext())
            {
                _volumeSeams = default;
                _nodeActive = false;
                return true;
            }
            meter.TryConsumeSurfaceComponentEdges(1);
            NavigationCellAddress destination = _volumeSeams.Current.Destination;
            AddNeighbor(destination);
        }
        return false;
    }

    private bool AdvanceIncrementalPreparation(MaintenanceWorkMeter meter)
    {
        while (_affectedKeyOrdinal < _affectedKeys.Count || _removedComponent != null)
        {
            if (_removedComponent == null)
            {
                bool hasNext = _affectedKeyEnumerator.MoveNext();
                System.Diagnostics.Debug.Assert(
                    hasNext,
                    "The immutable affected-key count matches its enumerator.");
                _affectedKeyOrdinal++;
                NavigationSurfaceComponentKey key = _affectedKeyEnumerator.Current;
                _previousGraph.SurfaceComponents.TryGet(key, out _removedComponent);
                System.Diagnostics.Debug.Assert(
                    _removedComponent != null,
                    "Affected keys originate from the previous component root.");
                _removedMembers = _removedComponent.Members.GetEnumerator();
                _removedRecord = false;
            }
            if (!_removedRecord)
            {
                if (!meter.TryConsumeDependencyEntries(1))
                    return false;
                _result = _result.RemoveComponentRecord(
                    _removedComponent,
                    out int copiedPersistentNodes);
                RecordPersistentCopies(copiedPersistentNodes);
                _removedRecord = true;
            }
            while (_hasPendingRemovedMember || _removedMembers.MoveNext())
            {
                if (!_hasPendingRemovedMember)
                {
                    _pendingRemovedMember = _removedMembers.Current;
                    _hasPendingRemovedMember = true;
                }
                if (!meter.TryConsumeDependencyEntries(1))
                    return false;
                // Surviving addresses can keep their immutable key until sealing
                // determines which of them actually changed components.
                TraversalMedia media = AddDomainRoot(_pendingRemovedMember);
                if ((media & NavigationCell.ToMedia(_removedComponent.Key.Medium)) == 0)
                {
                    _result = _result.RemoveMembership(
                        _pendingRemovedMember,
                        _removedComponent.Key,
                        out int copiedPersistentNodes);
                    RecordPersistentCopies(copiedPersistentNodes);
                }
                _hasPendingRemovedMember = false;
            }
            _removedComponent = null;
        }
        while (_seedOrdinal < _seedAddresses.Count)
        {
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            AddDomainRoot(_seedAddresses.GetAt(_seedOrdinal++));
        }
        _incrementalPreparationComplete = true;
        if (_rootCount == 0)
            IsComplete = true;
        return true;
    }

    private TraversalMedia AddDomainRoot(NavigationCellAddress address)
    {
        int bucket = FindBucket(address);
        int existing = _rootBuckets[bucket] - 1;
        if (existing >= 0)
            return _remainingMedia[existing];

        // Preparation finishes before the first walk. Until then this is the
        // full structural mask, independent of physical presence and closures.
        TraversalMedia media = _graph.TryGetMap(address.MapId, out NavigationMapInstance map)
            ? map.GetSpatialEffectiveMedia(address.Index)
            : TraversalMedia.None;
        int root = _rootCount++;
        _roots[root] = address;
        _remainingMedia[root] = media;
        _rootBuckets[bucket] = root + 1;
        return media;
    }

    private int FindBucket(NavigationCellAddress address)
    {
        // One-based ordinals keep zero empty. At most half the buckets are used.
        int mask = _rootBuckets.Length - 1;
        int bucket = address.GetHashCode() & mask;
        while (_rootBuckets[bucket] != 0 && !_roots[_rootBuckets[bucket] - 1].Equals(address))
            bucket = (bucket + 1) & mask;
        return bucket;
    }

    private void BeginSealComponent()
    {
        NavigationPagedSequence<NavigationCellAddress> sequence = _memberBuilder!.Seal();
        _memberBuilder = null;
        var key = new NavigationSurfaceComponentKey(_representative, _medium);
        _sealingComponent = new NavigationSurfaceComponent(
            key,
            _graph.GraphVersion,
            sequence,
            _certified);
        // The queue still holds every member in the order appended to the
        // sequence. Rewind it for sealing, including across budget yields.
        _queueRead = 0;
        _sealingRecordAdded = false;
        _newComponentPayloadBytes = checked(
            _newComponentPayloadBytes + _sealingComponent.RetainedBytes);
        _newComponentPayloadPages = checked(
            _newComponentPayloadPages + _sealingComponent.PersistentPageCount);
    }

    private bool AdvanceSealComponent(MaintenanceWorkMeter meter)
    {
        if (!_sealingRecordAdded)
        {
            if (!meter.TryConsumeDependencyEntries(1))
                return false;
            _result = _result.AddComponentRecord(
                _sealingComponent!,
                out int copiedPersistentNodes);
            RecordPersistentCopies(copiedPersistentNodes);
            _sealingRecordAdded = true;
        }
        if (!AdvanceMemberships(meter))
            return false;
        _sealingComponent = null;
        _componentActive = false;
        _nodeActive = false;
        _queueRead = 0;
        _queueWrite = 0;
        return true;
    }

    private bool AdvanceMemberships(MaintenanceWorkMeter meter)
    {
        // Keep edits local to this slice. At every yield the candidate owns
        // immutable roots and the retained ledger includes every copied path.
        PersistentVoxelIndexMap<NavigationSurfaceComponentKey>.ValueEditor? edits = null;
        NavigationCellAddress? first = null;
        var key = _sealingComponent!.Key;
        while (_queueRead < _queueWrite && meter.TryConsumeDependencyEntries(1))
        {
            var address = _roots[_queue[_queueRead++]];
            bool existing = _previousGraph.SurfaceComponents.TryGetMembership(address, _medium, out var previous);
            if (existing && previous.Equals(key))
                continue;

            // An insertion can rebalance the tree, invalidating the editor's
            // correspondence with its source. Finish before changing shape or map.
            if (first is { } pending && (!existing || address.MapId != pending.MapId))
                Flush(pending);
            if (!existing)
                SetSingle(address);
            else if (first is { } start)
            {
                if (edits == null)
                {
                    edits = _result.EditMemberships(start.MapId, _medium);
                    edits.Replace(start.Index, key);
                }
                edits.Replace(address.Index, key);
            }
            else
            {
                // Wait for a second change. A lone replacement or a single
                // dependency credit should not allocate an editor.
                first = address;
            }
        }
        if (first is { } last)
            Flush(last);
        return _queueRead == _queueWrite;

        void SetSingle(NavigationCellAddress address)
        {
            _result = _result.AddMembership(address, key, out int copied);
            RecordPersistentCopies(copied);
        }

        void Flush(NavigationCellAddress start)
        {
            first = null;
            if (edits == null)
            {
                SetSingle(start);
                return;
            }
            _result = _result.ReplaceMemberships(start.MapId, _medium, edits, out int copied);
            RecordPersistentCopies(copied);
            edits = null;
        }
    }

    private static long GetArrayBytes(int count, int elementBytes) => count == 0
        ? 0L
        : Align8(checked(24L + ((long)count * elementBytes)));

    private static long Align8(long value) => checked((value + 7L) & ~7L);

    private void RecordPersistentCopies(int count)
    {
        _ownsResultRoot = true;
        if (count == 0)
            return;
        _copiedPersistentNodes = checked(_copiedPersistentNodes + count);
    }

    private int GetRetainedCopiedPersistentNodes() =>
        Math.Min(_copiedPersistentNodes, _result.PersistentMapNodeCount);
}
