//=======================================================================
// LocomotionModule.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>A built-in locomotion module belongs to one handler at a time.</summary>
public abstract class LocomotionModule : ILocomotion
{
    private protected LocomotionModule() { }

    internal LocomotionHandlerBase? Owner;
    private protected bool _isEnabled = true;

    /// <summary>Disabling a module clears its transient state.</summary>
    /// <remarks>Disable installed modules outside the actor's frame and callbacks.
    /// Losing active flight, swimming or grip control reports a stop after disablement.</remarks>
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            RequireEnablementChange();
            _isEnabled = value;
            if (value)
                return;

            var active = Owner?.ActiveControl ?? MotorSignal.None;
            ClearState();
            Owner?.Dispatch(Owner.LostControl(active));
        }
    }

    private protected void SetAxisLimit(ref Fixed64 limit, Fixed64 value)
    {
        Owner?.RequireIdleActor();
        ChronicleGuard.ThrowIfArgument(value < Fixed64.Zero, nameof(value));
        limit = value;
    }

    private protected virtual void RequireEnablementChange() =>
        ((LocomotionHandler?)Owner)?.RequireClosedTraversal();

    // A missing or null Chronicler child leaves the fresh slot untouched. Every installed
    // module must have its own record, even when all its settings match the defaults.
    private bool _awaitingRecord;

    internal static void RecordSlot(IChronicler chronicler, LocomotionModule? slot, string name)
    {
        // Only fresh staging modules take this path on load. Keep explicit nulls
        // for absent spatial slots so the writer preserves the existing record.
        if (chronicler.Mode == SerializationMode.Loading && slot != null)
            slot._awaitingRecord = true;
        var module = slot!;
        RecordDeep.Look(chronicler, ref module, name);
        ChronicleGuard.ThrowIfTrue(slot is { _awaitingRecord: true },
            message: "An installed locomotion module is missing its record.");
    }

    private protected void BeginModuleLoad()
    {
        ChronicleGuard.ThrowIfTrue(Owner != null && !_awaitingRecord,
            message: "Restore installed modules through their owner.");
        _awaitingRecord = false;
    }

    internal virtual void ClearState() => this.ClearTransientState();

    internal virtual void Detach()
    {
        ClearState();
        Owner = null;
    }

    internal virtual void RequireAvailable(LocomotionHandlerBase handler) =>
        ChronicleGuard.ThrowIfTrue(Owner != null && Owner != handler,
            message: "This module belongs to another handler. Use CreateForActor().");

    /// <summary>Records module configuration and continuation for one actor.</summary>
    /// <remarks>Restore an installed module through its owner so the actor's state is validated together.</remarks>
    public abstract void RecordData(IChronicler chronicler);
}
