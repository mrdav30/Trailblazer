//=======================================================================
// NavSteering2D.Session.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Preserves durable intent across body replacement and controller restore.</content>
public sealed partial class NavSteering2D
{
    internal NavigationAreaPolicyKey? ActivePolicy => _hasIntent ? _trek.Policy : null;
    internal NavigationWorkBudget Budget => _trek.Budget;
    internal bool HasLiveAction => _heldTransition.HasValue && ValidateHeldAction() != NavigationGuideStatus.Stale;

    internal bool CanRetainGuidance(in NavigationAgentProfile2D replacement) =>
        !_hasIntent || _trek.Destination.MapId != null && CanRequestMedium(replacement, _actor.Medium, _trek.DestinationMedium, _trek.AllowTransitions);

    internal void ReplaceProfile(NavigationPose2D pose)
    {
        Pose = pose;
        IsGrounded = false;
        _wet = false;
        ReleaseGuide();
        ReleaseRequest();
        if (_hasIntent && !HasArrived)
        {
            GuideCost = default;
            GuidanceStatus = NavigationGuideStatus.Pending;
            _lastAcquisitionFrame = -1;
            // Reprove the chosen cell with the replacement shape. Re-centering here
            // would make the target depend on whether peers were restored recently.
            _resumeSideView = _binding.Mode == NavigationMode2D.SideView;
            RefreshGroupTarget();
        }
    }

    private PlanarTrek? CaptureTrek(NavigationCommittedCellState? lastCell)
    {
        // A support address can differ from the occupied cell. Free travel follows the
        // accepted cell across seams so retiring an earlier sector cannot erase the trek.
        var source = _actor.Medium == TraversalMedium.Solid ? _trek.Source : lastCell?.Address ?? _trek.Source;
        if (!CanRecordTrek(source))
            return null;
        var record = _trek;
        // Saving again while waiting preserves eligibility. Only committed
        // previews have advanced the source cursor at this boundary.
        record.ResumeLeg |= CanResumeSolidLeg && _guide?.CurrentStepIndex > 0;
        if (_binding.Mode == NavigationMode2D.SideView)
            record.Source = source;
        return record;
    }

    private bool CanRecordTrek(NavigationCellAddress source) =>
        (_hasIntent & (_trek.Algorithm == PathAlgorithm.AStar | _trek.Algorithm == PathAlgorithm.FlowField))
        && _actor.IsPublishedTrek(_context.Pathing.NavigationGraphStore.Current, source, _trek.Destination, _trek.Policy);

    internal void RestoreRecord(in PlanarSteeringRecord frame, NavigationPose2D pose)
    {
        Pose = pose;
        AcquisitionMode = frame.AcquisitionMode;
        _groupFactor = frame.GroupFactor;
        _avoidFactor = frame.AvoidFactor;
        BehaviorWeights = frame.BehaviorWeights;
        _visibilityInterval = frame.VisibilityInterval;
        _visibilityPhase = frame.VisibilityPhase;
        if (frame.Trek is PlanarTrek restored)
        {
            InstallTrek(restored);
            _formationGoalChosen = frame.FormationGoal.MapId != null;
            if (_formationGoalChosen)
                _routeGoal = frame.FormationGoal;
            _resumeSideView = _binding.Mode == NavigationMode2D.SideView && !restored.Arrived;
            GuidanceStatus = restored.Arrived ? NavigationGuideStatus.Success : NavigationGuideStatus.Pending;
        }
    }
}
