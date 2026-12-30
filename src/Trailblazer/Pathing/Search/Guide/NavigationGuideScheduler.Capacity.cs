//=======================================================================
// NavigationGuideScheduler.Capacity.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <content>Waits for denied payload reservations without occupying a search lane.</content>
internal sealed partial class NavigationGuideScheduler
{
    private NavigationGuideRequest? _aStarFirst;
    private NavigationGuideRequest? _aStarLast;
    private NavigationGuideRequest? _flowFirst;
    private NavigationGuideRequest? _flowLast;
    private NavigationGuideRequest? _aStarProbe;
    private bool _checkedAStar;
    private bool _checkedFlow;
    private bool _preferFlow;
    private bool _resuming;

    private bool HasBuildWork => _active != null || _scan != null || _cohortCount != 0
        || _aStarFirst != null || _flowFirst != null;

    internal void SaveBlockedAdmission(NavigationGuideRequest ticket, NavigationResolvedPathQuery resolved,
        NavigationWorkBudget remaining, NavigationDependencyWorkspace dependencies)
    {
        ticket.FlowProof = new NavigationFlowAdmissionProof(resolved, remaining, dependencies, null);
        RetainedFlowProofBytes += NavigationFlowAdmissionProof.Reservation;
    }

    private static bool UsesFlowPool(NavigationGuideRequest request) =>
        request.Algorithm == PathAlgorithm.FlowField && request is not INavigationPlanarGuideRequest;

    private void FinishPublication(NavigationGuideRequest request, NavigationGuideStatus status, long blocked)
    {
        if (status != NavigationGuideStatus.CapacityExceeded || !request.IsSteering || blocked == 0
            || blocked == NavigationPayloadShortfall.Impossible || request.Owner != this)
        {
            if (blocked == NavigationPayloadShortfall.Impossible)
                request.MarkImpossible();
            Complete(request, status);
            return;
        }

        // Reuse the intrusive links. The descriptor and its ticket continue
        // to count against both limits while the gate and any pin can drain.
        Unlink(request, ref _first, ref _last);
        request.Phase = NavigationGuideRequestPhase.WaitingForCapacity;
        request.BlockedReservation = blocked;
        _cohortPending--;
        // An intervening Immediate acquisition can close the opening
        // before reservation. Let queued work pass before another retry.
        if (UsesFlowPool(request))
        {
            _checkedFlow |= _resuming;
            AppendBlocked(request, ref _flowFirst, ref _flowLast);
        }
        else
        {
            _checkedAStar |= _resuming;
            AppendBlocked(request, ref _aStarFirst, ref _aStarLast);
        }
        ReleaseActiveWork();
    }

    private static void AppendBlocked(NavigationGuideRequest request,
        ref NavigationGuideRequest? first, ref NavigationGuideRequest? last)
    {
        request.Previous = last;
        request.Next = null;
        if (last == null)
            first = request;
        else
            last.Next = request;
        last = request;
    }

    private static void Unlink(NavigationGuideRequest request,
        ref NavigationGuideRequest? first, ref NavigationGuideRequest? last)
    {
        if (request.Previous == null)
            first = request.Next;
        else
            request.Previous.Next = request.Next;
        if (request.Next == null)
            last = request.Previous;
        else
            request.Next.Previous = request.Previous;
    }

    private void UnlinkBlocked(NavigationGuideRequest request)
    {
        if (UsesFlowPool(request))
            Unlink(request, ref _flowFirst, ref _flowLast);
        else
        {
            if (_aStarProbe == request)
                _aStarProbe = request.Next;
            Unlink(request, ref _aStarFirst, ref _aStarLast);
        }
    }

    // Charge one head per probe. Carry failed probes across one-credit
    // frames so a closed pool cannot crowd out direct rays or the other pool.
    private bool ProbeCapacity()
    {
        bool flow = _flowFirst != null && !_checkedFlow;
        bool aStar = _aStarFirst != null && !_checkedAStar;
        if (!flow && !aStar)
            return false;
        flow &= !aStar || _preferFlow;
        LastFrameOperationCount++;
        var request = (flow ? _flowFirst : _aStarProbe ?? _aStarFirst)!;
        if (IsWorldCurrent(request) && !CanResume(request, flow))
        {
            if (flow)
                _checkedFlow = true;
            else
                _checkedAStar = true;
            return true;
        }

        _resuming = true;
        _preferFlow = !flow;
        UnlinkBlocked(request);
        request.Previous = null;
        request.Next = _first;
        if (_first != null)
            _first.Previous = request;
        else
            _last = request;
        _first = request;
        // Retain the original raw-world fence. Activation also rechecks
        // the graph before restoring any saved endpoint evidence.
        _cohortWorldSequence = request.WorldChangeSequence;
        request.Phase = NavigationGuideRequestPhase.Queued;
        AddMember(request);
        return true;
    }

    private bool CanResume(NavigationGuideRequest request, bool flow)
    {
        long blocked = request.BlockedReservation;
        if (flow)
            return _context.Pathing.NavigationFlowAdmissionGate.PayloadCache.CanResume(blocked);

        // A short planar path may fit beside a live guide even when a
        // spatial reservation cannot. Keep FIFO when all slots are full.
        bool fits = _context.Pathing.NavigationAStarAdmissionGate.PayloadCache.CanReservePayload(blocked, out bool slot);
        _aStarProbe = !fits && slot ? request.Next : null;
        return fits;
    }
}
