//=======================================================================
// NavigationGuideRequest.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>Owns one scheduled acquisition and any successful lease until taken or disposed.</summary>
/// <remarks>Runtime-only. Submit and cancel in deterministic host order. Poll each request independently.
/// A guide can be ready while the scheduler is still discovering compatible requests.
/// Any raw GridWorld change between selection of the cohort's first request and transfer invalidates
/// this acquisition, even if unrelated.
/// After transfer, the existing lease's normal dependency-validation rules apply.</remarks>
public class NavigationGuideRequest : IDisposable
{
    internal NavigationGuideRequest(NavigationGuideScheduler owner, PathQuery query)
        : this(owner, query.Algorithm)
    {
        Query = query;
    }

    internal NavigationGuideRequest(NavigationGuideScheduler owner, PathAlgorithm algorithm)
    {
        Owner = owner;
        Algorithm = algorithm;
    }

    /// <summary>Gets the requested search family.</summary>
    public PathAlgorithm Algorithm { get; }

    /// <summary>Gets the latest acquisition outcome; successful transfer preserves Success.</summary>
    /// <remarks>A completed result is dependency-validated again when taken, which can change this status to Stale.</remarks>
    public NavigationGuideStatus Status { get; internal set; } = NavigationGuideStatus.Pending;

    /// <summary>Transfers the A* lease once; returns false when pending, unsuccessful, already released or the wrong family.</summary>
    public bool TryTakeGuide(out NavigationGuideLease? result)
    {
        result = null;
        NavigationGuideScheduler? owner = Owner;
        return owner != null && owner.TryTakeGuide(this, out result);
    }

    /// <summary>Transfers the Flow lease once; returns false when pending, unsuccessful, already released or the wrong family.</summary>
    public bool TryTakeFlowField(out NavigationFlowFieldLease? result)
    {
        result = null;
        NavigationGuideScheduler? owner = Owner;
        return owner != null && owner.TryTakeFlowField(this, out result);
    }

    /// <summary>Cancels this member's interest and releases retained capacity and any unclaimed lease. Completed outcomes are preserved.</summary>
    /// <remarks>A frozen cohort can retain an already-started build for its other members.</remarks>
    public void Dispose() => Owner?.Release(this);

    internal NavigationGuideScheduler? Owner { get; set; }
    internal NavigationGuideRequest? Previous { get; set; }
    internal NavigationGuideRequest? Next { get; set; }
    internal PathQuery Query;
    internal NavigationFlowAdmissionProof? FlowProof { get; set; }
    internal ulong WorldChangeSequence { get; set; }
    internal NavigationGuideRequestPhase Phase { get; set; }
    internal NavigationGuideLease? Guide { get; set; }
    internal NavigationFlowFieldLease? FlowField { get; set; }
    // Discovery ends at cohort selection. Planar followers can then remember
    // which graph admitted their start. Parking replaces that stamp with the
    // reservation, which is consumed before the ticket resumes alone.
    private long _queueValue;
    internal long SubmissionSequence { get => _queueValue; set => _queueValue = value; }
    internal long BlockedReservation { get => _queueValue; set => _queueValue = value; }
    internal long PlanarStartVersion { get => _queueValue; set => _queueValue = value; }
    internal bool InCohort { get; set; }
    internal NavigationGuideRequestFlavor Flavor { get; set; }
    internal bool DirectChecked { get; set; }

    // These flags fit in the existing ticket, including the two planar subtypes.
    [Flags]
    private enum RequestFlags : byte { None = 0, Steering = 1, Direct = 2, Impossible = 4 }

    private RequestFlags _flags;
    internal bool IsSteering
    {
        get => (_flags & RequestFlags.Steering) != 0;
        set => _flags = value ? RequestFlags.Steering : RequestFlags.None;
    }

    internal bool IsDirect => (_flags & RequestFlags.Direct) != 0;
    internal bool Impossible => (_flags & RequestFlags.Impossible) != 0;
    internal void MarkDirect() => _flags |= RequestFlags.Direct;
    internal void MarkImpossible() => _flags |= RequestFlags.Impossible;
}
