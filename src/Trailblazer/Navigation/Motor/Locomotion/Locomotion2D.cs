//=======================================================================
// Locomotion2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;

namespace Trailblazer.Navigation.Motor;

/// <summary>Owns enablement and recording for a planar locomotion module installed on one actor.</summary>
public abstract class Locomotion2D : LocomotionModule
{
    private protected Locomotion2D() { }

    private bool _recording;
    internal bool HasLoadedRecord { get; private set; }
    private protected NavMotor2D? Motor => ((LocomotionHandler2D?)Owner)?.Motor;

    private protected override void SetEnabled(bool enabled)
    {
        RequireMutable();
        base.SetEnabled(enabled);
    }

    private protected void RequireMutable(bool ordinaryMotion = false)
    {
        ChronicleGuard.ThrowIfTrue(_recording, message: "The module is recording or loading.");
        Motor?.RequireClosedFrame();
        // Transient sync must preserve the same exclusive motion sources as commit and restore.
        ChronicleGuard.ThrowIfTrue(ordinaryMotion && Motor is { } motor
            && (motor.Locomotion.Fly?.IsFlying == true || motor.Locomotion.Water?.IsInLiquid == true
                || motor.Locomotion.Climb?.IsClimbing == true),
            message: "Cannot import ordinary motion during flight, liquid motion or climbing.");
    }

    internal override void RequireAvailable(LocomotionHandlerBase handler)
    {
        base.RequireAvailable(handler);
        ChronicleGuard.ThrowIfTrue(_recording, message: "Cannot install a module during recording or load.");
    }

    private protected void RestoreEnablement(Locomotion2D loaded) => _isEnabled = loaded._isEnabled;

    /// <summary>Records this module or populates a detached module with matching tuning.</summary>
    /// <remarks>Populate installed modules through their motor so physical state can be validated together.</remarks>
    public sealed override void RecordData(IChronicler chronicler)
    {
        ChronicleGuard.ThrowIfTrue(_recording, message: "The module is already recording or loading.");
        _recording = true;
        try
        {
            RecordModule(chronicler);
        }
        finally
        {
            _recording = false;
        }
    }

    private void RecordModule(IChronicler chronicler)
    {
        bool loading = chronicler.Mode == SerializationMode.Loading;
        ChronicleGuard.ThrowIfTrue(loading && Owner != null, message: "Restore installed modules through the motor.");
        bool? enabled = _isEnabled;
        RecordValues.Look(chronicler, ref enabled, "IsEnabled", null);
        ChronicleGuard.ThrowIfTrue(!enabled.HasValue, message: "Missing module enablement.");
        RecordState(chronicler, enabled.GetValueOrDefault());
        if (loading)
        {
            _isEnabled = enabled.GetValueOrDefault();
            HasLoadedRecord = true;
        }
    }

    private protected abstract void RecordState(IChronicler chronicler, bool enabled);
}
