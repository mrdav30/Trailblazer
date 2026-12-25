//=======================================================================
// TrailblazerGuideService.Motion.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <content>Certifies a bounded, voluntary spatial step against the current publication.</content>
public sealed partial class TrailblazerGuideService
{
    internal NavigationGuideStatus CheckMotion(in PathQuery query, Vector3d start, Vector3d end,
        NavigationFlowFieldLease? flow, ref GuideSampleWorkMeter meter)
    {
        var pathing = _context.Pathing;
        var store = pathing.NavigationGraphStore;
        NavigationGuideStatus status;
        using (var lease = store.TryAcquire())
        {
            if (lease == null)
                return NavigationGuideStatus.CapacityExceeded;
            var graph = lease.Graph;
            if (!graph.AreaCatalog.TryGet(query.AreaPolicy, out var policy))
                return NavigationGuideStatus.Stale;
            status = pathing.ImmediateRayWorkspace.RunRay(_context.World, store, graph, query.Agent, policy,
                query.Traversal.StartMedium, start, end, default, ref meter, NavigationRayEndpointAllowance.Motion,
                query.Start.MapId);
        }

        // A clear foot can still leave Flow's selected passage. Release the ray lock
        // and graph pin before entering a lease, which may acquire both during sampling.
        return status == NavigationGuideStatus.Success && flow.HasValue
            ? flow.Value.CheckStep(end, ref meter) : status;
    }
}
