using System;
using FixedMathSharp;
using Gravitas;
using Gravitas.Queries;
using GridForge.Configuration;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DSupportBudgetTests
{
    private static readonly PhysicsQueryBudget Ample = new(8192, 8192, 8192);

    [Theory]
    [InlineData(PhysicsRuntimeMode.ThreeD)]
    [InlineData(PhysicsRuntimeMode.Both)]
    [InlineData(PhysicsRuntimeMode.Mixed)]
    public void SynchronousSupportUsesTheNativeIndexButBoundedSupportRequiresPure3D(PhysicsRuntimeMode mode)
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        fixture.Gravitas.Settings.RuntimeMode = mode;
        using var actor = fixture.CreateActor(carrierIdResolver: _ => 71);
        var navigator = actor.Navigator;
        fixture.Step(actor);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(71, navigator.Motor!.Handler.Platform.ActivePlatform!.Value.Id);

        navigator.ConfigureSupportQueryBudget(Ample, new PhysicsQueryScratch(128, 16));
        fixture.Step(actor);
        Assert.Equal(actor.Body.Position3d, navigator.Position);
        if (mode == PhysicsRuntimeMode.ThreeD)
        {
            Assert.Equal(PhysicsQueryExecutionStatus.Completed, navigator.LastSupportQueryExecutionStatus);
            Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
            Assert.True(navigator.LastSupportQueryWork!.Value.Geometry > 0);
        }
        else
        {
            Assert.Equal(PhysicsQueryExecutionStatus.UnsupportedRuntimeMode, navigator.LastSupportQueryExecutionStatus);
            Assert.Equal(default(PhysicsQueryWork), navigator.LastSupportQueryWork);
            Assert.Equal(NavigationSupportStatus.Unavailable, navigator.SupportStatus);
            Assert.Null(navigator.Motor.CurrentState.GroundState);
            Assert.Null(navigator.Motor.Handler.Platform.ActivePlatform);
        }

        navigator.ClearSupportQueryBudget();
        fixture.Step(actor);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Null(navigator.LastSupportQueryExecutionStatus);
        Assert.Equal(71, navigator.Motor.Handler.Platform.ActivePlatform!.Value.Id);
    }

    [Fact]
    public void IncompleteProbesDiscardPartialContactsAndRecoverAtTheExactBudget()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        var size = new Vector3d(Fixed64.Two, Fixed64.FromFraction(1, 8), Fixed64.Two);
        var upper = fixture.AddBox(fixture.StartFoot - Vector3d.Up * Fixed64.Quarter, size, layer: 0);
        fixture.AddBox(fixture.StartFoot - Vector3d.Up * Fixed64.FromFraction(3, 8), size, layer: 0);
        int resolutions = 0;
        using var actor = fixture.CreateActor(carrierIdResolver: owner =>
        {
            Assert.Same(upper, owner);
            resolutions++;
            return 71;
        });
        var navigator = actor.Navigator;
        var scratch = new PhysicsQueryScratch(128, 2);
        navigator.ConfigureSupportQueryBudget(Ample, scratch);
        fixture.Step(actor);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        var used = navigator.LastSupportQueryWork!.Value;
        var exact = new PhysicsQueryBudget(used.Discovery, used.Candidates, used.Geometry);

        // Final certification can run out even after both candidates have been sampled.
        var incomplete = Fail(new(used.Discovery - 1, used.Candidates, used.Geometry));
        Assert.Equal(used.Geometry, incomplete.Geometry);
        Fail(new(used.Discovery, used.Candidates - 1, used.Geometry));
        var partial = Fail(new(used.Discovery, used.Candidates, used.Geometry - 1));
        Assert.InRange(partial.Geometry, 1UL, used.Geometry - 1);
        Fail(exact, new PhysicsQueryScratch(0, 2));
        Fail(exact, new PhysicsQueryScratch(128, 1));

        navigator.ConfigureSupportQueryBudget(exact, scratch);
        fixture.Step(actor);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(used, navigator.LastSupportQueryWork);
        Assert.Equal(2, resolutions);
        Assert.Equal(71, navigator.Motor!.Handler.Platform.ActivePlatform!.Value.Id);

        PhysicsQueryWork Fail(PhysicsQueryBudget budget, PhysicsQueryScratch? limited = null)
        {
            navigator.ConfigureSupportQueryBudget(budget, limited ?? scratch);
            fixture.Step(actor);
            Assert.Equal(limited == null ? PhysicsQueryExecutionStatus.WorkBudgetExceeded
                : PhysicsQueryExecutionStatus.ScratchCapacityExceeded, navigator.LastSupportQueryExecutionStatus);
            Assert.Equal(NavigationSupportStatus.Unavailable, navigator.SupportStatus);
            Assert.Equal(actor.Body.Position3d, navigator.Position);
            Assert.Equal(1, resolutions);
            Assert.Null(navigator.Motor!.CurrentState.GroundState);
            Assert.Null(navigator.Motor.Handler.Platform.ActivePlatform);
            return navigator.LastSupportQueryWork!.Value;
        }
    }

    [Fact]
    public void BoundedSupport_ShouldCommitTheBatchAndReleaseTheCarrierDuringRepeatedExhaustion()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using GravitasNavigatorActor actor = fixture.CreateActor(carrierIdResolver: _ => 71);
        using GravitasNavigatorActor other = fixture.CreateActor(fixture.EndRoot);
        var navigator = actor.Navigator;
        var scratch = new PhysicsQueryScratch(128, 16);
        Assert.Equal(NavigationSupportStatus.NotApplicable, navigator.SupportStatus);
        Assert.Throws<ArgumentNullException>(() => navigator.ConfigureSupportQueryBudget(Ample, null!));
        navigator.ConfigureSupportQueryBudget(Ample, scratch);
        other.Navigator.ConfigureSupportQueryBudget(Ample, scratch);
        Assert.Throws<InvalidOperationException>(() => navigator.Motor!.Simulate(new TrekRequest(), out _, out _, out _));
        fixture.Prepare(actor, other);
        Assert.Throws<InvalidOperationException>(() => navigator.ConfigureSupportQueryBudget(default, scratch));
        Assert.Throws<InvalidOperationException>(navigator.ClearSupportQueryBudget);
        fixture.Resolve(actor, other);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(NavigationSupportStatus.Found, other.Navigator.SupportStatus);
        Assert.Equal(PhysicsQueryExecutionStatus.Completed, navigator.LastSupportQueryExecutionStatus);
        PhysicsQueryWork work = Assert.IsType<PhysicsQueryWork>(navigator.LastSupportQueryWork);
        Assert.True(work.Geometry > 0);
        Assert.Equal(71, navigator.Motor!.Handler.Platform.ActivePlatform!.Value.Id);

        navigator.ConfigureSupportQueryBudget(new PhysicsQueryBudget(work.Discovery, work.Candidates, work.Geometry), scratch);
        fixture.Step(actor, other);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(work, navigator.LastSupportQueryWork);

        fixture.SupportTransform!.LocalPosition += Vector3d.Right * Fixed64.Quarter;
        navigator.ConfigureSupportQueryBudget(new PhysicsQueryBudget(Ample.DiscoveryLimit, Ample.CandidateLimit, work.Geometry - 1), scratch);
        Assert.Null(navigator.LastSupportQueryExecutionStatus);
        Assert.Null(navigator.LastSupportQueryWork);
        Assert.Equal(71, navigator.Motor.Handler.Platform.ActivePlatform!.Value.Id);
        navigator.Motor.Handler.Forces.GravityForce = Fixed64.One;
        for (int frame = 0; frame < 3; frame++)
        {
            Vector3d previous = navigator.Position;
            fixture.Step(actor, other);
            Assert.Equal(actor.Body.Position3d, navigator.Position);
            Assert.Equal(previous.X, navigator.Position.X);
            if (frame > 0)
            {
                // Gravity still requests descent. The physical floor can block it even
                // when the separate support query has no budget left to report it.
                Assert.True(actor.NavigatorRequestedPosition.Y < previous.Y);
                Assert.Equal(previous.Y, navigator.Position.Y);
            }

            Assert.Equal(NavigationSupportStatus.Unavailable, navigator.SupportStatus);
            Assert.Equal(PhysicsQueryExecutionStatus.WorkBudgetExceeded, navigator.LastSupportQueryExecutionStatus);
            Assert.InRange(navigator.LastSupportQueryWork!.Value.Geometry, 1UL, work.Geometry - 1);
            Assert.True(navigator.Motor.IsInGas);
            Assert.Null(navigator.Motor.CurrentState.GroundState);
            Assert.Null(navigator.Motor.Handler.Platform.ActivePlatform);
            Assert.False(navigator.Motor.TraversalInProgress);
            Assert.Equal(NavigationSupportStatus.Found, other.Navigator.SupportStatus);
            Assert.Equal(other.Body.Position3d, other.Navigator.Position);
        }

        navigator.ConfigureSupportQueryBudget(Ample, scratch);
        fixture.Step(actor, other);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(PhysicsQueryExecutionStatus.Completed, navigator.LastSupportQueryExecutionStatus);
        Assert.Equal(71, navigator.Motor.Handler.Platform.ActivePlatform!.Value.Id);

        fixture.DeactivateSupport();
        fixture.Step(actor, other);
        Assert.Equal(NavigationSupportStatus.NoSupport, navigator.SupportStatus);
        Assert.Equal(PhysicsQueryExecutionStatus.Completed, navigator.LastSupportQueryExecutionStatus);
        Assert.True(navigator.Motor.IsInGas);
        Assert.Null(navigator.Motor.CurrentState.GroundState);
        Assert.Null(navigator.Motor.Handler.Platform.ActivePlatform);

        navigator.ClearSupportQueryBudget();
        Assert.Null(navigator.LastSupportQueryExecutionStatus);
        Assert.Null(navigator.LastSupportQueryWork);
        fixture.Step(actor, other);
        Assert.Equal(NavigationSupportStatus.NoSupport, navigator.SupportStatus);
        Assert.Null(navigator.LastSupportQueryExecutionStatus);
        Assert.Null(navigator.LastSupportQueryWork);

        other.Navigator.Reset();
        Assert.Equal(NavigationSupportStatus.NotApplicable, other.Navigator.SupportStatus);
        Assert.Null(other.Navigator.LastSupportQueryExecutionStatus);
        Assert.Null(other.Navigator.LastSupportQueryWork);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(2, true)]
    public void UnrepresentableProbeInputsShouldCommitTheAcceptedPose(int elevation, bool bounded)
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        // At a zero foot height the origin fits but the query radius extends past MaxValue.
        // Above zero, the origin itself overflows before reaching the query.
        var position = new Vector3d(Fixed64.Half, elevation == 0 ? Fixed64.Half : (Fixed64)elevation, Fixed64.Half);
        var profile = fixture.Profile;
        if (elevation < 0)
        {
            // The two offsets cancel, but the intermediate world foot lies below the scalar range.
            var shape = new KinematicBodyShape(profile.Shape.Radius, profile.Shape.Height, Fixed64.MaxValue);
            profile = new NavigationAgentProfile(shape, profile.MaxStepUp, profile.MaxDropDown,
                profile.AllowedMedia, profile.Capabilities);
        }
        using GravitasNavigatorActor actor = fixture.CreateActor(position, profile: profile, supportProbeOffset: Fixed64.MaxValue);
        if (bounded)
            actor.Navigator.ConfigureSupportQueryBudget(Ample, new PhysicsQueryScratch(128, 16));

        fixture.Step(actor);

        Assert.Equal(position, actor.Body.Position3d);
        Assert.Equal(actor.Body.Position3d, actor.Navigator.Position);
        Assert.Equal(NavigationSupportStatus.Unavailable, actor.Navigator.SupportStatus);
        Assert.Equal(bounded ? PhysicsQueryExecutionStatus.Unrepresentable : (PhysicsQueryExecutionStatus?)null,
            actor.Navigator.LastSupportQueryExecutionStatus);
        Assert.Equal(bounded ? default(PhysicsQueryWork) : (PhysicsQueryWork?)null, actor.Navigator.LastSupportQueryWork);
    }

    [Fact]
    public void BoundedSupportWaitsForTheNextPhysicsViewAfterAGridChange()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = fixture.CreateActor(carrierIdResolver: _ => 71);
        var navigator = actor.Navigator;
        navigator.ConfigureSupportQueryBudget(Ample, new PhysicsQueryScratch(128, 16));
        fixture.Step(actor);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);

        fixture.Prepare(actor);
        fixture.Gravitas.LateSimulate();
        Assert.True(fixture.Trailblazer.World.TryAddGrid(
            new GridConfiguration(new Vector3d(16, 16, 16), new Vector3d(20, 20, 20)), out _));
        navigator.LateSimulate();
        fixture.Trailblazer.LateSimulate();

        Assert.Equal(PhysicsQueryExecutionStatus.WorldNotReady, navigator.LastSupportQueryExecutionStatus);
        Assert.Equal(default(PhysicsQueryWork), navigator.LastSupportQueryWork);
        Assert.Equal(NavigationSupportStatus.Unavailable, navigator.SupportStatus);
        Assert.Null(navigator.Motor!.CurrentState.GroundState);
        Assert.Null(navigator.Motor.Handler.Platform.ActivePlatform);
        Assert.Equal(actor.Body.Position3d, navigator.Position);

        fixture.Step(actor);
        Assert.Equal(PhysicsQueryExecutionStatus.Completed, navigator.LastSupportQueryExecutionStatus);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(71, navigator.Motor.Handler.Platform.ActivePlatform!.Value.Id);
    }

    [Fact]
    public void SteeringCallback_ShouldNotChangeTheSupportPolicyDuringPrepare()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using GravitasNavigatorActor actor = fixture.CreateActor();
        var navigator = actor.Navigator;
        navigator.ConfigureSupportQueryBudget(Ample, new PhysicsQueryScratch(128, 16));
        navigator.Steering!.CanPathfind = false;
        int invalidPaths = 0;
        navigator.Steering.Events.OnInvalidPath += () =>
        {
            Assert.False(navigator.Motor!.TraversalInProgress);
            Assert.Throws<InvalidOperationException>(navigator.Simulate);
            Assert.Throws<InvalidOperationException>(navigator.ClearSupportQueryBudget);
            Assert.Equal(NavigationProfileReplacementStatus.UnsafeLifecycle,
                navigator.TryReplaceNavigationProfile(default, Ample, new PhysicsQueryScratch(0, 0),
                    out var clearanceStatus, out var clearanceWork));
            Assert.Null(clearanceStatus);
            Assert.Equal(default(PhysicsQueryWork), clearanceWork);
            invalidPaths++;
        };
        navigator.ApplyGuidedTrekRequest(fixture.CreateQuery());

        fixture.Step(actor);

        Assert.Equal(1, invalidPaths);
        Assert.Equal(PhysicsQueryExecutionStatus.Completed, navigator.LastSupportQueryExecutionStatus);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(actor.Body.Position3d, navigator.Position);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnmaterializableNativeWitness_ShouldNeverGroundTheNavigator(bool bounded)
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addNavigation: false);
        Fixed64 edge = (Fixed64)int.MaxValue;
        Fixed64 span = Fixed64.Two;
        Assert.True(fixture.Trailblazer.World.TryAddGrid(new GridConfiguration(
            new Vector3d(-span, edge - (Fixed64)10, -span), new Vector3d(span, edge, span)), out _));
        var box = fixture.AddBox(new Vector3d(Fixed64.Zero, Fixed64.MaxValue - Fixed64.Two, Fixed64.Zero),
            new Vector3d(8, 6, 8), layer: 0);
        // Keep the actor below the box. Only the offset probe starts inside its upper half.
        var root = new Vector3d(Fixed64.Zero, Fixed64.MaxValue - Fixed64.FromFraction(15, 2), Fixed64.Zero);
        using GravitasNavigatorActor actor = fixture.CreateActor(root, supportProbeOffset: Fixed64.FromFraction(49, 8));
        var scratch = new PhysicsQueryScratch(128, 16);
        if (bounded)
            actor.Navigator.ConfigureSupportQueryBudget(Ample, scratch);

        fixture.Step(actor);

        Assert.Equal(root, actor.Navigator.Position);
        Assert.Equal(actor.Body.Position3d, actor.Navigator.Position);
        Assert.True(actor.Navigator.Motor!.IsInGas);
        Assert.Equal(NavigationSupportStatus.Unavailable, actor.Navigator.SupportStatus);
        Assert.Null(actor.Navigator.Motor.CurrentState.GroundState);
        Assert.Equal(bounded ? PhysicsQueryExecutionStatus.Completed : (PhysicsQueryExecutionStatus?)null,
            actor.Navigator.LastSupportQueryExecutionStatus);

        // The probe itself completed. Its native anchor remains authoritative even though
        // the adapter cannot materialize a world-space ground height from it.
        Vector3d probe = root + Vector3d.Up * Fixed64.FromFraction(45, 8);
        var query = new Physics3DSupportQuery(actor.Body.Collider, probe, Fixed64.Quarter,
            Vector3d.Up, Fixed64.Quarter, Fixed64.MinIncrement, actor.Navigator.SupportLayers);
        var status = fixture.Gravitas.Query3D.QuerySupport(query, Ample, scratch, out var hit, out _);
        Assert.Equal(PhysicsQueryExecutionStatus.Completed, status);
        Physics3DHit witness = Assert.IsType<Physics3DSupportHit>(hit).Hit;
        Assert.Same(box, witness.Collider);
        Assert.Equal(Vector3d.Up, witness.Normal);
        Assert.False(witness.TryGetPoint(out _));
    }
}
