using System;
using System.Collections.Generic;
using Chronicler.Diagnostics;
using FixedMathSharp;
using FluentAssertions;
using GridForge;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Storage;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Heightmaps;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

[Collection("TrailblazerLoggerCollection")]
public sealed class NavigatorOccupancyDiagnosticsTests : IDisposable
{
    private static readonly Guid SharedOccupancyId =
        new("30000000-0000-0000-0000-000000000001");
    private readonly DiagnosticLevel _originalMinimumLevel = TrailblazerLogger.MinimumLevel;
    private readonly Action<DiagnosticLevel, string, string> _originalLogHandler = TrailblazerLogger.LogHandler;

    public NavigatorOccupancyDiagnosticsTests()
    {
        TestWorld.Setup();
        TestWorld.World.TryAddGrid(
            new GridConfiguration(new Vector3d(-4, -4, -4), new Vector3d(8, 8, 8)),
            out _).Should().BeTrue();
    }

    public void Dispose()
    {
        TrailblazerLogger.MinimumLevel = _originalMinimumLevel;
        TrailblazerLogger.LogHandler = _originalLogHandler;
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void StationaryNavigatorRetiresItsActualTicketAcrossOverlayHoleAndReveal()
    {
        Vector3d start = Vector3d.Up * PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY;
        TestNavigator navigator = CreateNavigator(start, SharedOccupancyId);
        (VoxelGrid bank, Voxel old) = TestRequire.GridAndVoxelAt(TestWorld.Context, start);
        (_, Voxel independent) = TestRequire.GridAndVoxelAt(TestWorld.Context, start + Vector3d.Right);
        bank.TryAddVoxelOccupant(independent, navigator).Should().BeTrue();
        var layer = new GridConfiguration(Vector3d.Zero, Vector3d.Zero, layout: new GridLayout(GridStorageKind.Sparse));
        TestWorld.World.TryRegisterGrid(new GridRegistrationDefinition(layer, "replacement", 1),
            out ushort slot).Should().BeTrue();
        navigator.LateSimulate();
        GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().Equal(independent.WorldIndex);
        old.IsOccupied.Should().BeFalse();
        navigator.LastCommittedCell.Should().BeNull();

        object hole = SerializationUtility.SerializeRecord(navigator, useMemoryPack: false);
        navigator.AddPositionDelta(Vector3d.Right * 2);
        navigator.LateSimulate();
        SerializationUtility.PopulateRecord(navigator, hole, useMemoryPack: false);
        Assert.Equal(start, navigator.Position);
        Assert.Null(navigator.LastCommittedCell);
        GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().Equal(independent.WorldIndex);

        VoxelGrid bridge = TestWorld.World.ActiveGrids[slot];
        bridge.TryAddVoxel(default(VoxelIndex), out Voxel? cell).Should().BeTrue();
        navigator.LateSimulate();
        navigator.Occupancy.Index.Should().Be(cell!.WorldIndex);
        GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should()
            .BeEquivalentTo(new[] { independent.WorldIndex, cell.WorldIndex });
        TestWorld.World.TryRemoveGrid(slot).Should().BeTrue();
        navigator.LateSimulate();
        navigator.Occupancy.Index.Should().Be(old.WorldIndex);
        independent.IsOccupied.Should().BeTrue();
        navigator.Reset();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void BlockedLoadPreservesLiveMotionAndTicketUntilRestoreCanSucceed(bool memoryPack)
    {
        NavigatorTests.PublishGraphLine(bakeVersion: 1);
        Vector3d saved = Vector3d.Up * PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY;
        TestNavigator navigator = CreateNavigator(saved, SharedOccupancyId);
        (VoxelGrid grid, Voxel destination) = TestRequire.GridAndVoxelAt(TestWorld.Context, saved);
        (_, Voxel shell) = TestRequire.GridAndVoxelAt(TestWorld.Context, saved + Vector3d.Right);
        object record = SerializationUtility.SerializeRecord(navigator, memoryPack);
        navigator.AddPositionDelta(Vector3d.Right);
        navigator.LateSimulate();
        var committed = navigator.LastCommittedCell;
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, shell.WorldIndex, out var original));
        var token = TestWorld.World.AllocateObstacleToken();
        Assert.True(grid.TryAddObstacle(destination, token));
        int entries = 0;
        navigator.CommittedCellChanged += _ => entries++;
        navigator.ConstrainTestMotionToSurface(Fixed64.Zero);
        navigator.Simulate();
        navigator.AddPositionDelta(Vector3d.Right);

        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(navigator, record, memoryPack));
        Assert.Equal(saved + Vector3d.Right, navigator.Position);
        Assert.Equal(committed, navigator.LastCommittedCell);
        Assert.True(grid.TryGetVoxelOccupant(shell, original, out var owner));
        Assert.Same(navigator, owner);
        navigator.LateSimulate();
        Assert.Equal(saved + Vector3d.Right * 2, navigator.Position);
        Assert.Equal(1, entries);

        Assert.True(grid.TryAddVoxelOccupant(shell, navigator, out var hostTicket));
        Assert.True(grid.TryRemoveObstacle(destination, token));
        SerializationUtility.PopulateRecord(navigator, record, memoryPack);
        Assert.Equal(saved, navigator.Position);
        Assert.Equal(destination.Index, navigator.LastCommittedCell!.Value.Address.Index);
        Assert.Equal(1, entries);
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, destination.WorldIndex, out _));
        Assert.True(grid.TryGetVoxelOccupant(shell, hostTicket, out owner));
        Assert.Same(navigator, owner);
        navigator.Reset();
        Assert.Empty(GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator));
    }

    [Fact]
    public void AmbiguousOverlapRetainsInsideTicketButReleasesOnExitUntilResolutionResumes()
    {
        NavigatorTests.PublishGraphLine(bakeVersion: 1);
        Vector3d start = Vector3d.Up * PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY;
        TestNavigator navigator = CreateNavigator(start, SharedOccupancyId);
        navigator.LateSimulate();
        var committed = navigator.LastCommittedCell;
        object record = SerializationUtility.SerializeRecord(navigator, useMemoryPack: false);
        (VoxelGrid grid, Voxel origin) = TestRequire.GridAndVoxelAt(TestWorld.Context, start);
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, origin.WorldIndex, out var ticket));
        var hex = new GridConfiguration(Vector3d.Zero, Vector3d.Zero, topologyKind: GridTopologyKind.HexPrism,
            topologyMetrics: GridTopologyMetrics.Hex((Fixed64)2, Fixed64.One, HexOrientation.PointyTop));
        Assert.True(TestWorld.World.TryAddGrid(hex, out ushort slot));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(navigator, record, useMemoryPack: false));
        int entries = 0;
        navigator.CommittedCellChanged += _ => entries++;
        navigator.LateSimulate();
        Assert.True(grid.TryGetVoxelOccupant(origin, ticket, out _));
        Assert.Equal(committed, navigator.LastCommittedCell);
        navigator.AddPositionDelta(Vector3d.Right);
        navigator.LateSimulate();
        Assert.Empty(GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator));
        Assert.Equal(0, entries);
        Assert.True(TestWorld.World.TryRemoveGrid(slot));
        navigator.LateSimulate();
        Assert.Single(GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator));
        navigator.Reset();
    }

    [Fact]
    public void ThrowingWarningDuringRejectedGroundProjectionStillRetiresExitedTicket()
    {
        Vector3d ground = Vector3d.Up * PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY;
        TestNavigator navigator = CreateNavigator(ground + Vector3d.Up * (Fixed64)3, SharedOccupancyId);
        (VoxelGrid grid, Voxel destination) = TestRequire.GridAndVoxelAt(TestWorld.Context, ground);
        Assert.True(grid.TryAddObstacle(destination, TestWorld.World.AllocateObstacleToken()));
        HeightmapSurface surface = HeightmapSurface.FromHeights("Ground", new Fixed64[1, 1], Vector3d.Zero,
            Fixed64.One, new HeightmapCompression(Fixed64.Zero, Fixed64.One));
        Assert.True(TestWorld.Context.Heightmaps.Register(surface, (Fixed64)(-4), (Fixed64)4));
        navigator.ConfigureHeightmapGrounding(HeightmapGroundingMode.SurfaceLevelAndPosition);
        TrailblazerLogger.MinimumLevel = DiagnosticLevel.Warning;
        TrailblazerLogger.LogHandler = (_, message, _) => throw new InvalidOperationException(message);
        Assert.Throws<InvalidOperationException>(() => navigator.ApplyHeightmapGrounding());
        Assert.Equal(ground, navigator.Position);
        Assert.Empty(GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator));
        navigator.Reset();
    }

    [Fact]
    public void FailedInitialAndProjectedOccupancyRegistrations_ShouldEmitExactDiagnostics()
    {
        var messages = new List<string>();
        TrailblazerLogger.MinimumLevel = DiagnosticLevel.Info;
        TrailblazerLogger.LogHandler = (_, message, _) => messages.Add(message);
        Guid sharedId = SharedOccupancyId;
        Fixed64 footOffset = PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY;
        var start = new Vector3d(Fixed64.Zero, footOffset, Fixed64.Zero);
        var incumbent = TestRequire.RegisterHostBody(TestWorld.Context, start, sharedId);
        CreateNavigator(start, sharedId).Reset();

        var projected = CreateNavigator(
            new Vector3d(Fixed64.Zero, (Fixed64)3 + footOffset, Fixed64.Zero), sharedId);
        HeightmapSurface surface = HeightmapSurface.FromHeights(
            "Ground",
            new Fixed64[1, 1] { { Fixed64.Zero } },
            Vector3d.Zero,
            Fixed64.One,
            new HeightmapCompression(Fixed64.Zero, Fixed64.One));
        TestWorld.Context.Heightmaps.Register(surface, (Fixed64)(-4), (Fixed64)4)
            .Should().BeTrue();
        projected.ConfigureHeightmapGrounding(HeightmapGroundingMode.SurfaceLevelAndPosition);
        projected.ApplyHeightmapGrounding().Should().BeTrue();

        messages.Should().HaveCount(3);
        messages.Should().OnlyContain(message =>
            message.Contains($"Navigator {sharedId} failed to register occupancy", StringComparison.Ordinal));
        messages.Should().ContainSingle(message => message.Contains("position (0, 3.25, 0)", StringComparison.Ordinal));
        messages.Should().ContainSingle(message => message.Contains("voxel (4, 7, 4)", StringComparison.Ordinal));
        GridOccupantManager.GetOccupiedIndices(TestWorld.World, incumbent).Should().ContainSingle();
        GridOccupantManager.GetOccupiedIndices(TestWorld.World, projected).Should().BeEmpty();
    }

    [Fact]
    public void MovingWithinRegisteredVoxel_ShouldPreserveTicketWithoutRegistrationFailure()
    {
        Vector3d start = new(Fixed64.Zero,
            PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY, Fixed64.Zero);
        TestNavigator navigator = CreateNavigator(start, SharedOccupancyId);
        (_, Voxel voxel) = TestRequire.GridAndVoxelAt(TestWorld.Context, start);
        GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, voxel.WorldIndex,
            out OccupantTicket originalTicket).Should().BeTrue();
        var messages = new List<string>();
        TrailblazerLogger.MinimumLevel = DiagnosticLevel.Info;
        TrailblazerLogger.LogHandler = (_, message, _) => messages.Add(message);

        try
        {
            navigator.AddPositionDelta(Vector3d.Right * Fixed64.FromFraction(1, 8));
            navigator.LateSimulate();

            navigator.Position.Should().Be(start + Vector3d.Right * Fixed64.FromFraction(1, 8));
            GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, voxel.WorldIndex,
                out OccupantTicket currentTicket).Should().BeTrue();
            currentTicket.Should().Be(originalTicket);
            voxel.OccupantCount.Should().Be(1);
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().Equal(voxel.WorldIndex);
            messages.Should().BeEmpty("a valid within-cell move is not a failed registration");
        }
        finally { navigator.Reset(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovingToAlreadyRegisteredTarget_ShouldReleasePreviousVoxel(bool fillTarget)
    {
        Vector3d start = new(Fixed64.Zero,
            PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY, Fixed64.Zero);
        TestNavigator navigator = CreateNavigator(start, SharedOccupancyId);
        (_, Voxel previous) = TestRequire.GridAndVoxelAt(TestWorld.Context, start);
        (VoxelGrid grid, Voxel target) = TestRequire.GridAndVoxelAt(TestWorld.Context, start + Vector3d.Right);
        grid.TryAddVoxelOccupant(target, navigator).Should().BeTrue();
        GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, target.WorldIndex,
            out OccupantTicket targetTicket).Should().BeTrue();
        var others = new List<TestNavigator>();
        try
        {
            if (fillTarget)
            {
                for (int i = 1; i < GridOccupantManager.MaxOccupantCount; i++)
                    others.Add(CreateNavigator(start + Vector3d.Right, new Guid(i, 0, 0, new byte[8])));
                target.HasVacancy.Should().BeFalse();
            }

            navigator.AddPositionDelta(Vector3d.Right);
            navigator.LateSimulate();

            previous.OccupantCount.Should().Be(0);
            target.OccupantCount.Should().Be(fillTarget ? byte.MaxValue : (byte)1);
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().Equal(target.WorldIndex);
            GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, target.WorldIndex,
                out OccupantTicket retainedTicket).Should().BeTrue();
            retainedTicket.Should().Be(targetTicket);
        }
        finally
        {
            navigator.Reset();
            foreach (TestNavigator other in others) other.Reset();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovingWithinVoxelAfterExternalRemoval_ShouldRestoreRegistration(bool reuseSlot)
    {
        Vector3d start = new(Fixed64.Zero,
            PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY, Fixed64.Zero);
        TestNavigator navigator = CreateNavigator(start, SharedOccupancyId);
        (VoxelGrid grid, Voxel voxel) = TestRequire.GridAndVoxelAt(TestWorld.Context, start);
        TestNavigator? other = null;
        try
        {
            for (int i = 0; i < 2; i++)
            {
                navigator.AddPositionDelta(Vector3d.Right * Fixed64.FromFraction(1, 8));
                navigator.LateSimulate();
            }
            GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, voxel.WorldIndex,
                out OccupantTicket originalTicket).Should().BeTrue();
            grid.TryRemoveVoxelOccupant(voxel, navigator).Should().BeTrue();
            voxel.OccupantCount.Should().Be(0);
            OccupantTicket otherTicket = default;
            if (reuseSlot)
            {
                other = CreateNavigator(start, new Guid("30000000-0000-0000-0000-000000000002"));
                GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, other, voxel.WorldIndex,
                    out otherTicket).Should().BeTrue();
                otherTicket.Slot.Should().Be(originalTicket.Slot);
                otherTicket.Generation.Should().NotBe(originalTicket.Generation);
            }

            navigator.AddPositionDelta(Vector3d.Right * Fixed64.FromFraction(1, 8));
            navigator.LateSimulate();

            voxel.OccupantCount.Should().Be(reuseSlot ? (byte)2 : (byte)1);
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().Equal(voxel.WorldIndex);
            GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, voxel.WorldIndex,
                out OccupantTicket repairedTicket).Should().BeTrue();
            repairedTicket.Should().NotBe(originalTicket);
            grid.TryGetVoxelOccupant(voxel, repairedTicket, out var repairedOwner).Should().BeTrue();
            repairedOwner.Should().BeSameAs(navigator);
            if (other != null)
            {
                grid.TryGetVoxelOccupant(voxel, otherTicket, out var retainedOwner).Should().BeTrue();
                retainedOwner.Should().BeSameAs(other);
                GridOccupantManager.GetOccupiedIndices(TestWorld.World, other).Should().Equal(voxel.WorldIndex);
            }
        }
        finally
        {
            navigator.Reset();
            other?.Reset();
        }
    }

    [Fact]
    public void MovingWithinVoxelAfterExternalReregistration_ShouldPreserveNewTicket()
    {
        Vector3d start = new(Fixed64.Zero,
            PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY, Fixed64.Zero);
        TestNavigator navigator = CreateNavigator(start, SharedOccupancyId);
        (VoxelGrid grid, Voxel voxel) = TestRequire.GridAndVoxelAt(TestWorld.Context, start);
        try
        {
            for (int i = 0; i < 2; i++)
            {
                navigator.AddPositionDelta(Vector3d.Right * Fixed64.FromFraction(1, 8));
                navigator.LateSimulate();
            }
            GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, voxel.WorldIndex,
                out OccupantTicket originalTicket).Should().BeTrue();
            grid.TryRemoveVoxelOccupant(voxel, navigator).Should().BeTrue();
            grid.TryAddVoxelOccupant(voxel, navigator).Should().BeTrue();
            GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, voxel.WorldIndex,
                out OccupantTicket replacementTicket).Should().BeTrue();
            replacementTicket.Generation.Should().NotBe(originalTicket.Generation);

            navigator.AddPositionDelta(Vector3d.Right * Fixed64.FromFraction(1, 8));
            navigator.LateSimulate();

            GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, voxel.WorldIndex,
                out OccupantTicket retainedTicket).Should().BeTrue();
            retainedTicket.Should().Be(replacementTicket);
            grid.TryGetVoxelOccupant(voxel, retainedTicket, out var owner).Should().BeTrue();
            owner.Should().BeSameAs(navigator);
            voxel.OccupantCount.Should().Be(1);
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().Equal(voxel.WorldIndex);
        }
        finally { navigator.Reset(); }
    }

    [Fact]
    public void MovingAfterCompletedGridReplacement_ShouldRegisterInNewGridLifetime()
    {
        Vector3d start = new(Fixed64.Zero,
            PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY, Fixed64.Zero);
        TestNavigator navigator = CreateNavigator(start, SharedOccupancyId);
        (VoxelGrid grid, Voxel voxel) = TestRequire.GridAndVoxelAt(TestWorld.Context, start);
        try
        {
            for (int i = 0; i < 2; i++)
            {
                navigator.AddPositionDelta(Vector3d.Right * Fixed64.FromFraction(1, 8));
                navigator.LateSimulate();
            }
            WorldVoxelIndex previousIndex = voxel.WorldIndex;
            GridConfiguration configuration = grid.Configuration;
            TestWorld.World.TryRemoveGrid(grid.GridIndex).Should().BeTrue();
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().BeEmpty();
            TestWorld.World.TryAddGrid(configuration, out _).Should().BeTrue();
            (VoxelGrid replacementGrid, Voxel replacementVoxel) =
                TestRequire.GridAndVoxelAt(TestWorld.Context, navigator.Position);
            replacementVoxel.WorldIndex.GridSpawnToken.Should().NotBe(previousIndex.GridSpawnToken);

            navigator.AddPositionDelta(Vector3d.Right * Fixed64.FromFraction(1, 8));
            navigator.LateSimulate();

            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator)
                .Should().Equal(replacementVoxel.WorldIndex);
            GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, replacementVoxel.WorldIndex,
                out OccupantTicket ticket).Should().BeTrue();
            replacementGrid.TryGetVoxelOccupant(replacementVoxel, ticket, out var owner).Should().BeTrue();
            owner.Should().BeSameAs(navigator);
            replacementVoxel.OccupantCount.Should().Be(1);
        }
        finally { navigator.Reset(); }
    }

    [Fact]
    public void MovingAfterRegistrationIsRemovedByAddCallback_ShouldRestoreRegistrationOnNextMove()
    {
        Vector3d start = new(Fixed64.Zero,
            PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY, Fixed64.Zero);
        TestNavigator navigator = CreateNavigator(start, SharedOccupancyId);
        (VoxelGrid grid, Voxel voxel) = TestRequire.GridAndVoxelAt(TestWorld.Context, start);
        int additions = 0;
        Action<OccupantEventInfo> removeFirstAddition = _ =>
        {
            if (++additions == 1)
                grid.TryRemoveVoxelOccupant(voxel, navigator).Should().BeTrue();
        };
        try
        {
            grid.TryRemoveVoxelOccupant(voxel, navigator).Should().BeTrue();
            voxel.OnOccupantAdded += removeFirstAddition;

            navigator.AddPositionDelta(Vector3d.Right * Fixed64.FromFraction(1, 8));
            navigator.LateSimulate();

            additions.Should().Be(1);
            voxel.OccupantCount.Should().Be(0);
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().BeEmpty();

            navigator.AddPositionDelta(Vector3d.Right * Fixed64.FromFraction(1, 8));
            navigator.LateSimulate();

            additions.Should().Be(2);
            voxel.OccupantCount.Should().Be(1);
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().Equal(voxel.WorldIndex);
            GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, voxel.WorldIndex,
                out OccupantTicket ticket).Should().BeTrue();
            grid.TryGetVoxelOccupant(voxel, ticket, out var owner).Should().BeTrue();
            owner.Should().BeSameAs(navigator);
        }
        finally
        {
            voxel.OnOccupantAdded -= removeFirstAddition;
            navigator.Reset();
        }
    }

    [Fact]
    public void SameCellResolution_AfterAddCallbackChangesVoxelIdentity_ShouldRetainCapturedRegistration()
    {
        Vector3d start = new(Fixed64.Zero,
            PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY, Fixed64.Zero);
        TestNavigator navigator = CreateNavigator(start, SharedOccupancyId);
        (VoxelGrid grid, Voxel voxel) = TestRequire.GridAndVoxelAt(TestWorld.Context, start);
        WorldVoxelIndex originalAddress = voxel.WorldIndex;
        DiagnosticLevel originalLevel = GridForgeLogger.MinimumLevel;
        Action<DiagnosticLevel, string, string> originalHandler = GridForgeLogger.LogHandler;
        var messages = new List<(DiagnosticLevel Level, string Message)>();
        int additions = 0;
        Action<OccupantEventInfo> corruptIdentity = ignoredEvent =>
        {
            additions++;
            WorldVoxelIndex malformed = originalAddress;
            malformed.VoxelIndex = new VoxelIndex(-1, originalAddress.VoxelIndex.y, originalAddress.VoxelIndex.z);
            voxel.WorldIndex = malformed;
        };
        try
        {
            grid.TryRemoveVoxelOccupant(voxel, navigator).Should().BeTrue();
            GridForgeLogger.MinimumLevel = DiagnosticLevel.Info;
            GridForgeLogger.LogHandler = (level, message, _) => messages.Add((level, message));
            voxel.OnOccupantAdded += corruptIdentity;

            NavigatorOccupancyTracker.Update(TestWorld.World, navigator,
                start + Vector3d.Right * Fixed64.FromFraction(1, 8));

            additions.Should().Be(1);
            voxel.Index.x.Should().Be(-1);
            navigator.Occupancy.Index.Should().Be(originalAddress);
            messages.Should().BeEmpty("the callback's borrowed voxel must not be read again");
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().Equal(originalAddress);
        }
        finally
        {
            voxel.OnOccupantAdded -= corruptIdentity;
            voxel.WorldIndex = originalAddress;
            GridForgeLogger.MinimumLevel = originalLevel;
            GridForgeLogger.LogHandler = originalHandler;
            navigator.Reset();
        }
    }

    [Fact]
    public void ResetCannotOrphanARegistrationAddedDuringIdentityTeardown()
    {
        Vector3d start = new(Fixed64.Zero,
            PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY, Fixed64.Zero);
        var navigator = new OccupancyRefreshNavigator();
        var condition = new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            SurfaceLevel = Fixed64.Zero,
            GroundState = new GroundCondition()
        };
        navigator.Activate(TestWorld.Context, condition, start,
            PathTestFactory.DefaultNavigationProfile, globalId: SharedOccupancyId);
        (VoxelGrid grid, Voxel voxel) = TestRequire.GridAndVoxelAt(TestWorld.Context, start);
        int callbacks = 0;
        bool callbackCompleted = false;
        Action<OccupantEventInfo> restoreRegistration = _ =>
        {
            callbacks++;
            Assert.Throws<InvalidOperationException>(navigator.Reset);
            grid.TryAddVoxelOccupant(voxel, navigator).Should().BeTrue();
            navigator.RefreshOccupancy();
            callbackCompleted = true;
        };
        try
        {
            var replacement = new Guid("30000000-0000-0000-0000-000000000003");
            var record = SerializationUtility.SerializeRecord(navigator, false);
            var changed = SerializationUtility.SetPayloadValue(record, false, replacement, "GlobalId");
            var empty = SerializationUtility.SetPayloadValue(record, false, Guid.Empty, "GlobalId");
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(navigator, empty, false));
            voxel.OnOccupantRemoved += restoreRegistration;
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(navigator, changed, false));
            Assert.Equal(SharedOccupancyId, navigator.GlobalId);
            var probe = new TestNavigator(TestWorld.Context);
            probe.Setup(start, PathTestFactory.DefaultNavigationProfile, globalId: replacement);
            probe.Reset();

            Assert.Throws<InvalidOperationException>(navigator.Reset);
            Assert.True(navigator.IsActive);
            Assert.Equal(SharedOccupancyId, navigator.GlobalId);
            Assert.True(GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, voxel.WorldIndex, out _));

            voxel.OnOccupantRemoved -= restoreRegistration;
            navigator.Reset();
            Assert.False(voxel.IsOccupied);
            callbacks.Should().Be(2);
            callbackCompleted.Should().BeTrue();
            Guid replacementId = new("30000000-0000-0000-0000-000000000002");
            navigator.Activate(TestWorld.Context, condition, start,
                PathTestFactory.DefaultNavigationProfile, globalId: replacementId);

            navigator.GlobalId.Should().Be(replacementId);
            Assert.Equal(1, voxel.OccupantCount);
            GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, voxel.WorldIndex,
                out OccupantTicket currentIdentityTicket).Should().BeTrue(
                    "a callback's registration under the old identity cannot replace registration of the reactivated identity");
            grid.TryGetVoxelOccupant(voxel, currentIdentityTicket, out var owner).Should().BeTrue();
            owner.Should().BeSameAs(navigator);
        }
        finally
        {
            voxel.OnOccupantRemoved -= restoreRegistration;
            navigator.Reset();
        }
    }

    [Fact]
    public void FailedAdmissionHonorsResetFromTheOccupancyDiagnostic()
    {
        Vector3d start = Vector3d.Up * PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY;
        var owner = TestRequire.RegisterHostBody(TestWorld.Context, start, SharedOccupancyId);
        TestNavigator other = CreateNavigator(start, SharedOccupancyId);
        var originalHandler = GridForgeLogger.LogHandler;
        var originalLevel = GridForgeLogger.MinimumLevel;
        bool reset = false;
        try
        {
            GridForgeLogger.MinimumLevel = DiagnosticLevel.Info;
            GridForgeLogger.LogHandler = (_, message, _) =>
            {
                if (!reset && message.Contains("id collision", StringComparison.Ordinal))
                {
                    reset = true;
                    other.Reset();
                }
            };
            other.LateSimulate();
            reset.Should().BeTrue();
            other.IsActive.Should().BeFalse();
            other.Occupancy.Index.Should().BeNull();
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, owner).Should().ContainSingle();
        }
        finally
        {
            GridForgeLogger.LogHandler = originalHandler;
            GridForgeLogger.MinimumLevel = originalLevel;
            GridOccupantManager.TryDeregister(TestWorld.World, owner);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void MovingToFullDestinationRetiresExitedTicketAndRetriesAtRest(bool throwWarning, bool sharedFloor)
    {
        var (foot, _, _) = NavigatorTests.PublishGraphLine(bakeVersion: 1);
        var profile = sharedFloor
            ? new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Eighth, Fixed64.One, Fixed64.Zero),
                Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None)
            : PathTestFactory.DefaultNavigationProfile;
        var start = sharedFloor ? foot : Vector3d.Up * profile.Shape.RootToFootOffsetY;
        TestNavigator navigator = CreateNavigator(start, SharedOccupancyId, profile);
        // Query the two cell centers independently of the motor's floor tie-break.
        (VoxelGrid originGrid, Voxel previous) = TestRequire.GridAndVoxelAt(TestWorld.Context, Vector3d.Zero);
        (_, Voxel target) = TestRequire.GridAndVoxelAt(TestWorld.Context, Vector3d.Right);
        var blocker = OccupancyFixture.Fill(originGrid, target);
        try
        {
            var warnings = new List<string>();
            TrailblazerLogger.MinimumLevel = DiagnosticLevel.Warning;
            TrailblazerLogger.LogHandler = (_, message, _) =>
            {
                warnings.Add(message);
                if (throwWarning)
                    throw new InvalidOperationException(message);
            };
            int entries = 0;
            navigator.CommittedCellChanged += _ => entries++;
            Assert.True(GridOccupantManager.TryGetOccupancyTicket(TestWorld.World, navigator, previous.WorldIndex, out var ticket));

            navigator.ConstrainTestMotionToSurface(start.Y - profile.Shape.RootToFootOffsetY);
            navigator.Simulate();
            navigator.AddPositionDelta(Vector3d.Right);
            if (throwWarning)
                Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
            else
                navigator.LateSimulate();

            navigator.Position.Should().Be(start + Vector3d.Right);
            navigator.LastCommittedCell!.Value.Address.Index.Should().Be(target.Index);
            entries.Should().Be(1);
            warnings.Should().ContainSingle().Which.Should().Contain("failed to register occupancy");
            Assert.False(originGrid.TryGetVoxelOccupant(previous, ticket, out _));
            previous.OccupantCount.Should().Be(0);
            target.OccupantCount.Should().Be(byte.MaxValue);
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().BeEmpty();

            Assert.True(originGrid.TryRemoveVoxelOccupant(target, blocker));
            TestWorld.Context.Simulate();
            navigator.Simulate();
            navigator.ResolveAcceptedFramePosition(navigator.Position);
            navigator.LateSimulate();
            navigator.Position.Should().Be(start + Vector3d.Right);
            entries.Should().Be(1);
            warnings.Should().ContainSingle();
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().Equal(target.WorldIndex);
            target.OccupantCount.Should().Be(byte.MaxValue);
        }
        finally
        {
            navigator.Reset();
        }
    }

    private sealed class OccupancyRefreshNavigator : Navigator
    {
        public void RefreshOccupancy() => CheckVoxelOccupancy(init: true);

        public override void CheckTrekCondition() { }
    }

    private static TestNavigator CreateNavigator(Vector3d position, Guid globalId, NavigationAgentProfile? profile = null)
    {
        var navigator = new TestNavigator(TestWorld.Context);
        navigator.Activate(
            new TrekCondition
            {
                Medium = TraversalMedium.Solid,
                SurfaceLevel = Fixed64.Zero,
                GroundState = new GroundCondition()
            },
            position,
            profile ?? PathTestFactory.DefaultNavigationProfile,
            globalId: globalId);
        return navigator;
    }
}
