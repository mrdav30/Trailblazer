//=======================================================================
// NavigationIncomingSurfaceEdgeEnumerator.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Enumerates original forward edges into one destination in canonical order.</summary>
internal struct NavigationIncomingSurfaceEdgeEnumerator
{
    private readonly NavigationWorldGraph? _graph;
    private readonly NavigationNodeRef _destination;
    private readonly NavigationCellAddress _destinationAddress;
    private readonly bool _structural;
    private NavigationSurfaceEdgeEnumerator _incomingCandidates;
    private NavigationSurfaceEdgeEnumerator _outgoingEdges;
    private NavigationGraphEdge _nativeForward;
    private bool _hasIncomingCandidate;
    private int _nativeOrdinal;
    private int _nativeDebits;

    internal NavigationIncomingSurfaceEdgeEnumerator(
        NavigationWorldGraph graph,
        NavigationNodeRef destination,
        bool structural = false)
    {
        _destination = destination;
        _outgoingEdges = default;
        _nativeForward = default;
        _hasIncomingCandidate = false;
        _structural = structural;
        Current = default;
        bool found = graph.TryGetNodeAddress(destination, out _destinationAddress);
        System.Diagnostics.Debug.Assert(found,
            "incoming enumeration receives a destination owned by this immutable graph");
        if (structural)
        {
            System.Diagnostics.Debug.Assert(graph.HasEffectiveCell(_destinationAddress),
                "structural enumeration receives an effective graph-owned destination");
        }
        else
        {
            bool hasState = graph.TryGetNodeState(
                destination,
                out NavigationNodeState state);
            System.Diagnostics.Debug.Assert(hasState && state.IsPresent,
                "runtime incoming enumeration receives a present graph-owned destination");
        }

        _graph = graph;
        _incomingCandidates = new NavigationSurfaceEdgeEnumerator(
            graph,
            destination,
            incoming: true,
            includeNative: true,
            includeAutomaticSeams: true,
            structural: structural);
    }

    internal NavigationIncomingSurfaceEdge Current { get; private set; }

    internal NavigationCellAddress CurrentEndpoint => _incomingCandidates.CurrentEndpoint;

    internal bool MoveNext()
    {
        int unbounded = int.MaxValue;
        NavigationSurfaceEdgeAdvanceStatus status;
        while ((status = AdvanceOne((NavigationWorkMeter?)null, ref unbounded))
            == NavigationSurfaceEdgeAdvanceStatus.Pending)
        {
            // Unmetered enumeration advances a candidate on Pending.
        }
        return status == NavigationSurfaceEdgeAdvanceStatus.Edge;
    }

    internal NavigationSurfaceEdgeAdvanceStatus AdvanceOne(
        NavigationWorkMeter? meter,
        ref int edgeStepRemaining)
        => AdvanceOneCore(meter, null, ref edgeStepRemaining);

    internal NavigationSurfaceEdgeAdvanceStatus AdvanceOne(
        MaintenanceWorkMeter meter,
        ref int edgeStepRemaining)
        => AdvanceOneCore(null, meter, ref edgeStepRemaining);

    private NavigationSurfaceEdgeAdvanceStatus AdvanceOneCore(
        NavigationWorkMeter? queryMeter,
        MaintenanceWorkMeter? maintenanceMeter,
        ref int edgeStepRemaining)
    {
        System.Diagnostics.Debug.Assert(_graph != null,
            "incoming enumeration advances only after graph-owned initialization");

        if (!_hasIncomingCandidate)
        {
            NavigationSurfaceEdgeAdvanceStatus status = maintenanceMeter != null
                ? _incomingCandidates.AdvanceOne(maintenanceMeter, ref edgeStepRemaining)
                : _incomingCandidates.AdvanceOne(queryMeter, ref edgeStepRemaining);
            if (status == NavigationSurfaceEdgeAdvanceStatus.Complete)
                Current = default;
            if (status != NavigationSurfaceEdgeAdvanceStatus.Edge)
                return status;
            BeginCandidate(queryMeter);
        }

        return _nativeDebits > 0
            ? AdvanceNative(queryMeter, maintenanceMeter, ref edgeStepRemaining)
            : AdvanceMerged(queryMeter, maintenanceMeter, ref edgeStepRemaining);
    }

    private void BeginCandidate(NavigationWorkMeter? queryMeter)
    {
        _hasIncomingCandidate = true;
        NavigationGraphEdge incoming = _incomingCandidates.Current;
        if ((_structural || queryMeter != null) && incoming.Kind == NavigationGraphEdgeKind.Native
            && _graph!.TryResolveNativeIncoming(_destination, incoming, _structural,
                out _nativeForward, out _nativeOrdinal))
        {
            // Maintenance visits every direction, including empty slots.
            // Queries charge only emitted neighbors. The ordinal always counts neighbors.
            _nativeDebits = (queryMeter == null ? _nativeForward.NativeDirectionOrdinal : _nativeOrdinal) + 1;
            return;
        }
        _outgoingEdges = _structural
            ? _graph!.EnumerateStructuralSurfaceEdges(incoming.Target)
            : _graph!.EnumerateSurfaceEdges(incoming.Target);
    }

    private NavigationSurfaceEdgeAdvanceStatus AdvanceNative(
        NavigationWorkMeter? queryMeter,
        MaintenanceWorkMeter? maintenanceMeter,
        ref int edgeStepRemaining)
    {
        // Rank is known, but the prefix must still be interruptible at each credit.
        GuideSampleWorkMeter unused = default;
        while (_nativeDebits > 0)
        {
            if (!NavigationSurfaceEdgeEnumerator.TryConsumeCandidate(
                    queryMeter, maintenanceMeter, ref unused, false, ref edgeStepRemaining))
                return NavigationSurfaceEdgeAdvanceStatus.Blocked;
            _nativeDebits--;
        }
        return Emit(_nativeForward, _nativeOrdinal);
    }

    private NavigationSurfaceEdgeAdvanceStatus AdvanceMerged(
        NavigationWorkMeter? queryMeter,
        MaintenanceWorkMeter? maintenanceMeter,
        ref int edgeStepRemaining)
    {
        NavigationSurfaceEdgeAdvanceStatus status;
        do
        {
            status = maintenanceMeter != null
                ? _outgoingEdges.AdvanceOne(maintenanceMeter, ref edgeStepRemaining)
                : _outgoingEdges.AdvanceOne(queryMeter, ref edgeStepRemaining);
            if (status == NavigationSurfaceEdgeAdvanceStatus.Edge
                && MatchesIncomingCandidate(_outgoingEdges.Current))
            {
                return Emit(_outgoingEdges.Current, _outgoingEdges.CurrentOrdinal);
            }
        }
        while (status == NavigationSurfaceEdgeAdvanceStatus.Edge);
        System.Diagnostics.Debug.Assert(status != NavigationSurfaceEdgeAdvanceStatus.Complete);
        return status;
    }

    private NavigationSurfaceEdgeAdvanceStatus Emit(in NavigationGraphEdge forward, int ordinal)
    {
        Current = new NavigationIncomingSurfaceEdge(
            _incomingCandidates.Current.Target,
            forward,
            new NavigationSelectedEdgeRef(_destinationAddress, TraversalMedium.Solid, ordinal));
        ClearIncomingCandidate();
        return NavigationSurfaceEdgeAdvanceStatus.Edge;
    }

    private bool MatchesIncomingCandidate(in NavigationGraphEdge forwardEdge)
    {
        NavigationGraphEdge incoming = _incomingCandidates.Current;
        if (!forwardEdge.Target.Equals(_destination)
            || forwardEdge.Kind != incoming.Kind)
        {
            return false;
        }

        return forwardEdge.Kind switch
        {
            NavigationGraphEdgeKind.Explicit => ReferenceEquals(
                forwardEdge.ExplicitConnection,
                incoming.ExplicitConnection),
            NavigationGraphEdgeKind.Seam => ReferenceEquals(
                forwardEdge.AutomaticSeam.Pair,
                incoming.AutomaticSeam.Pair),
            _ => true
        };
    }

    private void ClearIncomingCandidate()
    {
        _outgoingEdges = default;
        _nativeForward = default;
        _hasIncomingCandidate = false;
    }
}
