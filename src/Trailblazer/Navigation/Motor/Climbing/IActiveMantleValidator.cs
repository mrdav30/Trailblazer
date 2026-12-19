//=======================================================================
// IActiveMantleValidator.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Provides optional host-owned validation before movement toward a mantle exit.
/// </summary>
public interface IActiveMantleValidator
{
    /// <summary>
    /// Checks the proposed grip and exit against the last committed contact, including on the first step.
    /// Reuse evidence from the current resolver call. Approval cannot replace accepted motion and support.
    /// Returning false or denying continuation rejects the proposal and releases the grip at commit.
    /// Throwing discards preparation without releasing the committed grip.
    /// </summary>
    bool TryValidateActiveMantle(
        TransitState currentState,
        ActiveMantleState activeMantle,
        out MantleValidationSnapshot snapshot);
}
