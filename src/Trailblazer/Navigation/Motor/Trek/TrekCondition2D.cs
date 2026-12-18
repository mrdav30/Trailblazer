//=======================================================================
// TrekCondition2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Motor;

/// <summary>Describes the host's support and water observations at one accepted planar pose.</summary>
/// <remarks>
/// A side-view actor can be in water with a floor in reach. Report both samples and let the motor
/// determine grounding. Top-down actors use <see cref="NavigationSupportStatus.NotApplicable"/>.
/// </remarks>
public readonly struct TrekCondition2D
{
    /// <summary>Pairs a support result with an optional water sample for the same movement mode.</summary>
    public TrekCondition2D(NavigationSupportStatus supportStatus,
        NavigationSupport2D? support = null, NavigationWaterContact2D? water = null)
    {
        ChronicleGuard.ThrowIfArgument(supportStatus > NavigationSupportStatus.Unavailable
            || (supportStatus == NavigationSupportStatus.Found) != support.HasValue, nameof(supportStatus));
        support?.Validate();
        if (water is { IsWet: true } contact)
            ChronicleGuard.ThrowIfArgument(contact.IsSideView == (supportStatus == NavigationSupportStatus.NotApplicable),
                nameof(water), "Liquid and support samples must describe the same planar mode.");

        SupportStatus = supportStatus;
        Support = support;
        Water = water;
    }

    /// <summary>Gets the result of checking for physical support, independently of grounding policy.</summary>
    public NavigationSupportStatus SupportStatus { get; }

    /// <summary>Gets the physical witness, present only for <see cref="NavigationSupportStatus.Found"/>.</summary>
    public NavigationSupport2D? Support { get; }

    /// <summary>Gets the water sample. Null means unavailable. <see cref="NavigationWaterContact2D.Dry"/> confirms an exit.</summary>
    public NavigationWaterContact2D? Water { get; }
}
