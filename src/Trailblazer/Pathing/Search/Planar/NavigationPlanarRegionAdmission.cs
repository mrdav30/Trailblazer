//=======================================================================
// NavigationPlanarRegionAdmission.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Records the cost of resolving the current planar pin's destination, without retaining its anchors.</summary>
internal sealed class NavigationPlanarRegionAdmission
{
    private NavigationWorkBudget _budget;

    // A builder always enumerates the complete region. Followers need only
    // its admission result because they can take the pin or defer, never search.
    internal bool AfterStart(NavigationWorkMeter meter, bool endpointOnly)
    {
        if (!endpointOnly)
        {
            _budget = meter.RemainingBudget;
            return false;
        }

        // A costlier start can leave less than the goal enumeration needs.
        // Resolve normally to preserve the failing operation and frame charges.
        if (!meter.CanAffordReplay(_budget))
            return false;
        meter.DeductReplay(_budget);
        return true;
    }

    internal void Finish(NavigationWorkMeter meter) =>
        _budget = NavigationWorkMeter.Difference(_budget, meter.RemainingBudget);
}
