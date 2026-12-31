//=======================================================================
// PersistentVoxelIndexMap.ValueEditor.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Replaces values without changing the shape of the voxel tree.</content>
internal sealed partial class PersistentVoxelIndexMap<T>
{
    /// <summary>Copies each shared path node once between snapshots.</summary>
    internal sealed class ValueEditor
    {
        private Node? _source;
        private Node? _root;
        private int _copies;

        internal ValueEditor(PersistentVoxelIndexMap<T> source) => _source = _root = source._root;

        internal void Replace(VoxelIndex key, T value)
        {
            // Fixed keys keep both trees aligned. A different reference at the
            // same position can only be a copy owned by this editor.
            Node? source = _source;
            ref Node? slot = ref _root;
            while (source != null)
            {
                if (ReferenceEquals(slot, source))
                    slot = NewNode(source.Key, source.Value, source.Left, source.Right, ref _copies);
                int order = key.CompareTo(source.Key);
                if (order == 0)
                {
                    slot!.Value = value;
                    return;
                }
                bool left = order < 0;
                source = left ? source.Left : source.Right;
                slot = ref (left ? ref slot!.Left : ref slot!.Right);
            }
            throw new System.InvalidOperationException("A value replacement requires an existing voxel.");
        }

        internal PersistentVoxelIndexMap<T> Snapshot(out int copiedNodes)
        {
            // Further edits must copy even the nodes just returned to a reader.
            _source = _root;
            copiedNodes = _copies;
            _copies = 0;
            return new PersistentVoxelIndexMap<T>(_root);
        }
    }
}
