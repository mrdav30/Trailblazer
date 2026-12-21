//=======================================================================
// NavigatorModules.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Navigation;

/// <summary>Selects the independent modules installed on a Navigator. Choose at least one.</summary>
[Flags]
public enum NavigatorModules : byte
{
    /// <summary>Acquire routes and supply guided intent.</summary>
    Steering = 1,
    /// <summary>Integrate locomotion from intent and physical evidence.</summary>
    Motor = 2,
    /// <summary>Resolve facing and queued turns.</summary>
    Turning = 4,
    /// <summary>Install the default controller with all three modules.</summary>
    All = Steering | Motor | Turning
}
