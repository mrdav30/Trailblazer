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
    internal NavigationAreaPolicyKey? ActivePolicy => _hasIntent ? _policy : null;
    internal NavigationWorkBudget Budget => _budget;
    internal string? AcceptedMap => _acceptedMapId;
    internal int VisibilityInterval => _visibilityInterval;
    internal int? VisibilityPhase => _visibilityPhase;
    internal bool HasLiveAction => _heldTransition.HasValue && ValidateHeldAction() != NavigationGuideStatus.Stale;

    internal bool CanRetainGuidance(in NavigationAgentProfile2D replacement) =>
        !_hasIntent || (_requestedGoal.MapId != null && CanRequestMedium(replacement, _medium,
            _destinationMedium, _allowTransitions));

    internal void ReplaceProfile(NavigationAgentProfile2D profile, NavigationPose2D pose, string? acceptedMap)
    {
        NavigationProfile = profile;
        Pose = pose;
        IsGrounded = false;
        ReleaseGuide();
        ReleaseRequest();
        if (_hasIntent && !HasArrived)
        {
            GuideCost = default;
            GuidanceStatus = NavigationGuideStatus.Pending;
            _lastAcquisitionFrame = -1;
            _formationGoalChosen = false;
            _routeGoal = _requestedGoal;
            _resumeSideView = _binding.Mode == NavigationMode2D.SideView;
            RefreshGroupTarget();
        }
        _acceptedMapId = acceptedMap ?? _acceptedMapId;
    }

    internal Navigator2DTrekRecord? CaptureTrek(NavigationCommittedCellState? lastCell)
    {
        // A support address can differ from the occupied cell. Free travel follows the
        // accepted cell across seams so retiring an earlier sector cannot erase the trek.
        var source = _medium == TraversalMedium.Solid ? _sideViewSource : lastCell?.Address ?? _sideViewSource;
        return CanRecordTrek(source) ? new Navigator2DTrekRecord
        {
            Source = _binding.Mode == NavigationMode2D.SideView ? source : default,
            Destination = _requestedGoal,
            DestinationMedium = _destinationMedium,
            ArrivalRadius = _arrivalRadius.GetValueOrDefault(),
            Policy = _policy,
            Budget = _budget,
            Algorithm = _algorithm,
            MovementGroupId = MovementGroupId,
            AllowTransitions = _allowTransitions,
            Arrived = HasArrived
        } : null;
    }

    private bool CanRecordTrek(NavigationCellAddress source) =>
        (_hasIntent & (_algorithm == PathAlgorithm.AStar | _algorithm == PathAlgorithm.FlowField))
        && IsPublishedTrek(_context.Pathing.NavigationGraphStore.Current, source, _requestedGoal, _policy);

    internal void RestoreTrek(NavigationPose2D pose, TraversalMedium medium, NavigationAcquisitionMode acquisition,
        int visibilityInterval, int? visibilityPhase, string? acceptedMap, Navigator2DTrekRecord? trek)
    {
        Pose = pose;
        _medium = medium;
        AcquisitionMode = acquisition;
        _visibilityInterval = visibilityInterval;
        _visibilityPhase = visibilityPhase;
        _acceptedMapId = acceptedMap;
        if (trek is Navigator2DTrekRecord restored)
        {
            _hasIntent = true;
            _requestedGoal = _routeGoal = restored.Destination;
            _destinationMedium = restored.DestinationMedium;
            _arrivalRadius = restored.ArrivalRadius == Fixed64.Zero ? null : restored.ArrivalRadius;
            _sideViewSource = restored.Source;
            _policy = restored.Policy;
            _budget = restored.Budget;
            _algorithm = restored.Algorithm;
            _allowTransitions = restored.AllowTransitions;
            HasArrived = restored.Arrived;
            _resumeSideView = _binding.Mode == NavigationMode2D.SideView && !restored.Arrived;
            GuidanceStatus = restored.Arrived ? NavigationGuideStatus.Success : NavigationGuideStatus.Pending;
            JoinGroup(restored.MovementGroupId);
        }
    }

    internal bool IsPublishedTrek(NavigationWorldGraph graph, NavigationCellAddress source,
        NavigationCellAddress destination, NavigationAreaPolicyKey policy) =>
        graph.AreaCatalog.TryGet(policy, out _) & IsRecordedAddressPublished(graph, destination)
        & (_binding.Mode != NavigationMode2D.SideView | IsRecordedAddressPublished(graph, source));

    private bool IsRecordedAddressPublished(NavigationWorldGraph graph, NavigationCellAddress address) =>
        address.MapId != null && graph.TryGetMap(address.MapId, out var map)
        && NavigationPlanarWork.TryGetControllerLayer(map, _binding, out var layer)
        && (address.Index.y == layer.LayerIndex & map.Map.ContainsGridIndex(address.Index));
}
