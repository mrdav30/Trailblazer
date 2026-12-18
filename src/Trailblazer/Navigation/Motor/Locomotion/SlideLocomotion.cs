//=======================================================================
// SlideLocomotion.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>Targets downhill travel on steep, upward-facing Solid support.</summary>
/// <remarks>
/// Ground acceleration limits the change from accepted velocity. Surface friction divides
/// downhill and lateral speed by one plus the nonnegative coefficient.
/// </remarks>
public class SlideLocomotion : LocomotionModule
{
    #region Constants

    /// <summary>
    /// The default speed at which the scout slides down steep surfaces.
    /// </summary>
    public static readonly Fixed64 DefaultSlidingSpeed = (Fixed64)30;

    /// <summary>
    /// The default amount of control the scout has while sliding sideways.
    /// </summary>
    /// <remarks>
    /// A value of 0.5 allows the scout to slide sideways at half the speed of downward sliding.
    /// </remarks>
    public static readonly Fixed64 DefaultSidewaysControl = (Fixed64)1;

    /// <summary>
    /// The default amount the scout can influence sliding speed.
    /// </summary>
    /// <remarks>
    /// A value of 0.5 allows the scout to increase sliding speed up to 150% or reduce it to 50%.
    /// </remarks>
    public static readonly Fixed64 DefaultSpeedControl = Fixed64.Half;

    #endregion

    #region Configuration State

    /// <summary>
    /// Neutral speed along the downhill tangent in units per second. Negative values act as zero.
    /// </summary>
    public Fixed64 SlidingSpeed = DefaultSlidingSpeed;

    /// <summary>
    /// Scales lateral input as a fraction of the neutral slide speed.
    /// </summary>
    public Fixed64 SidewaysControl = DefaultSidewaysControl;

    /// <summary>
    /// Fraction of neutral speed added downhill or removed uphill. The motor clamps it to [0, 1].
    /// </summary>
    public Fixed64 SpeedControl = DefaultSpeedControl;

    #endregion

    #region Transient State

    /// <summary>
    /// Indicates whether Slide is active after support sync or motion finalization.
    /// </summary>
    [Transient]
    public bool IsSliding { get; set; }

    #endregion

    /// <inheritdoc />
    public override void RecordData(IChronicler chronicler)
    {
        if (chronicler.Mode == SerializationMode.Loading)
            RequireSpatialLoad();

        RecordValues.Look(chronicler, ref _isEnabled, "IsEnabled", true);
        RecordValues.Look(chronicler, ref SlidingSpeed, "SlidingSpeed", DefaultSlidingSpeed);
        RecordValues.Look(chronicler, ref SidewaysControl, "SidewaysControl", DefaultSidewaysControl);
        RecordValues.Look(chronicler, ref SpeedControl, "SpeedControl", DefaultSpeedControl);

        bool isSliding = IsSliding;
        RecordValues.Look(chronicler, ref isSliding, "IsSliding", false);

        if (chronicler.Mode == SerializationMode.Loading)
        {
            IsSliding = isSliding;

            if (!_isEnabled)
                this.ClearTransientState();
        }
    }
}
