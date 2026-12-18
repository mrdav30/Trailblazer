//=======================================================================
// LocomotionModule.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>A built-in locomotion module belongs to one handler at a time.</summary>
public abstract class LocomotionModule : ILocomotion
{
    private protected LocomotionModule() { }

    internal LocomotionHandlerBase? Owner;
    private protected bool _isEnabled = true;

    /// <summary>Disabling a module clears its transient state.</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetEnabled(value);
    }

    private protected virtual void SetEnabled(bool enabled)
    {
        _isEnabled = enabled;
        if (!enabled)
            ClearState();
    }

    // Spatial modules that stage a launch or carrier transfer must stay installed and enabled
    // consistently through acceptance. Direct population can change enablement too.
    private protected void RequireClosedSpatialTraversal() =>
        ((LocomotionHandler?)Owner)?.RequireClosedTraversal();

    // Nested loads use fresh slots, so a live controller's modules never need direct population.
    private protected void RequireSpatialLoad()
    {
        var handler = (LocomotionHandler?)Owner;
        handler?.Motor?.RequireStandalone();
        handler?.RequireClosedTraversal();
    }

    internal virtual void ClearState() => this.ClearTransientState();

    internal virtual void Detach()
    {
        ClearState();
        Owner = null;
    }

    internal virtual void RequireAvailable(LocomotionHandlerBase handler) =>
        ChronicleGuard.ThrowIfTrue(Owner != null && Owner != handler,
            message: "This module belongs to another handler. Use CreateForActor().");

    /// <summary>Records module configuration and continuation for one actor.</summary>
    public abstract void RecordData(IChronicler chronicler);
}
