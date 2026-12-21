//=======================================================================
// NavSteering2D.Visibility.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Checks the next ordinary leg on an optional fixed visibility phase.</content>
public sealed partial class NavSteering2D
{
    private int _visibilityInterval;
    private int? _visibilityPhase;
    private int _visibilityDelay;
    private long _visibilityArmedFrame;
    private Vector2d? _preparedVisibleAnchor;

    /// <summary>Sets an optional fixed-frame phase for looking ahead from an already accepted route center.</summary>
    /// <remarks>
    /// Only top-down guidance in Solid can preview the next certified ordinary leg.
    /// A null phase disables lookahead.
    /// </remarks>
    public void ConfigurePathRechecks(int intervalFrames, int? phase = null)
    {
        EnsureIdle();
        SetPathRechecks(intervalFrames, phase);
    }

    internal void SetPathRechecks(int intervalFrames, int? phase = null)
    {
        NavigationFramePhase.ValidateConfiguration(intervalFrames, phase);
        if (_visibilityInterval == intervalFrames && _visibilityPhase == phase)
            return;
        _visibilityInterval = intervalFrames;
        _visibilityPhase = phase;
        ArmVisibilityCheck();
    }

    private void ArmVisibilityCheck()
    {
        if (_visibilityPhase is not int phase)
            return;
        _visibilityArmedFrame = _context.FrameCount;
        _visibilityDelay = NavigationFramePhase.NextDelay(_visibilityArmedFrame, _visibilityInterval, phase);
    }

    private bool TrySelectVisibleLeg(NavigationTopDownGuideLease guide, out NavigationCellAddress address, out Vector2d center)
    {
        address = default;
        center = default;
        long frame = _context.FrameCount;
        if (_visibilityPhase is not int phase || frame - _visibilityArmedFrame < _visibilityDelay
            || frame % _visibilityInterval != phase)
            return false;
        ArmVisibilityCheck();
        return !_requiresConnector && guide.TryGetNextOrdinaryStep(out address, out center);
    }

    private bool CommitVisibleLeg(NavigationGuideLease guide, ref bool reachedTarget)
    {
        // Retire the previewed source only after positive travel along its proved segment.
        if (_preparedVisibleAnchor is not Vector2d next ||
            LastStepOutcome is NavigationStepOutcome.Blocked or NavigationStepOutcome.Deflected)
            return true;
        NavigationGuideStatus status = guide.TryAdvanceStep();
        if (status != NavigationGuideStatus.Success)
        {
            ApplyGuideStatus(status);
            return false;
        }
        reachedTarget = LastStepOutcome == NavigationStepOutcome.Accepted && Pose.Center == next;
        return true;
    }
}
