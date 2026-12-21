//=======================================================================
// GuidedMedia.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <summary>Restricts guided movement to media supported by the actor's traversal abilities.</summary>
internal static class GuidedMedia
{
    internal static TraversalMedia For(TraversalMedia allowed, TraversalCapability capabilities)
    {
        if ((capabilities & TraversalCapability.Fly) == 0)
            allowed &= ~TraversalMedia.Gas;
        if ((capabilities & TraversalCapability.Swim) == 0)
            allowed &= ~TraversalMedia.Liquid;
        return allowed;
    }
}
