//=======================================================================
// NavigationInstanceDirectory.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Stores immutable map instances in an ordinal persistent MapId tree.</summary>
internal sealed class NavigationInstanceDirectory
{
    private readonly PersistentStringMap<NavigationMapInstance> _instances;

    private readonly PersistentIntMap<string> _namedSlots;

    private NavigationInstanceDirectory(PersistentStringMap<NavigationMapInstance> instances, PersistentIntMap<string> namedSlots)
    {
        _instances = instances;
        _namedSlots = namedSlots;
    }

    internal int Count => _instances.Count;

    internal long RetainedBytes => _instances.RetainedBytes + 8L + (_namedSlots.Count == 0 ? 0 : _namedSlots.RetainedBytes);

    internal int PersistentPageCount => 1 + _instances.PersistentNodeCount + (_namedSlots.Count == 0 ? 0 : 1 + _namedSlots.Count);

    internal static NavigationInstanceDirectory Create(NavigationMapInstance[] instances)
    {
        PersistentStringMap<NavigationMapInstance> map = PersistentStringMap<NavigationMapInstance>.Empty;
        PersistentIntMap<string> slots = PersistentIntMap<string>.Empty;
        foreach (NavigationMapInstance instance in instances)
        {
            map = map.Set(instance.MapId, instance);
            if (TryGetNamedSlot(instance, out int slot))
                slots = slots.Set(slot, instance.MapId);
        }
        return new NavigationInstanceDirectory(map, slots);
    }

    internal NavigationMapInstance Get(int ordinal) => _instances.GetValueAt(ordinal);

    internal string GetMapId(int ordinal) => _instances.GetKeyAt(ordinal);

    internal bool TryGet(string mapId, out NavigationMapInstance instance) =>
        _instances.TryGetValue(mapId, out instance!);

    internal bool TryGetNamedMapId(ushort gridIndex, out string mapId) =>
        _namedSlots.TryGetValue(gridIndex, out mapId!);

    internal NavigationInstanceDirectory Set(
        string mapId, NavigationMapInstance instance, NavigationMapInstance? prior,
        out int copiedNodeCount, out int copiedSlotNodes) =>
        new(_instances.Set(mapId, instance, out copiedNodeCount),
            UpdateNamedSlots(mapId, prior, instance, out copiedSlotNodes));

    internal NavigationInstanceDirectory Remove(
        string mapId, NavigationMapInstance prior,
        out bool removed, out int copiedNodeCount, out int copiedSlotNodes) =>
        new(_instances.Remove(mapId, out removed, out copiedNodeCount),
            UpdateNamedSlots(mapId, prior, null, out copiedSlotNodes));

    private PersistentIntMap<string> UpdateNamedSlots(string mapId,
        NavigationMapInstance? prior, NavigationMapInstance? next, out int copiedNodes)
    {
        copiedNodes = 0;
        TryGetNamedSlot(prior, out int oldSlot);
        TryGetNamedSlot(next, out int newSlot);
        if (oldSlot == newSlot)
            return _namedSlots;
        PersistentIntMap<string> slots = _namedSlots;
        if (oldSlot >= 0)
        {
            bool found = slots.TryGetValue(oldSlot, out string owner);
            System.Diagnostics.Debug.Assert(found, "A materialized named map already indexed its live slot.");
            // A preceding map from the same snapshot can already own the recycled slot.
            if (owner == mapId)
                slots = slots.Remove(oldSlot, out copiedNodes);
        }
        if (newSlot >= 0)
        {
            slots = slots.Set(newSlot, mapId, out int copies);
            copiedNodes += copies;
        }
        return slots.Count == 0 ? PersistentIntMap<string>.Empty : slots;
    }

    private static bool TryGetNamedSlot(NavigationMapInstance? instance, out int slot)
    {
        if (instance != null && instance.IsMaterialized && instance.Map.GridName != null)
        {
            slot = instance.GridIdentity.GridIndex;
            return true;
        }
        slot = -1;
        return false;
    }
}
