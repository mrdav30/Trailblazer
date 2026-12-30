//=======================================================================
// NavigationPayloadShortfall.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids;

namespace Trailblazer.Pathing;

/// <summary>Tracks a controller's denied reservation for one admission generation.</summary>
internal struct NavigationPayloadShortfall
{
    // Zero means no reservation failure. A* waits on the required bytes
    // or just a reader. Flow converts temporary shortages to an observed
    // availability version because a new field can change either cost.
    internal const long LeaseOnly = -1;
    internal const long Impossible = -2;

    internal NavigationGuideRequest? Controller;
    internal long BlockedReservation;
    internal long PayloadBytes;
    private int _copyCredits;

    internal static long Classify(long bytes, long maximum, long remaining, int free, int issued)
    {
        if (bytes > maximum || (free == 0 && issued == 0))
            return Impossible;
        if (free == 0 || bytes > remaining)
            return bytes > 0 ? bytes : LeaseOnly;
        return 0;
    }

    // A controller leader already owns the certified pin. Transfer it
    // instead of duplicating its proof when fan-out would exceed the cap.
    internal static bool NeedsProofTransfer(bool preserveSourceProof, bool transferIfProofFull,
        long proofBytes, long spare) => preserveSourceProof && transferIfProofFull && proofBytes > spare;

    // Once the checkout is returned the next reader may have to reactivate
    // both the payload and this lease's proof. Only the combined active cap
    // applies to the sum, and no reader returning can increase that cap.
    internal void RejectProof(long bytes, long activeLimit)
    {
        if (Controller != null)
            BlockedReservation = PayloadBytes > activeLimit - bytes ? Impossible : PayloadBytes + bytes;
    }

    internal static void ValidateProof(NavigationGuideRequest? ticket, NavigationWorldGraphLease lease, GridWorld world)
    {
        if (ticket?.FlowProof is { } saved
            && (saved.Reads.GraphVersion != lease.Graph.GraphVersion || saved.Reads.WorldSequence != world.ChangeSequence))
            ticket.Owner!.DropProof(ticket);
    }

    // Called before any search or endpoint-proof sorting. A parked ticket
    // owns its exact first-touch reads and remaining budget, never the graph.
    internal bool SaveAdmission(NavigationResolvedPathQuery resolved, NavigationDependencyWorkspace dependencies,
        ref NavigationAcquisitionSlice remaining)
    {
        // Arrival-radius admission owns an ordered goal set. The compact
        // proof stores one endpoint and cannot replay those alternatives.
        if (Controller == null || BlockedReservation == Impossible || Controller.FlowProof != null
            || resolved.Query.ArrivalRadius.HasValue)
            return true;
        int count = dependencies.ComponentCount + dependencies.PageCount;
        if (!Controller.Owner!.CanSaveFlowProof(count))
            return true;
        if (!ChargeCopy(count, ref _copyCredits, ref remaining))
            return false;
        Controller.Owner.SaveBlockedAdmission(Controller, resolved, resolved.Meter.RemainingBudget, dependencies);
        return true;
    }

    internal static bool ChargeCopy(int count, ref int credits, ref NavigationAcquisitionSlice remaining)
    {
        int charge = Math.Min(count - credits, remaining.LookupRemaining);
        credits += charge;
        remaining.LookupRemaining -= charge;
        return credits == count;
    }
}
