//=======================================================================
// NavMotor.CapabilityLoss.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <content>Releases active locomotion and gathers notifications when navigation capabilities are revoked.</content>
public partial class NavMotor
{
    internal MotorNotifications ApplyNavigationCapabilityLoss(
        TraversalCapability previous,
        TraversalCapability replacement,
        ref TrekRequest request)
    {
        var active = Handler.ActiveControl;
        TraversalCapability lost = previous & ~replacement;
        if ((lost & TraversalCapability.Jump) != 0)
            request.IsRequestingJump = false;

        if ((lost & TraversalCapability.Fly) != 0)
        {
            request.IsRequestingFlight = false;
            if (FlyModule != null)
                FlyModule.IsFlying = false;
        }

        if ((lost & TraversalCapability.Swim) != 0)
        {
            request.IsRequestingSwim = false;
            if (WaterModule != null)
            {
                WaterModule.RequestedSwimThisTraversal = false;
                WaterModule.IsSwimming = false;
            }
        }

        if ((lost & TraversalCapability.Climb) != 0)
        {
            request.IsRequestingClimb = false;
            if (IsClimbing)
                ClimbModule!.ClearState();
        }

        return Handler.LostControl(active);
    }
}
