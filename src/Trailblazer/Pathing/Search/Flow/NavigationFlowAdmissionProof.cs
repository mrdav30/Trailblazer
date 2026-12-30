//=======================================================================
// NavigationFlowAdmissionProof.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>One ticket's exact endpoints and first-touch evidence, without a graph lease.</summary>
internal sealed class NavigationFlowAdmissionProof
{
    // Includes both endpoints, budget, object and array headers and up to
    // eight identities on x64. Larger admissions simply run again.
    internal const int MaxIdentities = 8;
    internal const long Reservation = 640;

    internal readonly NavigationResolvedEndpoint Start;
    internal readonly Evidence Reads;

    internal NavigationFlowAdmissionProof(NavigationResolvedPathQuery resolved, NavigationWorkBudget remaining,
        NavigationDependencyWorkspace dependencies, NavigationFlowAdmissionProof? candidate)
    {
        Start = resolved.Start;
        // The active cohort fixes destination, profile, policy and target
        // media. On the same graph and world its successful destination
        // resolution is identical. Compare charges and reads independently.
        Reads = candidate != null && candidate.Reads.Matches(resolved, remaining, dependencies)
            ? candidate.Reads : new Evidence(resolved, remaining, dependencies);
    }

    /// <summary>Immutable destination, allowance and first-touch identities shared on an exact match.</summary>
    internal sealed class Evidence
    {
        internal readonly long GraphVersion;
        internal readonly ulong WorldSequence;
        internal readonly NavigationResolvedEndpoint End;
        internal readonly NavigationWorkBudget Remaining;
        internal readonly bool RequiresWorldStamp;
        internal readonly GraphPageDependencyAddress[] Pages;
        internal readonly NavigationSurfaceComponentKey[] Components;

        internal Evidence(NavigationResolvedPathQuery resolved, NavigationWorkBudget remaining,
            NavigationDependencyWorkspace dependencies)
        {
            GraphVersion = resolved.Graph.GraphVersion;
            WorldSequence = resolved.WorldChangeSequence;
            End = resolved.End;
            Remaining = remaining;
            RequiresWorldStamp = resolved.RequiresWorldStamp;
            Pages = dependencies.Pages.AsSpan(0, dependencies.PageCount).ToArray();
            Components = dependencies.Components.AsSpan(0, dependencies.ComponentCount).ToArray();
        }

        internal bool Matches(NavigationResolvedPathQuery resolved, NavigationWorkBudget remaining,
            NavigationDependencyWorkspace dependencies)
        {
            if (!(GraphVersion, WorldSequence, End.Node, RequiresWorldStamp).Equals(
                (resolved.Graph.GraphVersion, resolved.WorldChangeSequence, resolved.End.Node, resolved.RequiresWorldStamp))
                || Remaining != remaining || Pages.Length != dependencies.PageCount
                || !Components.AsSpan().SequenceEqual(dependencies.Components.AsSpan(0, dependencies.ComponentCount)))
                return false;
            for (int i = 0; i < Pages.Length; i++)
                if (Pages[i].MapId != dependencies.Pages[i].MapId || Pages[i].PageIndex != dependencies.Pages[i].PageIndex)
                    return false;
            return true;
        }
    }
}
