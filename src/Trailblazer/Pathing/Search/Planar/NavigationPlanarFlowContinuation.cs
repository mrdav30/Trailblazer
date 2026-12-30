//=======================================================================
// NavigationPlanarFlowContinuation.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Remembers the unvisited incoming edges at a planar Flow stop within one frozen cohort.</summary>
internal sealed class NavigationPlanarFlowContinuation
{
    // While expanding, keep the reader's opening allowance. At a stop
    // replace it with the cumulative charge for the next reader.
    private NavigationWorkBudget _budget;
    private int _slot = -1;

    internal long GraphVersion { get; set; }
    internal bool YieldRequested { get; set; }
    internal bool HasStop => _slot >= 0;

    internal void InvalidateStop() => _slot = -1;

    internal void Reset()
    {
        GraphVersion = 0;
        YieldRequested = false;
        _slot = -1;
    }

    // The scheduler matches the full request except start and checks the world
    // and graph. Only the same uninterrupted workspace can supply the heap.
    internal bool TryResume(NavigationResolvedPathQuery query, NavigationFlowFieldWorkspace workspace,
        out int resumeSlot)
    {
        var meter = query.Meter;
        resumeSlot = _slot;
        if (!HasStop || !meter.CanAffordFlowIntegration(_budget))
            return false;

        if (workspace.TryGetSlot(new NavigationMediumStateRef(query.Start.Node, query.StartMedium), out int start)
            && workspace.GetRecord(start).Closed)
        {
            // We only know the cost of the entire prefix. Bound extraction
            // and both side-view support passes, or retry from the goal.
            long probes = query.Planar is NavigationSideViewSearch ? 3L : 1L;
            if (meter.RemainingLookupProbes - _budget.MaxLookupProbes < probes * workspace.SettledCount)
                return false;
            resumeSlot = -1;
        }
        var charge = _budget;
        if (resumeSlot >= 0)
            BeginExpansion(meter);
        meter.DeductFlowIntegration(charge);
        return true;
    }

    internal void BeginExpansion(NavigationWorkMeter meter)
    {
        _slot = -1;
        _budget = meter.RemainingBudget;
    }

    internal void Save(int slot, NavigationWorkMeter meter)
    {
        // Extraction reuses SettledSlots. Keep the stop independently so
        // an intervening reader of an earlier state cannot move it.
        _slot = slot;
        _budget = NavigationWorkMeter.Difference(_budget, meter.RemainingBudget);
    }
}
