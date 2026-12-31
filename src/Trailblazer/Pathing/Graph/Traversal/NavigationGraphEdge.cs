//=======================================================================
// NavigationGraphEdge.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Describes one allocation-free graph edge result.</summary>
internal readonly struct NavigationGraphEdge
{
    internal NavigationGraphEdge(NavigationNodeRef target, int nativeDirectionOrdinal)
    {
        Target = target;
        Kind = NavigationGraphEdgeKind.Native;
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
        NativeDirectionOrdinal = -1;
        ExplicitConnection = null!;
        AutomaticSeam = automaticSeam;
    }

    internal NavigationNodeRef Target { get; }

    internal NavigationGraphEdgeKind Kind { get; }

    // The owning map has one immutable portal template per direction.
    // Keep cursors and cached selections independent of the template storage.
    internal int NativeDirectionOrdinal { get; }

    internal NavigationExplicitConnectionRecord ExplicitConnection { get; }

    internal NavigationAutomaticSeamRef AutomaticSeam { get; }
}
