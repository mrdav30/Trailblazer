//=======================================================================
// NavigatorModuleSelection.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;

namespace Trailblazer.Navigation;

/// <summary>Validates the installation before binding an actor or populating its existing shell.</summary>
internal static class NavigatorModuleSelection
{
    internal static void Validate(this NavigatorModules modules) =>
        ChronicleGuard.ThrowIfArgumentOutOfRange(modules == 0 || (modules & ~NavigatorModules.All) != 0,
            (int)modules, nameof(modules));

    internal static void Record(this NavigatorModules modules, IChronicler chronicler)
    {
        // Earlier records always describe fully equipped controllers.
        var recorded = modules;
        RecordValues.Look(chronicler, ref recorded, "Modules", NavigatorModules.All);
        ChronicleGuard.ThrowIfTrue(recorded != modules, message: "The saved modules must match the configured Navigator.");
    }
}
