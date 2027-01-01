//=======================================================================
// NavigationAStarPayloadKey.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using SwiftCollections.Utility;

namespace Trailblazer.Pathing;

/// <summary>Identifies one exact addressed A* request independently of a graph generation.</summary>
internal readonly struct NavigationAStarPayloadKey : IEquatable<NavigationAStarPayloadKey>
{
    internal NavigationAStarPayloadKey(
        PathQuery query,
        NavigationCellAddress start,
        NavigationCellAddress end,
        TraversalMedium startMedium,
        TraversalMedia targetMedia)
    {
        Query = query;
        Start = start;
        End = end;
        _startMedium = (byte)startMedium;
        _targetMedia = (byte)targetMedia;
    }

    internal readonly PathQuery Query;

    internal NavigationCellAddress Start { get; }

    internal NavigationCellAddress End { get; }

    private readonly byte _startMedium;

    private readonly byte _targetMedia;

    internal TraversalMedium StartMedium => (TraversalMedium)_startMedium;

    internal TraversalMedia TargetMedia => (TraversalMedia)_targetMedia;

    public bool Equals(NavigationAStarPayloadKey other) => Matches(other);

    internal bool Matches(in NavigationAStarPayloadKey other) =>
        Query.Matches(other.Query)
        && Start == other.Start
        && End == other.End
        && StartMedium == other.StartMedium
        && TargetMedia == other.TargetMedia;

    public override int GetHashCode()
    {
        int hash = SwiftHashTools.CombineHashCodes(Query.GetHashCode(), Start.GetHashCode());
        hash = SwiftHashTools.CombineHashCodes(hash, End.GetHashCode());
        hash = SwiftHashTools.CombineHashCodes(hash, (int)StartMedium);
        return SwiftHashTools.CombineHashCodes(hash, (int)TargetMedia);
    }

}
