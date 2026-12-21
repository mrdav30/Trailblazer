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
        !_hasIntent || _trek.Destination.MapId != null && CanRequestMedium(replacement, _medium, _trek.DestinationMedium, _trek.AllowTransitions);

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
            _routeGoal = _trek.Destination;
            _resumeSideView = _binding.Mode == NavigationMode2D.SideView;
            RefreshGroupTarget();
        }
        _acceptedMapId = acceptedMap ?? _acceptedMapId;
    }

    private PlanarTrek? CaptureTrek(NavigationCommittedCellState? lastCell)
    {
        // A support address can differ from the occupied cell. Free travel follows the
        // accepted cell across seams so retiring an earlier sector cannot erase the trek.
        var source = _medium == TraversalMedium.Solid ? _trek.Source : lastCell?.Address ?? _trek.Source;
        if (!CanRecordTrek(source))
            return null;
        var record = _trek;
        if (_binding.Mode == NavigationMode2D.SideView)
            record.Source = source;
        return record;
    }

    private bool CanRecordTrek(NavigationCellAddress source) =>
        (_hasIntent & (_trek.Algorithm == PathAlgorithm.AStar | _trek.Algorithm == PathAlgorithm.FlowField))
        && IsPublishedTrek(_context.Pathing.NavigationGraphStore.Current, source, _trek.Destination, _trek.Policy);

    internal void RestoreRecord(in PlanarSteeringRecord frame, NavigationPose2D pose, string? resolvedMap)
    {
        Pose = pose;
        _medium = frame.Medium;
        AcquisitionMode = frame.AcquisitionMode;
        _visibilityInterval = frame.VisibilityInterval;
        _visibilityPhase = frame.VisibilityPhase;
        _acceptedMapId = resolvedMap ?? frame.AcceptedMap;
        if (frame.Trek is PlanarTrek restored)
        {
            InstallTrek(restored);
            _resumeSideView = _binding.Mode == NavigationMode2D.SideView && !restored.Arrived;
            GuidanceStatus = restored.Arrived ? NavigationGuideStatus.Success : NavigationGuideStatus.Pending;
        }
    }

    private bool IsPublishedTrek(NavigationWorldGraph graph, NavigationCellAddress source,
        NavigationCellAddress destination, NavigationAreaPolicyKey policy) =>
        graph.AreaCatalog.TryGet(policy, out _) & IsRecordedAddressPublished(graph, destination)
        & (_binding.Mode != NavigationMode2D.SideView | IsRecordedAddressPublished(graph, source));

    private bool IsRecordedAddressPublished(NavigationWorldGraph graph, NavigationCellAddress address) =>
        address.MapId != null && graph.TryGetMap(address.MapId, out var map)
        && NavigationPlanarWork.TryGetControllerLayer(map, _binding, out var layer)
        && (address.Index.y == layer.LayerIndex & map.Map.ContainsGridIndex(address.Index));
}
