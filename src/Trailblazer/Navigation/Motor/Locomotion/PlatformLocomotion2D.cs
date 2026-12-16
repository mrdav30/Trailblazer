//=======================================================================
// PlatformLocomotion2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>Controls side-view anchor carry and horizontal momentum after an accepted jump.</summary>
/// <remarks>Disabling Platform suppresses carry and clears inherited speed. Support remains available.</remarks>
public sealed class PlatformLocomotion2D : Locomotion2D
{
    /// <summary>Creates a carrier module with optional horizontal transfer on a native jump.</summary>
    public PlatformLocomotion2D(bool transferOnJump = true) => TransferOnJump = transferOnJump;

    /// <summary>Gets whether a jump with fully accepted horizontal travel inherits the anchor's X velocity.</summary>
    public bool TransferOnJump { get; }

    internal Fixed64 Velocity;

    /// <summary>Gets the committed horizontal contribution in world units per second for the next airborne step.</summary>
    [Transient]
    public Fixed64 FramePlatformVelocity
    {
        get => Velocity;
        private set
        {
            RequireMutable(conflictsWithFlight: value != Fixed64.Zero);
            ValidateTransfer(value, IsEnabled);
            if (Motor != null)
                ValidateMotion(value, Motor.Locomotion.JumpCount, 0);
            Velocity = value;
        }
    }

    internal override void ClearState() => Velocity = default;

    internal PlatformLocomotion2D CreateForActor() => new(TransferOnJump) { IsEnabled = IsEnabled };

    internal void Restore(PlatformLocomotion2D loaded)
    {
        RestoreEnablement(loaded);
        Velocity = loaded.Velocity;
    }

    internal static void ValidateMotion(Fixed64 velocity, int jumpCount, int carrierId) =>
        ChronicleGuard.ThrowIfTrue(velocity != Fixed64.Zero & (jumpCount != 1 | carrierId != 0),
            message: "Inherited platform speed requires a single committed jump away from the carrier.");

    private void ValidateTransfer(Fixed64 velocity, bool enabled) =>
        ChronicleGuard.ThrowIfTrue(velocity != Fixed64.Zero & (!enabled | !TransferOnJump),
            message: "Inherited platform speed requires enabled jump transfer.");

    private protected override void RecordState(IChronicler chronicler, bool enabled)
    {
        bool? transfer = TransferOnJump;
        Fixed64? velocity = Velocity;
        RecordValues.Look(chronicler, ref transfer, "TransferOnJump", null);
        RecordValues.Look(chronicler, ref velocity, "FramePlatformVelocity", null);
        ChronicleGuard.ThrowIfTrue(transfer != TransferOnJump | !velocity.HasValue,
            message: "Serialized planar Platform must match the installed transfer policy and include its speed.");
        ValidateTransfer(velocity.GetValueOrDefault(), enabled);
        if (chronicler.Mode == SerializationMode.Loading)
            Velocity = velocity.GetValueOrDefault();
    }
}
