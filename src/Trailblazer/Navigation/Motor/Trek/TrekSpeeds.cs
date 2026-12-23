//=======================================================================
// TrekSpeeds.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Immutable base speeds in world units per second. The default value is stationary at every pace.</summary>
public readonly record struct TrekSpeeds
{
    /// <summary>Gets the standard Move tuning of 0.1, 0.25 and 0.5 world units per second.</summary>
    public static TrekSpeeds Default { get; } = new(Fixed64.FromFraction(1, 10), Fixed64.Quarter, Fixed64.Half);

    // Preserve the original planar ratios, including the rounding of the spatial Slow preset.
    private static readonly TrekSpeeds Proportions = new(Default.Slow / Default.Fast, Default.Moderate / Default.Fast, Fixed64.One);

    /// <summary>Sets three nonnegative speeds in ascending order. Equal speeds are allowed.</summary>
    public TrekSpeeds(Fixed64 slow, Fixed64 moderate, Fixed64 fast)
    {
        ChronicleGuard.ThrowIfArgument(slow < Fixed64.Zero, nameof(slow));
        ChronicleGuard.ThrowIfArgument(moderate < slow, nameof(moderate));
        ChronicleGuard.ThrowIfArgument(fast < moderate, nameof(fast));
        Slow = slow;
        Moderate = moderate;
        Fast = fast;
    }

    /// <summary>Gets the Slow preset.</summary>
    public Fixed64 Slow { get; }

    /// <summary>Gets the Moderate preset.</summary>
    public Fixed64 Moderate { get; }

    /// <summary>Gets the Fast preset and ceiling for numeric requests.</summary>
    public Fixed64 Fast { get; }

    /// <summary>Uses the standard proportions of approximately 20%, 50% and 100% of the supplied maximum.</summary>
    public static TrekSpeeds FromMaximum(Fixed64 maximum)
    {
        ChronicleGuard.ThrowIfArgument(maximum < Fixed64.Zero, nameof(maximum));
        return new(maximum * Proportions.Slow, maximum * Proportions.Moderate, maximum);
    }

    /// <summary>Rescales these presets proportionally. An all-zero set can only scale to zero.</summary>
    public TrekSpeeds ScaleTo(Fixed64 maximum)
    {
        ChronicleGuard.ThrowIfArgument(maximum < Fixed64.Zero, nameof(maximum));
        if (maximum == Fixed64.Zero)
            return default;

        ChronicleGuard.ThrowIfArgument(Fast == Fixed64.Zero, nameof(maximum),
            "Specify all three speeds when scaling from a stationary set.");
        // Each ratio is at most one. The fused results fit even if the intermediate products would overflow.
        Fixed64.TryMultiplyDivide(Slow, maximum, Fast, out var slow);
        Fixed64.TryMultiplyDivide(Moderate, maximum, Fast, out var moderate);
        return new(slow, moderate, maximum);
    }

    /// <summary>Resolves a preset or caps an absolute request at Fast before input, effects and acceleration.</summary>
    public Fixed64 Resolve(TrekSpeed speed) => speed.Resolve(this);

    /// <summary>Uses one speed for all moving presets, as in a single-speed climb.</summary>
    public static TrekSpeeds Uniform(Fixed64 speed) => new(speed, speed, speed);

    internal static Fixed64 ApplyMultiplier(Fixed64 speed, Fixed64 multiplier)
    {
        if (multiplier == Fixed64.One)
            return speed;
        if (!Fixed64.TryMultiplyDivide(speed, multiplier, Fixed64.One, out var result))
            throw new OverflowException("The adjusted travel speed exceeds the fixed-point range.");
        return result;
    }

    internal static Fixed64 RecordMultiplier(IChronicler chronicler, Fixed64 multiplier)
    {
        RecordValues.Look(chronicler, ref multiplier, "SpeedMultiplier", -Fixed64.One);
        ChronicleGuard.ThrowIfTrue(multiplier < Fixed64.Zero, message: "Missing or invalid motor speed multiplier.");
        return multiplier;
    }

    internal TrekSpeeds Record(IChronicler chronicler)
    {
        // Older spatial records could contain all three keys when every default was overridden.
        const int currentSchema = 2;
        int schema = currentSchema;
        RecordValues.Look(chronicler, ref schema, "SpeedSchema", 0);
        ChronicleGuard.ThrowIfTrue(schema != currentSchema, message: "Unsupported speed configuration schema.");
        var slow = Slow;
        var moderate = Moderate;
        var fast = Fast;
        // Keep spatial Move's field names. A missing preset must be distinguishable from an explicit zero.
        RecordValues.Look(chronicler, ref slow, "MaxSlowSpeed", -Fixed64.One);
        RecordValues.Look(chronicler, ref moderate, "MaxModerateSpeed", -Fixed64.One);
        RecordValues.Look(chronicler, ref fast, "MaxFastSpeed", -Fixed64.One);
        if (chronicler.Mode != SerializationMode.Loading)
            return this;

        ChronicleGuard.ThrowIfTrue(slow < Fixed64.Zero | moderate < slow | fast < moderate,
            message: "Expected complete, nonnegative speeds in ascending order.");
        return new(slow, moderate, fast);
    }
}
