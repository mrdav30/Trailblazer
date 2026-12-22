//=======================================================================
// Navigator.Actions.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Submits host-authored motion for a held spatial action.</content>
public abstract partial class Navigator
{
    private bool _actionPrepared;
    private bool _actionStarted;

    /// <summary>Proposes a world-space root position for one step of the exact held action.</summary>
    /// <param name="instruction">The instruction issued by this actor's current guide.</param>
    /// <param name="target">The proposed root position. Action points on the instruction are foot positions.</param>
    /// <param name="canOccupySource">A motorless host confirms support or permission to occupy the source medium.
    /// An installed motor supplies its own evidence.</param>
    /// <returns>Success opens a frame. InvalidStart means the first departure lacks its exact source or
    /// permission. A mismatched instruction returns Stale. Lease failures retain their guide status.</returns>
    /// <exception cref="OverflowException">The displacement to the target cannot be represented.</exception>
    /// <remarks>
    /// Use instead of the ordinary fixed step. Resolve and accept or abort each successful submission.
    /// A committed partial crossing can continue away from the source. Call CompletePendingTransition
    /// separately after accepting the exact destination foot and its contact.
    /// </remarks>
    public virtual NavigationGuideStatus Simulate(in NavigationTransitionInstruction instruction,
        Vector3d target, bool canOccupySource = false)
    {
        RequireReadyForMotion();
        var steering = RequireSteering();
        if (steering.PendingTransition is not NavigationTransitionInstruction held || !held.HasSameCompletion(instruction))
            return NavigationGuideStatus.Stale;

        var status = steering.PendingTransitionGuideStatus;
        if (status == NavigationGuideStatus.Stale)
            steering.StopMove();
        if (status != NavigationGuideStatus.Success)
            return status;

        // An abort leaves the departure check in force. Only an accepted action step can leave its anchor.
        if (!_actionStarted && (FootPosition != held.SourcePosition || _frameCondition.Medium != held.SourceMedium
            || !AdmitsTransitionMedium(held.SourceMedium, canOccupySource)))
            return NavigationGuideStatus.InvalidStart;

        PrepareFrame(target);
        return NavigationGuideStatus.Success;
    }

    private void PrepareActionMotion(in NavigatorFrame frame, Vector3d target)
    {
        if (!Vector3d.TrySubtract(target, Position, out var displacement))
            throw new OverflowException("The proposed action displacement is outside the representable volume.");

        if (_motor != null)
        {
            // Reconcile contact and velocity through the same traversal as an ordinary step. The host
            // supplies the entire displacement, so no voluntary motion, gravity or carry is added twice.
            // Preserve a held ladder grip until the authored dismount completes.
            ApplyTransitionLocomotionHints(PendingTransition!.Value.LocomotionHints, pending: true);
            MaskUnsupportedNavigationRequests();
            var request = new TrekRequest { IsRequestingClimb = _frameRequest.IsRequestingClimb };
            request.SetTransientState(Position, FootPosition, Rotation, Vector3d.Zero);
            _motor.Simulate(request, null, out _, out _, out _);
        }
        else
            _host!.Frame = frame;

        _turning?.PrepareIdle(Rotation);
        _positionDelta = displacement;
        _locomotionDisplacement = Vector3d.Zero;
        _rotationDelta = FixedQuaternion.Identity;
        _actionPrepared = true;
    }
}
