//=======================================================================
// PlanarMotionFrame.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Navigation;

/// <summary>One submission slot for a standalone motor or a controller, regardless of propulsion.</summary>
internal struct PlanarMotionFrame
{
    internal NavigatorFrame Epoch;
    internal NavigationMotionRequest2D? Pending;

    // Validation alone does not spend a frame. A standalone host can correct
    // invalid carrier input before motion preparation begins.
    internal readonly NavigatorFrame CaptureNext(TrailblazerWorldContext context)
    {
        var next = NavigatorFrame.Capture(context);
        ChronicleGuard.ThrowIfTrue(next.Frame == 0 || Epoch.SameStep(next),
            message: "Prepare once after advancing the context frame.");
        return next;
    }

    internal NavigationMotionRequest2D Consume()
    {
        if (Pending is not NavigationMotionRequest2D request)
            throw new InvalidOperationException("No motion is prepared for commit.");
        Pending = null;
        return request;
    }
}
