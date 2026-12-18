//=======================================================================
// TransitMedium.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Motor;

/// <summary>Compares physical media only when both observations are known.</summary>
internal static class TransitMedium
{
    internal static bool Changed(TraversalMedium current, TraversalMedium previous) =>
        current != previous && current != TraversalMedium.Unknown && previous != TraversalMedium.Unknown;
}
