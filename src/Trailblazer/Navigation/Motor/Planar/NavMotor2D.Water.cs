//=======================================================================
// NavMotor2D.Water.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <content>Stages swim, passive liquid response and breach against the last accepted water contact.</content>
public sealed partial class NavMotor2D
{
    private long _waterFrame;
    private bool _preparedWater;
    private bool _swimRequested;

    internal bool PreparedPassiveWater => _preparedWater && !_swimRequested && !_preparedJump;

    internal bool HasFreshWater =>
        NavigationWaterContact2D.IsFresh(CurrentState.WaterContact is { IsWet: true }, _waterFrame, _context.FrameCount);

    internal bool TryPrepareManualMotion(in TrekRequest2D input, out Vector2d target, bool deferPassiveWater = false)
    {
        // Contact is evidence for the next step only. A saved velocity alone never admits swimming.
        if (Handler.Water is { IsEnabled: true } water)
        {
            _swimRequested = input.SwimDirection.HasValue && water.CanSwim
                && (_capabilities & TraversalCapability.Swim) != 0;
            if (HasFreshWater)
            {
                if (deferPassiveWater && !_swimRequested && !CanBreach(input, water, CurrentState.WaterContact!.Value))
                {
                    target = default;
                    return false;
                }
                _preparedWater = true;
                var direction = _swimRequested ? input.SwimDirection.GetValueOrDefault() : default;
                target = PrepareWater(input, input.Speed, direction, water, CurrentState.WaterContact!.Value);
                return true;
            }
        }
        return input.ClimbDirection.HasValue && TryPrepareClimb(input, out target)
            || TryPrepareFlight(input, out target);
    }

    private bool CanBreach(in TrekRequest2D input, WaterLocomotion2D water, NavigationWaterContact2D contact) =>
        AllowsLaunch(input) && water.CanBreachWater && !contact.IsSubmerged(Pose.Center);

    private Vector2d PrepareWater(in TrekRequest2D input, TrekSpeed speedOrder, Vector2d direction,
        WaterLocomotion2D water, NavigationWaterContact2D contact)
    {
        var delta = _context.DeltaTime;
        TravelHeading = direction;
        var current = CurrentWaterVelocity(water);
        // Passive immersion and a held swimmer can coast without requesting thrust.
        var limit = direction == Vector2d.Zero ? Fixed64.Zero
            : TrekSpeeds.ApplyMultiplier(water.Speeds.Resolve(speedOrder), SpeedMultiplier);
        var desired = LimitVolumeInput(direction) * limit * WaterControl.RetainedSpeed(water.WaterDragFactor);
        if (Mode == NavigationMode2D.TopDown)
            return SteerTopDown(current, desired, limit, water.MaxSwimAcceleration, delta);

        var settings = Handler.Profile.Settings;
        var velocity = Accelerate(current, desired, water.MaxSwimAcceleration, delta);
        var buoyancy = WaterControl.BuoyancyStep(Multiply(Handler.Forces.Gravity, delta), water.BuoyancyFactor);
        _preparedMove = Add(velocity, new Vector2d(default, buoyancy));

        if (CanBreach(input, water, contact))
        {
            // Swim already owns X. Only the upward impulse can become a held jump.
            _preparedVertical = _preparedMove.Y;
            var speed = Multiply(settings.JumpSpeed, water.BreachJumpMultiplier);
            _preparedMove.Y = PrepareLaunch(new Vector2d(default, _preparedMove.Y), default, speed, delta).Y;
        }
        return SteerSideView(delta);
    }

    private Vector2d CurrentWaterVelocity(WaterLocomotion2D water)
    {
        if (water.IsInLiquid)
            return water.FrameVelocity;
        // Body displacement may include an unconfirmed breach or a floor correction.
        // Refresh and late module installation must resume the same reconciled vertical speed.
        return Mode == NavigationMode2D.SideView ? new Vector2d(Velocity.X, Handler.VerticalVelocity) : Velocity;
    }

    private void ReconcileBreach(in NavigationMotionResult2D result, ref Vector2d retained)
    {
        _preparedJump = result.Condition.Water is { IsWet: false }
            && JumpAllowance.AcceptsAscent(result.Accepted.Center.Y - Pose.Center.Y, _launch.BaseTravel);
        // An accepted pose can still touch the pool. Keep the swim component only,
        // or repeated unconfirmed breaches would accumulate free launch speed.
        if (!_preparedJump)
            retained.Y = WaterControl.RejectedBreach(retained.Y, _preparedVertical);
    }

    private void SampleWater(in NavigationMotionResult2D result, Vector2d velocity, bool advance)
    {
        if (Handler.Water is not { IsEnabled: true } water)
            return;

        var timer = water.UnderwaterTimer;
        if (result.Condition.Water is not { IsWet: true } contact)
        {
            // Missing evidence cannot grant a breath refill or keep an actor swimming.
            water.State = new WaterState2D { Timer = result.Condition.Water.HasValue ? default : timer };
            return;
        }

        // A host correction may fit on each axis but exceed the replayable vector range.
        if (!advance)
            velocity = CurrentWaterVelocity(water);
        if (!FitsVelocity(velocity))
            throw new OverflowException("The accepted water velocity is outside the representable plane.");

        bool diving = contact.IsSubmerged(result.Accepted.Center);
        water.State = new WaterState2D
        {
            InLiquid = true,
            Swimming = advance ? _swimRequested : water.IsSwimming,
            Diving = diving,
            Velocity = velocity,
            Timer = advance ? WaterControl.AdvanceTimer(timer, diving, _context, water.BreathRegenerateIncrement) : timer
        };
    }
}
