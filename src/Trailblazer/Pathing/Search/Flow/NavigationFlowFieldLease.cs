//=======================================================================
// NavigationFlowFieldLease.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <summary>Owns one generation-validated graph flow field and its sampling cursor.</summary>
public readonly struct NavigationFlowFieldLease : IDisposable
{
    private readonly NavigationFlowFieldGuideLease? _inner;
    private readonly ulong _generation;

    internal NavigationFlowFieldLease(NavigationFlowFieldGuideLease inner)
    {
        _inner = inner;
        _generation = inner.Generation;
    }

    /// <summary>Gets the lease's current dependency-validated status.</summary>
    public NavigationGuideStatus Status =>
        _inner?.GetStatus(_generation) ?? NavigationGuideStatus.Stale;

    /// <summary>Gets the immutable integration cost at the resolved origin.</summary>
    public Fixed64 OriginIntegrationCost =>
        _inner?.GetOriginIntegrationCost(_generation) ?? Fixed64.Zero;

    /// <summary>Samples movement or a held action. A successful poll of a held action returns the same instruction.</summary>
    /// <remarks>
    /// Supply the accepted foot once per step. When it straddles a different opening, one recovery
    /// attempt can locate a covered cell and prove a return to its anchor. Follow the sample target
    /// while rejoining. Failed proofs leave this lease's cursor unchanged.
    /// </remarks>
    public NavigationGuideStatus TrySample(
        Vector3d actualFootPosition,
        GuideSampleWorkBudget budget,
        out NavigationFlowSample sample)
    {
        NavigationFlowFieldGuideLease? inner = _inner;
        if (inner == null)
        {
            sample = default;
            return NavigationGuideStatus.Stale;
        }
        var meter = new GuideSampleWorkMeter(budget);
        NavigationGuideStatus status = inner.TrySample(
            _generation,
            actualFootPosition,
            ref meter,
            out sample);
        return status;
    }

    internal NavigationGuideStatus TrySample(
        Vector3d actualFootPosition,
        ref GuideSampleWorkMeter meter,
        out NavigationFlowSample sample)
    {
        NavigationFlowFieldGuideLease? inner = _inner;
        if (inner == null)
        {
            sample = default;
            return NavigationGuideStatus.Stale;
        }
        return inner.TrySample(
            _generation,
            actualFootPosition,
            ref meter,
            out sample);
    }

    /// <summary>Checks whether the proposed Solid foot remains sampleable without advancing the cursor.</summary>
    internal NavigationGuideStatus CheckStep(Vector3d end, ref GuideSampleWorkMeter meter) =>
        _inner?.TrySample(_generation, end, ref meter, out _, checkingStep: true)
            ?? NavigationGuideStatus.Stale;

    /// <summary>Completes the exact held action once, after the host confirms arrival at its destination.</summary>
    public NavigationGuideStatus CompletePendingTransition(
        in NavigationTransitionInstruction instruction) =>
        _inner?.CompletePendingTransition(_generation, instruction)
            ?? NavigationGuideStatus.Stale;

    /// <inheritdoc />
    public void Dispose() => _inner?.Dispose(_generation);
}
