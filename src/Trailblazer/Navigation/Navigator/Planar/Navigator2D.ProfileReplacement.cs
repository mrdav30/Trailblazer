//=======================================================================
// Navigator2D.ProfileReplacement.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Coordinates the host's atomic planar posture and capability replacement.</content>
public abstract partial class Navigator2D
{
    /// <summary>Replaces the active profile and host envelope while preserving the nominal side-view foot.</summary>
    /// <remarks>
    /// Call between frames. A successful replacement retires old guidance proofs and preserves destination intent.
    /// Refresh side-view support at the new pose before using it for locomotion.
    /// Until this call finishes, another replacement on this Navigator returns
    /// <see cref="NavigationProfileReplacementStatus.UnsafeLifecycle"/>.
    /// Notification failures propagate after commitment.
    /// </remarks>
    public NavigationProfileReplacementStatus TryReplaceNavigationProfile(NavigationAgentProfile2D replacement) =>
        TryReplaceNavigationProfile(replacement, null);

    /// <summary>Runs the normal replacement transaction with an invocation-specific physical commit.</summary>
    /// <param name="replacement">The complete replacement profile.</param>
    /// <param name="commit">The physical commit, or null to use the host override.</param>
    /// <returns>The navigation preflight or physical transaction outcome.</returns>
    protected NavigationProfileReplacementStatus TryReplaceNavigationProfile(NavigationAgentProfile2D replacement,
        NavigationProfileReplacementCommit<NavigationAgentProfile2D, Vector2d>? commit)
    {
        if (_disposed | _context.IsDisposed | !_context.World.IsActive | Busy | HasPreparedFrame)
            return NavigationProfileReplacementStatus.UnsafeLifecycle;
        if (_steering?.HasLiveAction == true)
            return NavigationProfileReplacementStatus.ActionInProgress;
        if (replacement.Mode != _binding.Mode || replacement.Radius <= Fixed64.Zero)
            return NavigationProfileReplacementStatus.InvalidProfile;
        if (replacement == NavigationProfile)
            return NavigationProfileReplacementStatus.Unchanged;
        if ((replacement.AllowedMedia & NavigationCell.ToMedia(CurrentMedium)) == 0)
            return NavigationProfileReplacementStatus.CurrentMediumNotAllowed;
        if (_steering?.CanRetainGuidance(replacement) == false)
            return NavigationProfileReplacementStatus.GuidanceIncompatible;
        var center = Pose.Center;
        if (_binding.Mode == NavigationMode2D.SideView)
        {
            if (!Fixed64.TrySubtract(center.Y, NavigationProfile.NominalFootOffset, out var foot)
                || !Fixed64.TryAdd(foot, replacement.NominalFootOffset, out var height))
                return NavigationProfileReplacementStatus.FootAnchorUnrepresentable;
            center.Y = height;
        }

        bool guided = _steering?.HasIntent == true;
        var pathing = _context.Pathing;
        var resolved = pathing.ResolvePlanarCommittedCell(_mapId, _binding, center, CurrentMedium, _steering?.ActivePolicy,
            _context.FrameCount, out var grid, out var voxel, out var cell, out var acceptedMap, CurrentMapId, CurrentMapId,
            replacement, _steering?.Budget ?? default, IsGrounded ? Support!.Value.Point : null,
            detachedReplacementOrigin: guided ? null : Pose.Center);
        if (resolved == NavigationCommittedCellResolveStatus.Unavailable || !CanPublishCell(voxel))
            return NavigationProfileReplacementStatus.NavigationClearanceRejected;
        if (!cell.HasValue && guided)
            return NavigationProfileReplacementStatus.NavigationClearanceRejected;

        return CommitProfileReplacement(replacement, center, grid, voxel, cell, acceptedMap, commit);
    }

    /// <summary>Commits the complete host-owned envelope and invokes the supplied state publisher synchronously.</summary>
    /// <remarks>
    /// Invoke the publisher once after committing the physical envelope and before host notifications.
    /// Return post-commit notification failures separately. A rejection preserves host state and skips publication.
    /// A host that supports runtime replacement must override this method.
    /// </remarks>
    protected virtual bool TryCommitPhysicalProfileReplacement(NavigationAgentProfile2D replacement,
        Vector2d replacementCenter, Action publishNavigationState, out Exception? notificationException)
    {
        notificationException = null;
        return false;
    }

    private NavigationProfileReplacementStatus CommitProfileReplacement(NavigationAgentProfile2D replacement,
        Vector2d center, VoxelGrid? grid, Voxel? voxel, NavigationCommittedCellState? cell, string? acceptedMap,
        NavigationProfileReplacementCommit<NavigationAgentProfile2D, Vector2d>? commit)
    {
        var publication = new NavigationProfilePublication();
        Exception? navigationFailure = null;
        Busy = true;
        try
        {
            Exception? physicalFailure;
            NavigationProfileReplacementStatus status;
            if (commit != null)
                status = commit(replacement, center, Publish, out physicalFailure);
            else
                status = TryCommitPhysicalProfileReplacement(replacement, center, Publish, out physicalFailure)
                    ? NavigationProfileReplacementStatus.Applied : NavigationProfileReplacementStatus.PhysicalFitRejected;
            return publication.Complete(status, navigationFailure, physicalFailure);
        }
        finally
        {
            // Planar shape changes stay busy through the host's exit
            // notifications, including a second posture request from one.
            publication.Close();
            Busy = false;
        }

        void Publish()
        {
            publication.Publish();
            var active = _motor?.Handler.ActiveControl ?? default;
            var pose = new NavigationPose2D(center, Pose.RotationRadians);
            if (_motor != null)
                _motor.ReplaceBodyPolicy(pose, replacement.Capabilities, replacement.MinimumSupportNormalDot);
            else
                _host!.Pose = pose;
            _actor.Profile = replacement;
            if (_turning != null)
                _turning.CollisionRadius = replacement.Radius;
            _actor.AcceptedMapId = acceptedMap ?? _actor.AcceptedMapId;
            _steering?.ReplaceProfile(pose);
            InvalidateSupport();
            try
            {
                try { PublishCell(grid, voxel, cell); }
                finally { _motor?.Dispatch(_motor.Handler.LostControl(active)); }
            }
            catch (Exception exception)
            {
                navigationFailure = exception;
            }
        }
    }
}
