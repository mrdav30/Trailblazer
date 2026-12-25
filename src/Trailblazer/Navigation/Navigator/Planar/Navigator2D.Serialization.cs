//=======================================================================
// Navigator2D.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Stages planar navigation records before replacing the live controller state.</content>
public abstract partial class Navigator2D : IRecordable
{
    private const string RecordKind = "Trailblazer.Navigator2D";
    private const int RecordSchemaVersion = 8;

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
        Busy = true;
        try
        {
            var epoch = NavigatorFrame.Capture(_context);
            _actor.RecordShell(chronicler, loading, RecordKind, RecordSchemaVersion);
            Modules.Record(chronicler);
            var frame = loading ? default : _steering?.CaptureRecord(LastCommittedCell)
                ?? new PlanarSteeringRecord { Medium = CurrentMedium, AcceptedMap = _actor.AcceptedMapId };
            bool? faceMovement = loading ? null : FaceMovement;
            byte occupantGroup = OccupantGroupId;
            var travel = _lastTurnTravel;
            var speed = _guidedSpeed;
            NavMotor2D? motor;
            NavTurning2D? turning;
            HostMotion? host;
            try
            {
                RecordValues.Look(chronicler, ref frame.Medium, "Medium", TraversalMedium.Unknown);
                if (_turning != null)
                    RecordValues.Look(chronicler, ref faceMovement, "FaceMovement", null);
                RecordValues.Look(chronicler, ref occupantGroup, "OccupantGroup", (byte)0);
                if (_steering != null || loading)
                    frame.LookOptions(chronicler);
                else
                    RecordValues.Look(chronicler, ref frame.AcceptedMap, "AcceptedMap", null);
                // Steering owns the route. Only a controller driving a motor has a persistent propulsion order.
                if (_motor != null && frame.Trek is { Arrived: false })
                    speed = speed.Record(chronicler);
                else
                    speed = default;
                motor = RecordMotor(chronicler, loading);
                host = RecordHostMotion(chronicler, loading);
                turning = RecordTurn(chronicler, loading);
                if (_turning != null)
                    RecordValues.Look(chronicler, ref travel, "LastTurnTravel", Vector2d.Zero);
                if (loading)
                {
                    ChronicleGuard.ThrowIfTrue(_turning != null && !faceMovement.HasValue,
                        message: "Serialized Navigator2D requires FaceMovement with an installed turn.");
                    ChronicleGuard.ThrowIfTrue(_steering == null && frame.Trek.HasValue,
                        message: "A saved trek requires steering.");
                    NavSteering2D.ValidateRecord(frame, NavigationProfile);
                }
            }
            catch (ArgumentException exception) when (loading)
            {
                throw new InvalidOperationException("Serialized Navigator2D continuation is invalid.", exception);
            }

            if (loading)
            {
                epoch.Validate(_context);
                var pose = motor?.Pose ?? host!.Pose;
                _actor.ResolveRecord(frame, pose, out var grid, out var voxel, out var cell, out var resolvedMap);
                ChronicleGuard.ThrowIfTrue(!CanPublishCell(voxel), message: "The restored cell cannot accept this actor.");

                ResetNavigation(releaseOccupancy: false);
                if (_motor != null)
                    _motor.RestoreRecordedState(motor!);
                else
                {
                    _host!.Pose = pose;
                    _host.Facing = host!.Facing;
                    _host.Velocity = host.Velocity;
                }
                _turning?.RestoreValidatedTurn(turning!);
                _lastTurnTravel = travel;
                _guidedSpeed = speed;
                _faceMovement = faceMovement.GetValueOrDefault();
                OccupantGroupId = occupantGroup;
                _actor.Restore(frame, resolvedMap);
                _steering?.RestoreRecord(frame, pose);
                PublishCell(grid, voxel, cell, emitChange: false);
            }
        }
        finally
        {
            Busy = false;
        }
    }

    private NavMotor2D? RecordMotor(IChronicler chronicler, bool loading)
    {
        if (_motor == null)
            return null;
        var motor = loading ? _motor.CreateRecordLoadTarget() : _motor;
        RecordDeep.Look(chronicler, ref motor, "Motor");
        ChronicleGuard.ThrowIfTrue(loading && !motor.HasLoadedRecord, message: "Serialized Navigator2D requires its motor.");
        return motor;
    }

    private NavTurning2D? RecordTurn(IChronicler chronicler, bool loading)
    {
        if (_turning == null)
            return null;
        var turning = loading ? new NavTurning2D(_context, _binding.Mode) : _turning;
        RecordDeep.Look(chronicler, ref turning, "Turning");
        ChronicleGuard.ThrowIfTrue(loading && !turning.HasLoadedRecord, message: "Serialized Navigator2D requires its turn.");
        return turning;
    }

    // Without a motor the controller carries the accepted snapshot itself. The
    // propulsion delegate stays on the live shell and contact must be refreshed.
    private HostMotion? RecordHostMotion(IChronicler chronicler, bool loading)
    {
        if (_host == null)
            return null;
        Vector2d? center = loading ? null : _host.Pose.Center;
        Fixed64 angle = _host.Pose.RotationRadians;
        var velocity = _host.Velocity;
        var facing = _host.Facing;
        RecordValues.Look(chronicler, ref center, "Center", null);
        RecordValues.Look(chronicler, ref angle, "RotationRadians", Fixed64.Zero);
        RecordValues.Look(chronicler, ref velocity, "Velocity", Vector2d.Zero);
        RecordValues.Look(chronicler, ref facing, "Facing", Vector2d.Right);
        if (!loading)
            return _host;
        var pose = new NavigationPose2D(center.GetValueOrDefault(), angle);
        ChronicleGuard.ThrowIfTrue(!center.HasValue | pose.RotationRadians != angle
            | (_binding.Mode == NavigationMode2D.SideView & angle != Fixed64.Zero)
            | (facing != Vector2d.Right & (_binding.Mode == NavigationMode2D.TopDown | facing != -Vector2d.Right)),
            message: "The saved host pose or facing is invalid.");
        return new HostMotion { Pose = pose, Velocity = velocity, Facing = facing };
    }
}
