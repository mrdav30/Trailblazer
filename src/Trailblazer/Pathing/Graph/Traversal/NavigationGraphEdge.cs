//=======================================================================
// NavigationGraphEdge.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <summary>Describes one allocation-free graph edge result.</summary>
internal readonly struct NavigationGraphEdge
{
    internal NavigationGraphEdge(
        NavigationNodeRef target,
        NavigationGraphEdgeKind kind,
        GridNavigationPortal nativePortal,
        int nativeDirectionOrdinal = -1)
    {
        Target = target;
        Kind = kind;
        NativePortal = nativePortal;
        NativeDirectionOrdinal = nativeDirectionOrdinal;
        ExplicitConnection = null!;
        AutomaticSeam = default;
    }

    internal NavigationGraphEdge(
        NavigationNodeRef target,
        NavigationExplicitConnectionRecord explicitConnection)
    {
        Target = target;
        Kind = NavigationGraphEdgeKind.Explicit;
        NativePortal = default;
        NativeDirectionOrdinal = -1;
        ExplicitConnection = explicitConnection;
        AutomaticSeam = default;
    }

    internal NavigationGraphEdge(
        NavigationNodeRef target,
        NavigationAutomaticSeamRef automaticSeam)
    {
        Target = target;
        Kind = NavigationGraphEdgeKind.Seam;
        NativePortal = default;
        NativeDirectionOrdinal = -1;
        ExplicitConnection = null!;
        AutomaticSeam = automaticSeam;
    }

    internal NavigationNodeRef Target { get; }

    internal NavigationGraphEdgeKind Kind { get; }

    // Let the shared portal resolver read the template by reference on every expansion.
    internal readonly GridNavigationPortal NativePortal;

    internal int NativeDirectionOrdinal { get; }

    internal NavigationExplicitConnectionRecord ExplicitConnection { get; }

    internal NavigationAutomaticSeamRef AutomaticSeam { get; }
}
