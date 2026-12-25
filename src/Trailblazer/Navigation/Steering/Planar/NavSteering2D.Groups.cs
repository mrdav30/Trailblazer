//=======================================================================
// NavSteering2D.Groups.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Navigation.MovementGroups;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Resolves formation goals using the shared group coordinator.</content>
public sealed partial class NavSteering2D
{
    private MovementGroupCoordinatorState? _groupCoordinator;
    private MovementGroupSession? _groupSession;
    private bool _formationGoalChosen;

    /// <summary>Gets the current movement group ID, or -1 outside a group.</summary>
    public int MovementGroupId => _hasIntent ? _trek.MovementGroupId : -1;

    /// <summary>Publishes the current top-down group slot without sampling or advancing guidance.</summary>
    /// <remarks>After loading or pausing, prewarm every member before anyone samples local forces.
    /// Use Navigator2D.PrewarmMovementGroup for an installed session.</remarks>
    public void PrewarmMovementGroup()
    {
        EnsureIdle();
        RefreshMembership();
    }

    internal void RefreshMembership()
    {
        if (MovementGroupId >= 0)
            UpdateGroup(_trek);
    }

    private MovementGroupTarget UpdateGroup(in PlanarTrek trek, bool preview = false)
    {
        // A region still participates in local forces. Never preview or adopt an offset for it.
        if (trek.MovementGroupId < 0 || (preview && trek.Range.HasValue)
            || !_context.Pathing.TryGetTopDownCenter(trek.Destination, _binding, out Vector2d center))
            return default;

        var destination = new Vector3d(center.X, _binding.EmbeddingY, center.Y);
        var position = new Vector3d(Pose.Center.X, _binding.EmbeddingY, Pose.Center.Y);
        var navigation = _context.Navigation;
        if (preview)
        {
            var groups = navigation.FindPlanarMovementGroups(trek.Destination.MapId);
            if (groups == null)
                return default;
            int previous = groups == _groupCoordinator && MovementGroupId == trek.MovementGroupId
                ? _groupSession!.GroupIndex : -1;
            return groups.PreviewTarget(trek.MovementGroupId, previous, destination, position, NavigationProfile.Radius);
        }

        // A restored ID is not a live member. Another actor can retire an empty
        // coordinator between population and this actor's first update.
        _groupCoordinator ??= navigation.GetPlanarMovementGroups(_context, trek.Destination.MapId);
        _groupSession ??= new MovementGroupSession();
        _groupSession.GroupId = trek.MovementGroupId;
        // An actor can influence a peer even with all of its own weights disabled.
        _groupSession.OwnerId = GlobalId;
        return _groupCoordinator.UpdateTarget(_groupSession, destination, position, NavigationProfile.Radius,
            keepFormationGoal: _formationGoalChosen, localOnly: trek.Range.HasValue);
    }

    private bool TryResolveFormation(in PlanarTrek trek, MovementGroupTarget target, out NavigationCellAddress goal)
    {
        goal = trek.Destination;
        if (target.TravelMode != MovementGroupTravelMode.Formation)
            return false;
        var status = _context.Pathing.ResolveTopDownEndpoint(trek.Destination.MapId, target.Destination.ToVector2d(),
            NavigationProfile.Radius, trek.Policy, trek.DestinationMedium, NavigationProfile.Capabilities, trek.Budget, out var address);
        if (status != NavigationGuideStatus.Success)
            return false;
        goal = address;
        return true;
    }

    private bool RefreshGroupTarget()
    {
        var target = UpdateGroup(_trek);
        if (_formationGoalChosen || !TryResolveFormation(_trek, target, out var goal))
            return false;
        _formationGoalChosen = true;
        if (goal == _routeGoal)
            return false;
        _routeGoal = goal;
        return true;
    }

    private void LeaveGroup()
    {
        if (_groupCoordinator != null)
        {
            _context.Navigation.ReleasePlanarMovementGroup(_trek.Destination.MapId, _groupCoordinator, _groupSession!);
            _groupSession!.Reset();
            _groupCoordinator = null;
        }
        _trek.MovementGroupId = -1;
        _formationGoalChosen = false;
    }
}
