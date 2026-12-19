//=======================================================================
// IActiveMantleValidator2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Motor;

/// <summary>Optional veto on a side-view resolver for every proposed mantle step.</summary>
/// <remarks>Enable <see cref="ClimbLocomotion2D.ValidateActiveMantleWithHost"/> on the actor.
/// Reuse evidence from the current resolver call. Do not modify the actor or advance the world.</remarks>
public interface IActiveMantleValidator2D
{
    /// <summary>
    /// Checks the renewed grip and exit against the last committed contact, including on the first step.
    /// Returning false or denying continuation rejects the proposal and releases the grip at commit.
    /// Throwing leaves the grip intact and no request to commit. Prepare again on the next frame.
    /// </summary>
    bool TryValidateActiveMantle(
        TransitState2D currentState,
        ActiveMantleState2D activeMantle,
        out MantleValidationSnapshot snapshot);
}
