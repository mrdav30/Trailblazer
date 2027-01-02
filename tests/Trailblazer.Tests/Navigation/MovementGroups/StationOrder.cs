using System;
using Trailblazer.Pathing;

namespace Trailblazer.Tests.Navigation.MovementGroups;

/// <summary>Host policy for a small crew and a fixed list of mutually clear stations.</summary>
internal static class StationOrder
{
    // The host fixes both orders before anyone moves. One reassignment can rescue
    // a restricted worker, but an unassigned worker does not prove the site is full.
    internal static int[] Assign(int actorCount, int stationCount, int routeLimit,
        Func<int, int, NavigationGuideStatus> checkRoute)
    {
        var assigned = new int[actorCount];
        var owner = new int[stationCount];
        Array.Fill(assigned, -1);
        Array.Fill(owner, -1);

        int remaining = stationCount;
        for (int actor = 0; actor < actorCount && remaining > 0; actor++)
        {
            int place = FindFree(actor);
            if (place < 0)
                place = TryReassign(actor);
            if (place < 0)
                continue;

            Place(actor, place);
            remaining--;
        }
        return assigned;

        int FindFree(int actor)
        {
            for (int place = 0; place < owner.Length; place++)
                if (owner[place] < 0 && CanReach(actor, place))
                    return place;
            return -1;
        }

        int TryReassign(int actor)
        {
            for (int place = 0; place < owner.Length; place++)
            {
                int previous = owner[place];
                if (previous < 0 || !CanReach(actor, place))
                    continue;
                int alternative = FindFree(previous);
                if (alternative < 0)
                    continue;

                Place(previous, alternative);
                return place;
            }
            return -1;
        }

        void Place(int actor, int place)
        {
            assigned[actor] = place;
            owner[place] = actor;
        }

        // Only a definitive miss allows the next choice. This synchronous example
        // aborts the order if the host cannot finish a proof on this publication.
        bool CanReach(int actor, int place)
        {
            if (routeLimit <= 0)
                throw new InvalidOperationException("The order needs more route checks.");
            routeLimit--;
            return checkRoute(actor, place) switch
            {
                NavigationGuideStatus.Success => true,
                NavigationGuideStatus.NoPath or NavigationGuideStatus.InvalidEnd => false,
                var status => throw new InvalidOperationException($"Station check for worker {actor} returned {status}.")
            };
        }
    }
}
