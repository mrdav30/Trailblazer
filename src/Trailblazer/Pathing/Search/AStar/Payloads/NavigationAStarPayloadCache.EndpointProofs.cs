//=======================================================================
// NavigationAStarPayloadCache.EndpointProofs.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <content>Accounts for endpoint and connector proofs and validates shared route checkout.</content>
internal sealed partial class NavigationAStarPayloadCache
{
    internal bool TryReserveEndpointProof(long bytes)
    {
        NavigationPayloadShortfall shortfall = default;
        return TryReserveEndpointProof(bytes, ref shortfall);
    }

    internal bool TryReserveEndpointProof(long bytes, ref NavigationPayloadShortfall shortfall)
    {
        lock (_sync)
        {
            if (bytes > _maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes)
            {
                shortfall.RejectProof(bytes, _maximumActivePayloadBytes);
                return false;
            }
            _reservedPayloadBytes += bytes;
            return true;
        }
    }

    internal bool TryAttachEndpointProof(NavigationAStarPayloadLease lease,
        GraphDependencyStamp proof, ref long reservedBytes)
    {
        lock (_sync)
        {
            if (lease.GetOwnedEntry(this) == null)
                return false;
            ChronicleGuard.ThrowIfTrue(proof.RetainedBytes > reservedBytes,
                message: "Endpoint proof must be reserved before attachment.");
            _leasedBytes += proof.RetainedBytes - (lease.EndpointProof?.RetainedBytes ?? 0);
            lease.EndpointProof = proof;
            _reservedPayloadBytes -= reservedBytes;
            reservedBytes = 0;
            return true;
        }
    }

    internal void ReleaseEndpointProof(ref long bytes)
    {
        lock (_sync)
        {
            _reservedPayloadBytes -= bytes;
            bytes = 0;
        }
    }

    // Connector reservations share the existing active ceiling and reservation total.
    // Committed proof bytes are per guide, in addition to once-per-active-payload bytes.
    internal void CommitConnectorProof(ref long reservedBytes)
    {
        lock (_sync)
        {
            _reservedPayloadBytes -= reservedBytes;
            _leasedBytes += reservedBytes;
            reservedBytes = 0;
        }
    }

    internal void ReleaseConnectorProof(long bytes)
    {
        if (bytes == 0)
            return;
        lock (_sync)
            _leasedBytes -= bytes;
    }

    internal NavigationAStarQueryStatus TryCheckoutShared(
        NavigationWorldGraphStore store, NavigationWorldGraph expectedGraph,
        in NavigationAStarPayloadKey key, NavigationCohortSource source,
        GraphDependencyStamp? endpointProof, out NavigationAStarPayloadLease? lease,
        long reservedEndpointProofBytes = 0, bool preserveSourceProof = false, bool transferIfProofFull = false)
    {
        lease = null;
        lock (_sync)
        {
            NavigationAStarPayloadLease? pin = source.AStar;
            CacheEntry? entry = pin?.Generation == source.AStarGeneration
                ? pin!.GetOwnedEntry(this) : null;
            if (entry == null || !entry.Payload.Key.Matches(key))
                return NavigationAStarQueryStatus.Pending;
            if (preserveSourceProof) endpointProof = source.AStar!.EndpointProof;
            if (!expectedGraph.IsDependencyCurrent(entry.Payload.Dependencies)
                || !store.Current.IsDependencyCurrent(entry.Payload.Dependencies, expectedGraph)
                || !IsWorldCurrent(entry.Payload)
                || !NavigationEndpointProofWork.IsCurrent(store, source.AStar!.EndpointProof)
                || !NavigationEndpointProofWork.IsCurrent(store, endpointProof))
                return NavigationAStarQueryStatus.Stale;
            long proofBytes = endpointProof?.RetainedBytes ?? 0;
            long spare = _maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes + reservedEndpointProofBytes;
            bool transfer = source.Transfer || _activeLeaseCount + _reservedLeaseCount >= _maximumActiveLeases
                || NavigationPayloadShortfall.NeedsProofTransfer(preserveSourceProof, transferIfProofFull, proofBytes, spare);
            long replacedBytes = transfer ? source.AStar!.EndpointProof?.RetainedBytes ?? 0 : 0;
            if (proofBytes - replacedBytes > spare)
                return NavigationAStarQueryStatus.CapacityExceeded;
            if (transfer)
            {
                lease = source.AStar;
                source.AStar = null;
            }
            else
                lease = Checkout(entry);
            _leasedBytes -= lease!.EndpointProof?.RetainedBytes ?? 0;
            lease.EndpointProof = endpointProof;
            _leasedBytes += proofBytes;
        }
        return CompleteSharedCheckoutValidation(store, expectedGraph, endpointProof, ref lease);
    }

    internal NavigationAStarQueryStatus CompleteSharedCheckoutValidation(
        NavigationWorldGraphStore store, NavigationWorldGraph validatedGraph,
        GraphDependencyStamp? endpointProof, ref NavigationAStarPayloadLease? lease)
    {
        if (!store.Current.IsDependencyCurrent(lease!.Payload.Dependencies, validatedGraph)
            || !NavigationEndpointProofWork.IsCurrent(store, endpointProof)
            || !IsWorldCurrent(lease.Payload))
        {
            lease.Dispose();
            lease = null;
            return NavigationAStarQueryStatus.Stale;
        }
        return NavigationAStarQueryStatus.Success;
    }
}
