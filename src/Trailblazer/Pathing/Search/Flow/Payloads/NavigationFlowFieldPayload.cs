//=======================================================================
// NavigationFlowFieldPayload.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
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

    // Only fields without actions may share an earlier cost prefix. Their
    // private tail can use the instruction slot without growing every field.
    private readonly Array _instructionsOrTail;

    internal NavigationFlowFieldPayload(
        NavigationFlowFieldPayloadKey key,
        NavigationFlowFieldNode[] nodes,
        int[] addressLookupOrdinals,
        NavigationTransitionInstruction[] transitionInstructions,
        GraphDependencyStamp dependencies,
        Fixed64 firstExcludedCost,
        ulong? worldChangeSequence, ulong compositionReadSequence = 0,
        NavigationFlowFieldNode[]? prefix = null)
    {
        ChronicleGuard.ThrowIfNull(nodes, nameof(nodes));
        ChronicleGuard.ThrowIfNull(addressLookupOrdinals, nameof(addressLookupOrdinals));
        ChronicleGuard.ThrowIfNull(
            transitionInstructions,
            nameof(transitionInstructions));
        ChronicleGuard.ThrowIfNull(dependencies, nameof(dependencies));
        ChronicleGuard.ThrowIfArgument(
            nodes.Length == 0 || addressLookupOrdinals.Length - nodes.Length != (prefix?.Length ?? 0),
            paramName: null,
            message: "Flow payload arrays must be non-empty and aligned.");
        ChronicleGuard.ThrowIfArgument(
            prefix != null && transitionInstructions.Length != 0,
            nameof(prefix),
            "Shared Flow rows cannot contain transition instructions.");
        ChronicleGuard.ThrowIfArgument(
            firstExcludedCost != Fixed64.Zero && firstExcludedCost <= nodes[^1].IntegrationCost,
            nameof(firstExcludedCost),
            "A partial field must exclude a higher cost than its last settled group.");
        Key = key;
        Nodes = prefix ?? nodes;
        AddressLookupOrdinals = addressLookupOrdinals;
        _instructionsOrTail = prefix == null ? transitionInstructions : nodes;
        Dependencies = dependencies;
        _frontierAndStamp = firstExcludedCost.m_rawValue
            | (worldChangeSequence.HasValue ? WorldStampFlag : 0L);
        CompositionReadSequence = worldChangeSequence ?? compositionReadSequence;
    }

    internal readonly NavigationFlowFieldPayloadKey Key;
    /// <summary>First immutable block. Read logical ordinals through <see cref="GetNode"/>.</summary>
    internal NavigationFlowFieldNode[] Nodes { get; }
    internal int NodeCount => AddressLookupOrdinals.Length;
    internal ReadOnlySpan<NavigationFlowFieldNode> PrivateTail =>
        _instructionsOrTail as NavigationFlowFieldNode[];
    internal ref readonly NavigationFlowFieldNode GetNode(int ordinal)
    {
        if (ordinal < Nodes.Length)
            return ref Nodes[ordinal];
        return ref ((NavigationFlowFieldNode[])_instructionsOrTail)[ordinal - Nodes.Length];
    }

    internal int[] AddressLookupOrdinals { get; }
    internal NavigationTransitionInstruction[] TransitionInstructions =>
        _instructionsOrTail as NavigationTransitionInstruction[] ?? Array.Empty<NavigationTransitionInstruction>();
    internal GraphDependencyStamp Dependencies { get; }

    // Zero means exhaustion. A partial field stops strictly above the requested cost.
    internal Fixed64 FirstExcludedCost => Fixed64.FromRaw(_frontierAndStamp & ~WorldStampFlag);
    internal bool IsComplete => FirstExcludedCost == Fixed64.Zero;
    internal ulong CompositionReadSequence { get; }
    internal ulong? WorldChangeSequence => (_frontierAndStamp & WorldStampFlag) != 0 ? CompositionReadSequence : null;
    internal Fixed64 LastSettledCost => GetNode(NodeCount - 1).IntegrationCost;
    internal NavigationCellAddress LastSettledAddress => GetNode(NodeCount - 1).Address;

    // Charge the whole field to each owner, including both array headers.
    internal long RetainedBytes => GetRetainedBytes(NodeCount, TransitionInstructions.Length, Dependencies)
        + (NodeCount == Nodes.Length ? 0 : ArrayHeaderBytes);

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
            ref readonly var candidate = ref GetNode(AddressLookupOrdinals[middle]);
            int comparison = candidate.CompareAddress(address, medium);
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
