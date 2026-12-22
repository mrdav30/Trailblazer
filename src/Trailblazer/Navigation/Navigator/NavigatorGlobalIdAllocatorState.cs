//=======================================================================
// NavigatorGlobalIdAllocatorState.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using SwiftCollections;

namespace Trailblazer.Navigation;

/// <summary>
/// Allocates deterministic navigator ids for one Trailblazer world context.
/// </summary>
internal sealed class NavigatorGlobalIdAllocatorState
{
    // All binding changes run in host command order. Never enumerate the set to choose an ID.
    private readonly SwiftHashSet<Guid> _live = new();
    private ulong _nextId;

    internal void Reserve(Guid id)
    {
        ChronicleGuard.ThrowIfTrue(id == Guid.Empty || !_live.Add(id),
            message: "An actor ID must be nonempty and unique in this context.");
    }

    internal void Release(Guid id) => _live.Remove(id);

    internal Guid Create()
    {
        // Distinct counters give distinct IDs, so at most Count + 1 probes.
        // Exhaustion fails before wrapping into the same sequence.
        Guid id;
        do
        {
            id = Encode(checked(++_nextId));
        } while (_live.Contains(id));

        return id;
    }

    private static Guid Encode(ulong next)
    {
        return new Guid(
            unchecked((int)next),
            unchecked((short)(next >> 32)),
            unchecked((short)(next >> 48)),
            (byte)'T',
            (byte)'R',
            (byte)'A',
            (byte)'I',
            (byte)'L',
            (byte)'B',
            (byte)'L',
            (byte)'Z');
    }

    internal void Reset()
    {
        // Reset restarts generation. Only an actor ending its lifetime releases its ID.
        _nextId = 0;
    }
}
