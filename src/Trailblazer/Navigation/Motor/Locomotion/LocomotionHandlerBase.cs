//=======================================================================
// LocomotionHandlerBase.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Trailblazer.Navigation.Motor;

/// <summary>Provides the same module discovery and transient reset operations in both dimensions.</summary>
public abstract class LocomotionHandlerBase
{
    private protected LocomotionHandlerBase() => Forces = new LocomotionForces(this);

    /// <summary>Gets this actor's gravity and ordinary fall speed overrides.</summary>
    public LocomotionForces Forces { get; private protected set; }

    internal WorldForces? Environment { get; private protected set; }

    internal abstract void RequireIdleActor();

    // Capture the stop signals that could apply before replacement detaches the old slots.
    // A successful retune can retain control, so only publish what actually ended.
    internal abstract MotorSignal ActiveControl { get; }
    internal abstract void Dispatch(in MotorNotifications notifications);

    private protected static MotorSignal ActiveControls(bool flying, bool swimming, bool climbing) =>
        (flying ? MotorSignal.StopFlight : MotorSignal.None)
        | (swimming ? MotorSignal.StopSwim : MotorSignal.None)
        | (climbing ? MotorSignal.StopClimb : MotorSignal.None);

    internal MotorNotifications LostControl(MotorSignal previous) => new() { Signals = previous & ~ActiveControl };

    // The actor keeps its allowance even when a profile has no Jump module.
    internal JumpAllowance Jumps;

    /// <summary>Gets the number of launches spent since the actor last regained support.</summary>
    public int JumpCount => Jumps.Count;

    /// <summary>
    /// Gets the currently installed locomotion kinds.
    /// </summary>
    public LocomotionKind InstalledKinds { get; private protected set; }

    // Both handlers validate all incoming slots before retiring any live state.
    private protected void ReplaceModule(LocomotionModule? current, LocomotionModule? next)
    {
        if (ReferenceEquals(current, next))
            return;
        current?.Detach();
        if (next != null)
            next.Owner = this;
    }

    private protected abstract ILocomotion? GetLocomotion(Type type);

    // Each dimension keeps its published order. A missing slot does not shift later modules.
    private protected const int SlotCount = 8;
    private protected abstract LocomotionModule? ModuleAt(int index);

    /// <summary>Returns installed modules in the handler's stable traversal order, including disabled modules.</summary>
    public IEnumerable<ILocomotion> GetLocomotions()
    {
        for (int index = 0; index < SlotCount; index++)
            if (ModuleAt(index) is { } module)
                yield return module;
    }

    /// <summary>
    /// Gets whether a built-in locomotion kind is installed.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Has(LocomotionKind kind)
    {
        return (InstalledKinds & kind) == kind;
    }

    /// <summary>
    /// Gets whether a built-in locomotion type is installed.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Has<T>() where T : class, ILocomotion
    {
        return TryGet<T>(out _);
    }

    /// <summary>
    /// Attempts to retrieve an installed locomotion by type.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGet<T>([NotNullWhen(true)] out T? locomotion) where T : class, ILocomotion
    {
        locomotion = GetLocomotion(typeof(T)) as T;
        return locomotion != null;
    }

    /// <summary>
    /// Retrieves an installed locomotion by type or throws if it is not installed.
    /// </summary>
    public T Require<T>() where T : class, ILocomotion
    {
        if (TryGet<T>(out T? locomotion))
            return locomotion;

        throw new InvalidOperationException($"{typeof(T).Name} is not installed on this locomotion handler.");
    }

    /// <summary>
    /// Clears the transient state for the locomotion component of the specified type, if it is enabled.
    /// </summary>
    /// <remarks>This method has no effect if the specified locomotion component is not present or is not enabled.</remarks>
    /// <typeparam name="T">The type of locomotion component for which to clear transient state. Must implement the ILocomotion interface.</typeparam>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearTransientState<T>() where T : ILocomotion
    {
        RequireIdleActor();
        var locomotion = GetLocomotion(typeof(T));
        if (locomotion != null && locomotion.IsEnabled)
            locomotion.ClearTransientState();
    }

    /// <summary>
    /// Clears the transient state of all enabled locomotion modules.
    /// </summary>
    /// <remarks>
    /// This method resets movement states without altering locomotion configurations,
    /// ensuring a clean reset of position, velocity, and state-based properties.
    /// </remarks>
    public void ClearAllTransientState()
    {
        RequireIdleActor();
        // Avoid allocating a discovery iterator.
        for (int index = 0; index < SlotCount; index++)
            if (ModuleAt(index) is ILocomotion { IsEnabled: true } locomotion)
                locomotion.ClearTransientState();
    }
}
