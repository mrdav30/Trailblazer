using System;
using System.Collections.Generic;
using Chronicler.Diagnostics;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Grids;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DSupportTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void FullDestinationKeepsAcceptedPoseAndRetriesWithoutAnotherCellEntry(bool suppressed, bool throwOnWarning)
    {
        using var context = GuidedStepScene(flat: true);
        if (suppressed)
        {
            var delta = new NavigationMapOverlayDelta("side", new[] { NavigationCellOverlayOperation.Suppress(GuidedAddress(1).Index) });
            var operation = new NavigationOverlayCommitOperation(new PreparedNavigationOverlay(new NavigationOverlayTransaction(
                new[] { delta })), 3, context.FrameCount + 1);
            Assert.True(context.Pathing.Admit(operation));
            for (int i = 0; i < 8; i++) { context.Simulate(); context.LateSimulate(); }
            Assert.Equal(NavigationOperationStatus.Applied, operation.Receipt.Status);
        }

        using var host = new Host(context);
        var entries = new List<NavigationCellAddress?>();
        host.CommittedCellChanged += state => entries.Add(state?.Address);
        host.Sample(Ground);
        host.RefreshSupport();
        Commit(Vector2d.Zero);
        var origin = TestRequire.VoxelAt(context, Vector3d.Up);
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, host, origin.WorldIndex, out var old));
        var (grid, target) = TestRequire.GridAndVoxelAt(context, new Vector3d(1, 1, 0));
        var blocker = OccupancyFixture.Fill(grid, target);

        var level = TrailblazerLogger.MinimumLevel;
        var handler = TrailblazerLogger.LogHandler;
        var warnings = new List<string>();
        var failure = new InvalidOperationException();
        try
        {
            TrailblazerLogger.MinimumLevel = DiagnosticLevel.Warning;
            TrailblazerLogger.LogHandler = (severity, message, _) =>
            {
                Assert.Equal(DiagnosticLevel.Warning, severity);
                warnings.Add(message);
                if (throwOnWarning)
                    throw failure;
            };
            if (throwOnWarning)
                Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => Commit(Vector2d.Right)));
            else
                Commit(Vector2d.Right);

            NavigationCellAddress? expected = suppressed ? null : GuidedAddress(1);
            Assert.Equal(Vector2d.Right, host.Pose.Center);
            Assert.Equal(expected, host.LastCommittedCell?.Address);
            entries.Should().Equal(GuidedAddress(0), expected);
            Assert.False(grid.TryGetVoxelOccupant(origin, old, out _));
            Assert.Empty(GridOccupantManager.GetOccupiedIndices(context.World, host));
            string warning = Assert.Single(warnings);
            Assert.Contains(host.GlobalId.ToString(), warning);
            Assert.Contains(target.Index.ToString(), warning);

            Assert.True(grid.TryRemoveVoxelOccupant(target, blocker));
            Commit(Vector2d.Right);
            Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, host, target.WorldIndex, out var owned));
            Assert.True(grid.TryGetVoxelOccupant(target, owned, out var occupant));
            Assert.Same(host, occupant);
            Assert.Equal(expected, host.LastCommittedCell?.Address);
            entries.Should().Equal(GuidedAddress(0), expected);
            Assert.Single(warnings);
            host.Dispose();
            Assert.False(grid.TryGetVoxelOccupant(target, owned, out _));
        }
        finally
        {
            TrailblazerLogger.MinimumLevel = level;
            TrailblazerLogger.LogHandler = handler;
        }

        void Commit(Vector2d center)
        {
            context.Simulate();
            host.PrepareFrameMotion();
            host.Accept(center, Ground);
            try { host.CommitFrameMotion(); }
            finally { context.LateSimulate(); }
        }
    }
}
