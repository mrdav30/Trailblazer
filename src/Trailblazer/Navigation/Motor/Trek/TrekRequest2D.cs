//=======================================================================
// TrekRequest2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Describes one frame of planar locomotion intent and host permissions.</summary>
public readonly struct TrekRequest2D
{
    /// <summary>Creates input. Null movement selects Navigator guidance or remains neutral for a direct motor.</summary>
    public TrekRequest2D(Vector2d? move, bool jumpRequested, Vector2d? facing = null, bool blockJump = false)
        : this(move, jumpRequested, facing, blockJump, TrekRate.Fast, false, false) { }

    private TrekRequest2D(Vector2d? move, bool jumpRequested, Vector2d? facing, bool blockJump,
        TrekRate rate, bool controlledDescentRequested, bool jumpHeld, Vector2d? flightDirection = null, bool? flightGranted = null,
        Vector2d? swimDirection = null, Fixed64? climbDirection = null)
    {
        Move = move;
        JumpRequested = jumpRequested;
        Facing = facing;
        BlockJump = blockJump;
        _rate = rate;
        JumpHeld = jumpHeld;
        ControlledDescentRequested = controlledDescentRequested;
        FlightDirection = flightDirection;
        FlightGranted = flightGranted;
        SwimDirection = swimDirection;
        ClimbDirection = climbDirection;
    }

    internal bool RequiresMotor => Move.HasValue | JumpRequested | JumpHeld | BlockJump | ControlledDescentRequested
        | FlightDirection.HasValue | SwimDirection.HasValue | ClimbDirection.HasValue | (Rate != TrekRate.Fast);

    /// <summary>Gets movement of magnitude at most one, or null for no explicit movement command.</summary>
    public Vector2d? Move { get; }

    /// <summary>Gets the host's jump input edge.</summary>
    public bool JumpRequested { get; }

    /// <summary>Gets whether the host continues holding a previously accepted jump.</summary>
    public bool JumpHeld { get; }

    /// <summary>Continues a tuned jump without requesting another launch. Release ends the hold until the next launch.</summary>
    public TrekRequest2D WithJumpHeld() =>
        new(Move, JumpRequested, Facing, BlockJump, Rate, ControlledDescentRequested, true, FlightDirection, FlightGranted,
            SwimDirection, ClimbDirection);

    /// <summary>Gets the optional nonzero facing override.</summary>
    /// <remarks>Navigator2D applies this override. Direct motor callers can pass it to a separate turn.</remarks>
    public Vector2d? Facing { get; }

    /// <summary>Gets whether the host denies a jump this frame.</summary>
    public bool BlockJump { get; }

    // Default input follows a guide at the profile's normal maximum. Stationary is an explicit request.
    private readonly TrekRate? _rate;

    /// <summary>Gets the requested travel rate. Defaults to Fast, including for a default request.</summary>
    public TrekRate Rate => _rate ?? TrekRate.Fast;

    /// <summary>Scales voluntary Move, flight and swim speed for this frame without overriding guidance.</summary>
    /// <remarks>Move uses the configured presets. With a single maximum, Slow uses about one fifth
    /// and Moderate uses half. Stationary requests zero speed.
    /// Gravity, buoyancy, carrier travel and authored action targets remain independent.</remarks>
    public TrekRequest2D WithRate(TrekRate rate)
    {
        ChronicleGuard.ThrowIfArgument(rate > TrekRate.Fast, nameof(rate));
        return new(Move, JumpRequested, Facing, BlockJump, rate, ControlledDescentRequested, JumpHeld,
            FlightDirection, FlightGranted, SwimDirection, ClimbDirection);
    }

    /// <summary>Gets whether the host requests controlled descent this frame.</summary>
    public bool ControlledDescentRequested { get; }

    /// <summary>Returns this frame's input with a request for controlled descent while falling in side-view.</summary>
    public TrekRequest2D WithControlledDescent() =>
        new(Move, JumpRequested, Facing, BlockJump, Rate, true, JumpHeld, FlightDirection, FlightGranted,
            SwimDirection, ClimbDirection);

    /// <summary>Gets the flight command. Zero requests hover, null releases flight.</summary>
    public Vector2d? FlightDirection { get; }

    /// <summary>Gets the host's physical grant for this frame. Null means eligibility is unavailable.</summary>
    public bool? FlightGranted { get; }

    /// <summary>Requests flight with a fresh physical grant. Denied or unavailable grants leave ordinary input in effect.</summary>
    /// <param name="direction">Top-down uses a unit disk. Side-view uses independent horizontal and vertical axes in [-1, 1].</param>
    /// <param name="canFly">True to admit flight this frame, false to deny it, null when the sample is unavailable.</param>
    public TrekRequest2D WithFlight(Vector2d direction, bool? canFly) =>
        new(Move, JumpRequested, Facing, BlockJump, Rate, ControlledDescentRequested, JumpHeld, direction, canFly,
            SwimDirection, ClimbDirection);

    /// <summary>Supplies this frame's flight permission without overriding the guide's direction.</summary>
    public TrekRequest2D WithFlightPermission(bool? canFly) =>
        new(Move, JumpRequested, Facing, BlockJump, Rate, ControlledDescentRequested, JumpHeld, null, canFly,
            SwimDirection, ClimbDirection);

    /// <summary>Gets the requested swim direction. Null leaves the body under passive water control in liquid.</summary>
    public Vector2d? SwimDirection { get; }

    /// <summary>Requests active swimming when a fresh liquid sample and the body's capabilities allow it.</summary>
    /// <param name="direction">Top-down uses a unit disk. Side-view uses independent horizontal and vertical axes in [-1, 1].</param>
    public TrekRequest2D WithSwim(Vector2d direction) =>
        new(Move, JumpRequested, Facing, BlockJump, Rate, ControlledDescentRequested, JumpHeld, FlightDirection, FlightGranted,
            direction, ClimbDirection);

    /// <summary>Gets signed side-view travel along the climb axis. Zero holds a grip. Null releases it.</summary>
    public Fixed64? ClimbDirection { get; }

    /// <summary>Requests a side-view grab, continued climb or mantle with fresh host evidence.</summary>
    /// <param name="direction">Input in [-1, 1]. Positive climbs toward the top, negative descends.</param>
    public TrekRequest2D WithClimb(Fixed64 direction)
    {
        ChronicleGuard.ThrowIfArgument(direction < -Fixed64.One || direction > Fixed64.One, nameof(direction));
        return new(Move, JumpRequested, Facing, BlockJump, Rate, ControlledDescentRequested, JumpHeld, FlightDirection,
            FlightGranted, SwimDirection, direction);
    }
}
