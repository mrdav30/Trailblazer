//=======================================================================
// NavigationMotorSettings2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>Defines native planar motor tuning separately from body geometry.</summary>
public readonly struct NavigationMotorSettings2D
{
    private readonly bool _sideView;

    private NavigationMotorSettings2D(bool sideView, Fixed64 moveSpeed, Fixed64 turnRateRadians, Fixed64 jumpSpeed, int maxJumpCount)
    {
        ChronicleGuard.ThrowIfArgument(moveSpeed < Fixed64.Zero, nameof(moveSpeed));
        ChronicleGuard.ThrowIfArgument(turnRateRadians < Fixed64.Zero, nameof(turnRateRadians));
        ChronicleGuard.ThrowIfArgument(jumpSpeed < Fixed64.Zero, nameof(jumpSpeed));
        ChronicleGuard.ThrowIfArgument(maxJumpCount <= 0, nameof(maxJumpCount));
        _sideView = sideView;
        MoveSpeed = moveSpeed;
        TurnRateRadians = turnRateRadians;
        JumpSpeed = jumpSpeed;
        MaxJumpCount = maxJumpCount;
    }

    /// <summary>Creates top-down movement with optional in-plane turning.</summary>
    public static NavigationMotorSettings2D TopDown(Fixed64 moveSpeed, Fixed64 turnRateRadians = default) =>
        new(false, moveSpeed, turnRateRadians, default, 1);

    /// <summary>Creates upright motion with optional speed-driven jumps. Gravity comes from the handler.</summary>
    public static NavigationMotorSettings2D SideView(Fixed64 moveSpeed, Fixed64 jumpSpeed = default, int maxJumpCount = 1) =>
        new(true, moveSpeed, default, jumpSpeed, maxJumpCount);

    /// <summary>Gets the intended movement plane. A default value is stationary top-down motion.</summary>
    public NavigationMode2D Mode => _sideView ? NavigationMode2D.SideView : NavigationMode2D.TopDown;

    /// <summary>Gets movement speed in world units per second.</summary>
    public Fixed64 MoveSpeed { get; }
    /// <summary>Gets angular speed in radians per second.</summary>
    public Fixed64 TurnRateRadians { get; }
    /// <summary>Gets upward jump speed in world units per second.</summary>
    public Fixed64 JumpSpeed { get; }
    /// <summary>Gets the side-view launch limit. Values above one permit extra jumps during ascent.</summary>
    public int MaxJumpCount { get; }
}
