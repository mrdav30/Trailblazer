//=======================================================================
// NavigationMotorSettings2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>Defines native planar motor tuning separately from body geometry.</summary>
public readonly struct NavigationMotorSettings2D
{
    private readonly bool _sideView;

    /// <summary>Gets the intended movement plane. A default value is stationary top-down motion.</summary>
    public NavigationMode2D Mode => _sideView ? NavigationMode2D.SideView : NavigationMode2D.TopDown;
    /// <summary>Gets the side-view launch limit. Values above one permit extra jumps during ascent.</summary>
    public int MaxJumpCount { get; }
    /// <summary>Gets the configured Move speeds in world units per second.</summary>
    public TrekSpeeds Speeds { get; }
    /// <summary>Gets the Fast Move speed in world units per second.</summary>
    public Fixed64 MoveSpeed => Speeds.Fast;
    /// <summary>Gets upward jump speed in world units per second.</summary>
    public Fixed64 JumpSpeed { get; }

    private NavigationMotorSettings2D(bool sideView, TrekSpeeds speeds, Fixed64 jumpSpeed, int maxJumpCount)
    {
        ChronicleGuard.ThrowIfArgument(jumpSpeed < Fixed64.Zero, nameof(jumpSpeed));
        ChronicleGuard.ThrowIfArgument(maxJumpCount <= 0, nameof(maxJumpCount));
        _sideView = sideView;
        Speeds = speeds;
        JumpSpeed = jumpSpeed;
        MaxJumpCount = maxJumpCount;
    }

    /// <summary>Creates top-down movement with Slow and Moderate derived from the Fast speed.</summary>
    public static NavigationMotorSettings2D TopDown(Fixed64 moveSpeed) =>
        TopDownWithSpeeds(TrekSpeeds.FromMaximum(moveSpeed));

    /// <summary>Sets each top-down Move speed in world units per second.</summary>
    public static NavigationMotorSettings2D TopDownWithSpeeds(TrekSpeeds speeds) =>
        new(false, speeds, default, 1);

    /// <summary>Creates upright motion with optional speed-driven jumps. Gravity comes from the handler.</summary>
    public static NavigationMotorSettings2D SideView(Fixed64 moveSpeed, Fixed64 jumpSpeed = default, int maxJumpCount = 1) =>
        SideViewWithSpeeds(TrekSpeeds.FromMaximum(moveSpeed), jumpSpeed, maxJumpCount);

    /// <summary>Sets each horizontal Move speed independently of the upward jump speed.</summary>
    public static NavigationMotorSettings2D SideViewWithSpeeds(TrekSpeeds speeds, Fixed64 jumpSpeed = default, int maxJumpCount = 1) =>
        new(true, speeds, jumpSpeed, maxJumpCount);
}
