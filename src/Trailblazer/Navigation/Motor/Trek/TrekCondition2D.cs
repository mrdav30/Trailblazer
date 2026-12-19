//=======================================================================
// TrekCondition2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Runtime.CompilerServices;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Describes the host's support and water observations at one accepted planar pose.</summary>
/// <remarks>
/// A side-view actor can be in water with a floor in reach. Report both samples and let the motor
/// determine grounding. Top-down actors use <see cref="NavigationSupportStatus.NotApplicable"/>.
/// </remarks>
public readonly struct TrekCondition2D
{
    /// <summary>Pairs a support result with an optional water sample for the same movement mode.</summary>
    // Inlining lets top-down callers discard support validation and its large temporary.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TrekCondition2D(NavigationSupportStatus supportStatus,
        NavigationSupport2D? support = null, NavigationWaterContact2D? water = null)
    {
        ChronicleGuard.ThrowIfArgument(supportStatus > NavigationSupportStatus.Unavailable
            || (supportStatus == NavigationSupportStatus.Found) != support.HasValue, nameof(supportStatus));
        _support = support.GetValueOrDefault();
        if (support.HasValue)
            _support.Validate();
        if (water is { IsWet: true } contact)
            ChronicleGuard.ThrowIfArgument(contact.IsSideView == (supportStatus == NavigationSupportStatus.NotApplicable),
                nameof(water), "Liquid and support samples must describe the same planar mode.");

        SupportStatus = supportStatus;
        _water = water.GetValueOrDefault();
        _hasWater = water.HasValue;
    }

    /// <summary>Gets the result of checking for physical support, independently of grounding policy.</summary>
    public NavigationSupportStatus SupportStatus { get; }

    // Found already records support presence. Only water needs a separate bit for dry vs unsampled.
    // Keep the two flags adjacent so the complete sample fits in 128 bytes on x64.
    private readonly bool _hasWater;
    private readonly NavigationSupport2D _support;
    private readonly NavigationWaterContact2D _water;

    /// <summary>Gets the physical witness, present only for <see cref="NavigationSupportStatus.Found"/>.</summary>
    public NavigationSupport2D? Support => SupportStatus == NavigationSupportStatus.Found ? _support : null;

    /// <summary>Gets the water sample. Null means unavailable. <see cref="NavigationWaterContact2D.Dry"/> confirms an exit.</summary>
    public NavigationWaterContact2D? Water => _hasWater ? _water : null;

    /// <summary>Gets the physical medium indicated by the sample, independent of route and modules.</summary>
    /// <remarks>Wet contact takes precedence over a floor. A completed side-view miss indicates Gas.
    /// Unavailable support and dry top-down samples cannot identify a medium.</remarks>
    public TraversalMedium Medium => _water.IsWet ? TraversalMedium.Liquid : SupportStatus switch
    {
        NavigationSupportStatus.Found => TraversalMedium.Solid,
        NavigationSupportStatus.NoSupport => TraversalMedium.Gas,
        _ => TraversalMedium.Unknown
    };

    /// <summary>Gets the support inclination in degrees from upright, or zero without a support witness.</summary>
    public Fixed64 SlopeAngle => SupportStatus == NavigationSupportStatus.Found && _support.Normal.Y != Fixed64.One
        ? FixedMath.RadToDeg(FixedMath.Acos(_support.Normal.Y)) : Fixed64.Zero;

    internal bool HasWalkableSupport(Fixed64 minimumNormalDot) =>
        SupportStatus == NavigationSupportStatus.Found && _support.Normal.Y >= minimumNormalDot;
}
