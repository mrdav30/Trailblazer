//=======================================================================
// Navigator2D.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Stages planar navigation records before replacing the live controller state.</content>
public abstract partial class Navigator2D : IRecordable
{
    private const string RecordKind = "Trailblazer.Navigator2D";
    private const int RecordSchemaVersion = 6;

    /// <summary>Records accepted planar motion, turn intent and durable guidance, or populates a matching existing shell.</summary>
    /// <remarks>
    /// Restore the host body and world before population. Successful population restores the current and
    /// requested media and retires old guidance. Supply fresh physical evidence when resuming motion.
    /// </remarks>
    public virtual void RecordData(IChronicler chronicler)
    {
        bool loading = chronicler.Mode == SerializationMode.Loading;
        if (loading)
            EnsureAvailable();
        else
            EnsureIdle();
        _motor.NavigatorBusy = true;
        try
        {
            var epoch = loading ? _motor.CaptureFrame() : default;
            Steering.RecordShell(chronicler, loading, RecordKind, RecordSchemaVersion);
            var frame = loading ? default : Steering.CaptureRecord(LastCommittedCell);
            bool? faceMovement = loading ? null : FaceMovement;
            byte occupantGroup = OccupantGroupId;
            NavMotor2D motor;
            NavTurning2D turning;
            try
            {
                // Keep the schema 6 field order. The motor already owns the accepted pose.
                RecordValues.Look(chronicler, ref frame.Medium, "Medium", TraversalMedium.Unknown);
                RecordValues.Look(chronicler, ref faceMovement, "FaceMovement", null);
                RecordValues.Look(chronicler, ref occupantGroup, "OccupantGroup", (byte)0);
                frame.LookOptions(chronicler);
                (motor, turning) = RecordModules(chronicler, loading);
                if (loading)
                {
                    ChronicleGuard.ThrowIfTrue(!faceMovement.HasValue, message: "Serialized Navigator2D requires FaceMovement.");
                    Steering.ValidateRecord(frame);
                }
            }
            catch (ArgumentException exception) when (loading)
            {
                throw new InvalidOperationException("Serialized Navigator2D continuation is invalid.", exception);
            }

            if (loading)
            {
                ChronicleGuard.ThrowIfTrue(!_motor.IsCurrentFrame(epoch),
                    message: "The Navigator2D world changed during population.");
                Steering.ResolveRecord(frame, motor.Pose, out var grid, out var voxel, out var cell, out var resolvedMap);
                ChronicleGuard.ThrowIfTrue(!CanPublishCell(voxel), message: "The restored cell cannot accept this actor.");

                ResetNavigation(releaseOccupancy: false);
                _motor.RestoreRecordedState(motor);
                Turning.RestoreValidatedTurn(turning);
                FaceMovement = faceMovement.GetValueOrDefault();
                OccupantGroupId = occupantGroup;
                Steering.RestoreRecord(frame, Pose, resolvedMap);
                PublishCell(grid, voxel, cell, emitChange: false);
            }
        }
        finally
        {
            _motor.NavigatorBusy = false;
        }
    }

    private (NavMotor2D, NavTurning2D) RecordModules(IChronicler chronicler, bool loading)
    {
        // A pending frame stays live until both peers and the restored cell validate.
        var motor = loading ? _motor.CreateRecordLoadTarget() : _motor;
        var turning = loading ? new NavTurning2D(_context, _binding.Mode) : Turning;
        RecordDeep.Look(chronicler, ref motor, "Motor");
        RecordDeep.Look(chronicler, ref turning, "Turning");
        ChronicleGuard.ThrowIfTrue(loading && (!motor.HasLoadedRecord || !turning.HasLoadedRecord),
            message: "Serialized Navigator2D requires Motor and Turning records.");
        return (motor, turning);
    }
}
