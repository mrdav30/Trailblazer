//=======================================================================
// NavigationSchedulingSettings.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Finite retention and counted work slices for context-owned guide acquisition.</summary>
/// <remarks>These limits do not promise an elapsed-time deadline. Query total budgets remain independent.</remarks>
public sealed class NavigationSchedulingSettings
{
    /// <summary>Gets the default bounded scheduler settings.</summary>
    /// <remarks>Retain up to 65 requests within 128 KiB of descriptors and check
    /// up to 32 endpoint candidates per frame across all scheduled orders. The queue
    /// fits 64 orders and one overlapping replacement. No slot is reserved.</remarks>
    public static NavigationSchedulingSettings Default { get; } = new();

    /// <summary>Creates positive retention ceilings and per-frame continuation limits.</summary>
    public NavigationSchedulingSettings(
        int maxRetainedRequests = 65,
        long maxRetainedDescriptorBytes = 131_072,
        int lookupStepLimit = 8192,
        int endpointCandidateStepLimit = 32,
        int nodeStepLimit = 256,
        int edgeStepLimit = 256,
        int connectionStepLimit = 64,
        int operationStepLimit = 96)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(maxRetainedRequests <= 0, maxRetainedRequests, nameof(maxRetainedRequests));
        ChronicleGuard.ThrowIfArgumentOutOfRange(maxRetainedDescriptorBytes <= 0, null, nameof(maxRetainedDescriptorBytes));
        ChronicleGuard.ThrowIfArgumentOutOfRange(lookupStepLimit <= 0, lookupStepLimit, nameof(lookupStepLimit));
        ChronicleGuard.ThrowIfArgumentOutOfRange(endpointCandidateStepLimit <= 0, endpointCandidateStepLimit, nameof(endpointCandidateStepLimit));
        ChronicleGuard.ThrowIfArgumentOutOfRange(nodeStepLimit <= 0, nodeStepLimit, nameof(nodeStepLimit));
        ChronicleGuard.ThrowIfArgumentOutOfRange(edgeStepLimit <= 0, edgeStepLimit, nameof(edgeStepLimit));
        ChronicleGuard.ThrowIfArgumentOutOfRange(connectionStepLimit <= 0, connectionStepLimit, nameof(connectionStepLimit));
        ChronicleGuard.ThrowIfArgumentOutOfRange(operationStepLimit <= 0, operationStepLimit, nameof(operationStepLimit));
        MaxRetainedRequests = maxRetainedRequests;
        MaxRetainedDescriptorBytes = maxRetainedDescriptorBytes;
        LookupStepLimit = lookupStepLimit;
        EndpointCandidateStepLimit = endpointCandidateStepLimit;
        NodeStepLimit = nodeStepLimit;
        EdgeStepLimit = edgeStepLimit;
        ConnectionStepLimit = connectionStepLimit;
        OperationStepLimit = operationStepLimit;
    }

    /// <summary>Gets the maximum queued, active, capacity-blocked and completed-but-unclaimed requests combined.</summary>
    public int MaxRetainedRequests { get; }
    /// <summary>Gets the logical query descriptor-byte ceiling across all retained requests.</summary>
    /// <remarks>The scheduler also uses this value as an independent ceiling for optional
    /// spatial endpoint proofs. Filling that space does not reject new requests.</remarks>
    public long MaxRetainedDescriptorBytes { get; }
    /// <summary>Gets the shared lookup allowance per context frame; one atomic evaluation may overrun it.</summary>
    public int LookupStepLimit { get; }
    /// <summary>Gets the shared endpoint-candidate allowance per context frame.</summary>
    public int EndpointCandidateStepLimit { get; }
    /// <summary>Gets the shared node allowance, including clearing, reconstruction and payload copying, per context frame.</summary>
    public int NodeStepLimit { get; }
    /// <summary>Gets the shared evaluated-edge allowance per context frame.</summary>
    public int EdgeStepLimit { get; }
    /// <summary>Gets the shared connection-leg allowance per context frame.</summary>
    public int ConnectionStepLimit { get; }
    /// <summary>Gets the shared frame ceiling on queue operations, admission offers, capacity probes, direct checks and validation turns.</summary>
    /// <remarks>A validation turn includes constant-time owner selection and one atomic validation; unused turns expire without refill.</remarks>
    public int OperationStepLimit { get; }
}
