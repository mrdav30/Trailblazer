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
    /// <summary>Gets the exact action after its source center has been accepted.</summary>
    public NavigationTransitionInstruction2D? PendingTransition => _steering?.PendingTransition;

    /// <summary>Submits a host-owned target for the current held action.</summary>
    public NavigationGuideStatus PrepareActionFrameMotion(in NavigationTransitionInstruction2D instruction, NavigationPose2D target)
        => PrepareActionFrameMotion(instruction, target, null);

    /// <summary>Submits host motion with fresh flight permission when departing a Gas anchor.</summary>
    public NavigationGuideStatus PrepareActionFrameMotion(in NavigationTransitionInstruction2D instruction,
        NavigationPose2D target, bool? canFly)
    {
        EnsureIdle();
        var status = Steering.CheckAction(instruction, AdmitsVolume(CurrentMedium, canFly));
        if (status != NavigationGuideStatus.Success)
            return status;
        ChronicleGuard.ThrowIfArgument(_binding.Mode == NavigationMode2D.SideView && target.RotationRadians != Fixed64.Zero,
            nameof(target), "A side-view action target must be upright.");
        BeginPrepareFrame();
        try
        {
            _turning?.HoldStep();
            if (_host != null)
                _host.Carried = false;
            Steering.IsActionStep = true;
            SubmitPreparedTarget(target);
            return NavigationGuideStatus.Success;
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Completes the exact held action after an accepted, admissible destination landing.</summary>
    public NavigationGuideStatus CompletePendingTransition(in NavigationTransitionInstruction2D instruction)
        => CompletePendingTransition(instruction, null);

    /// <summary>Completes the accepted action with fresh flight permission for a Gas landing.</summary>
    public NavigationGuideStatus CompletePendingTransition(in NavigationTransitionInstruction2D instruction, bool? canFly)
    {
        EnsureIdle();
        var previous = CurrentMedium;
        var status = Steering.CompleteAction(instruction, AdmitsVolume(instruction.DestinationMedium, canFly));
        if (previous != CurrentMedium)
            PublishMediumChange();
        return status;
    }

    private void PublishMediumChange()
    {
        // Landing requires a committed cell. The host already committed occupancy at that pose.
        var cell = LastCommittedCell!.Value;
        LastCommittedCell = new NavigationCommittedCellState(cell.Address, cell.Area, CurrentMedium, cell.GraphVersion,
            cell.AreaPolicy, _context.FrameCount);
        Busy = true;
        try { CommittedCellChanged?.Invoke(LastCommittedCell); }
        finally { Busy = false; }
    }
}
