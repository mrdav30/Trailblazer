//=======================================================================
// NavTurning2D.Directions.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Turning;

/// <content>Translates host directions into native targets and tests accepted alignment.</content>
public sealed partial class NavTurning2D
{
    // Match the spatial request threshold. Turning a direction into radians and
    // back can lose low bits. Arrival still compares the actual accepted angle.
    private static readonly Fixed64 MinimumTurnRadians = FixedMath.DegToRad(NavTurning.MinimumTurnDegrees);

    /// <summary>Tests a top-down direction against the accepted angle with a nonnegative tolerance in radians.</summary>
    public static bool IsAligned(Fixed64 currentRotationRadians, Vector2d targetDirection,
        Fixed64? toleranceRadians = null) =>
        targetDirection != Vector2d.Zero && WithinTolerance(currentRotationRadians, targetDirection, toleranceRadians);

    /// <summary>True when a nonzero top-down target lies outside the supplied angular tolerance in radians.</summary>
    public static bool NeedsTurn(Fixed64 currentRotationRadians, Vector2d targetDirection,
        Fixed64? toleranceRadians = null) =>
        targetDirection != Vector2d.Zero && !WithinTolerance(currentRotationRadians, targetDirection, toleranceRadians);

    /// <summary>Whether two nonzero horizontal side-view directions point the same way.</summary>
    public static bool IsAligned(Vector2d currentFacing, Vector2d targetDirection) =>
        currentFacing != Vector2d.Zero && targetDirection != Vector2d.Zero
        && HorizontalSign(currentFacing) == HorizontalSign(targetDirection);

    /// <summary>Whether two nonzero horizontal side-view directions point in opposite directions.</summary>
    public static bool NeedsTurn(Vector2d currentFacing, Vector2d targetDirection) =>
        currentFacing != Vector2d.Zero && targetDirection != Vector2d.Zero
        && HorizontalSign(currentFacing) != HorizontalSign(targetDirection);

    private static bool WithinTolerance(Fixed64 rotation, Vector2d direction, Fixed64? tolerance)
    {
        ChronicleGuard.ThrowIfArgument(tolerance < Fixed64.Zero, nameof(tolerance));
        // Reduce the host angle before subtracting, including at Fixed64's limits.
        return Difference(rotation, Angle(direction)) <= (tolerance ?? MinimumTurnRadians);
    }

    private static Fixed64 Difference(Fixed64 current, Fixed64 target) =>
        FixedMath.Abs(NavigationPose2D.WrapRadians(target - NavigationPose2D.WrapRadians(current)));

    private static Fixed64 Angle(Vector2d direction) =>
        NavigationPose2D.WrapRadians(FixedMath.Atan2(direction.Y, direction.X));

    private static Fixed64 HorizontalSign(Vector2d direction)
    {
        ChronicleGuard.ThrowIfArgument(direction.Y != Fixed64.Zero || direction.X == Fixed64.Zero,
            nameof(direction), "Side-view facing must be horizontal and nonzero.");
        return direction.X < Fixed64.Zero ? -Fixed64.One : Fixed64.One;
    }

    private void Aim(Fixed64 rotation, Vector2d direction, Fixed64? rate, bool replace)
    {
        RequireMode(NavigationMode2D.TopDown);
        RequireNoProposal();
        ChronicleGuard.ThrowIfArgument(rate <= Fixed64.Zero, nameof(rate),
            "Supply a positive angular speed override or omit it to follow TurnRateRadians.");
        if (direction == Vector2d.Zero)
            return;
        Fixed64 target = Angle(direction);
        SetGoal(target, rate.GetValueOrDefault(), replace, Difference(rotation, target) <= MinimumTurnRadians);
    }

    private void AimHorizontal(Vector2d current, Vector2d direction, bool replace)
    {
        RequireMode(NavigationMode2D.SideView);
        RequireNoProposal();
        if (current == Vector2d.Zero || direction == Vector2d.Zero)
            return;
        Fixed64 target = HorizontalSign(direction);
        SetGoal(target, default, replace, HorizontalSign(current) == target);
    }

    private void SetGoal(Fixed64 target, Fixed64 rate, bool replace, bool aligned)
    {
        if (replace)
        {
            _requests.Start(target, rate);
            if (aligned)
                _requests.Stop();
        }
        else if (!aligned)
            _requests.Buffer(target, rate);
    }
}
