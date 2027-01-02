//=======================================================================
// NavigationFlowRecoveryWorkspace.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <summary>Temporary covered-cell search storage for one synchronous Flow rebase.</summary>
internal sealed class NavigationFlowRecoveryWorkspace
{
    internal NavigationFlowRecoveryWorkspace(int mapCapacity)
    {
        Cursor = new GridCoveredAddressCursor(mapCapacity);
        Generations = mapCapacity == 0
            ? Array.Empty<GridCoveredAddressGeneration>()
            : new GridCoveredAddressGeneration[mapCapacity];
    }

    internal GridCoveredAddressCursor Cursor { get; }
    internal GridCoveredAddressGeneration[] Generations { get; }
}
