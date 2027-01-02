//=======================================================================
// NavigationMapInstance.Baseline.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Builds default physical baselines and tracks when each dynamic slot was captured.</content>
internal sealed partial class NavigationMapInstance
{
    internal PersistentIntMap<NavigationPhysicalPage> AppendPhysicalBaselinePages(
        PersistentIntMap<NavigationPhysicalPage> pages,
        ReadOnlySpan<NavigationBaselineVoxelState> states,
        long pageVersion)
    {
        for (int i = 0; i < states.Length; i++)
        {
            if (!states[i].IsPresent && states[i].ObstacleCount == 0)
                continue;
            bool found = TryGetSlot(states[i].VoxelIndex, out int slot);
            System.Diagnostics.Debug.Assert(found);
            int pageIndex = slot / NavigationPhysicalPage.SlotCount;
            if (!pages.TryGetValue(pageIndex, out NavigationPhysicalPage? page))
            {
                page = new NavigationPhysicalPage(pageIndex, pageVersion);
                pages = pages.Set(pageIndex, page);
            }
            int offset = slot % NavigationPhysicalPage.SlotCount;
            page!.IsPresent[offset] = states[i].IsPresent;
            page.ObstacleCounts[offset] = states[i].ObstacleCount;
        }
        return pages;
    }

    internal bool TryGetDefaultBaselineSeedSlot(
        int ordinal,
        out NavigationDynamicCellSlot slot,
        out bool retain)
    {
        if ((uint)ordinal >= (uint)_dynamicSlots.Count)
        {
            slot = default;
            retain = false;
            return false;
        }
        VoxelIndex index = _dynamicSlots.GetKeyAt(ordinal);
        slot = _dynamicSlots.GetValueAt(ordinal);
        retain = _dynamicAddresses.TryGetValue(index, out _);
        return true;
    }

    internal NavigationMapInstance CreateDefaultBaselineSeed(
        long instanceVersion,
        PersistentVoxelIndexMap<NavigationDynamicCellSlot> dynamicSlots,
        PersistentIntMap<VoxelIndex> dynamicSlotIndexes)
    {
        if (!Map.DefaultCell.HasValue)
            return this;

        return new NavigationMapInstance(
            Map,
            BakeVersion,
            Overlay,
            DynamicSlotGeneration,
            dynamicSlots,
            dynamicSlotIndexes,
            _nextDynamicSlot,
            _semanticPages,
            PersistentIntMap<NavigationPhysicalPage>.Empty,
            PersistentIntMap<ulong>.Empty,
            _bakedLookup,
            _preparedMapRetainedBytes,
            default,
            baselineCapturedChangeSequence: 0,
            gridLastChangeSequence: 0,
            instanceVersion,
            SemanticVersion,
            physicalVersion: instanceVersion,
            lastBaselineAddressCount: 0,
            lastCopiedSemanticPages: LastCopiedSemanticPages,
            lastCopiedPhysicalPages: 0,
            dynamicAddresses: _dynamicAddresses);
    }

    internal NavigationMapInstance AppendDefaultBaselineStates(
        NavigationMapInstance source,
        ReadOnlySpan<NavigationBaselineVoxelState> states,
        ulong capturedChangeSequence,
        long instanceVersion)
    {
        PersistentVoxelIndexMap<NavigationDynamicCellSlot> dynamicSlots = _dynamicSlots;
        PersistentIntMap<VoxelIndex> dynamicSlotIndexes = _dynamicSlotIndexes;
        PersistentIntMap<NavigationPhysicalPage> physicalPages = _physicalPages;
        PersistentIntMap<ulong> dynamicCapturedChangeSequences =
            _dynamicBaselineCapturedChangeSequences;
        int nextDynamicSlot = _nextDynamicSlot;
        for (int i = 0; i < states.Length; i++)
        {
            NavigationBaselineVoxelState state = states[i];
            int slot = _bakedLookup.Find(state.VoxelIndex);
            if (slot < 0
                && dynamicSlots.TryGetValue(
                    state.VoxelIndex,
                    out NavigationDynamicCellSlot existing))
            {
                slot = existing.Slot;
            }
            if (slot < 0 && state.IsPresent)
            {
                if (source._dynamicSlots.TryGetValue(
                        state.VoxelIndex,
                        out NavigationDynamicCellSlot prior))
                {
                    slot = prior.Slot;
                }
                else
                {
                    slot = nextDynamicSlot++;
                }
                var added = new NavigationDynamicCellSlot(state.VoxelIndex, slot);
                dynamicSlots = dynamicSlots.Set(state.VoxelIndex, added);
                dynamicSlotIndexes = dynamicSlotIndexes.Set(slot, state.VoxelIndex);
            }
            if (slot < 0)
                continue;
            physicalPages = ApplyPhysicalState(
                physicalPages,
                slot,
                state.IsPresent,
                state.ObstacleCount,
                instanceVersion);
            if (slot >= DynamicSlotBase)
                dynamicCapturedChangeSequences = dynamicCapturedChangeSequences.Set(
                    slot,
                    capturedChangeSequence);
        }

        return new NavigationMapInstance(
            Map,
            BakeVersion,
            Overlay,
            DynamicSlotGeneration,
            dynamicSlots,
            dynamicSlotIndexes,
            nextDynamicSlot,
            _semanticPages,
            physicalPages,
            dynamicCapturedChangeSequences,
            _bakedLookup,
            _preparedMapRetainedBytes,
            default,
            baselineCapturedChangeSequence: 0,
            gridLastChangeSequence: 0,
            instanceVersion,
            SemanticVersion,
            physicalVersion: instanceVersion,
            lastBaselineAddressCount: 0,
            lastCopiedSemanticPages: LastCopiedSemanticPages,
            lastCopiedPhysicalPages: physicalPages.Count,
            dynamicAddresses: _dynamicAddresses);
    }

    internal NavigationMapInstance CompleteDefaultBaseline(
        long instanceVersion,
        bool hasSameDynamicSlots)
    {
        long dynamicSlotGeneration = hasSameDynamicSlots
            ? DynamicSlotGeneration
            : instanceVersion;
        return new NavigationMapInstance(
            Map,
            BakeVersion,
            Overlay,
            dynamicSlotGeneration,
            _dynamicSlots,
            _dynamicSlotIndexes,
            _nextDynamicSlot,
            _semanticPages,
            _physicalPages,
            _dynamicBaselineCapturedChangeSequences,
            _bakedLookup,
            _preparedMapRetainedBytes,
            default,
            baselineCapturedChangeSequence: 0,
            gridLastChangeSequence: 0,
            instanceVersion,
            SemanticVersion,
            physicalVersion: instanceVersion,
            lastBaselineAddressCount: AddressCount,
            lastCopiedSemanticPages: LastCopiedSemanticPages,
            lastCopiedPhysicalPages: _physicalPages.Count,
            dynamicAddresses: _dynamicAddresses);
    }

    internal long DefaultBaselineRetainedBytes => checked(
        200L
        + _dynamicSlots.RetainedBytes
        + _dynamicSlotIndexes.RetainedBytes
        + _physicalPages.RetainedBytes
        + ((long)_physicalPages.Count * 320L)
        + _dynamicBaselineCapturedChangeSequences.RetainedBytes);

    internal int DefaultBaselinePersistentPages => checked(
        4
        + _dynamicSlots.PersistentNodeCount
        + _dynamicSlotIndexes.PersistentNodeCount
        + (_physicalPages.PersistentNodeCount * 2)
        + _dynamicBaselineCapturedChangeSequences.PersistentNodeCount);

    private PersistentIntMap<ulong> FillDynamicBaselineCapturedChangeSequences(
        ulong capturedChangeSequence)
    {
        PersistentIntMap<ulong> result = PersistentIntMap<ulong>.Empty;
        for (int i = 0; i < _dynamicSlots.Count; i++)
            result = result.Set(
                _dynamicSlots.GetValueAt(i).Slot,
                capturedChangeSequence);
        return result;
    }

    private ulong GetBaselineCapturedChangeSequence(int slot)
    {
        if (slot < BakedSlotCount)
            return BaselineCapturedChangeSequence;
        bool found = _dynamicBaselineCapturedChangeSequences.TryGetValue(
            slot,
            out ulong capturedChangeSequence);
        System.Diagnostics.Debug.Assert(found);
        return capturedChangeSequence;
    }
}
