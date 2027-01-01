//=======================================================================
// NavigationOperationCandidate.MapState.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <content>Contains the MapState companion type.</content>
internal sealed partial class NavigationOperationCandidate
{
    /// <summary>Retains the staged replacement and original state for one map.</summary>
    internal sealed class MapState
    {
        internal MapState(
            NavigationMap map,
            long bakeVersion,
            long preparedMapRetainedBytes,
            NavigationMapOverlayState overlay,
            long dynamicSlotGeneration,
            PersistentVoxelIndexMap<byte>? dynamicAddresses = null,
            NavigationBakedCellLookup? bakedCellLookup = null)
        {
            Map = map;
            BakeVersion = bakeVersion;
            PreparedMapRetainedBytes = preparedMapRetainedBytes;
            Overlay = overlay;
            // The candidate's generation is a bake version. Physical discoveries
            // advance a separate generation on the published map instance.
            ReservationStartBake = dynamicSlotGeneration;
            DynamicAddresses = dynamicAddresses ?? PersistentVoxelIndexMap<byte>.Empty;
            BakedCellLookup = bakedCellLookup ?? NavigationBakedCellLookup.Create(map);
        }

        internal NavigationMap Map { get; }

        internal long BakeVersion { get; }

        internal long PreparedMapRetainedBytes { get; }

        internal NavigationMapOverlayState Overlay { get; }

        // A clear or a new installation starts a new history. Bake versions
        // increase even across removal and multiple commits in one frame.
        internal long ReservationStartBake { get; }

        internal PersistentVoxelIndexMap<byte> DynamicAddresses { get; private set; }

        internal NavigationBakedCellLookup BakedCellLookup { get; }

        internal static bool RequiresSlot(NavigationCellOverlayOperationKind kind, bool hasDefaultCell) =>
            kind == NavigationCellOverlayOperationKind.Set
            || hasDefaultCell && kind == NavigationCellOverlayOperationKind.Suppress;

        // Only the private replacement under validation may acquire new reservations.
        // An active override can lose its baked cell or start masking a new default.
        internal void ReserveDuringPreparation(NavigationCellOverlayOperation change,
            NavigationOperationCandidate working) =>
            DynamicAddresses = ReserveAddress(change, DynamicAddresses, working);

        internal PersistentVoxelIndexMap<byte> ReserveAddress(NavigationCellOverlayOperation change,
            PersistentVoxelIndexMap<byte> addresses, NavigationOperationCandidate working)
        {
            if (!RequiresSlot(change.Kind, Map.DefaultCell.HasValue)
                || BakedCellLookup.Find(change.Index) >= 0
                || addresses.TryGetValue(change.Index, out _))
                return addresses;
            var updated = addresses.Set(change.Index, 0, out int copiedNodes);
            working.RecordPersistentCopies(copiedNodes);
            return updated;
        }
    }
}
