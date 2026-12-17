//=======================================================================
// NavigationMotionResult2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation;

/// <summary>Returns accepted physical motion and fresh support and liquid samples through the host barrier.</summary>
public readonly struct NavigationMotionResult2D
{
    /// <summary>Creates an accepted result. Only Found carries a support snapshot.</summary>
    public NavigationMotionResult2D(NavigationPose2D accepted, NavigationSupportStatus supportStatus,
        NavigationSupport2D? support = null, NavigationWaterContact2D? water = null)
    {
        Accepted = accepted;
        SupportStatus = supportStatus;
        Support = support;
        Water = water;
        Validate();
    }

    /// <summary>Gets the host-accepted pose.</summary>
    public NavigationPose2D Accepted { get; }

    /// <summary>Gets the freshness and applicability of the support sample.</summary>
    public NavigationSupportStatus SupportStatus { get; }

    /// <summary>Gets the physical support witness, only for Found.</summary>
    public NavigationSupport2D? Support { get; }

    /// <summary>Gets liquid contact at the accepted pose. Null means unavailable, while Dry confirms an exit.</summary>
    public NavigationWaterContact2D? Water { get; }

    internal void Validate()
    {
        ChronicleGuard.ThrowIfArgument(SupportStatus > NavigationSupportStatus.Unavailable
            || (SupportStatus == NavigationSupportStatus.Found) != Support.HasValue, nameof(SupportStatus));
        Support?.Validate();
        if (Water is { IsWet: true } contact)
            ChronicleGuard.ThrowIfArgument(contact.IsSideView == (SupportStatus == NavigationSupportStatus.NotApplicable),
                nameof(Water), "Liquid and support samples must describe the same planar mode.");
    }
}
