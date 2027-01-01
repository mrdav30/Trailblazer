//=======================================================================
// NavigationAStarPayload.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Runtime.CompilerServices;
using FixedMathSharp;
using Trailblazer.Navigation;

namespace Trailblazer.Pathing;

/// <summary>Stores one immutable fixed-point A* result independent of graph slots.</summary>
internal class NavigationAStarPayload
{
    private const long ObjectHeaderBytes = 16L;
    private const long ArrayHeaderBytes = 24L;
    private const long ReferenceSlotBytes = 8L;
    private const long Int64Bytes = 8L;
    private const long ByteBytes = 1L;
    private const long Fixed64Bytes = Int64Bytes;
    private const long NullableUInt64Bytes = 16L;
    private static readonly long BaseRetainedBytes = Align8(
        ObjectHeaderBytes
        + Unsafe.SizeOf<NavigationAStarPayloadKey>()
        + (3L * ReferenceSlotBytes)
        + Fixed64Bytes
        + NullableUInt64Bytes
        + ByteBytes);

    internal NavigationAStarPayload(
        NavigationAStarPayloadKey key,
        NavigationAStarGuidePoint[] guidePoints,
        NavigationTransitionInstruction[] transitionInstructions,
        Fixed64 cost,
        GraphDependencyStamp dependencies,
        ulong? worldChangeSequence,
        NavigationSurfaceAStarStatus status, ulong compositionReadSequence = 0)
    {
        ChronicleGuard.ThrowIfNull(guidePoints, nameof(guidePoints));
        ChronicleGuard.ThrowIfNull(
            transitionInstructions,
            nameof(transitionInstructions));
        ChronicleGuard.ThrowIfNull(dependencies, nameof(dependencies));
        ChronicleGuard.ThrowIfArgument(
            !IsReusableResult(status, guidePoints.Length),
            paramName: nameof(status),
            message: "Only successful paths and exact no-path results are reusable.");
        Key = key;
        GuidePoints = guidePoints;
        TransitionInstructions = transitionInstructions;
        Cost = cost;
        Dependencies = dependencies;
        CompositionReadSequence = worldChangeSequence ?? compositionReadSequence;
        _requiresWorldStamp = worldChangeSequence.HasValue;
        Status = status;
    }

    internal readonly NavigationAStarPayloadKey Key;

    internal NavigationAStarGuidePoint[] GuidePoints { get; }

    internal NavigationTransitionInstruction[] TransitionInstructions { get; }

    internal bool HasPath => GuidePoints.Length != 0;

    // Spatial A* keys retain the exact submitted foot and resolved map.
    // A planar embedding has no physical height, but a spatial step does.
    internal bool CanResumeSpatialLeg()
    {
        var foot = Key.Query.Start.Position;
        return CanResumeFirstLeg(Key.Start.MapId, foot.ToVector2d())
            && GuidePoints[0].Position.Y == foot.Y && GuidePoints[1].Position.Y == foot.Y;
    }

    // Only the strict interior of one ordinary Solid sweep inherits its proof.
    // Bends, seams and action anchors still require the usual exact acceptance.
    internal bool CanResumeFirstLeg(string mapId, Vector2d accepted)
    {
        if (GuidePoints.Length < 2)
            return false;
        ref readonly var from = ref GuidePoints[0];
        ref readonly var to = ref GuidePoints[1];
        if (from.TransitionOrdinal != NavigationAStarGuidePoint.OrdinaryOrdinal
            || to.TransitionOrdinal != NavigationAStarGuidePoint.OrdinaryOrdinal
            || from.Medium != TraversalMedium.Solid || to.Medium != TraversalMedium.Solid
            || from.Address.MapId != mapId || to.Address.MapId != mapId)
            return false;
        var start = from.Position.ToVector2d();
        var end = to.Position.ToVector2d();
        return MotionAcceptance.Classify(start, end, accepted) == NavigationStepOutcome.Clipped;
    }

    internal Fixed64 Cost { get; }

    internal GraphDependencyStamp Dependencies { get; }

    private readonly bool _requiresWorldStamp;
    internal ulong CompositionReadSequence { get; }
    internal ulong? WorldChangeSequence => _requiresWorldStamp ? CompositionReadSequence : null;

    internal NavigationSurfaceAStarStatus Status { get; }

    internal virtual long RetainedBytes => GetRetainedBytes(
        GuidePoints.Length,
        TransitionInstructions.Length,
        Dependencies);

    internal static long GetRetainedBytes(
        int guidePointCount,
        int transitionInstructionCount,
        GraphDependencyStamp dependencies)
    {
        ChronicleGuard.ThrowIfNegative(guidePointCount, nameof(guidePointCount));
        ChronicleGuard.ThrowIfNegative(
            transitionInstructionCount,
            nameof(transitionInstructionCount));
        ChronicleGuard.ThrowIfNull(dependencies, nameof(dependencies));
        return checked(
        BaseRetainedBytes
        + GetGuidePointArrayRetainedBytes(guidePointCount)
        + GetTransitionInstructionArrayRetainedBytes(transitionInstructionCount)
        + dependencies.RetainedBytes);
    }

    internal static long GetMaximumRetainedBytes(
        int guidePointCount,
        int transitionInstructionCount,
        int componentCount,
        int pageCount)
    {
        ChronicleGuard.ThrowIfNegative(guidePointCount, nameof(guidePointCount));
        ChronicleGuard.ThrowIfNegative(
            transitionInstructionCount,
            nameof(transitionInstructionCount));
        return checked(
            BaseRetainedBytes
            + GetGuidePointArrayRetainedBytes(guidePointCount)
            + GetTransitionInstructionArrayRetainedBytes(transitionInstructionCount)
            + GraphDependencyStamp.GetRetainedBytes(componentCount, pageCount));
    }

    internal static bool IsReusableResult(
        NavigationSurfaceAStarStatus status,
        int guidePointCount) =>
        (status == NavigationSurfaceAStarStatus.Success && guidePointCount > 0)
        || (status == NavigationSurfaceAStarStatus.NoPath && guidePointCount == 0);

    private static long GetGuidePointArrayRetainedBytes(int length) =>
        length == 0
            ? 0L
            : Align8(checked(
                ArrayHeaderBytes
                + ((long)length * Unsafe.SizeOf<NavigationAStarGuidePoint>())));

    private static long GetTransitionInstructionArrayRetainedBytes(int length) =>
        length == 0
            ? 0L
            : Align8(checked(
                ArrayHeaderBytes
                + ((long)length * Unsafe.SizeOf<NavigationTransitionInstruction>())));

    private static long Align8(long value) => checked((value + 7L) & ~7L);
}
