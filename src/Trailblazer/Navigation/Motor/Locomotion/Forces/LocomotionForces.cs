//=======================================================================
// LocomotionForces.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Resolves an actor's independent overrides against its world's published forces.</summary>
/// <remarks>Unbound handlers use the built-in defaults. Edit overrides outside prepared motion.
/// Replacing a locomotion module preserves both choices.</remarks>
public sealed class LocomotionForces : IRecordable
{
    private readonly LocomotionHandlerBase? _owner;
    private Fixed64? _gravity;
    private Fixed64? _limit;

    /// <summary>Creates unbound overrides that inherit the built-in defaults.</summary>
    public LocomotionForces() { }

    internal LocomotionForces(LocomotionHandlerBase owner) => _owner = owner;

    internal Fixed64 Gravity => _gravity ?? _owner?.Environment?.Current.Gravity ?? WorldForces.DefaultGravityForce;

    internal Fixed64? Limit => HasTerminalVelocityOverride ? _limit
        : _owner?.Environment is WorldForces world ? world.Current.Limit : WorldForces.DefaultTerminalVelocity;

    /// <summary>Gets the effective downward acceleration or overrides its nonnegative magnitude.</summary>
    public Fixed64 GravityForce
    {
        get
        {
            _owner?.Environment?.EnsureAvailable();
            return Gravity;
        }
        set
        {
            _owner?.RequireForceChange();
            ChronicleGuard.ThrowIfArgument(value < Fixed64.Zero, nameof(value));
            _gravity = value;
        }
    }

    /// <summary>Gets whether the actor overrides gravity.</summary>
    public bool HasGravityForceOverride => _gravity.HasValue;

    /// <summary>Gets or overrides ordinary downward speed in units per second. Zero stops descent.
    /// Set null for explicitly uncapped fall. Call <see cref="ClearTerminalVelocityOverride"/> to inherit.</summary>
    public Fixed64? TerminalVelocity
    {
        get
        {
            _owner?.Environment?.EnsureAvailable();
            return Limit;
        }
        set
        {
            _owner?.RequireForceChange();
            ChronicleGuard.ThrowIfArgument(value < Fixed64.Zero, nameof(value));
            _limit = value;
            HasTerminalVelocityOverride = true;
        }
    }

    /// <summary>Gets whether the actor has a fixed limit or explicitly uncapped fall.</summary>
    public bool HasTerminalVelocityOverride { get; private set; }

    /// <summary>Resumes tracking the world's gravity without changing the speed limit.</summary>
    public void ClearGravityForceOverride()
    {
        _owner?.RequireForceChange();
        _gravity = null;
    }

    /// <summary>Resumes tracking the world's speed limit without changing gravity.</summary>
    public void ClearTerminalVelocityOverride()
    {
        _owner?.RequireForceChange();
        HasTerminalVelocityOverride = false;
        _limit = null;
    }

    internal void Restore(LocomotionForces loaded)
    {
        _gravity = loaded._gravity;
        _limit = loaded._limit;
        HasTerminalVelocityOverride = loaded.HasTerminalVelocityOverride;
    }

    // Populate a separate record so missing deep entries cannot silently inherit the target's overrides.
    internal LocomotionForces RecordOverrides(IChronicler chronicler)
    {
        var forces = chronicler.Mode == SerializationMode.Loading ? new LocomotionForces() : this;
        RecordDeep.Look(chronicler, ref forces, "Forces");
        ChronicleGuard.ThrowIfTrue(!forces._recorded, message: "Missing actor forces.");
        return forces;
    }

    private bool _recorded;

    /// <summary>Records explicit override choices independently of the active world's values.</summary>
    public void RecordData(IChronicler chronicler)
    {
        int schema = 1;
        bool? gravity = HasGravityForceOverride;
        bool? limit = HasTerminalVelocityOverride;
        var pair = (Gravity: _gravity.GetValueOrDefault(), Limit: HasTerminalVelocityOverride ? _limit : Fixed64.Zero);
        RecordValues.Look(chronicler, ref schema, "SchemaVersion", 0);
        RecordValues.Look(chronicler, ref gravity, "HasGravityOverride", null);
        RecordValues.Look(chronicler, ref limit, "HasTerminalVelocityOverride", null);
        WorldForces.RecordPair(chronicler, ref pair, "GravityForce", "TerminalVelocity", "Uncapped");
        if (chronicler.Mode == SerializationMode.Loading)
        {
            _owner?.RequireForceChange();
            ChronicleGuard.ThrowIfTrue(schema != 1 | !gravity.HasValue | !limit.HasValue
                | (!gravity.GetValueOrDefault() & pair.Gravity != Fixed64.Zero)
                | (!limit.GetValueOrDefault() & pair.Limit != Fixed64.Zero), message: "Invalid force overrides.");
            _gravity = gravity.GetValueOrDefault() ? pair.Gravity : null;
            HasTerminalVelocityOverride = limit.GetValueOrDefault();
            _limit = pair.Limit;
        }
        _recorded = true;
    }
}
