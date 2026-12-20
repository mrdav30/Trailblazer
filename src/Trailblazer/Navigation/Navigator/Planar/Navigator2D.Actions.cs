//=======================================================================
// Navigator2D.Actions.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Holds a lease-issued action until the host commits its accepted landing.</content>
public abstract partial class Navigator2D
{
    private NavigationTransitionInstruction2D? _heldTransition;
    private bool _actionFrame;
    private bool _actionStarted;
    private bool _actionLandingAccepted;

    /// <summary>Gets the exact current action stamp after its source center has been accepted.</summary>
    public NavigationTransitionInstruction2D? PendingTransition =>
        _heldTransition is NavigationTransitionInstruction2D instruction
            && _guide!.Value.Status == NavigationGuideStatus.Success
            ? instruction : null;

    /// <summary>Submits a host-owned target for the current held action.</summary>
    public NavigationGuideStatus PrepareActionFrameMotion(in NavigationTransitionInstruction2D instruction, NavigationPose2D target)
        => PrepareActionFrameMotion(instruction, target, null);

    /// <summary>Submits host motion with fresh flight permission when departing a Gas anchor.</summary>
    public NavigationGuideStatus PrepareActionFrameMotion(in NavigationTransitionInstruction2D instruction,
        NavigationPose2D target, bool? canFly)
    {
        EnsureIdle();
        if (!MatchesHeldAction(instruction))
            return NavigationGuideStatus.Stale;
        var status = ValidateHeldAction();
        if (status != NavigationGuideStatus.Success)
            return status;
        if (!_actionStarted && (Pose.Center != instruction.SourcePosition || !AdmitsAction(_medium, canFly)))
            return NavigationGuideStatus.InvalidStart;
        ChronicleGuard.ThrowIfArgument(_binding.Mode == NavigationMode2D.SideView && target.RotationRadians != Fixed64.Zero,
            nameof(target), "A side-view action target must be upright.");
        BeginPrepareFrame();
        try
        {
            Turning.HoldStep();
            SubmitPreparedTarget(_motor.CreateRequest(target), isAction: true);
            return NavigationGuideStatus.Success;
        }
        finally
        {
            _motor.NavigatorBusy = false;
        }
    }

    /// <summary>Completes the exact held action after an accepted, admissible destination landing.</summary>
    public NavigationGuideStatus CompletePendingTransition(in NavigationTransitionInstruction2D instruction)
        => CompletePendingTransition(instruction, null);

    /// <summary>Completes the accepted action with fresh flight permission for a Gas landing.</summary>
    public NavigationGuideStatus CompletePendingTransition(in NavigationTransitionInstruction2D instruction, bool? canFly)
    {
        EnsureIdle();
        if (!MatchesHeldAction(instruction))
            return NavigationGuideStatus.Stale;
        // Every committed pose updates the exact landing flag. A support refresh can change grounding between commits.
        if (!_actionLandingAccepted || !AdmitsAction(instruction.DestinationMedium, canFly))
        {
            var current = ValidateHeldAction();
            return current == NavigationGuideStatus.Success ? NavigationGuideStatus.InvalidEnd : current;
        }
        // The current lease already certifies the exact landing center in this medium.
        var status = _guide!.Value.CompletePendingTransition(instruction.Instruction);
        if (status == NavigationGuideStatus.Success)
        {
            bool changed = _medium != instruction.DestinationMedium;
            _medium = instruction.DestinationMedium;
            ClearHeldAction();
            if (_guide.Value.CurrentStepIndex == _guide.Value.StepCount - 1)
                FinishArrival();
            GuidanceStatus = status;
            if (changed)
                PublishMediumChange();
        }
        else
            ApplyGuideStatus(status);
        return status;
    }

    private void PublishMediumChange()
    {
        // Landing requires a committed cell. The host already committed occupancy at that pose.
        var cell = LastCommittedCell!.Value;
        LastCommittedCell = new NavigationCommittedCellState(cell.Address, cell.Area, _medium, cell.GraphVersion,
            cell.AreaPolicy, _context.FrameCount);
        _motor.NavigatorBusy = true;
        try { CommittedCellChanged?.Invoke(LastCommittedCell); }
        finally { _motor.NavigatorBusy = false; }
    }

    private NavigationGuideStatus ValidateHeldAction()
    {
        var status = _guide!.Value.Status;
        if (status == NavigationGuideStatus.Stale)
            ApplyGuideStatus(status);
        return status;
    }

    private bool MatchesHeldAction(in NavigationTransitionInstruction2D instruction) =>
        _heldTransition is NavigationTransitionInstruction2D held && held.Matches(instruction);

    private bool HoldActionIfPresent(NavigationGuideLease guide)
    {
        if (guide.TryGetPendingPlanarTransition(out var instruction) != NavigationGuideStatus.Success)
            return false;
        _heldTransition = instruction;
        ReleaseConnectorValidation();
        GuidanceStatus = NavigationGuideStatus.Pending;
        return true;
    }

    private string? GetAcceptedActionMap(Vector2d accepted) =>
        _heldTransition is NavigationTransitionInstruction2D instruction
        && (_actionFrame || _actionLandingAccepted)
        && accepted == instruction.DestinationPosition
            ? instruction.DestinationAddress.MapId : null;

    private void CommitActionMotion(bool acceptedLanding)
    {
        if (_heldTransition is not NavigationTransitionInstruction2D action)
            return;
        _actionStarted |= _actionFrame;
        _actionLandingAccepted = acceptedLanding && (action.DestinationMedium != TraversalMedium.Solid || HasActionSupport());
        // A stale lease can still leave the body at a candidate for a fresh anchor proof.
        if (_actionLandingAccepted && _binding.Mode == NavigationMode2D.SideView)
            _sideViewSource = action.DestinationAddress;
    }

    private bool AdmitsAction(TraversalMedium medium, bool? canFly) =>
        medium == TraversalMedium.Solid ? HasActionSupport() : AdmitsVolume(medium, canFly);

    private bool HasActionSupport() => _binding.Mode == NavigationMode2D.TopDown || IsGrounded;

    private void ClearHeldAction()
    {
        _heldTransition = null;
        _actionStarted = false;
        _actionLandingAccepted = false;
    }
}
