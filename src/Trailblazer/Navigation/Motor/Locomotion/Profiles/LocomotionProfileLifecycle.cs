//=======================================================================
// LocomotionProfileLifecycle.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Motor;

/// <summary>Enforces the shared profile replacement rule for open motion frames.</summary>
internal static class LocomotionProfileLifecycle
{
    internal static void RequireClosedFrame(bool frameInProgress) =>
        ChronicleGuard.ThrowIfTrue(frameInProgress,
            message: "Cannot change locomotion composition while a traversal frame is in progress.");
}
