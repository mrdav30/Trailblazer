using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using static Trailblazer.Benchmarks.Pathing.NavigationCrowdScene;

namespace Trailblazer.Benchmarks.Pathing;

/// <summary>Replays complete Scheduled Navigator trips through the last committed arrival.</summary>
internal static class NavigationCrowdCapture
{
    private sealed class Walker(TrailblazerWorldContext context, Fixed64 surface) : Navigator(context), ISteeringNeighbor
    {
        // LocalSteering reads velocity once per accepted group contribution.
        // This counts peers influencing the calculation, not raw broad-phase hits.
        internal int Contributions;
        Vector3d ISteeringNeighbor.Velocity
        {
            get
            {
                Contributions++;
                return Velocity;
            }
        }

        public override void CheckTrekCondition() => SetGroundContact(surface, Vector3d.Up);
    }

    internal static int Run(string selection, int repetitions)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(repetitions);
        Console.WriteLine("CROWD_RUNTIME " + JsonSerializer.Serialize(new
        {
            runtime = Environment.Version.ToString(),
            Stopwatch.Frequency,
            core = typeof(Navigator).Assembly.Location,
            selection,
            repetitions
        }));
        if (selection == "sparse")
            return NavigationSparseGateCapture.Run(repetitions);
        if (selection == "identical")
            return NavigationIdenticalOrdersCapture.Run(repetitions);

        foreach (var scene in Scenes(selection))
        {
            object expected = null, expectedWarm = null;
            for (int i = 0; i < repetitions; i++)
            {
                int run = i + 1;
                long before = GC.GetAllocatedBytesForCurrentThread();
                long setup = Stopwatch.GetTimestamp();
                using var context = TrailblazerWorldContext.CreateOwned(settings: scene.Settings());
                var orders = scene.Publish(context);
                long setupTicks = Stopwatch.GetTimestamp() - setup;
                long setupBytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Console.WriteLine("CROWD_SETUP " + JsonSerializer.Serialize(new { scene, run, setupTicks, setupBytes }));

                Replay(context, scene, orders, run, false, ref expected);
                if (!scene.TwoFloors)
                    Replay(context, scene, orders, run, true, ref expectedWarm);
            }
        }
        return 0;
    }

    private static IEnumerable<NavigationCrowdScene> Scenes(string selection)
    {
        foreach (PathAlgorithm algorithm in new[] { PathAlgorithm.AStar, PathAlgorithm.FlowField })
        {
            switch (selection)
            {
                case "gate":
                    foreach (int count in new[] { 64, 128 })
                    {
                        yield return new("gate", algorithm, count);
                        yield return new("gate", algorithm, count, ZeroWeights: true);
                    }
                    break;
                case "edits":
                    yield return new("exact", algorithm, 64);
                    yield return new("distant", algorithm, 64);
                    yield return new("closed", algorithm, 64);
                    yield return new("closed", algorithm, 64, HoldReader: true);
                    yield return new("reopened", algorithm, 64);
                    yield return new("reopened", algorithm, 64, HoldReader: true);
                    break;
                case "pursuit":
                    yield return new("pursuit", algorithm, 64);
                    break;
                case "wall":
                    if (algorithm == PathAlgorithm.FlowField)
                        yield return new("wall", algorithm, 100);
                    break;
                case "wide":
                    if (algorithm == PathAlgorithm.FlowField)
                    {
                        yield return new("wide", algorithm, 1000, ZeroWeights: true);
                        yield return new("wide", algorithm, 1000, ZeroWeights: true, NearFirst: true);
                    }
                    break;
                default:
                    throw new ArgumentException("Choose gate, edits, pursuit, wall, wide, sparse or identical.");
            }
        }
    }

    private static void Replay(TrailblazerWorldContext context, NavigationCrowdScene scene, PathQuery[] orders,
        int run, bool warm, ref object expected)
    {
        var aStar = context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        var flow = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        bool star = scene.Algorithm == PathAlgorithm.AStar;
        var diagnostics = star ? aStar.AcquisitionDiagnostics : flow.AcquisitionDiagnostics;
        Walker[] agents = [];
        NavigationGuideLease? heldPath = null;
        NavigationFlowFieldLease? heldField = null;
        try
        {
            long publicationTicks = 0, publicationBytes = 0;
            if (scene.TwoFloors)
            {
                bool reopen = scene.Name == "reopened";
                if (reopen)
                    scene.Edit(context);
                for (int i = 0; i < orders.Length; i++)
                {
                    NavigationGuideLease? path = null;
                    NavigationFlowFieldLease? field = null;
                    var status = star ? context.Guides.RequestGuide(orders[i], out path)
                        : context.Guides.RequestFlowField(orders[i], out field);
                    if (status != NavigationGuideStatus.Success)
                        throw new InvalidOperationException($"Priming {scene.Name} actor {i}: {status}");
                    // The first walker starts left of the gate. Keep its original
                    // guide through the entire trip in the held-reader control.
                    if (scene.HoldReader && i == 0)
                    {
                        heldPath = path;
                        heldField = field;
                    }
                    else
                    {
                        path?.Dispose();
                        field?.Dispose();
                    }
                }
                if (scene.Name != "exact")
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    long start = Stopwatch.GetTimestamp();
                    scene.Edit(context, reopen);
                    publicationTicks = Stopwatch.GetTimestamp() - start;
                    publicationBytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    if (scene.HoldReader)
                        Require((heldPath?.Status ?? heldField?.Status) == NavigationGuideStatus.Stale,
                            "The original reader survived a gate edit.");
                }
            }

            long activationBefore = GC.GetAllocatedBytesForCurrentThread();
            long activationStart = Stopwatch.GetTimestamp();
            agents = new Walker[orders.Length];
            for (int i = 0; i < agents.Length; i++)
            {
                var q = orders[i];
                var unit = agents[i] = new Walker(context, q.Start.Position.Y);
                unit.Activate(new TrekCondition
                {
                    Medium = TraversalMedium.Solid,
                    GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
                }, q.Start.Position + Vector3d.Up * q.Agent.Shape.RootToFootOffsetY, q.Agent,
                    FixedQuaternion.FromDirection(Vector3d.Right), globalId: new Guid(i + 1, 0, 0, new byte[8]),
                    modules: NavigatorModules.Motor | NavigatorModules.Steering);
                unit.Steering.BrakingPower = (Fixed64)64;
                unit.Steering.WaypointTolerance = default;
                if (scene.ZeroWeights)
                    unit.Steering.BehaviorWeights = default;
                unit.Steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
                var move = unit.Motor.Handler.Move;
                move.MaxGroundAcceleration = (Fixed64)1024;
                move.MaxSidewaysSpeed = move.MaxBackwardsSpeed = (Fixed64)4;
                move.Speeds = TrekSpeeds.FromMaximum((Fixed64)4);
            }

            long activationTicks = Stopwatch.GetTimestamp() - activationStart;
            long activationBytes = GC.GetAllocatedBytesForCurrentThread() - activationBefore;
            var trip = new Trip(scene, agents, orders);
            long builds = diagnostics.BuildStarts, hits = diagnostics.CacheCheckoutHits;
            long shares = diagnostics.SharedFollowerCheckouts, nodes = diagnostics.ExpandedNodes;
            long edges = diagnostics.EvaluatedEdges, candidates = diagnostics.EndpointCandidates;
            trip.Drive(context);
            var replay = new
            {
                trip.Hash,
                trip.Frames,
                trip.FirstGuide,
                trip.Holds,
                trip.Waits,
                trip.Reversals,
                trip.CapacityFrames,
                trip.Replacements,
                capacityActors = trip.Capacity.Count(affected => affected),
                overlaps = trip.Overlaps(),
                builds = diagnostics.BuildStarts - builds,
                hits = diagnostics.CacheCheckoutHits - hits,
                shares = diagnostics.SharedFollowerCheckouts - shares,
                nodes = diagnostics.ExpandedNodes - nodes,
                edges = diagnostics.EvaluatedEdges - edges,
                candidates = diagnostics.EndpointCandidates - candidates,
                contributions = agents.Sum(unit => (long)unit.Contributions),
                distinct = trip.Positions.Distinct().Count(),
                trip.PeakReaderBytes,
                trip.PeakCacheBytes
            };
            expected ??= replay;
            if (!expected.Equals(replay))
                throw new InvalidOperationException($"Divergent {scene} replay {run}: {expected} vs {replay}");
            Console.WriteLine("CROWD_TRIP " + JsonSerializer.Serialize(new
            {
                scene,
                run,
                phase = scene.TwoFloors ? "primed" : warm ? "repeat" : "cold",
                activationTicks,
                activationBytes,
                publicationTicks,
                publicationBytes,
                trip.SubmitTicks,
                trip.SubmitBytes,
                replay,
                timing = trip.Timing(),
                starts = trip.Starts,
                arrivals = trip.Arrivals,
                trip.FrameTicks,
                trip.FrameBytes,
                trip.Moving
            }));
        }
        finally
        {
            foreach (var unit in agents)
                unit?.Reset();
            heldPath?.Dispose();
            heldField?.Dispose();
        }
        Require(aStar.ActiveLeaseCount == 0 && flow.ActiveLeaseCount == 0
            && aStar.ReservedPayloadBytes == 0 && flow.ReservedPayloadBytes == 0
            && context.Guides.Scheduler.RetainedDescriptorBytes == 0 && context.Guides.Scheduler.RetainedFlowProofBytes == 0
            && context.Guides.Scheduler.RetainedRequestCount == 0, "Crowd left outstanding work.");
    }

    private sealed class Trip(NavigationCrowdScene scene, Walker[] units, PathQuery[] orders)
    {
        internal readonly bool[] Capacity = new bool[units.Length];
        internal readonly int[] Starts = new int[units.Length];
        internal readonly int[] Arrivals = new int[units.Length];
        internal readonly Vector3d[] Positions = units.Select(unit => unit.Position).ToArray();
        private readonly Vector3d[] _previousStep = new Vector3d[units.Length];
        internal readonly List<long> FrameTicks = new(), FrameBytes = new();
        internal readonly List<int> Moving = new();
        internal long Hash = 17, PeakReaderBytes, PeakCacheBytes;
        internal long SubmitTicks, SubmitBytes;
        internal int Frames, FirstGuide, Holds, Waits, Reversals, CapacityFrames, Replacements;
        private int _done;

        internal void Drive(TrailblazerWorldContext context)
        {
            var aStar = context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
            var flow = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
            // Keep the initial order call separate so D5 timings start at the
            // world step. Subsequent pursuit commands are part of live frames.
            long submitBefore = GC.GetAllocatedBytesForCurrentThread();
            long submitStart = Stopwatch.GetTimestamp();
            Submit(1);
            SubmitTicks = Stopwatch.GetTimestamp() - submitStart;
            SubmitBytes = GC.GetAllocatedBytesForCurrentThread() - submitBefore;
            for (int frame = 1; frame <= 8192 && _done < units.Length; frame++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                if (scene.Name == "pursuit" && frame is 17 or 33 or 49)
                    Submit(frame);
                context.Simulate();
                for (int i = 0; i < units.Length; i++)
                {
                    int actor = FirstFrameOrder(frame, i);
                    if (!scene.Wide || Arrivals[actor] == 0)
                        units[actor].Simulate();
                }
                for (int i = 0; i < units.Length; i++)
                    if (!scene.Wide || Arrivals[i] == 0)
                        units[i].LateSimulate();
                context.LateSimulate();
                long ticks = Stopwatch.GetTimestamp() - start;
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                FrameTicks.Add(ticks);
                FrameBytes.Add(bytes);
                PeakReaderBytes = Math.Max(PeakReaderBytes, aStar.LeasedBytes + aStar.ReservedPayloadBytes
                    + flow.LeasedBytes + flow.ReservedPayloadBytes);
                PeakCacheBytes = Math.Max(PeakCacheBytes, aStar.CachedBytes + flow.CachedBytes);
                Observe(frame);
                Frames = frame;
            }
            Require(_done == units.Length, $"{scene}: {_done}/{units.Length} arrived in {Frames} frames");
            int stationary = scene.TwoFloors && scene.Name != "exact" ? 16 : 0;
            Require(Starts.Count(start => start == 0) == stationary, $"Unexpected stationary actors in {scene}.");
        }

        // Keep the pair check outside the frame. Wide walkers disappear on
        // arrival, so their last poses do not form a simultaneous crowd.
        internal int? Overlaps()
        {
            if (scene.Wide)
                return null;
            Fixed64 diameter = Fixed64.Two * orders[0].Agent.Shape.Radius;
            int pairs = 0;
            for (int i = 0; i < Positions.Length; i++)
                for (int j = 0; j < i; j++)
                {
                    Vector3d delta = Positions[i] - Positions[j];
                    if (Vector3d.Dot(delta, delta) < diameter * diameter)
                        pairs++;
                }
            return pairs;
        }

        internal object Timing()
        {
            long[] sorted = FrameTicks.Order().ToArray();
            int tail = FrameTicks.IndexOf(sorted[(Frames * 99 - 1) / 100]);
            int peak = FrameTicks.IndexOf(sorted[^1]);
            return new
            {
                total = FrameTicks.Sum(),
                bytes = FrameBytes.Sum(),
                median = sorted[(Frames - 1) / 2],
                p95 = sorted[(Frames * 95 - 1) / 100],
                p99 = FrameTicks[tail],
                p99Frame = tail + 1,
                p99Moving = Moving[tail],
                peak = FrameTicks[peak],
                peakFrame = peak + 1,
                peakBytes = FrameBytes[peak]
            };
        }

        // The first prepare requests tickets. Move the nearest origin to the
        // front for that turn only, without renumbering any actor.
        private int FirstFrameOrder(int frame, int i) =>
            scene.NearFirst && frame == 1 && i <= 991 ? (i == 0 ? 991 : i - 1) : i;

        private void Submit(int frame)
        {
            for (int i = 0; i < units.Length; i++)
            {
                int actor = FirstFrameOrder(frame, i);
                var unit = units[actor];
                var q = orders[actor];
                if (frame != 1)
                {
                    var goal = q.End.Position + Vector3d.Forward * (frame == 33 ? Fixed64.Two : Fixed64.One);
                    q = new PathQuery(new NavigationEndpoint(unit.FootPosition, q.Start.MapId),
                        new NavigationEndpoint(goal, q.End.MapId), q.Agent, q.AreaPolicy, q.Traversal,
                        q.Algorithm, q.Budget, q.AllowTransitions);
                    Replacements++;
                }
                unit.ApplyGuidedTrekRequest(q, TrekSpeed.Fast, groupId: scene.Wide ? -1 : 7);
            }
        }

        private void Observe(int frame)
        {
            int moving = 0;
            for (int i = 0; i < units.Length; i++)
            {
                if (scene.Wide && Arrivals[i] != 0)
                    continue;
                var unit = units[i];
                var steering = unit.Steering;
                Vector3d position = unit.Position;
                if (FirstGuide == 0 && steering.HasNavigationGuidance)
                    FirstGuide = frame;
                if (steering.IsAwaitingGuidance)
                    Waits++;
                if (steering.LastAcquisitionStatus == NavigationGuideStatus.CapacityExceeded)
                {
                    Capacity[i] = true;
                    CapacityFrames++;
                }
                if (position != Positions[i])
                {
                    moving++;
                    if (Starts[i] == 0)
                        Starts[i] = frame;
                    Vector3d step = position - Positions[i];
                    if (Vector3d.Dot(step, _previousStep[i]) < Fixed64.Zero)
                        Reversals++;
                    _previousStep[i] = step;
                    if (Positions[i].X < scene.Barrier && position.X >= scene.Barrier)
                    {
                        bool primary = FixedMath.Abs(position.Z - scene.Opening) <= Fixed64.Half;
                        bool bypass = scene.TwoFloors && position.Z >= (Fixed64)11 - Fixed64.Half;
                        Require((scene.Name != "closed" && primary) || bypass
                            || (scene.Wall && position.Z >= (Fixed64)95), "Walker crossed a sealed part of the wall.");
                    }
                    Positions[i] = position;
                }
                else if (Starts[i] > 0 && !steering.IsAtDestination && !steering.IsAwaitingGuidance)
                    Holds++;

                if (steering.IsAtDestination && Arrivals[i] == 0)
                {
                    Arrivals[i] = frame;
                    _done++;
                }
                unchecked
                {
                    Hash = ((Hash * 31 + position.X.m_rawValue) * 31 + position.Y.m_rawValue) * 31 + position.Z.m_rawValue;
                    Hash = ((Hash * 31 + Starts[i]) * 31 + Arrivals[i]) * 31 + (steering.IsAwaitingGuidance ? 1 : 0);
                }
                if (scene.Wide && Arrivals[i] != 0)
                    unit.Reset();
            }
            Moving.Add(moving);
        }
    }
}
