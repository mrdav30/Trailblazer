//=======================================================================
// NavMotor.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using Trailblazer.Pathing;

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
        CurrentState.Restore(staged.CurrentState.ToTrekCondition(), staged.CurrentState.PreviousState);
        _speedMultiplier = staged.SpeedMultiplier;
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

        int schema = 1;
        RecordValues.Look(chronicler, ref schema, "MotorSchema", 0);
        ChronicleGuard.ThrowIfTrue(schema != 1, message: "Unsupported spatial motor schema.");
        var multiplier = TrekSpeeds.RecordMultiplier(chronicler, _speedMultiplier);
        TrekCondition currentCondition = CurrentState.ToTrekCondition();
        TrekCondition? previousCondition = CurrentState.PreviousState;

        bool initialized = _isInitialized;
        // Preserve the writer's field order. On load, parse every value before the
        // handler installs its validated slots so a malformed contact cannot retire them.
        if (chronicler.Mode == SerializationMode.Saving)
            RecordDeep.Look(chronicler, ref _handler, "Handler");
        RecordValues.Look(chronicler, ref currentCondition, "CurrentCondition");
        RecordValues.Look(chronicler, ref previousCondition, "PreviousCondition");
        RecordValues.Look(chronicler, ref initialized, "IsInitialized", false);

        if (chronicler.Mode == SerializationMode.Loading)
        {
            // Unknown is a valid unsampled contact, including on uninitialized standalone motors.
            ChronicleGuard.ThrowIfTrue(!ValidContact(currentCondition.Medium)
                || !ValidContact(previousCondition.GetValueOrDefault().Medium),
                message: "Unsupported spatial contact medium.");
            Handler.HasLoadedRecord = false;
            RecordDeep.Look(chronicler, ref _handler, "Handler");
            ChronicleGuard.ThrowIfTrue(!Handler.HasLoadedRecord, message: "Missing spatial motor handler.");
            _speedMultiplier = multiplier;
            _isInitialized = initialized;
            CurrentState.Restore(currentCondition, previousCondition);
            if (IsInLiquid)
                PlatformModule.ClearState();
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

    private static bool ValidContact(TraversalMedium medium) =>
        medium == TraversalMedium.Unknown || TraversalTransitionDefinition.IsKnownMedium(medium);

    #endregion
}
