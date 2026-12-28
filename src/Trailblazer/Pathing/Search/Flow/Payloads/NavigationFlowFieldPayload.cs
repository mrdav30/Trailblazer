//=======================================================================
// NavigationFlowFieldPayload.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Runtime.CompilerServices;
using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <summary>Stores one immutable stable-address flow-field prefix.</summary>
internal sealed class NavigationFlowFieldPayload
{
    private const long ObjectHeaderBytes = 16L;
    private const long ArrayHeaderBytes = 24L;
    private const long ReferenceSlotBytes = 8L;
    private const long Int32Bytes = 4L;
    private const long UInt64Bytes = 8L;
    private const long BooleanBytes = 1L;

    // Charge the stamp flag separately to preserve the logical byte budget.
    private static readonly long BaseRetainedBytes = Align8(
        ObjectHeaderBytes
        + Unsafe.SizeOf<NavigationFlowFieldPayloadKey>()
        + (4L * ReferenceSlotBytes)
        + UInt64Bytes
        + Unsafe.SizeOf<Fixed64>()
        + BooleanBytes);

    // Costs are nonnegative. Using the sign bit for the stamp flag avoids
    // another aligned word per field and preserves the full world sequence.
    private const long WorldStampFlag = long.MinValue;
    private readonly long _frontierAndStamp;

    internal NavigationFlowFieldPayload(
        NavigationFlowFieldPayloadKey key,
        NavigationFlowFieldNode[] nodes,
        int[] addressLookupOrdinals,
        NavigationTransitionInstruction[] transitionInstructions,
        GraphDependencyStamp dependencies,
        Fixed64 firstExcludedCost,
        ulong? worldChangeSequence, ulong compositionReadSequence = 0)
    {
        ChronicleGuard.ThrowIfNull(nodes, nameof(nodes));
        ChronicleGuard.ThrowIfNull(addressLookupOrdinals, nameof(addressLookupOrdinals));
        ChronicleGuard.ThrowIfNull(
            transitionInstructions,
            nameof(transitionInstructions));
        ChronicleGuard.ThrowIfNull(dependencies, nameof(dependencies));
        ChronicleGuard.ThrowIfArgument(
            nodes.Length == 0 || addressLookupOrdinals.Length != nodes.Length,
            paramName: null,
            message: "Flow payload arrays must be non-empty and aligned.");
        ChronicleGuard.ThrowIfArgument(
            firstExcludedCost != Fixed64.Zero && firstExcludedCost <= nodes[^1].IntegrationCost,
            nameof(firstExcludedCost),
            "A partial field must exclude a higher cost than its last settled group.");
        Key = key;
        Nodes = nodes;
        AddressLookupOrdinals = addressLookupOrdinals;
        TransitionInstructions = transitionInstructions;
        Dependencies = dependencies;
        _frontierAndStamp = firstExcludedCost.m_rawValue
            | (worldChangeSequence.HasValue ? WorldStampFlag : 0L);
        CompositionReadSequence = worldChangeSequence ?? compositionReadSequence;
    }

    internal NavigationFlowFieldPayloadKey Key { get; }
    internal NavigationFlowFieldNode[] Nodes { get; }
    internal int[] AddressLookupOrdinals { get; }
    internal NavigationTransitionInstruction[] TransitionInstructions { get; }
    internal GraphDependencyStamp Dependencies { get; }

    // Zero means exhaustion. A partial field stops strictly above the requested cost.
    internal Fixed64 FirstExcludedCost => Fixed64.FromRaw(_frontierAndStamp & ~WorldStampFlag);
    internal bool IsComplete => FirstExcludedCost == Fixed64.Zero;
    internal ulong CompositionReadSequence { get; }
    internal ulong? WorldChangeSequence => (_frontierAndStamp & WorldStampFlag) != 0 ? CompositionReadSequence : null;
    internal Fixed64 LastSettledCost => Nodes[Nodes.Length - 1].IntegrationCost;
    internal NavigationCellAddress LastSettledAddress => Nodes[Nodes.Length - 1].Address;

    internal long RetainedBytes => GetRetainedBytes(
        Nodes.Length,
        TransitionInstructions.Length,
        Dependencies);

    internal bool TryGetNode(
        NavigationCellAddress address,
        TraversalMedium medium,
        out NavigationFlowFieldNode node)
    {
        int low = 0;
        int high = AddressLookupOrdinals.Length - 1;
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            NavigationFlowFieldNode candidate = Nodes[AddressLookupOrdinals[middle]];
            int comparison = candidate.Address.CompareTo(address);
            if (comparison == 0)
                comparison = ((int)candidate.Medium).CompareTo((int)medium);
            if (comparison == 0)
            {
                node = candidate;
                return true;
            }
            if (comparison < 0)
                low = middle + 1;
            else
                high = middle - 1;
        }
        node = default;
        return false;
    }

    internal static long GetRetainedBytes(
        int nodeCount,
        int transitionInstructionCount,
        GraphDependencyStamp dependencies)
    {
        ChronicleGuard.ThrowIfNegative(nodeCount, nameof(nodeCount));
        ChronicleGuard.ThrowIfNegative(
            transitionInstructionCount,
            nameof(transitionInstructionCount));
        ChronicleGuard.ThrowIfNull(dependencies, nameof(dependencies));
        return checked(
            BaseRetainedBytes
            + GetArrayRetainedBytes(
                nodeCount,
                Unsafe.SizeOf<NavigationFlowFieldNode>())
            + GetArrayRetainedBytes(nodeCount, Int32Bytes)
            + GetArrayRetainedBytes(
                transitionInstructionCount,
                Unsafe.SizeOf<NavigationTransitionInstruction>())
            + dependencies.RetainedBytes);
    }

    internal static long GetMaximumRetainedBytes(
        int nodeCount,
        int transitionInstructionCount,
        int componentCount,
        int pageCount)
    {
        ChronicleGuard.ThrowIfNegative(nodeCount, nameof(nodeCount));
        ChronicleGuard.ThrowIfNegative(
            transitionInstructionCount,
            nameof(transitionInstructionCount));
        ChronicleGuard.ThrowIfNegative(componentCount, nameof(componentCount));
        ChronicleGuard.ThrowIfNegative(pageCount, nameof(pageCount));
        return checked(
            BaseRetainedBytes
            + GetArrayRetainedBytes(
                nodeCount,
                Unsafe.SizeOf<NavigationFlowFieldNode>())
            + GetArrayRetainedBytes(nodeCount, Int32Bytes)
            + GetArrayRetainedBytes(
                transitionInstructionCount,
                Unsafe.SizeOf<NavigationTransitionInstruction>())
            + GraphDependencyStamp.GetRetainedBytes(componentCount, pageCount));
    }

    private static long GetArrayRetainedBytes(int length, long elementBytes) =>
        length == 0
            ? 0L
            : Align8(checked(ArrayHeaderBytes + ((long)length * elementBytes)));

    private static long Align8(long value) => checked((value + 7L) & ~7L);
}
