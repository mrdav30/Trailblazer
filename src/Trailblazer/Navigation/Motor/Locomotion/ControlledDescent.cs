//=======================================================================
// ControlledDescent.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Steps signed vertical speed toward the controlled terminal speed.</summary>
internal static class ControlledDescent
{
    internal static Fixed64 Step(Fixed64 velocity, Fixed64 terminalSpeed, Fixed64 deceleration,
        Fixed64 deltaTime, Fixed64 gravityStep)
    {
        Fixed64 terminalVelocity = -terminalSpeed;
        if (velocity < terminalVelocity)
        {
            // Round the speed change before adding it to preserve the spatial fixed-step response.
            Fixed64 maximumSpeedChange = deceleration * deltaTime;
            return FixedMath.Min(terminalVelocity, velocity + maximumSpeedChange);
        }

        return FixedMath.Min(Fixed64.Zero, FixedMath.Max(terminalVelocity, velocity - gravityStep));
    }
}
