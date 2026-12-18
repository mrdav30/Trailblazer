//=======================================================================
// NavMotor.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;

namespace Trailblazer.Navigation.Motor;

/// <content>Records and restores motor and locomotion state.</content>
public partial class NavMotor
{
    #region Serialization

    // Navigator has already validated this detached record and discarded its open frame.
    // Keep the live motor, handler and event subscriptions. Transfer only the recorded state.
    internal void RestoreValidatedMotor(NavMotor staged)
    {
        Handler.RestoreValidatedProfile(staged.Handler);
        CurrentState.Update(staged.CurrentState.ToTrekCondition(), staged.CurrentState.PreviousState);
        _isInitialized = staged.IsInitialized;
    }

    /// <inheritdoc />
    public void RecordData(IChronicler chronicler)
    {
        if (chronicler.Mode == SerializationMode.Loading)
        {
            RequireStandalone();
            Handler.RequireClosedTraversal();
        }

        TrekCondition currentCondition = CurrentState?.ToTrekCondition() ?? new TrekCondition();
        TrekCondition? previousCondition = CurrentState?.PreviousState;

        // A partial Navigator may omit Motor, but a present motor must restore its own handler.
        if (chronicler.Mode == SerializationMode.Loading)
            Handler.HasLoadedRecord = false;
        RecordDeep.Look(chronicler, ref _handler, "Handler");
        ChronicleGuard.ThrowIfTrue(chronicler.Mode == SerializationMode.Loading && !Handler.HasLoadedRecord,
            message: "Missing spatial motor handler.");
        RecordValues.Look(chronicler, ref currentCondition, "CurrentCondition");
        RecordValues.Look(chronicler, ref previousCondition, "PreviousCondition");
        RecordValues.Look(chronicler, ref _isInitialized, "IsInitialized", false);

        if (chronicler.Mode == SerializationMode.Loading)
        {
            CurrentState ??= new(currentCondition, previousCondition);
            CurrentState.Update(currentCondition, previousCondition);
            if (Handler.Fall.IsControlledDescending
                && (CurrentState.Medium != TraversalMedium.Gas
                    || Handler.Fly?.IsFlying == true
                    || Handler.Climb?.IsClimbing == true
                    || Handler.Water?.IsSwimming == true))
            {
                Handler.Fall.IsControlledDescending = false;
            }
            DiscardTraversal();
        }
    }

    #endregion
}
