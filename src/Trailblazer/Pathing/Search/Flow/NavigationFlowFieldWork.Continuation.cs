//=======================================================================
// NavigationFlowFieldWork.Continuation.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <content>Reopens the reverse search only at a previously completed cost layer.</content>
internal sealed partial class NavigationFlowFieldWork
{
    private bool CanExtend(NavigationResolvedPathQuery query)
    {
        // An evicted or transferred field might already have covered this
        // origin. Never publish a larger prefix than a cold build would.
        if (!_workspace.TryGetSlot(new NavigationMediumStateRef(query.Start.Node, query.StartMedium), out int slot)
            || !_workspace.GetRecord(slot).Closed)
            return true;
        // Save only runs with a nonempty frontier. A cold restart handles
        // overflow in the original order relative to other budget failures.
        bool pending = _heap.TryPeek(out int next);
        System.Diagnostics.Debug.Assert(pending);
        _originSettled = NeedsAnotherLayer(_workspace.GetRecord(slot).IntegrationCost,
            query.Query.FlowField.ExtraIntegrationCost, _workspace.GetRecord(next).IntegrationCost,
            out _coverageThreshold);
        return _originSettled;
    }

    internal static bool NeedsAnotherLayer(Fixed64 cost, Fixed64 margin, Fixed64 firstExcluded, out Fixed64 threshold) =>
        Fixed64.TryAdd(cost, margin, out threshold) && firstExcluded <= threshold;

    private bool RestoreSearch(ref int lookups)
    {
        if (!_continuation!.Restore(_workspace.EndpointWorkspace.Dependencies, ref lookups, out bool fits))
            return false;
        if (!fits)
        {
            _originSettled = false;
            _stage = Stage.ResetSearch;
            return true;
        }

        _continuation.Charge(_meter);
        _requiresWorldStamp |= _continuation.RequiresWorldStamp;
        _stage = Stage.Search;
        return true;
    }
}
