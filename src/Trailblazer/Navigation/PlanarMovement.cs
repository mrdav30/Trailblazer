//=======================================================================
// PlanarMovement.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;

namespace Trailblazer.Navigation;

/// <summary>Combines independent steering and movement for an ordinary planar Solid route.</summary>
public static class PlanarMovement
{
    /// <summary>Prepares both peers once and returns their shared absolute motion request.</summary>
    /// <remarks>
    /// Use standalone peers with the same world, body policy and accepted pose. The motor supplies
    /// the current support evidence, including a refresh made since the last commit. Supply an
    /// optional carrier displacement in world units. The optional rate selector receives the
    /// remaining leg vector and requested rate once on a nonzero leg. Read the accepted state
    /// without mutating either peer. A Stationary rate preserves the aiming heading.
    /// Resolve turning separately, then give both peers the same accepted result or abort both.
    /// This operation does not register occupancy, execute transitions or steer through fluid or air.
    /// </remarks>
    public static NavigationMotionRequest2D Simulate(NavMotor2D motor, NavSteering2D steering,
        TrekRate rate = TrekRate.Fast, Vector2d carrierDisplacement = default,
        Func<Vector2d, TrekRate, TrekRate>? selectGuidedRate = null)
    {
        ChronicleGuard.ThrowIfNull(motor, nameof(motor));
        ChronicleGuard.ThrowIfNull(steering, nameof(steering));
        var input = default(TrekRequest2D).WithRate(rate);
        motor.ValidateBody(steering.NavigationProfile, steering.Pose);
        // Validate both frame slots before spending either one.
        var epoch = motor.CaptureStandaloneFrame(input, carrierDisplacement);
        steering.BeginGroundStep(motor.Context);
        // A host rate selector must not commit, abort or replace either peer while sampling.
        motor.NavigatorBusy = steering.SamplingGround = true;
        try
        {
            motor.BeginStandaloneFrame(epoch);
            steering.SetSupport(motor.IsGrounded, motor.CurrentState.Support);
            var target = PrepareGroundTarget(motor, steering, input, carrierDisplacement, selectGuidedRate);
            var request = motor.SubmitStandaloneTarget(target);
            steering.SetGroundTarget(request.Target.Center);
            return request;
        }
        finally
        {
            steering.SamplingGround = motor.NavigatorBusy = false;
            if (!motor.HasPreparedMotion)
                steering.ClearStep();
        }
    }

    private static Vector2d PrepareGroundTarget(NavMotor2D motor, NavSteering2D steering,
        in TrekRequest2D input, Vector2d carrierDisplacement, Func<Vector2d, TrekRate, TrekRate>? select)
    {
        if (motor.TryPrepareManualMotion(input, out var passive))
        {
            // Passive water suspends a Solid route without discarding its destination.
            steering.ReleaseRequest();
            return passive;
        }
        motor.PrepareStandaloneCarry(carrierDisplacement);
        steering.AdvanceAcquisition();
        var center = steering.HasSolidLeg ? PrepareLeg(motor, steering, input.Rate, select) : motor.Pose.Center;
        return motor.PrepareTarget(center, input, steering.SideViewStagePrepared, steering.HasIntent);
    }

    internal static Vector2d PrepareLeg(NavMotor2D motor, NavSteering2D steering, TrekRate rate,
        Func<Vector2d, TrekRate, TrekRate>? select)
    {
        // Steering proves only the distance this actor can cover, including the final short leg.
        var center = steering.PrepareSolid(new MotorTravel(motor, rate, select), motor.PreparedCarry != Vector2d.Zero);
        motor.TravelHeading = steering.PreparedHeading;
        return center;
    }

    private readonly struct MotorTravel : IPlanarTravel
    {
        private readonly NavMotor2D _motor;
        private readonly TrekRate _rate;
        private readonly Func<Vector2d, TrekRate, TrekRate>? _select;

        internal MotorTravel(NavMotor2D motor, TrekRate rate, Func<Vector2d, TrekRate, TrekRate>? select) =>
            (_motor, _rate, _select) = (motor, rate, select);

        public Fixed64 GetDistance(Vector2d delta, Fixed64 length)
        {
            var rate = _select == null ? _rate
                : GuidedRate.Select(_select, delta, _rate, _motor.MotionFrame.Epoch, _motor.Context);
            return _motor.PrepareGuideDistance(delta, length, _motor.Context.DeltaTime, rate);
        }
    }
}
