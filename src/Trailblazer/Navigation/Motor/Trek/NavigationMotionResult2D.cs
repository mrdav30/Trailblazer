//=======================================================================
// NavigationMotionResult2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>Pairs the host-accepted pose with the physical evidence sampled there.</summary>
public readonly struct NavigationMotionResult2D
{
    /// <summary>Creates an accepted result from the host's support and water samples.</summary>
    public NavigationMotionResult2D(NavigationPose2D accepted, NavigationSupportStatus supportStatus,
        NavigationSupport2D? support = null, NavigationWaterContact2D? water = null)
    {
        Accepted = accepted;
        Condition = new TrekCondition2D(supportStatus, support, water);
    }

    /// <summary>Creates an accepted result from a condition already sampled at this pose.</summary>
    public NavigationMotionResult2D(NavigationPose2D accepted, in TrekCondition2D condition)
    {
        Accepted = accepted;
        Condition = condition;
    }

    /// <summary>Gets the host-accepted pose.</summary>
    public NavigationPose2D Accepted { get; }

    /// <summary>Support and water evidence at <see cref="Accepted"/>, available by readonly reference.</summary>
    public readonly TrekCondition2D Condition;

    internal void ValidateRefresh(NavigationMode2D mode, NavigationPose2D pose)
    {
        Validate(mode);
        ChronicleGuard.ThrowIfArgument(Accepted.Center != pose.Center || Accepted.RotationRadians != pose.RotationRadians,
            "result", "Support refresh must sample the actor's accepted pose.");
    }

    internal void Validate(NavigationMode2D mode)
    {
        ChronicleGuard.ThrowIfArgument(mode == NavigationMode2D.TopDown
            ? Condition.SupportStatus != NavigationSupportStatus.NotApplicable
            : Condition.SupportStatus == NavigationSupportStatus.NotApplicable || Accepted.RotationRadians != Fixed64.Zero,
            "result");
    }
}
