//=======================================================================
// TraversalCapabilityMask.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>Builds the validation mask once from individually named traversal capability bits.</summary>
internal static class TraversalCapabilityMask
{
    internal static readonly TraversalCapability Known =
        GetKnown((TraversalCapability[])Enum.GetValues(typeof(TraversalCapability)));

    internal static TraversalCapability GetKnown(ReadOnlySpan<TraversalCapability> declarations)
    {
        TraversalCapability known = TraversalCapability.None;
        foreach (TraversalCapability capability in declarations)
        {
            int bit = (int)capability;
            // Composite aliases must not introduce bits without a named individual capability.
            if (bit != 0 && (bit & unchecked(bit - 1)) == 0)
                known |= capability;
        }
        return known;
    }
}
