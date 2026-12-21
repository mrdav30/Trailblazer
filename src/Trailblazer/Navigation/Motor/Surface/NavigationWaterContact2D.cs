//=======================================================================
// NavigationWaterContact2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation;

/// <summary>Describes the host's liquid sample at an accepted planar pose.</summary>
public readonly struct NavigationWaterContact2D
{
    private readonly bool _submerged;

    // Contact at an accepted pose authorizes only the sampling frame and the next fixed step.
    internal static bool IsFresh(bool wet, long sampleFrame, long frame) => wet && frame - sampleFrame <= 1;

    private NavigationWaterContact2D(bool sideView, bool submerged, Fixed64 surfaceLevel)
    {
        IsWet = true;
        IsSideView = sideView;
        _submerged = submerged;
        SurfaceLevel = surfaceLevel;
    }

    /// <summary>A confirmed absence of liquid in either mode. Use null on the condition when no sample is available.</summary>
    public static NavigationWaterContact2D Dry => default;

    /// <summary>Reports top-down liquid contact with host-supplied underwater exposure.</summary>
    public static NavigationWaterContact2D TopDown(bool submerged = false) => new(false, submerged, default);

    /// <summary>Reports side-view liquid contact and the surface elevation in the same coordinates as the pose center.</summary>
    public static NavigationWaterContact2D SideView(Fixed64 surfaceLevel) => new(true, false, surfaceLevel);

    /// <summary>Gets whether the body touches liquid.</summary>
    public bool IsWet { get; }

    /// <summary>Gets whether the sample carries a side-view surface.</summary>
    public bool IsSideView { get; }

    /// <summary>Gets the surface elevation when <see cref="IsSideView"/> is true.</summary>
    public Fixed64 SurfaceLevel { get; }

    /// <summary>Uses the host's top-down exposure or a side-view center strictly below the surface.</summary>
    public bool IsSubmerged(Vector2d center) => IsSideView ? center.Y < SurfaceLevel : _submerged;

    /// <summary>Gets the side-view center's depth below the surface, clamped to the representable range. Other samples return zero.</summary>
    public Fixed64 DepthAt(Vector2d center) => IsSideView ? FixedMath.Max(Fixed64.Zero, SurfaceLevel - center.Y) : Fixed64.Zero;
}
