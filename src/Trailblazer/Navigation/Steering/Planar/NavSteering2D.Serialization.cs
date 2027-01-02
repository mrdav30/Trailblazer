//=======================================================================
// NavSteering2D.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Stages one accepted actor snapshot and its durable route before releasing live guidance.</content>
public sealed partial class NavSteering2D : IRecordable
{
    /// <summary>Saves or restores a standalone session between steps on a matching actor and world.</summary>
    /// <remarks>Record installed steering through Navigator2D. Refresh physical contact after loading.
    /// A chosen top-down formation cell survives. Active routes reacquire from the accepted pose.
    /// A walker past its source can resume inside a freshly proved first segment.
    /// Tickets, leases and pending actions are transient.</remarks>
    public void RecordData(IChronicler chronicler)
    {
        EnsureIdle();
        bool loading = chronicler.Mode == SerializationMode.Loading;
        var epoch = (_context.FrameCount, _context.ClockLifetime, _context.WorldResetCount);
        _actor.RecordShell(chronicler, loading, "Trailblazer.NavSteering2D", 2);
        var center = Pose.Center;
        var angle = Pose.RotationRadians;
        RecordValues.Look(chronicler, ref center, "Center", Vector2d.Zero);
        RecordValues.Look(chronicler, ref angle, "RotationRadians", Fixed64.Zero);
        var frame = loading ? default : CaptureRecord(null);
        RecordValues.Look(chronicler, ref frame.Medium, "Medium", TraversalMedium.Unknown);
        frame.LookOptions(chronicler);
        if (!loading)
            return;

        var pose = new NavigationPose2D(center, angle);
        ChronicleGuard.ThrowIfTrue(pose.RotationRadians != angle
            | (_binding.Mode == NavigationMode2D.SideView & angle != Fixed64.Zero),
            message: "The recorded rotation must be canonical and side-view actors must be upright.");
        ValidateRecord(frame, NavigationProfile);
        ChronicleGuard.ThrowIfTrue(!_context.MatchesMotionFrame(epoch.FrameCount, epoch.ClockLifetime, epoch.WorldResetCount),
            message: "The world changed during steering population.");
        _actor.ResolveRecord(frame, pose, out _, out _, out _, out var resolvedMap);
        Reset();
        _actor.Restore(frame, resolvedMap);
        RestoreRecord(frame, pose);
    }

    internal PlanarSteeringRecord CaptureRecord(NavigationCommittedCellState? cell) => new()
    {
        Medium = _actor.Medium,
        AcceptedMap = _actor.AcceptedMapId,
        AcquisitionMode = AcquisitionMode,
        VisibilityInterval = _visibilityInterval,
        VisibilityPhase = _visibilityPhase,
        GroupFactor = GroupFactor,
        AvoidFactor = AvoidFactor,
        BehaviorWeights = BehaviorWeights,
        Trek = CaptureTrek(cell),
        FormationGoal = _formationGoalChosen ? _routeGoal : default
    };

    internal static void ValidateRecord(in PlanarSteeringRecord frame, in NavigationAgentProfile2D profile)
    {
        bool sideView = profile.Mode == NavigationMode2D.SideView;
        ChronicleGuard.ThrowIfTrue((profile.AllowedMedia & NavigationCell.ToMedia(frame.Medium)) == 0,
            message: "Serialized Navigator2D medium is outside its configured profile.");
        ChronicleGuard.ThrowIfTrue(frame.AcquisitionMode != NavigationAcquisitionMode.Immediate
            & frame.AcquisitionMode != NavigationAcquisitionMode.Scheduled, message: "Serialized Navigator2D acquisition mode is invalid.");
        ChronicleGuard.ThrowIfTrue(frame.GroupFactor < Fixed64.Zero || frame.AvoidFactor < Fixed64.Zero,
            message: "Serialized steering range factors must be non-negative.");
        NavigationFramePhase.ValidateConfiguration(frame.VisibilityInterval, frame.VisibilityPhase);
        if (frame.Trek is PlanarTrek trek)
        {
            ValidateFormationGoal(trek, frame.FormationGoal);
            // A completed route cannot still owe a medium handoff.
            ChronicleGuard.ThrowIfTrue(!CanRequestMedium(profile, frame.Medium, trek.DestinationMedium,
                trek.AllowTransitions && !trek.Arrived),
                message: "Serialized Navigator2D trek media are incompatible with the route or profile.");
            ChronicleGuard.ThrowIfTrue((trek.Algorithm != PathAlgorithm.AStar & trek.Algorithm != PathAlgorithm.FlowField)
                | trek.MovementGroupId < -1 | ((sideView | trek.Arrived) & trek.MovementGroupId >= 0)
                | (trek.ResumeLeg & (trek.Arrived | frame.Medium != TraversalMedium.Solid))
                | trek.ArrivalRadius < Fixed64.Zero
                | (sideView != (trek.Source.MapId != null)), message: "Serialized Navigator2D trek options are invalid.");
        }
    }

    // A preferred cell is on the original top-down layer. Reacquisition proves the route.
    private static void ValidateFormationGoal(in PlanarTrek trek, NavigationCellAddress goal)
    {
        if (goal.MapId != null)
            ChronicleGuard.ThrowIfTrue(trek.MovementGroupId < 0 || trek.Range.HasValue
                || goal.MapId != trek.Destination.MapId || goal.Index.y != trek.Destination.Index.y,
                message: "Invalid planar formation target.");
    }
}
