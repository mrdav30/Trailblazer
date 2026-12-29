//=======================================================================
// INavigationPayloadEntry.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Compares an exact request against the key already stored on the immutable payload.</summary>
internal interface INavigationPayloadEntry<TKey> where TKey : struct
{
    bool Matches(in TKey key);
}
