//=======================================================================
// NavigationFlowFieldPayloadCache.Coverage.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <content>Compares flow prefixes, transition instructions and dependencies before reusing a cached payload.</content>
internal sealed partial class NavigationFlowFieldPayloadCache
{
    private static NavigationFlowFieldStatus ClassifyCoverage(
        NavigationFlowFieldPayload payload,
        NavigationCellAddress requiredOrigin)
    {
        if (!payload.TryGetNode(
                requiredOrigin,
                payload.Key.StartMedium,
                out NavigationFlowFieldNode origin))
        {
            return payload.IsComplete
                ? NavigationFlowFieldStatus.NoPath
                : NavigationFlowFieldStatus.Pending;
        }
        if (!FixedMathSharp.Fixed64.TryAdd(
                origin.IntegrationCost,
                payload.Key.FlowField.ExtraIntegrationCost,
                out FixedMathSharp.Fixed64 requiredCost))
        {
            return NavigationFlowFieldStatus.CostOverflow;
        }
        // The requested margin is inclusive. Equality needs the next whole cost group.
        return payload.IsComplete || requiredCost < payload.FirstExcludedCost
            ? NavigationFlowFieldStatus.Success
            : NavigationFlowFieldStatus.Pending;
    }

    // Nodes contain values and instruction ordinals. The actual instructions,
    // frontier, goal and lease state stay with each independently built field.
    internal static void ShareStorage(NavigationFlowFieldPayload? previous,
        ref NavigationFlowFieldNode[] nodes, ref int[] lookup)
    {
        if (previous == null || !lookup.AsSpan().SequenceEqual(previous.AddressLookupOrdinals))
            return;
        for (int i = 0; i < nodes.Length; i++)
            if (!SameNode(nodes[i], previous.Nodes[i]))
                return;
        nodes = previous.Nodes;
        lookup = previous.AddressLookupOrdinals;
    }

    internal static bool SameNode(in NavigationFlowFieldNode left, in NavigationFlowFieldNode right) =>
        left.Address == right.Address
        && left.Medium == right.Medium
        && left.IntegrationCost == right.IntegrationCost
        && left.SelectedEdge.Equals(right.SelectedEdge)
        && left.SelectedTargetIsGoal == right.SelectedTargetIsGoal
        && left.TransitionInstructionOrdinal
            == right.TransitionInstructionOrdinal;

    private static PrefixRelation ComparePrefixes(
        NavigationFlowFieldPayload existing,
        NavigationFlowFieldPayload candidate)
    {
        int common = Math.Min(existing.Nodes.Length, candidate.Nodes.Length);
        for (int i = 0; i < common; i++)
        {
            NavigationFlowFieldNode left = existing.Nodes[i];
            NavigationFlowFieldNode right = candidate.Nodes[i];
            bool nodesEqual = SameNode(left, right)
                && NodeTransitionInstructionsAreEqual(
                    existing,
                    left,
                    candidate,
                    right);
            ChronicleGuard.ThrowIfTrue(
                !nodesEqual,
                message: "Same-key flow payloads do not share one canonical node prefix.");
        }

        if (existing.Nodes.Length == candidate.Nodes.Length)
        {
            bool completionEqual = existing.FirstExcludedCost == candidate.FirstExcludedCost
                && existing.WorldChangeSequence == candidate.WorldChangeSequence
                && existing.TransitionInstructions.Length
                    == candidate.TransitionInstructions.Length
                && DependenciesAreEqual(existing.Dependencies, candidate.Dependencies);
            ChronicleGuard.ThrowIfTrue(
                !completionEqual,
                message: "Equal flow prefixes do not share exact completion dependencies.");
            return PrefixRelation.Equal;
        }

        NavigationFlowFieldPayload shorter = existing.Nodes.Length < candidate.Nodes.Length
            ? existing
            : candidate;
        NavigationFlowFieldPayload longer = ReferenceEquals(shorter, existing)
            ? candidate
            : existing;
        ChronicleGuard.ThrowIfTrue(
            shorter.IsComplete
            || !WorldDependencyIsSubset(shorter, longer)
            || longer.Nodes[shorter.Nodes.Length].IntegrationCost != shorter.FirstExcludedCost
            || !DependenciesAreSubset(shorter.Dependencies, longer.Dependencies),
            message: "A complete or dependency-incompatible flow payload cannot be a strict prefix.");
        return ReferenceEquals(longer, candidate)
            ? PrefixRelation.CandidateLonger
            : PrefixRelation.ExistingLonger;
    }

    // Both operands are current against the same graph before prefix comparison,
    // so two active transition-rule dependencies necessarily share its one version.
    private static bool DependenciesAreEqual(
        GraphDependencyStamp left,
        GraphDependencyStamp right) =>
        left.Components.Length == right.Components.Length
        && left.Pages.Length == right.Pages.Length
        && left.HasTransitionRuleDependency == right.HasTransitionRuleDependency
        && DependenciesAreSubset(left, right);

    internal static bool DependenciesAreSubset(
        GraphDependencyStamp shorter,
        GraphDependencyStamp longer) =>
        // Prefix comparison only runs for payloads with the same key, and that
        // key already includes the exact area-policy revision.
        (!shorter.HasTransitionRuleDependency
            || longer.HasTransitionRuleDependency)
        && ComponentDependenciesAreSubset(shorter.Components, longer.Components)
        && PageDependenciesAreSubset(shorter.Pages, longer.Pages);

    private static bool WorldDependencyIsSubset(
        NavigationFlowFieldPayload shorter,
        NavigationFlowFieldPayload longer) =>
        !shorter.WorldChangeSequence.HasValue
        || longer.WorldChangeSequence == shorter.WorldChangeSequence;

    private static bool NodeTransitionInstructionsAreEqual(
        NavigationFlowFieldPayload leftPayload,
        NavigationFlowFieldNode left,
        NavigationFlowFieldPayload rightPayload,
        NavigationFlowFieldNode right)
    {
        int ordinal = left.TransitionInstructionOrdinal;
        if (ordinal < 0)
            return true;
        return TransitionInstructionsAreEqual(
            leftPayload.TransitionInstructions[ordinal],
            rightPayload.TransitionInstructions[ordinal]);
    }

    private static bool TransitionInstructionsAreEqual(
        in NavigationTransitionInstruction left,
        in NavigationTransitionInstruction right) =>
        left.IdentityKind == right.IdentityKind
        && string.Equals(left.OwnerMapId, right.OwnerMapId, StringComparison.Ordinal)
        && string.Equals(left.Id, right.Id, StringComparison.Ordinal)
        && left.Type == right.Type
        && left.SourceAddress == right.SourceAddress
        && left.DestinationAddress == right.DestinationAddress
        && left.SourceMedium == right.SourceMedium
        && left.DestinationMedium == right.DestinationMedium
        && left.SourcePosition == right.SourcePosition
        && left.DestinationPosition == right.DestinationPosition
        && left.LocomotionHints == right.LocomotionHints;

    private static bool ComponentDependenciesAreSubset(
        GraphComponentDependency[] shorter,
        GraphComponentDependency[] longer)
    {
        int longerIndex = 0;
        for (int i = 0; i < shorter.Length; i++)
        {
            GraphComponentDependency expected = shorter[i];
            while (longerIndex < longer.Length
                && longer[longerIndex].Key.CompareTo(expected.Key) < 0)
            {
                longerIndex++;
            }
            if (longerIndex >= longer.Length
                || !longer[longerIndex].Equals(expected))
            {
                return false;
            }
            longerIndex++;
        }
        return true;
    }

    private static bool PageDependenciesAreSubset(
        GraphPageDependency[] shorter,
        GraphPageDependency[] longer)
    {
        int longerIndex = 0;
        for (int i = 0; i < shorter.Length; i++)
        {
            GraphPageDependency expected = shorter[i];
            while (longerIndex < longer.Length
                && ComparePageAddress(longer[longerIndex], expected) < 0)
            {
                longerIndex++;
            }
            if (longerIndex >= longer.Length
                || !longer[longerIndex].Equals(expected))
            {
                return false;
            }
            longerIndex++;
        }
        return true;
    }

    private static int ComparePageAddress(
        GraphPageDependency left,
        GraphPageDependency right)
    {
        int mapComparison = string.CompareOrdinal(left.MapId, right.MapId);
        return mapComparison != 0
            ? mapComparison
            : left.PageIndex.CompareTo(right.PageIndex);
    }
}
