//=======================================================================
// GuidedSpeed.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Trailblazer.Navigation.Motor;

namespace Trailblazer.Navigation;

/// <summary>Applies a host's frame-local speed choice at the steering-to-motor boundary.</summary>
internal static class GuidedSpeed
{
    internal static void RequireModules(NavigatorModules modules)
    {
        const NavigatorModules required = NavigatorModules.Steering | NavigatorModules.Motor;
        ChronicleGuard.ThrowIfTrue((modules & required) != required,
            message: "Selecting a guided speed requires both steering and a motor.");
    }

    internal static void RequireActive(NavigatorModules modules, bool active)
    {
        RequireModules(modules);
        ChronicleGuard.ThrowIfTrue(!active, message: "Start a trek before changing its speed.");
    }

    internal static TrekSpeed Select<T>(Func<T, TrekSpeed, TrekSpeed> select, T heading, TrekSpeed requested,
        NavigatorFrame frame, TrailblazerWorldContext context) where T : struct, IEquatable<T>
    {
        // An occupied anchor can still require commitment, but has no direction to evaluate.
        if (heading.Equals(default(T)))
            return requested;
        var speed = select(heading, requested);
        frame.Validate(context);
        return speed;
    }
}
