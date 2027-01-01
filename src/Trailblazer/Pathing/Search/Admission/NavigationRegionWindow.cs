//=======================================================================
// NavigationRegionWindow.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Shares at most two complete destination scans within one frozen scheduler queue.</summary>
internal sealed class NavigationRegionWindow
{
    private NavigationRegionProof _first = new();
    private NavigationRegionProof? _second;

    internal NavigationRegionProof? Selected { get; private set; }
    internal long Horizon { get; private set; }

    internal void EndAdmission()
    {
        if (Selected is { HasGoals: false })
        {
            Selected.Reset();
            // A cancelled or ineligible scan must not hide the last complete one.
            if (_second != null)
                (_first, _second) = (_second, _first);
        }
        Selected = null;
    }

    internal void Select(in PathQuery query, long horizon)
    {
        if (Horizon == 0)
            Horizon = horizon;

        // Keep the most recent destination and recycle the older buffer
        // on a miss. Alternating orders need no extra queue traversal.
        if (_first.HasGoals)
        {
            if (_first.Matches(query))
            {
                Selected = _first;
                return;
            }
            _second ??= new NavigationRegionProof();
            (_first, _second) = (_second, _first);
        }
        _first.Bind(query);
        Selected = _first;
    }

    internal void CheckPublication(TrailblazerWorldContext context)
    {
        if (Horizon == 0)
            return;

        long version = context.Pathing.NavigationGraphStore.Current.GraphVersion;
        ulong sequence = context.World.ChangeSequence;
        _first.CheckPublication(version, sequence);
        _second?.CheckPublication(version, sequence);
    }

    internal void Reset()
    {
        Selected = null;
        Horizon = 0;
        _first.Reset();
        _second?.Reset();
    }
}
