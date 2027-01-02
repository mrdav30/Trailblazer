//=======================================================================
// NavigationFlowFieldPayloadCache.EndpointProofs.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <content>Validates endpoint evidence and checks out shared fields for individual origins.</content>
internal sealed partial class NavigationFlowFieldPayloadCache
{
    internal static NavigationFlowFieldPayload? ResolveValidatedProof(
        NavigationFlowFieldStatus status,
        NavigationFlowFieldPayload payload) => status == NavigationFlowFieldStatus.Stale
        ? null
        : payload;

    internal bool TryReserveEndpointProof(long bytes)
    {
        NavigationPayloadShortfall shortfall = default;
        return TryReserveEndpointProof(bytes, ref shortfall);
    }

    internal bool TryReserveEndpointProof(long bytes, ref NavigationPayloadShortfall shortfall)
    {
        lock (_sync)
        {
            if (_disposed || bytes > _maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes)
            {
                shortfall.RejectProof(bytes, _maximumActivePayloadBytes);
                if (shortfall.BlockedReservation > 0)
                    shortfall.BlockedReservation = AvailabilityVersion(_availability);
                return false;
            }
            _reservedPayloadBytes += bytes;
            return true;
        }
    }

    internal void ReleaseEndpointProof(ref long bytes)
    {
        if (bytes == 0)
            return;
        lock (_sync)
        {
            _reservedPayloadBytes -= bytes;
            bytes = 0;
            SignalAvailability();
        }
    }

    internal bool TryAttachEndpointProof(NavigationFlowFieldPayloadLease lease,
        GraphDependencyStamp? proof, ref long reservedBytes)
    {
        lock (_sync)
        {
            if (!lease.IsOwnedBy(this, out int slot, out ulong generation)) return false;
            ref LeaseSlot owned = ref _leaseSlots[slot];
            if (owned.Generation != generation || owned.State != LeaseSlotState.ActivePayload
                || owned.Entry == null || owned.Entry.IsInvalidated) return false;
            ChronicleGuard.ThrowIfTrue((proof?.RetainedBytes ?? 0) > reservedBytes,
                message: "Endpoint proof must be reserved before attachment.");
            _leasedBytes += (proof?.RetainedBytes ?? 0) - (owned.EndpointProof?.RetainedBytes ?? 0);
            owned.EndpointProof = proof;
            _reservedPayloadBytes -= reservedBytes;
            reservedBytes = 0;
            return true;
        }
    }

    internal NavigationFlowFieldStatus TryCheckoutShared(
        NavigationWorldGraphStore store, NavigationWorldGraph expectedGraph,
        in NavigationFlowFieldPayloadKey key, NavigationCellAddress origin,
        NavigationCohortSource source, GraphDependencyStamp? endpointProof,
        out NavigationFlowFieldPayloadLease lease, out NavigationFlowFieldPayload? proof,
        long reservedEndpointProofBytes = 0, bool preserveSourceProof = false, bool transferIfProofFull = false)
    {
        lease = default;
        proof = null;
        NavigationFlowFieldStatus status;
        lock (_sync)
        {
            if (_disposed || !source.HasFlow
                || !source.Flow.IsOwnedBy(this, out int slot, out ulong generation))
                return NavigationFlowFieldStatus.Stale;
            ref LeaseSlot pin = ref _leaseSlots[slot];
            CacheEntry? entry = pin.Entry;
            if (pin.Generation != generation || pin.State != LeaseSlotState.ActivePayload
                || entry == null || entry.IsInvalidated)
                return NavigationFlowFieldStatus.Stale;
            if (!entry.Payload.Key.Matches(key))
                return NavigationFlowFieldStatus.Pending;
            if (preserveSourceProof) endpointProof = pin.EndpointProof;
            // Reuse the payload check only for this immutable graph. A world
            // edit or either reader's endpoint proof can still invalidate it.
            if (!IsPayloadCurrent(expectedGraph, entry.Payload)
                || !IsPayloadCurrent(store.Current, entry.Payload, expectedGraph)
                || !NavigationEndpointProofWork.IsCurrent(store, pin.EndpointProof)
                || !NavigationEndpointProofWork.IsCurrent(store, endpointProof))
                return NavigationFlowFieldStatus.Stale;
            proof = entry.Payload;
            status = ClassifyCoverage(proof, origin);
            if (status == NavigationFlowFieldStatus.Success)
            {
                long proofBytes = endpointProof?.RetainedBytes ?? 0;
                long spare = _maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes + reservedEndpointProofBytes;
                bool transfer = source.Transfer || _freeLeaseCount == 0
                    || NavigationPayloadShortfall.NeedsProofTransfer(preserveSourceProof, transferIfProofFull, proofBytes, spare);
                long replacedBytes = transfer ? pin.EndpointProof?.RetainedBytes ?? 0 : 0;
                if (proofBytes - replacedBytes > spare)
                {
                    proof = null;
                    return NavigationFlowFieldStatus.CapacityExceeded;
                }
                if (transfer)
                {
                    lease = source.Flow;
                    source.Flow = default;
                    source.HasFlow = false;
                }
                else
                    lease = Checkout(entry);
                lease.IsOwnedBy(this, out int targetSlot, out _);
                _leasedBytes -= _leaseSlots[targetSlot].EndpointProof?.RetainedBytes ?? 0;
                _leaseSlots[targetSlot].EndpointProof = endpointProof;
                _leasedBytes += proofBytes;
                if (replacedBytes > proofBytes)
                    SignalAvailability();
            }
        }
        return CompleteSharedCheckoutValidation(store, endpointProof, status, ref lease, ref proof, expectedGraph);
    }

    internal NavigationFlowFieldStatus CompleteSharedCheckoutValidation(
        NavigationWorldGraphStore store, GraphDependencyStamp? endpointProof,
        NavigationFlowFieldStatus status, ref NavigationFlowFieldPayloadLease lease,
        ref NavigationFlowFieldPayload? proof, NavigationWorldGraph validatedGraph)
    {
        status = CompletePostLockValidation(store, proof!, status, ref lease, validatedGraph);
        if (!NavigationEndpointProofWork.IsCurrent(store, endpointProof))
        {
            lease.Dispose();
            lease = default;
            proof = null;
            return NavigationFlowFieldStatus.Stale;
        }
        if (status is NavigationFlowFieldStatus.Pending or NavigationFlowFieldStatus.Stale)
            proof = null;
        return status;
    }

    internal bool IsExactProofCurrent(
        NavigationWorldGraphStore store,
        NavigationFlowFieldPayload proof,
        NavigationCellAddress requiredOrigin,
        NavigationFlowFieldStatus expectedStatus)
    {
        ChronicleGuard.ThrowIfNull(store, nameof(store));
        ChronicleGuard.ThrowIfNull(proof, nameof(proof));
        bool current;
        lock (_sync)
        {
            int slot = _index.Find(proof.Key, out _);
            current = !_disposed
                && slot >= 0
                && ReferenceEquals(_index[slot].Payload, proof)
                && IsPayloadCurrent(store.Current, proof)
                && ClassifyCoverage(proof, requiredOrigin) == expectedStatus;
        }
        if (current && IsPayloadCurrent(store.Current, proof))
        {
            return true;
        }
        InvalidateExact(proof);
        return false;
    }

    internal bool IsEndpointProofCurrent(NavigationFlowFieldPayloadLease lease, NavigationWorldGraph graph)
    {
        lock (_sync)
        {
            if (!lease.IsOwnedBy(this, out int slot, out ulong generation))
                return false;
            ref LeaseSlot owned = ref _leaseSlots[slot];
            return owned.Generation == generation && owned.State == LeaseSlotState.ActivePayload
                && (owned.EndpointProof == null || graph.IsDependencyCurrent(owned.EndpointProof));
        }
    }
}
