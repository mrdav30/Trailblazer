//=======================================================================
// NavigatorOccupancyTracker.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Navigation;

/// <summary>Owns the exact ticket a navigator acquired at its last occupied address.</summary>
internal struct NavigatorOccupancyTracker
{
    private OccupantTicket _ticket;
    internal WorldVoxelIndex? Index { readonly get; private set; }

    // A host can register the same body elsewhere. Preserve the first encounter
    // in scan order if our own ticket is still live, even on a different hit.
    internal readonly bool OwnsRegistration<T>(GridWorld world, in OccupantHit<T> hit) where T : IVoxelOccupant =>
        hit.Matches(_ticket) || (Index is WorldVoxelIndex index
            && GridScanManager.TryGetVoxelOccupant(world, index, _ticket, out _));

    public static void Update(GridWorld world, Navigator navigator, Vector3d position)
    {
        Vector3d sample = navigator.OccupancySample(position, navigator.NavigationProfile);
        var status = world.PickPhysicalCell(sample, out var grid, out var voxel);
        if (status == GridPhysicalPickStatus.UnsupportedGeometry)
            navigator.Occupancy.ReleaseIfExited(world, navigator, sample);
        else
            navigator.Occupancy.Handoff(world, grid, voxel, navigator);
    }

    // An unavailable publication cannot prove entry. The old prism can still prove exit.
    internal void ReleaseIfExited(GridWorld world, IVoxelOccupant occupant, Vector3d sample)
    {
        if (Index is not WorldVoxelIndex index)
            return;
        GridCellPrism prism = default;
        if (world.TryGetGridAndVoxel(index, out var grid, out var voxel))
            GridCellGeometry.TryGetPrism(grid!, voxel!.Index, out prism);
        if (!prism.Contains(sample))
            Release(world, occupant);
    }

    internal void Handoff(GridWorld world, VoxelGrid? grid, Voxel? voxel, IVoxelOccupant occupant)
    {
        if (voxel == null)
        {
            Release(world, occupant);
            return;
        }

        var previous = this;
        WorldVoxelIndex next = voxel.WorldIndex;
        Index = next;
        _ticket = default;
        try
        {
            if (GridOccupantManager.TryGetOccupancyTicket(world, occupant, next, out OccupantTicket existing))
            {
                // Adopt an existing destination on entry. A replacement issued at the
                // current address still belongs to the host that acquired it.
                _ticket = Nullable.Equals(previous.Index, next) ? previous._ticket : existing;
                return;
            }
            // GridForge writes the committed ticket before its callbacks can reenter.
            if (grid!.TryAddVoxelOccupant(voxel, occupant, out _ticket))
                return;
        }
        finally
        {
            if (Index == next && !_ticket.IsValid)
                this = default;
            // Accepted motion stands even if registration fails or a callback throws.
            if (previous.Index != Index)
                previous.Release(world, occupant);
        }

        TrailblazerLogger.Channel.Warn($"Navigator {occupant.GlobalId} failed to register occupancy in voxel {next.VoxelIndex} of grid {next.GridIndex} at position {occupant.Position}.");
    }

    internal void Release(GridWorld world, IVoxelOccupant occupant)
    {
        if (Index is WorldVoxelIndex index)
        {
            OccupantTicket ticket = _ticket;
            this = default;
            GridOccupantManager.TryRemoveVoxelOccupant(world, index, occupant, ticket);
        }
    }

    internal static Vector3d AboveFloor(Vector3d foot) =>
        new Vector3d(foot.X, foot.Y + Fixed64.FromRaw(1), foot.Z);

    internal static bool CanProjectRoot(GridWorld world, Navigator navigator, Vector3d sample)
    {
        if (!TryResolveVoxel(world, sample, out _, out Voxel? voxel, out bool outside))
            return outside;
        return CanOccupy(world, navigator, voxel);
    }

    internal static bool CanOccupy(GridWorld world, IVoxelOccupant occupant, Voxel? voxel) =>
        voxel == null || voxel.HasVacancy || GridOccupantManager.TryGetOccupancyTicket(world, occupant, voxel.WorldIndex, out _);

    internal static bool TryResolveVoxel(
        GridWorld world,
        Vector3d position,
        out VoxelGrid? grid,
        out Voxel? voxel) =>
        TryResolveVoxel(world, position, out grid, out voxel, out _);

    internal static bool TryResolveVoxel(GridWorld world, Vector3d position,
        out VoxelGrid? grid, out Voxel? voxel, out bool outside)
    {
        GridPhysicalPickStatus status = world.PickPhysicalCell(position, out grid, out voxel);
        outside = status == GridPhysicalPickStatus.Outside;
        if (status == GridPhysicalPickStatus.Present)
            return true;
        grid = null;
        return false;
    }
}
