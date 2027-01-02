//=======================================================================
// NavigationFlowSample.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <summary>Stores one medium-specific movement sample or semantic action.</summary>
public readonly struct NavigationFlowSample
{
    internal NavigationFlowSample(
        Vector3d heading,
        Vector3d target,
        TraversalMedium medium,
        NavigationTransitionInstruction transition,
        bool hasTransition,
        bool isTransitionApproach = false,
        bool isGoalApproach = false,
        bool isGoalReached = false,
        bool isRejoining = false)
    {
        Heading = heading;
        Target = target;
        Medium = medium;
        Transition = transition;
        HasTransition = hasTransition;
        // One sample selects at most one approach. Keep the lease slot the same size.
        _approach = isRejoining ? Approach.Rejoin : isTransitionApproach ? Approach.Transition
            : isGoalApproach ? Approach.Goal : Approach.Ordinary;
        IsGoalReached = isGoalReached;
    }

    /// <summary>Gets the deterministic ordinary movement heading.</summary>
    /// <remarks>Use <see cref="IsGoalReached"/> to distinguish arrival from a heading that rounds to zero.</remarks>
    public Vector3d Heading { get; }

    /// <summary>Gets the selected movement, rejoin or action-approach target.</summary>
    /// <remarks>
    /// An ordinary heading can aim at a portal along the way to this target.
    /// At a split hex crossing the target can be just one raw unit away.
    /// Stop at the target and sample again from the accepted foot.
    /// </remarks>
    public Vector3d Target { get; }

    /// <summary>Gets the exact traversal medium before this sample completes.</summary>
    public TraversalMedium Medium { get; }

    /// <summary>Gets the semantic action when <see cref="HasTransition"/> is true.</summary>
    public NavigationTransitionInstruction Transition { get; }

    /// <summary>Gets whether this sample requires explicit semantic-action completion.</summary>
    public bool HasTransition { get; }

    /// <summary>Gets whether the sampled foot satisfies the request's arrival condition at the proved terminal approach.</summary>
    public bool IsGoalReached { get; }

    private enum Approach : byte { Ordinary, Transition, Goal, Rejoin }

    private readonly Approach _approach;

    internal bool IsRejoining => _approach == Approach.Rejoin;
    internal bool IsTransitionApproach => _approach == Approach.Transition;
    internal bool IsGoalApproach => _approach == Approach.Goal;
}
