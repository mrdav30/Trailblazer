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
    internal WorldVoxelIndex? Index { get; private set; }

    public static void Update(
        GridWorld world,
        Navigator navigator,
        Vector3d position,
        bool retireOnFailure = false)
    {
        Vector3d sample = navigator.OccupancySample(position, navigator.NavigationProfile);
        TryResolveVoxel(world, sample, out VoxelGrid? grid, out Voxel? voxel);
        WorldVoxelIndex? next = voxel?.WorldIndex;
        if (!navigator.Occupancy.TryHandoff(world, grid, voxel, navigator, retireOnFailure))
            TrailblazerLogger.Channel.Warn($"Navigator {navigator.GlobalId} failed to register occupancy in voxel {next!.Value.VoxelIndex} of grid {grid} at position {position}.");
    }

    internal bool TryHandoff(GridWorld world, VoxelGrid? grid, Voxel? voxel, IVoxelOccupant occupant, bool retireOnFailure)
    {
        if (voxel == null)
        {
            Release(world, occupant);
            return true;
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
                return true;
            }
            // GridForge writes the committed ticket before its callbacks can reenter.
            return grid!.TryAddVoxelOccupant(voxel, occupant, out _ticket);
        }
        finally
        {
            if (Index == next && !_ticket.IsValid)
                this = retireOnFailure ? default : previous;
            if (previous.Index != Index)
                previous.Release(world, occupant);
        }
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

    internal static bool CanProjectRoot(GridWorld world, Navigator navigator, Vector3d newPosition, Pathing.NavigationAgentProfile profile)
    {
        if (!TryResolveVoxel(world, navigator.OccupancySample(newPosition, profile), out _, out Voxel? voxel, out bool outside))
            return outside;
        return voxel!.HasVacancy || GridOccupantManager.TryGetOccupancyTicket(world, navigator, voxel.WorldIndex, out _);
    }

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
