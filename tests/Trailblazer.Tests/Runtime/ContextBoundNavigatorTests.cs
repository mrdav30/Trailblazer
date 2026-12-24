using System;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Grids;
using SwiftCollections;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.MovementGroups;
using Trailblazer.Tests.Navigation;
using Xunit;

namespace Trailblazer.Tests.Worlds;

[Collection("PathingCollection")]
public sealed class ContextBoundNavigatorTests : IDisposable
{
    public void Dispose()
    {
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Setup_WithContext_ShouldAssignDeterministicIdsPerContext()
    {
        using TrailblazerWorldContext contextA = CreateContextWithGrid();
        using TrailblazerWorldContext contextB = CreateContextWithGrid();

        var contextAFirst = new TestNavigator(contextA);
        var contextASecond = new TestNavigator(contextA);
        var contextBFirst = new TestNavigator(contextB);
        var contextBSecond = new TestNavigator(contextB);

        contextAFirst.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        contextASecond.Setup(new Vector3d(1, 0, 0), PathTestFactory.DefaultNavigationProfile);
        contextBFirst.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        contextBSecond.Setup(new Vector3d(1, 0, 0), PathTestFactory.DefaultNavigationProfile);

        contextBFirst.GlobalId.Should().Be(contextAFirst.GlobalId);
        contextBSecond.GlobalId.Should().Be(contextASecond.GlobalId);
        contextAFirst.GlobalId.Should().NotBe(contextASecond.GlobalId);
    }

    [Fact]
    public void SetupAndRotationDelta_ShouldRejectExplicitZeroBeforePublishingPose()
    {
        using TrailblazerWorldContext context = CreateContextWithGrid();
        var navigator = new TestNavigator(context);
        var unbound = new TestNavigator();
        var profile = PathTestFactory.DefaultNavigationProfile;
        Assert.Throws<ArgumentException>(() => unbound.Setup(context, Vector3d.Right, profile, FixedQuaternion.Zero));
        unbound.Context.Should().BeNull();
        Assert.Throws<ArgumentException>(() => navigator.Setup(Vector3d.Right, profile, FixedQuaternion.Zero));
        navigator.Position.Should().Be(Vector3d.Zero);
        navigator.Setup(Vector3d.Zero, profile);
        navigator.Initialize(new TrekCondition());
        Assert.Throws<ArgumentException>(() => navigator.ApplyRotationDelta(FixedQuaternion.Zero));
        navigator.LateSimulate();
        navigator.Rotation.Should().Be(FixedQuaternion.Identity);
        navigator.Forward.Should().Be(Vector3d.Forward);
    }

    [Fact]
    public void SetupAndActivate_ContextOverloads_ShouldBindBeforeInitializing()
    {
        using TrailblazerWorldContext context = CreateContextWithGrid();
        var setupNavigator = new TestNavigator();
        var activeNavigator = new TestNavigator();

        setupNavigator.Setup(context, Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        activeNavigator.Activate(
            context,
            new TrekCondition(),
            new Vector3d(1, 0, 0),
            PathTestFactory.DefaultNavigationProfile);

        setupNavigator.Context.Should().BeSameAs(context);
        setupNavigator.IsActive.Should().BeFalse();
        setupNavigator.Position.Should().Be(Vector3d.Zero);
        activeNavigator.Context.Should().BeSameAs(context);
        activeNavigator.IsActive.Should().BeTrue();
    }

    [Fact]
    public void ContextResetRestartsGenerationButSkipsLiveActors()
    {
        using TrailblazerWorldContext contextA = CreateContextWithGrid();
        using TrailblazerWorldContext contextB = CreateContextWithGrid();

        var originalA = new TestNavigator(contextA);
        var originalB = new TestNavigator(contextB);
        originalA.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        originalB.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);

        Guid originalAId = originalA.GlobalId;
        Guid originalBId = originalB.GlobalId;

        contextA.Reset();

        var replayA = new TestNavigator(contextA);
        var nextB = new TestNavigator(contextB);
        replayA.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        nextB.Setup(new Vector3d(1, 0, 0), PathTestFactory.DefaultNavigationProfile);

        replayA.GlobalId.Should().NotBe(originalAId);
        replayA.GlobalId.Should().Be(nextB.GlobalId);
        nextB.GlobalId.Should().NotBe(originalBId);

        originalA.Reset();
        contextA.Reset();
        var released = new TestNavigator(contextA);
        released.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        released.GlobalId.Should().Be(originalAId);
    }

    [Fact]
    public void Setup_WithoutContext_ShouldThrow()
    {
        var navigator = new TestNavigator();

        navigator.Invoking(n => n.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile))
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*context*");
    }

    [Fact]
    public void Reset_ShouldDeregisterFromBoundContextWorld()
    {
        using TrailblazerWorldContext contextA = CreateContextWithGrid();

        var navigator = new TestNavigator(contextA);
        navigator.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        navigator.Initialize(new TrekCondition());

        ScanNavigatorCount(contextA, Vector3d.Zero).Should().Be(1);

        navigator.Reset();

        ScanNavigatorCount(contextA, Vector3d.Zero).Should().Be(0);
    }

    [Fact]
    public void MovementGroups_WithSameGroupId_ShouldStayContextLocal()
    {
        using TrailblazerWorldContext contextA = CreateContextWithGrid();
        using TrailblazerWorldContext contextB = CreateContextWithGrid();
        var contextASession = new MovementGroupSession { GroupId = 7 };
        var contextBSession = new MovementGroupSession { GroupId = 7 };
        var contextBProbe = new MovementGroupSession { GroupId = 7 };
        Guid contextAOwner = Guid.NewGuid();
        Guid contextBOwner = Guid.NewGuid();
        Vector3d destination = new(5, 0, 0);

        contextA.Navigation.MovementGroups.Prewarm(
            contextASession,
            contextAOwner,
            destination,
            Vector3d.Zero,
            Fixed64.One);
        contextB.Navigation.MovementGroups.Prewarm(
            contextBSession,
            contextBOwner,
            destination,
            Vector3d.Zero,
            Fixed64.One);

        contextB.Navigation.MovementGroups.FindNeighbor(
                contextBProbe,
                contextAOwner,
                destination,
                contextB.FrameCount)
            .Should()
            .BeNull();
        contextB.Navigation.MovementGroups.FindNeighbor(
                contextBProbe,
                contextBOwner,
                destination,
                contextB.FrameCount)
            .Should()
            .NotBeNull();
    }

    private static TrailblazerWorldContext CreateContextWithGrid()
    {
        return PathTestFactory.CreateContextWithGrid(
            new Vector3d(-4, -4, -4),
            new Vector3d(16, 8, 8));
    }

    private static int ScanNavigatorCount(TrailblazerWorldContext context, Vector3d position)
    {
        var results = new SwiftList<ISteeringNeighbor>();
        var scratch = new GridScanScratch();
        GridScanManager.ScanRadiusInto<ISteeringNeighbor>(
            context.World,
            position,
            Fixed64.One,
            results,
            scratch);

        return results.Count;
    }
}
