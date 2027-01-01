//=======================================================================
// NavSteering2D.Guidance.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Owns durable trek intent, scheduled acquisition, and moved-origin validation.</content>
public sealed partial class NavSteering2D
{
    private NavigationCellAddress _routeGoal;
    private bool _hasIntent;
    private long _lastAcquisitionFrame = -1;
    private NavigationGuideRequest? _guideRequest;
    private NavigationAdmissionInterest? _admission;
    private Vector2d _queuedOrigin;
    private NavigationValidationInterest? _connectorValidation;
    private bool _requiresConnector;
    private bool _waitingForTurn;
    private bool _interruptedLeg;

    /// <summary>Gets the policy used for future guide acquisition.</summary>
    public NavigationAcquisitionMode AcquisitionMode { get; private set; }

    /// <summary>Changes acquisition policy, preserving any adopted guide and its connector obligations.</summary>
    public void ConfigureAcquisitionMode(NavigationAcquisitionMode mode)
    {
        EnsureIdle();
        SetAcquisitionMode(mode);
    }

    internal void SetAcquisitionMode(NavigationAcquisitionMode mode)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(mode is not NavigationAcquisitionMode.Immediate
            and not NavigationAcquisitionMode.Scheduled, (int)mode, nameof(mode));
        if (AcquisitionMode == mode)
            return;
        AcquisitionMode = mode;
        if (_guideRequest != null || _admission?.Owner != null)
        {
            ReleaseRequest();
            _lastAcquisitionFrame = -1;
        }
    }

    /// <summary>Replaces guidance and optionally joins a movement group or admits authored actions.</summary>
    /// <remarks>
    /// The destination defaults to the current medium. Changing medium requires an authored action and allowTransitions.
    /// The supplied budget bounds acquisition and each separate guided movement proof.
    /// A first Scheduled order can wait for capacity. Keep stepping without resubmitting it.
    /// After a live edit, accepted Solid travel can resume inside the first ordinary
    /// segment of a fresh guide on the same map.
    /// A positive arrival radius allows reachable centers within the inclusive range of the requested
    /// destination center on its map. The accepted pose can complete the final proved leg within that range.
    /// </remarks>
    /// <returns>Success or scheduled Pending accepts a replacement. A refusal leaves existing guidance intact.</returns>
    public NavigationGuideStatus ApplyGuidedTrekRequest(NavigationCellAddress destination, NavigationAreaPolicyKey policy,
        PathAlgorithm algorithm, NavigationWorkBudget budget, int groupId = -1, bool allowTransitions = false,
        Fixed64? arrivalRadius = null, TraversalMedium? destinationMedium = null)
    {
        EnsureIdle();
        return RequestTopDown(destination, policy, algorithm, budget, groupId, allowTransitions, arrivalRadius, destinationMedium);
    }

    internal NavigationGuideStatus RequestTopDown(NavigationCellAddress destination, NavigationAreaPolicyKey policy,
        PathAlgorithm algorithm, NavigationWorkBudget budget, int groupId, bool allowTransitions,
        Fixed64? arrivalRadius, TraversalMedium? destinationMedium)
    {
        if (_binding.Mode != NavigationMode2D.TopDown || !CanRequestMedium(destinationMedium, allowTransitions))
            return NavigationGuideStatus.InvalidProfile;
        policy.Validate(nameof(policy));
        ChronicleGuard.ThrowIfArgumentOutOfRange(groupId < -1, groupId, nameof(groupId));
        return BeginTrek(default, destination, policy, algorithm, budget, groupId, allowTransitions,
            arrivalRadius, destinationMedium);
    }

    private NavigationGuideStatus BeginTrek(NavigationCellAddress source, NavigationCellAddress destination,
        NavigationAreaPolicyKey policy, PathAlgorithm algorithm, NavigationWorkBudget budget, int groupId,
        bool allowTransitions, Fixed64? arrivalRadius, TraversalMedium? destinationMedium)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(arrivalRadius < Fixed64.Zero, actualValue: null, nameof(arrivalRadius));
        var candidate = new PlanarTrek
        {
            Source = source,
            Destination = destination,
            DestinationMedium = destinationMedium ?? _actor.Medium,
            Policy = policy,
            Budget = budget,
            ArrivalRadius = arrivalRadius.GetValueOrDefault(),
            Algorithm = algorithm,
            MovementGroupId = destination.MapId == null ? -1 : groupId,
            AllowTransitions = allowTransitions
        };
        // Resolve the slot once before admission. Acquiring the common goal first
        // would make the actor discard that guide on its first formation step.
        var target = UpdateGroup(candidate, preview: true);
        bool formation = TryResolveFormation(candidate, target, out var goal);
        return Acquire(ref candidate, goal, initial: true, formation);
    }

    private void InstallTrek(in PlanarTrek trek)
    {
        _trek = trek;
        _hasIntent = true;
        _routeGoal = trek.Destination;
    }

    private NavigationGuideStatus Acquire(ref PlanarTrek trek, NavigationCellAddress goal, bool initial = false,
        bool formation = false)
    {
        var pathing = _context.Pathing;
        var graph = pathing.NavigationGraphStore.Current;
        var world = _context.World;
        var epoch = (world.SpawnToken, world.Version, world.ChangeSequence);
        // A replacement cannot borrow the active journey's priority.
        var attempt = new NavigationAdmissionAttempt(_admission, initial && _hasIntent);
        var status = RequestRoute(ref trek, goal, initial, ref attempt, out var center, out var guide, out var request);
        status = TrailblazerPathingService.ResolvePlanarSnapshotStatus(status, graph, pathing.NavigationGraphStore.Current,
            epoch, (world.SpawnToken, world.Version, world.ChangeSequence));
        if (status is not (NavigationGuideStatus.Success or NavigationGuideStatus.Pending))
        {
            guide.Dispose();
            ReleaseRequest(ref request);
            if (attempt.Replacement)
                return status;
        }
        if (initial)
        {
            // A first order can retry transient failure. For a replacement, the
            // new lease or FIFO ticket must already belong to this actor.
            _admission = null; // The new order may have reused the session's node.
            ResetGuidance();
            InstallTrek(trek);
            _routeGoal = goal;
            _formationGoalChosen = formation;
        }

        _lastAcquisitionFrame = _context.FrameCount;
        _admission = attempt.Interest;
        if (_admission?.Owner != null && _binding.Mode == NavigationMode2D.SideView)
            _resumeSideView = true;
        _guideRequest = request;
        _queuedOrigin = center;
        if (status == NavigationGuideStatus.Success)
            status = AdoptPlanarGuide(guide);
        status = RecordAcquisitionStatus(status, attempt.Impossible);
        if (initial && MovementGroupId >= 0)
            UpdateGroup(_trek);
        return status;
    }

    private NavigationGuideStatus RequestRoute(ref PlanarTrek trek, NavigationCellAddress goal, bool initial,
        ref NavigationAdmissionAttempt attempt, out Vector2d center, out NavigationGuideLease guide,
        out NavigationGuideRequest? request)
    {
        guide = default;
        request = null;
        center = Pose.Center;
        NavigationCellAddress start;
        NavigationGuideStatus status;
        if (_binding.Mode == NavigationMode2D.SideView)
        {
            status = ResolveSideViewSource(ref trek, initial, out center);
            start = trek.Source;
        }
        else
            status = _context.Pathing.ResolvePlanarControllerStart(_mapId, _binding, center, NavigationProfile.Radius,
                trek.Policy, _actor.Medium, NavigationProfile.Capabilities, trek.Budget, out start, CurrentMapId);
        if (status != NavigationGuideStatus.Success)
            return status;

        var profile = GuideProfile();
        if (AcquisitionMode == NavigationAcquisitionMode.Scheduled)
            return _context.Guides.SchedulePlanarGuide(start, goal, profile, trek.Policy, _binding.Mode, _actor.Medium,
                trek.DestinationMedium, profile.AllowedMedia, trek.Algorithm, trek.Budget, out request, trek.AllowTransitions,
                trek.Range, ref attempt);
        return _context.Guides.RequestPlanarGuide(start, goal, profile, trek.Policy, _binding.Mode, _actor.Medium,
            trek.DestinationMedium, profile.AllowedMedia, trek.Algorithm, trek.Budget, out guide, trek.AllowTransitions, trek.Range);
    }

    internal void AdvanceAcquisition()
    {
        _waitingForTurn = false;
        if (!_hasIntent || HasArrived || _heldTransition.HasValue)
            return;
        if (RefreshGroupTarget())
        {
            ReleaseGuide();
            ReleaseRequest();
            Acquire(ref _trek, _routeGoal);
        }
        if (_guideRequest is NavigationGuideRequest request)
        {
            NavigationGuideStatus status = request.Status;
            if (status == NavigationGuideStatus.Pending)
            {
                GuidanceStatus = request.Phase == NavigationGuideRequestPhase.WaitingForCapacity
                    ? NavigationGuideStatus.CapacityExceeded : NavigationGuideStatus.Pending;
                return;
            }
            status = request is NavigationSideViewGuideRequest sideView
                ? AdoptScheduledSideView(sideView) : AdoptScheduledTopDown((NavigationTopDownGuideRequest)request);
            ReleaseRequest();
            RecordAcquisitionStatus(status, request.Impossible);
            _lastAcquisitionFrame = _context.FrameCount;
        }
        if (_admission is { Owner: not null } waiting && waiting.GrantedFrame != _context.FrameCount)
            return;
        if (!_guide.HasValue && _lastAcquisitionFrame != _context.FrameCount && CanRetry(GuidanceStatus.GetValueOrDefault()))
            Acquire(ref _trek, _routeGoal);
    }

    private NavigationGuideStatus AdoptScheduledTopDown(NavigationTopDownGuideRequest request)
    {
        if (!request.TryTakeTopDownGuide(out var guide))
            return FailedScheduledTransfer(request);
        return AdoptPlanarGuide(guide.RouteLease);
    }

    private NavigationGuideStatus AdoptPlanarGuide(NavigationGuideLease guide)
    {
        _guide = guide;
        GuideCost = guide.TotalCost;
        ArmVisibilityCheck();
        if (_interruptedLeg)
        {
            _interruptedLeg = false;
            // Recognize progress already committed on the new guide's first sweep.
            // Only the source is behind us. The next anchor still needs acceptance.
            if (guide.TryResumePlanarLeg(CurrentMapId, Pose.Center))
            {
                _resumeSideView = false;
                return NavigationGuideStatus.Success;
            }
        }
        var status = NavigationGuideStatus.Success;
        if (Pose.Center != _queuedOrigin)
        {
            _sideViewConnectorStart = Pose.Center;
            _connectorValidation ??= new NavigationValidationInterest();
            _guide = _context.Guides.Scheduler.RegisterPlanarConnectorValidation(_connectorValidation, guide, ref status);
            _requiresConnector = _guide.HasValue;
        }
        return status;
    }

    private static NavigationGuideStatus FailedScheduledTransfer(NavigationGuideRequest request) =>
        request.Status == NavigationGuideStatus.Success ? NavigationGuideStatus.Stale : request.Status;

    private static bool CanRetry(NavigationGuideStatus status) =>
        status is NavigationGuideStatus.Stale or NavigationGuideStatus.CapacityExceeded
            or NavigationGuideStatus.Pending or NavigationGuideStatus.Cancelled;

    private NavigationGuideStatus RecordAcquisitionStatus(NavigationGuideStatus status, bool impossible = false)
    {
        if ((status is NavigationGuideStatus.NoPath or NavigationGuideStatus.InvalidEnd) && _routeGoal != _trek.Destination)
        {
            _routeGoal = _trek.Destination;
            status = NavigationGuideStatus.Pending;
        }
        // A terminal refusal has no resumable intent or membership. Keep the
        // diagnosis visible until another command. Failed replacements return earlier.
        if (impossible || (status != NavigationGuideStatus.Success && !CanRetry(status)))
            ResetGuidance();
        GuidanceStatus = status;
        return status;
    }

    private bool TryValidateMovedOrigin(Vector2d waypoint, string waypointMapId)
    {
        if (!_requiresConnector)
            return true;
        if (!TryConsumeConnectorValidationTurn())
            return false;
        var status = _context.Pathing.ValidatePlanarMotion(_mapId, _binding, Pose.Center, waypoint, NavigationProfile.Radius,
            _trek.Policy, _actor.Medium, NavigationProfile.Capabilities, _trek.Budget, (CurrentMapId, waypointMapId), NavigationProfile.AxisLength);
        if (status == NavigationGuideStatus.Success)
            return true;
        ReleaseGuide();
        GuidanceStatus = status == NavigationGuideStatus.NoPath ? NavigationGuideStatus.Stale : status;
        return false;
    }

    private bool TryConsumeConnectorValidationTurn()
    {
        if (_context.Guides.Scheduler.TryConsumeValidationTurn(_connectorValidation!))
            return true;
        // Pending can also mean a stationary command or a held action.
        _waitingForTurn = true;
        GuidanceStatus = NavigationGuideStatus.Pending;
        return false;
    }

    private void ReleaseConnectorValidation()
    {
        if (_requiresConnector)
            _context.Guides.Scheduler.ReleaseValidation(_connectorValidation!);
        _requiresConnector = false;
    }

    private void FinishArrival()
    {
        _trek.Arrived = true;
        ReleaseGuide();
        LeaveGroup();
    }

    internal void ReleaseRequest()
    {
        _admission?.Cancel();
        ReleaseRequest(ref _guideRequest);
    }

    private static void ReleaseRequest(ref NavigationGuideRequest? request)
    {
        request?.Dispose();
        request = null;
    }

    private void CancelAcquisition()
    {
        ReleaseRequest();
        _hasIntent = false;
        _resumeSideView = false;
        _lastAcquisitionFrame = -1;
    }
}
