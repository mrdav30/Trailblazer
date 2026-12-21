//=======================================================================
// NavigationStepOutcome.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation;

/// <summary>Describes the displacement of one committed step. Route progress is checked separately.</summary>
public enum NavigationStepOutcome : byte
{
    /// <summary>No step has been committed since initialization, reset or restore.</summary>
    None,
    /// <summary>The requested point was accepted, including an intentional hold.</summary>
    Accepted,
    /// <summary>The request asked for travel but the body stayed at the start.</summary>
    Blocked,
    /// <summary>The accepted point lies strictly inside the requested segment.</summary>
    Clipped,
    /// <summary>The body left the requested segment, including overshoot or reverse motion.</summary>
    Deflected
}
