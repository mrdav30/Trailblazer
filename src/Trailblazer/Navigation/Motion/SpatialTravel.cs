//=======================================================================
// SpatialTravel.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>One optional travel constraint shared by host propulsion and the spatial motor.</summary>
internal struct SpatialTravel
{
    private readonly NavSteering? _owner;
    private GuideSampleWorkMeter _meter;

    internal SpatialTravel(NavSteering owner, GuideSampleWorkBudget budget)
    {
        _owner = owner;
        _meter = new GuideSampleWorkMeter(budget);
    }

    internal readonly bool IsGuided => _owner != null;

    internal bool Allows(Vector3d step, out Vector3d retry) =>
        _owner!.CheckStep(step, ref _meter, out retry);
}
