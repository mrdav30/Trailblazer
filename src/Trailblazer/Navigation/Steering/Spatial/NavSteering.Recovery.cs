//=======================================================================
// NavSteering.Recovery.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Runtime.CompilerServices;
using FixedMathSharp;

namespace Trailblazer.Navigation.Steering;

/// <content>Distinguishes a slow approach from a stall and bounds retries.</content>
public partial class NavSteering
{
    private int StuckFrameThresholdForContext => ResolveFrameRate() / 4;

    private int AutoPauseStopTimeForContext => ResolveFrameRate() / 8;

    private int ResolveFrameRate()
    {
        return ResolveContext().FrameRate;
    }

    /// <summary>Computes the Navigator stuck threshold for the next steering sample.</summary>
    /// <remarks>
    /// At commit, pass the change in accepted world velocity per second. Keep the result
    /// with the actor's acceleration. A stopped trek or zero acceleration yields zero.
    /// If every slow step through the first retry, including this commit, brings
    /// the foot closer to the target sampled for that step, zero starts a fresh window.
    /// </remarks>
    public Fixed64 GetStuckThresholdSpeed(Vector3d acceptedAcceleration)
    {
        if (!ShouldMove || acceptedAcceleration == Vector3d.Zero)
            return Fixed64.Zero;

        var context = ResolveContext();
        if (_closingThroughoutGrace && _stuckFrameCount == context.FrameRate / 4)
        {
            // Check the commit that would trigger recovery too. A single reversal
            // can erase the whole window. Undo the host's two velocity differences
            // with its actual fixed step, including at non-power-of-two rates.
            var velocity = _closingVelocity + acceptedAcceleration / context.InvDeltaTime;
            var foot = _sampleFoot + velocity / context.InvDeltaTime;
            var target = ApproachTarget.GetValueOrDefault();
            if (Vector3d.CompareDistanceSquared(foot, target, _sampleFoot, target) < 0)
                return Fixed64.Zero;
        }
        return (acceptedAcceleration / context.FrameRate).Magnitude;
    }

    // A sharp turn can change velocity more than the actor's entire speed.
    // Judge the accepted step against the target that produced it, even if
    // this sample has advanced to another waypoint. Below 4 Hz there are no
    // grace samples. Only the commit itself needs to show progress.
    private void ObserveApproach(in Vector3d? previousTarget, in Vector3d previousFoot, bool wasClosing,
        in Vector3d velocity)
    {
        _closingThroughoutGrace = ApproachTarget.HasValue && (_stuckFrameCount == 0
            ? StuckFrameThresholdForContext == 0
            : (_stuckFrameCount == 1 || wasClosing)
                && previousTarget is Vector3d target
                && Vector3d.CompareDistanceSquared(_sampleFoot, target, previousFoot, target) < 0);
        if (_closingThroughoutGrace)
            _closingVelocity = velocity;
    }

    /// <summary>Applies the actor's speed threshold and bounded retry policy.</summary>
    protected virtual bool CheckStuckStatus(
        Vector3d position,
        Fixed64 speed,
        Fixed64 stuckThreshold)
    {
        if (!CanAutoStop)
            return true;

        if (stuckThreshold <= Fixed64.Zero || speed >= stuckThreshold)
            return ResetStuckStatus();

        _stuckFrameCount++;
        if (_stuckFrameCount <= StuckFrameThresholdForContext)
            return true;

        return _repathTries < StuckRepathTries
            ? TryRecoverFromStuck(position)
            : DeclareHardStuck();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ResetStuckStatus()
    {
        _isStuck = false;
        _stuckFrameCount = 0;
        _repathTries = 0;
        return true;
    }

    private bool TryRecoverFromStuck(Vector3d position)
    {
        _hasLineOfSightPath = false;

        if (IsInGroup)
            ReleaseGroup();

        PreparePathRetry();
        // Direct-only recovery needs a fresh ray before the next heading,
        // even when the periodic visibility slot is still several frames away.
        if (!CanPathfind)
            _pathCheckCooldown = 0;
        _repathTries++;
        return true;
    }

    private void PreparePathRetry(LegResume resume = LegResume.None)
    {
        _targetDirection = Vector3d.Zero;
        _shouldRequestPathThisFrame = true;
        DisposeCurrentNavigationGuidance();
        _legResume = resume;
    }

    private bool DeclareHardStuck()
    {
        _isStuck = true;
        DisposeCurrentNavigationGuidance();
        _events?.OnIsStuck?.Invoke();
        return false;
    }
}
