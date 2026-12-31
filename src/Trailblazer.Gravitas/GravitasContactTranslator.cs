//=======================================================================
// GravitasContactTranslator.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler.Diagnostics;
using FixedMathSharp;
using Gravitas;
using Gravitas.Colliders;
using Gravitas.Queries;
using Gravitas.Support;
using Trailblazer.Navigation.Motor;

namespace Trailblazer.Navigation;

/// <summary>Translates Gravitas collision contacts into navigator support samples.</summary>
internal static class GravitasContactTranslator
{
    internal static GravitasContact Sample(
        SolidBody body,
        Vector3d acceptedRoot,
        Fixed64 rootToFootOffset,
        PhysicsLayerMask supportLayers,
        Fixed64 supportProbeRadius,
        Fixed64 supportProbeOffset,
        Fixed64 supportProbeDistance,
        Fixed64 slopeLimit,
        Func<LSCollider, int>? carrierIdResolver,
        ref SupportQueryPolicy policy,
        out NavigationSupportStatus supportStatus)
    {
        if (!Fixed64.TrySubtract(acceptedRoot.Y, rootToFootOffset, out var footY)
            || !Fixed64.TryAdd(footY, supportProbeOffset, out var originY))
        {
            if (policy.Scratch != null)
                policy.Record(PhysicsQueryExecutionStatus.Unrepresentable, default);
            supportStatus = NavigationSupportStatus.Unavailable;
            return default;
        }

        // Contact remains observable even without Slide. Prefer walkable surfaces
        // before reducing compound parts or triangles to a single witness.
        var probe = Physics3DSupportQuery.PreferAngle(body.Collider,
            new Vector3d(acceptedRoot.X, originY, acceptedRoot.Z), supportProbeRadius, Vector3d.Up,
            supportProbeDistance, Fixed64.MinIncrement, MoveLocomotion.GetMaximumWalkableAngle(slopeLimit), supportLayers);
        supportStatus = QuerySupport(body.Context.Query3D, probe, ref policy, out var support);
        if (supportStatus == NavigationSupportStatus.NoSupport)
            return default;
        var hit = support.Hit;
        if ((supportStatus != NavigationSupportStatus.Found) | (support.SampledFrame != body.Context.FrameCount)
            | !support.IsCurrentLifetime | !hit.TryGetPoint(out Vector3d point))
        {
            supportStatus = NavigationSupportStatus.Unavailable;
            return default;
        }

        // Identity and motion belong to the registration, friction to the sampled part.
        LSCollider collider = hit.Collider!;
        ChronicleGuard.ThrowIfTrue(
            !collider.Transform.TryGetLocalToWorldMatrix(out Fixed4x4 transform),
            nameof(FixedTransform),
            "Supporting transform cannot be represented as a deterministic matrix.");

        int carrierId = 0;
        if (carrierIdResolver != null)
        {
            var state = new Physics3DSupportState(body.Collider, collider);
            carrierId = carrierIdResolver(collider);
            ChronicleGuard.ThrowIfArgument(carrierId < 0, nameof(carrierIdResolver),
                "Carrier identifiers must be zero or positive.");
            // The host transform can change before the collider publishes its next pose.
            ChronicleGuard.ThrowIfTrue(!state.IsCurrent || !collider.Transform.TryGetLocalToWorldMatrix(out var current)
                || current != transform, message: "Carrier lookup changed the sampled support.");
        }

        PlatformSnapshot platform = new(
            carrierId,
            transform,
            inert: carrierId == 0);
        return new GravitasContact(
            point.Y,
            hit.Normal,
            support.Material.DynamicFriction,
            platform);
    }

    private static NavigationSupportStatus QuerySupport(GravitasQuery3DService query,
        in Physics3DSupportQuery probe, ref SupportQueryPolicy policy, out Physics3DSupportHit support)
    {
        if (policy.Scratch is not { } scratch)
            return query.QuerySupport(probe, out support) switch
            {
                Physics3DSupportQueryStatus.Found => NavigationSupportStatus.Found,
                Physics3DSupportQueryStatus.NoSupport => NavigationSupportStatus.NoSupport,
                _ => NavigationSupportStatus.Unavailable
            };

        var status = query.QuerySupport(probe, policy.Budget, scratch, out var sampled, out var work);
        return policy.Complete(status, work, sampled, out support);
    }
}
