using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;

namespace Trailblazer.Benchmarks;

/// <summary>A headless Navigator with horizontal ground support and no collision solver.</summary>
internal class BenchmarkNavigator : Navigator
{
    private readonly TrailblazerWorldContext _worldContext;
    private readonly Vector3d _initialRoot;
    private readonly NavigationAgentProfile _profile;
    private readonly Guid _identity;

    internal BenchmarkNavigator(
        TrailblazerWorldContext context,
        Vector3d foot,
        NavigationAgentProfile profile,
        int index)
    {
        _worldContext = context;
        _initialRoot = foot + Vector3d.Up * profile.Shape.RootToFootOffsetY;
        _profile = profile;
        _identity = new Guid(index + 1, 0, 0, new byte[8]);
    }

    // Reset/setup are deliberately outside timing: every measurement starts with
    // the same pose, motor state, input, and occupancy instead of drifting off-map.
    internal void PrepareFrame(bool observeDirectChecks = false)
    {
        Reset();
        Setup(_worldContext, _initialRoot, _profile, globalId: _identity);
        Initialize(new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            SurfaceLevel = _initialRoot.Y - _profile.Shape.RootToFootOffsetY,
            GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
        });
        if (observeDirectChecks)
        {
            // Replace the fresh peer before applying an order or restoring a record.
            _steering.UnbindNavigator(this);
            _steering = new ObservedSteering(_worldContext);
            _steering.BindNavigator(this);
        }
    }

    internal static int SimulateWithDirectChecks(
        TrailblazerWorldContext context, BenchmarkNavigator[] agents, Span<byte> observations)
    {
        context.Simulate();
        int count = 0;
        for (int i = 0; i < agents.Length; i++)
        {
            BenchmarkNavigator agent = agents[i];
            var steering = (ObservedSteering)agent.Steering;
            steering.BeginObservation();
            agent.Simulate();
            if (!observations.IsEmpty)
                observations[i] = steering.Observed;
            count += steering.Observed;
            agent.LateSimulate();
        }
        return count;
    }

    private sealed class ObservedSteering(TrailblazerWorldContext context) : NavSteering(context)
    {
        private readonly NavigationWorkMeter _meter = context.Pathing.ImmediateRayWorkspace.WorkMeter;

        internal byte Observed { get; private set; }

        internal void BeginObservation()
        {
            // A paused actor skips FindTargetDirection entirely.
            Observed = 0;
            _meter.Reset(default);
        }

        protected override Vector3d FindTargetDirection(
            Vector3d position, out NavigationTransitionInstruction? pendingTransition)
        {
            // Direct admission and periodic checks have run. Sampling the guide
            // or checking the motor step can now reuse this same workspace.
            if (_meter.IsGuideSampleBridge)
                throw new InvalidOperationException("Guide sampling preceded the direct check observation.");
            Observed = _meter.TraceIntervals > 0 ? (byte)1 : (byte)0;
            return base.FindTargetDirection(position, out pendingTransition);
        }
    }

    public override void CheckTrekCondition()
    {
        _position.Y = _initialRoot.Y;
        SetGroundContact(FootPosition.Y, Vector3d.Up);
    }
}
