//=======================================================================
// NavigationFlowAdmissionProof.Evidence.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <content>Captures the immutable reads that tickets in one cohort can share.</content>
internal sealed partial class NavigationFlowAdmissionProof
{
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
