//=======================================================================
// NavSteering2D.Actions.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Holds a lease-issued action until the host commits its accepted landing.</content>
public sealed partial class NavSteering2D
{
    private NavigationTransitionInstruction2D? _heldTransition;
    internal bool IsActionStep { get; set; }
    private bool _actionStarted;
    private bool _actionLandingAccepted;

    /// <summary>Gets the exact current action stamp after its source center has been accepted.</summary>
    public NavigationTransitionInstruction2D? PendingTransition =>
        _heldTransition is NavigationTransitionInstruction2D instruction
            && _guide!.Value.Status == NavigationGuideStatus.Success
            ? instruction : null;

    /// <summary>Opens a host-executed action. Supply the actual landing to LateSimulate.</summary>
    public NavigationGuideStatus Simulate(in NavigationTransitionInstruction2D instruction, bool canFly = false)
    {
        EnsureIdle();
        var status = CheckAction(instruction, AdmitsVolume(_actor.Medium, canFly));
        if (status == NavigationGuideStatus.Success)
        {
            BeginStep();
            _target = instruction.DestinationPosition;
            IsActionStep = true;
        }
        return status;
    }

    internal NavigationGuideStatus CheckAction(in NavigationTransitionInstruction2D instruction, bool volumeAllowed)
    {
        if (!MatchesHeldAction(instruction))
            return NavigationGuideStatus.Stale;
        var status = ValidateHeldAction();
        if (status != NavigationGuideStatus.Success)
            return status;
        if (!_actionStarted && (Pose.Center != instruction.SourcePosition || !AdmitsAction(_actor.Medium, volumeAllowed)))
            return NavigationGuideStatus.InvalidStart;
        return NavigationGuideStatus.Success;
    }

    /// <summary>Completes only the exact held action after committing its supported or permitted exit.</summary>
    public NavigationGuideStatus CompletePendingTransition(in NavigationTransitionInstruction2D instruction, bool canFly = false)
    {
        EnsureIdle();
        return CompleteAction(instruction, AdmitsVolume(instruction.DestinationMedium, canFly));
    }

    internal NavigationGuideStatus CompleteAction(in NavigationTransitionInstruction2D instruction, bool volumeAllowed)
    {
        if (!MatchesHeldAction(instruction))
            return NavigationGuideStatus.Stale;
        // Every committed pose updates the exact landing flag. A support refresh can change grounding between commits.
        if (!_actionLandingAccepted || !AdmitsAction(instruction.DestinationMedium, volumeAllowed))
        {
            var current = ValidateHeldAction();
            return current == NavigationGuideStatus.Success ? NavigationGuideStatus.InvalidEnd : current;
        }
        // The current lease already certifies the exact landing center in this medium.
        var status = _guide!.Value.CompletePendingTransition(instruction.Instruction);
        if (status == NavigationGuideStatus.Success)
        {
            _actor.Medium = instruction.DestinationMedium;
            ClearHeldAction();
            if (_guide.Value.CurrentStepIndex == _guide.Value.StepCount - 1)
                FinishArrival();
            GuidanceStatus = status;
        }
        else
            ApplyGuideStatus(status);
        return status;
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
        && (IsActionStep || _actionLandingAccepted)
        && accepted == instruction.DestinationPosition
            ? instruction.DestinationAddress.MapId : null;

    private void CommitActionMotion(bool acceptedLanding)
    {
        if (_heldTransition is not NavigationTransitionInstruction2D action)
            return;
        _actionStarted |= IsActionStep && Pose.Center != action.SourcePosition;
        _actionLandingAccepted = acceptedLanding && (action.DestinationMedium != TraversalMedium.Solid || HasActionSupport());
        // A stale lease can still leave the body at a candidate for a fresh anchor proof.
        if (_actionLandingAccepted && _binding.Mode == NavigationMode2D.SideView)
            _trek.Source = action.DestinationAddress;
    }

    private bool AdmitsAction(TraversalMedium medium, bool volumeAllowed) =>
        medium == TraversalMedium.Solid ? HasActionSupport() : volumeAllowed;

    private bool HasActionSupport() => _binding.Mode == NavigationMode2D.TopDown || IsGrounded;

    private void ClearHeldAction()
    {
        _heldTransition = null;
        _actionStarted = false;
        _actionLandingAccepted = false;
    }
}
