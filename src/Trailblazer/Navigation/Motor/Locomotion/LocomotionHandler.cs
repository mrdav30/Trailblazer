//=======================================================================
// LocomotionHandler.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Manages locomotion states and behaviors for the <see cref="NavMotor"/>.
/// </summary>
/// <remarks>
/// Finish traversal and notification before changing modules or loading a record.
/// Removing active flight, swimming or climbing control publishes a stop on the owning
/// motor after installation. Standalone handlers have no traversal boundary or observers.
/// </remarks>
public class LocomotionHandler : LocomotionHandlerBase, IRecordable
{
    #region Nested Types

    private enum LocomotionSlot
    {
        Move,
        Platform,
        Jump,
        Fall,
        Water,
        Fly,
        Climb,
        Slide
    }

    #endregion

    #region Fields

    /// <summary>
    /// Reports whether the last finalized step admitted movement control. Preparing a step leaves this unchanged.
    /// </summary>
    public bool IsInControl = true;

    private MoveLocomotion _move = null!;

    private FallLocomotion _fall = null!;

    private PlatformLocomotion _platform = null!;

    private JumpLocomotion? _jump;

    private SlideLocomotion? _slide;

    private WaterLocomotion? _water;

    private FlyLocomotion? _fly;

    private ClimbLocomotion? _climb;

    private TrailblazerWorldContext? _context;

    // Direct slot edits and whole profiles must see the same accepted medium as the motor.
    internal NavMotor? Motor { get; set; }
    internal bool TraversalInProgress { get; set; }

    internal void RequireClosedTraversal()
    {
        LocomotionProfileLifecycle.RequireClosedFrame(TraversalInProgress);
        Motor?.RequireIdleEvents();
    }

    internal override void Dispatch(in MotorNotifications notifications) => Motor?.Dispatch(notifications);

    internal override MotorSignal ActiveControl =>
        ActiveControls(Fly?.IsFlying == true, Water?.IsSwimming == true, Climb?.IsClimbing == true);

    #endregion

    #region Initialization

    /// <summary>
    /// Initializes a new handler using the default locomotion profile.
    /// </summary>
    public LocomotionHandler()
        : this(LocomotionProfile.CreateDefault()) { }

    /// <summary>
    /// Initializes a new handler from a locomotion profile.
    /// </summary>
    public LocomotionHandler(LocomotionProfile profile)
    {
        ApplyProfile(profile ?? throw new ArgumentNullException(nameof(profile)));
    }

    #endregion

    #region Properties

    internal override void RequireIdleActor()
    {
        RequireClosedTraversal();
        _context?.ThrowIfDisposed();
    }

    /// <summary>
    /// Handles general movement, including speed limits, acceleration, and velocity calculations.
    /// </summary>
    public MoveLocomotion Move => _move;

    /// <summary>
    /// Manages movement when interacting with moving platforms or surfaces.
    /// </summary>
    /// <remarks>
    /// This locomotion maintains platform velocity tracking and movement transfer states.
    /// </remarks>
    public PlatformLocomotion Platform => _platform;

    /// <summary>
    /// Controls the airborne state when a jump is executed successfully.
    /// </summary>
    /// <remarks>
    /// This locomotion governs jump height, cooldown timing, and jump force calculations.
    /// </remarks>
    public JumpLocomotion? Jump => _jump;

    /// <summary>Whether held input can still extend the current launch.</summary>
    public bool IsHoldingJump => Jump?.IsHoldingJump == true;

    /// <summary>Whether cooldown prevents a new launch.</summary>
    public bool IsCoolingDown => Jump?.IsCoolingDown == true;

    /// <summary>
    /// Handles the scout’s falling behavior when downward momentum is detected.
    /// </summary>
    /// <remarks>
    /// This locomotion tracks fall distance, applies landing impact logic, and determines if a scout is free-falling.
    /// </remarks>
    public FallLocomotion Fall => _fall;

    /// <summary>
    /// Manages movement when sliding down steep surfaces.
    /// </summary>
    /// <remarks>
    /// This locomotion determines when the scout should slide and how much control it has over movement during the slide.
    /// </remarks>
    public SlideLocomotion? Slide => _slide;

    /// <summary>
    /// Handles movement when the scout is in water, including active swimming, buoyancy, and water resistance.
    /// </summary>
    /// <remarks>
    /// This locomotion tracks liquid-medium state such as swim speed, floating and sinking behavior,
    /// dive time, and breath management.
    /// </remarks>
    public WaterLocomotion? Water => _water;

    /// <summary>
    /// Handles controlled flight while the scout is airborne.
    /// </summary>
    public FlyLocomotion? Fly => _fly;

    /// <summary>
    /// Handles climb configuration and runtime attachment state.
    /// </summary>
    public ClimbLocomotion? Climb => _climb;

    #endregion

    #region Composition

    /// <summary>
    /// Installs or replaces a locomotion instance.
    /// </summary>
    public void Install<T>(T locomotion) where T : class, ILocomotion
    {
        Replace(locomotion);
    }

    /// <summary>
    /// Replaces a locomotion instance with a new one of the same type.
    /// </summary>
    public void Replace<T>(T locomotion) where T : class, ILocomotion
    {
        ChronicleGuard.ThrowIfNull(locomotion, nameof(locomotion));

        SetLocomotion(typeof(T), locomotion);
    }

    /// <summary>
    /// Removes an optional locomotion from the handler.
    /// </summary>
    /// <returns>False for required or absent modules.</returns>
    /// <exception cref="InvalidOperationException">An installed optional module would be removed during traversal.</exception>
    public bool Remove<T>() where T : class, ILocomotion
    {
        Type type = typeof(T);
        if (type == typeof(MoveLocomotion)
            || type == typeof(PlatformLocomotion)
            || type == typeof(FallLocomotion))
        {
            return false;
        }

        ILocomotion? locomotion = GetLocomotion(type);
        if (locomotion == null)
            return false;

        SetLocomotion(type, null);
        return true;
    }

    /// <summary>
    /// Replaces the installed locomotions with a new profile.
    /// </summary>
    public void ApplyProfile(LocomotionProfile profile)
    {
        var active = ActiveControl;
        ApplyProfileCore(profile);
        Motor?.RefreshProfileContact();
        Dispatch(LostControl(active));
    }

    private void ApplyProfileCore(LocomotionProfile profile)
    {
        ChronicleGuard.ThrowIfNull(profile, nameof(profile));
        RequireClosedTraversal();

        if (_context != null)
            TrailblazerWorldContext.ThrowIfUnusable(_context);

        // A profile can mix an actor's retained slots with new modules.
        profile.Move.RequireAvailable(this);
        profile.Fall.RequireAvailable(this);
        profile.Platform.RequireAvailable(this);
        profile.Jump?.RequireAvailable(this);
        profile.Slide?.RequireAvailable(this);
        profile.Water?.RequireAvailable(this);
        profile.Fly?.RequireAvailable(this);
        profile.Climb?.RequireAvailable(this);

        PreserveMotion(profile.Move);
        PreserveMotion(profile.Fall);
        PreserveMotion(profile.Jump);
        PreserveMotion(profile.Water);
        PreserveMotion(profile.Fly);
        PreserveMotion(profile.Climb);
        InstallProfile(profile);
    }

    private void InstallProfile(LocomotionProfile profile)
    {
        ReplaceModule(Move, profile.Move);
        ReplaceModule(Fall, profile.Fall);
        ReplaceModule(Platform, profile.Platform);
        ReplaceModule(Jump, profile.Jump);
        ReplaceModule(Slide, profile.Slide);
        ReplaceModule(Water, profile.Water);
        ReplaceModule(Fly, profile.Fly);
        ReplaceModule(Climb, profile.Climb);

        _move = profile.Move;
        _fall = profile.Fall;
        _platform = profile.Platform;
        _jump = profile.Jump;
        _slide = profile.Slide;
        _water = profile.Water;
        _fly = profile.Fly;
        _climb = profile.Climb;

        BindInstalledLocomotions();
        RefreshInstalledKinds();
    }

    internal void Reinitialize(LocomotionProfile profile)
    {
        ApplyProfileCore(profile);
        // A new activation must clear even retained slots and disabled Move's accepted velocity.
        for (int index = 0; index < SlotCount; index++)
            ModuleAt(index)?.ClearState();
        Jumps.Reset();
        Forces = new LocomotionForces(this);
        IsInControl = true;
    }

    internal void BindContext(TrailblazerWorldContext context)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);
        RequireClosedTraversal();
        _context = context;
        Environment = context.Forces;
        BindInstalledLocomotions();
    }

    /// <summary>
    /// Creates a profile representing the handler's current locomotion composition.
    /// </summary>
    public LocomotionProfile ToProfile()
    {
        return new LocomotionProfile(
            Move,
            Fall,
            Platform,
            Jump,
            Slide,
            Water,
            Fly,
            Climb);
    }

    internal static LocomotionProfile BuildProfile(LocomotionKind kinds)
    {
        LocomotionKind normalizedKinds = kinds | LocomotionKind.Core;
        var builder = new LocomotionProfileBuilder(includeOptionalLocomotions: false);

        if ((normalizedKinds & LocomotionKind.Jump) != 0)
            builder.WithJump();

        if ((normalizedKinds & LocomotionKind.Slide) != 0)
            builder.WithSlide();

        if ((normalizedKinds & LocomotionKind.Water) != 0)
            builder.WithWater();

        if ((normalizedKinds & LocomotionKind.Fly) != 0)
            builder.WithFly();

        if ((normalizedKinds & LocomotionKind.Climb) != 0)
            builder.WithClimb();

        return builder.Build();
    }

    private void RefreshInstalledKinds()
    {
        InstalledKinds = LocomotionKind.Core;

        if (Jump != null)
            InstalledKinds |= LocomotionKind.Jump;

        if (Slide != null)
            InstalledKinds |= LocomotionKind.Slide;

        if (Water != null)
            InstalledKinds |= LocomotionKind.Water;

        if (Fly != null)
            InstalledKinds |= LocomotionKind.Fly;

        if (Climb != null)
            InstalledKinds |= LocomotionKind.Climb;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected override ILocomotion? GetLocomotion(Type type)
    {
        if (!TryResolveLocomotionSlot(type, out LocomotionSlot slot))
            return null;

        return GetLocomotion(slot);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private LocomotionModule? GetLocomotion(LocomotionSlot slot)
    {
        if (slot == LocomotionSlot.Move) return Move;
        if (slot == LocomotionSlot.Platform) return Platform;
        if (slot == LocomotionSlot.Jump) return Jump;
        if (slot == LocomotionSlot.Fall) return Fall;
        if (slot == LocomotionSlot.Slide) return Slide;
        if (slot == LocomotionSlot.Water) return Water;
        if (slot == LocomotionSlot.Fly) return Fly;
        return Climb;
    }

    // The private slot ordinals follow the spatial discovery order.
    private protected override LocomotionModule? ModuleAt(int index) => GetLocomotion((LocomotionSlot)index);

    private void SetLocomotion(Type type, ILocomotion? locomotion)
    {
        if (!TryResolveLocomotionSlot(type, out LocomotionSlot slot))
            throw new NotSupportedException($"Unsupported locomotion type '{type.Name}'.");

        RequireClosedTraversal();
        var module = (LocomotionModule?)locomotion;
        module?.RequireAvailable(this);
        BindLocomotion(module);
        var active = ActiveControl;
        PreserveMotion(module);
        ReplaceModule(GetLocomotion(slot), module);
        SetLocomotion(slot, module);
        RefreshInstalledKinds();
        Dispatch(LostControl(active));
    }

    internal void ResetJumpCounter()
    {
        if (Jump == null)
            Jumps.Reset();
        else
            Jump.ResetJumpCounter();
    }

    private void PreserveMotion(LocomotionModule? next)
    {
        if (next is MoveLocomotion move
            && (JumpCount > 0 || Fall?.IsFalling == true || Fly?.IsFlying == true || Climb?.IsClimbing == true || Motor?.CurrentState is { Medium: TraversalMedium.Liquid }))
            move.FrameVelocity = Move.FrameVelocity;
        if (next is FallLocomotion { IsEnabled: true } fall && Fall is { IsFalling: true } drop)
        {
            fall.IsFalling = true;
            fall.FallStart = drop.FallStart;
            fall.IsControlledDescending = drop.IsControlledDescending & fall.CanControlDescent
                & fall.ControlledDescentTerminalSpeed > Fixed64.Zero & fall.ControlledDescentDeceleration > Fixed64.Zero;
        }
        if (next is JumpLocomotion { IsEnabled: true } jump && Jump is { IsEnabled: true } previous)
            jump.Retune(previous);
        if (next is WaterLocomotion { IsEnabled: true } water && Water is { IsEnabled: true } source)
            water.Retune(source);
        if (next is FlyLocomotion { IsEnabled: true } fly && Fly is { IsFlying: true })
            fly.IsFlying = fly.CanFly;
        if (next is ClimbLocomotion { IsEnabled: true, CanClimb: true } climb && Climb is { IsClimbing: true } grip)
            climb.Retune(grip);
    }

    private static bool TryResolveLocomotionSlot(Type type, out LocomotionSlot slot)
    {
        if (type == typeof(MoveLocomotion))
        {
            slot = LocomotionSlot.Move;
            return true;
        }

        if (type == typeof(PlatformLocomotion))
        {
            slot = LocomotionSlot.Platform;
            return true;
        }

        if (type == typeof(JumpLocomotion))
        {
            slot = LocomotionSlot.Jump;
            return true;
        }

        if (type == typeof(FallLocomotion))
        {
            slot = LocomotionSlot.Fall;
            return true;
        }

        if (type == typeof(SlideLocomotion))
        {
            slot = LocomotionSlot.Slide;
            return true;
        }

        if (type == typeof(WaterLocomotion))
        {
            slot = LocomotionSlot.Water;
            return true;
        }

        if (type == typeof(FlyLocomotion))
        {
            slot = LocomotionSlot.Fly;
            return true;
        }

        if (type == typeof(ClimbLocomotion))
        {
            slot = LocomotionSlot.Climb;
            return true;
        }

        slot = default;
        return false;
    }

    private void SetLocomotion(LocomotionSlot slot, ILocomotion? locomotion)
    {
        switch (slot)
        {
            case LocomotionSlot.Move:
                _move = (MoveLocomotion)locomotion!;
                return;
            case LocomotionSlot.Platform:
                _platform = (PlatformLocomotion)locomotion!;
                return;
            case LocomotionSlot.Jump:
                _jump = locomotion as JumpLocomotion;
                return;
            case LocomotionSlot.Fall:
                _fall = (FallLocomotion)locomotion!;
                return;
            case LocomotionSlot.Slide:
                _slide = locomotion as SlideLocomotion;
                return;
            case LocomotionSlot.Water:
                _water = locomotion as WaterLocomotion;
                return;
            case LocomotionSlot.Fly:
                _fly = locomotion as FlyLocomotion;
                return;
        }

        _climb = locomotion as ClimbLocomotion;
    }

    private void BindInstalledLocomotions()
    {
        BindLocomotion(_move);
        BindLocomotion(_platform);
        BindLocomotion(_jump);
        BindLocomotion(_fall);
        BindLocomotion(_slide);
        BindLocomotion(_water);
        BindLocomotion(_fly);
        BindLocomotion(_climb);
    }

    private void BindLocomotion(ILocomotion? locomotion)
    {
        if (_context == null || locomotion == null)
            return;

        switch (locomotion)
        {
            case JumpLocomotion jump:
                jump.BindContext(_context);
                break;
            case PlatformLocomotion platform:
                platform.BindContext(_context);
                break;
            case WaterLocomotion water:
                water.BindContext(_context);
                break;
        }
    }

    #endregion

    #region Transient State Management

    /// <summary>
    /// Synchronizes locomotion states with another <see cref="LocomotionHandler"/> instance.
    /// </summary>
    /// <remarks>
    /// This ensures that all locomotion modules maintain consistent movement behavior when synchronizing states,
    /// which is useful for rollback systems or deterministic simulations.
    /// </remarks>
    /// <param name="other">The locomotion handler instance to sync with.</param>
    public void SyncTransientState(LocomotionHandler other)
    {
        if (other == null) return;
        RequireClosedTraversal();

        IsInControl = other.IsInControl;
        Jumps = other.Jumps;
        if (other.Jump == null)
            Jump?.ClearState();

        foreach (var locomotion in GetLocomotions())
        {
            if (!locomotion.IsEnabled) continue;
            ILocomotion? otherLocomotion = other.GetLocomotion(locomotion.GetType());
            if (otherLocomotion == null) continue;
            locomotion.SyncTransientState(otherLocomotion);
        }
    }

    #endregion

    #region Serialization

    internal bool HasLoadedRecord { get; set; }

    /// <inheritdoc />
    public void RecordData(IChronicler chronicler)
    {
        if (chronicler.Mode == SerializationMode.Loading)
        {
            Motor?.RequireStandalone();
            RequireClosedTraversal();
        }

        int spent = JumpCount;
        RecordValues.Look(chronicler, ref spent, "JumpCount", -1);
        ChronicleGuard.ThrowIfTrue(spent < 0, message: "Missing or invalid jump count.");
        var forces = Forces.RecordOverrides(chronicler);
        bool control = IsInControl;
        RecordValues.Look(chronicler, ref control, "IsInControl", true);
        int installedKinds = (int)InstalledKinds;
        RecordValues.Look(chronicler, ref installedKinds, "InstalledKinds", (int)LocomotionKind.All);

        // Load into fresh slots. A missing child must never inherit the live actor's hold.
        if (chronicler.Mode == SerializationMode.Saving)
        {
            RecordModules(chronicler);
            return;
        }

        var loaded = new LocomotionHandler(BuildProfile((LocomotionKind)installedKinds));
        loaded.RecordModules(chronicler);
        ChronicleGuard.ThrowIfTrue(!loaded.Platform.HasLoadedRecord, message: "Missing platform record.");
        if (loaded.Jump is { } jump)
        {
            ChronicleGuard.ThrowIfTrue(!jump.HasLoadedRecord, message: "Missing jump record.");
            ChronicleGuard.ThrowIfTrue(
                (jump.IsJumping & spent == 0) | (jump.IsHoldingJump & (!jump.IsJumping | jump.HoldDuration == Fixed64.Zero)),
                message: "Jump continuation conflicts with the spent allowance or hold window.");
            ChronicleGuard.ThrowIfTrue(jump.IsHoldingJump && _context != null && jump.JumpStartTime > _context.ElapsedTime,
                message: "The jump started after the restore clock.");
        }
        ChronicleGuard.ThrowIfTrue(loaded.Climb is { HasLoadedRecord: false }, message: "Missing climb record.");
        loaded.Jumps.Count = spent;
        loaded.IsInControl = control;
        loaded.Forces.Restore(forces);
        RestoreValidatedProfile(loaded);
    }

    internal void RestoreValidatedProfile(LocomotionHandler loaded)
    {
        InstallProfile(loaded.ToProfile());
        Jumps = loaded.Jumps;
        IsInControl = loaded.IsInControl;
        Forces.Restore(loaded.Forces);
        HasLoadedRecord = true;
    }

    private void RecordModules(IChronicler chronicler)
    {
        RecordDeep.Look(chronicler, ref _move, "Move");
        RecordDeep.Look(chronicler, ref _platform, "Platform");
        RecordOptionalLocomotion(chronicler, ref _jump, "Jump");
        RecordDeep.Look(chronicler, ref _fall, "Fall");
        RecordOptionalLocomotion(chronicler, ref _slide, "Slide");
        RecordOptionalLocomotion(chronicler, ref _water, "Water");
        RecordOptionalLocomotion(chronicler, ref _fly, "Fly");
        RecordOptionalLocomotion(chronicler, ref _climb, "Climb");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void RecordOptionalLocomotion<T>(
        IChronicler chronicler,
        ref T? locomotion,
        string id)
        where T : class, ILocomotion, IRecordable
    {
        T local = locomotion ?? null!;
        RecordDeep.Look(chronicler, ref local, id);
        locomotion = local;
    }

    #endregion
}
