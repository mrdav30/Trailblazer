//=======================================================================
// NavigationFlowAdmissionProof.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>One ticket's exact endpoints and first-touch evidence, without a graph lease.</summary>
internal sealed partial class NavigationFlowAdmissionProof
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
}
