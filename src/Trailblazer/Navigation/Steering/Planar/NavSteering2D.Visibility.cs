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
    private bool _preparedPreview;
    private bool _resumePreview;

    /// <summary>Sets an optional fixed-frame phase for looking ahead from an already accepted route center.</summary>
    /// <remarks>
    /// Only top-down guidance in Solid can preview the next certified ordinary leg.
    /// After a deflection, steering may prove the remaining same-map leg from the
    /// accepted center before returning to the source. A null phase disables lookahead.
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
        _resumePreview = false;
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

    // Only a deflected preview can revisit the next center before retiring
    // the current one. An off-center spawn or a queued connector cannot skip it.
    private bool CanResumePreview(NavigationTopDownGuideLease guide, NavigationCellAddress source,
        Vector2d start, out Vector2d end)
    {
        end = default;
        return CurrentMapId == source.MapId
            && guide.TryGetNextOrdinaryStep(out _, out end, source.MapId)
            && Vector2d.CompareDistanceSquared(Pose.Center, end, start, end) < 0;
    }

    private bool CommitVisibleLeg(NavigationGuideLease guide, ref bool reachedTarget)
    {
        // Retire the previewed source only after positive travel along its proved segment.
        if (!_preparedPreview || LastStepOutcome == NavigationStepOutcome.Blocked)
            return true;
        _resumePreview = LastStepOutcome == NavigationStepOutcome.Deflected;
        if (_resumePreview)
            return true;
        NavigationGuideStatus status = guide.TryAdvanceStep();
        if (status != NavigationGuideStatus.Success)
        {
            ApplyGuideStatus(status);
            return false;
        }
        reachedTarget = LastStepOutcome == NavigationStepOutcome.Accepted && _preparedDestinationMap != null;
        return true;
    }
}
