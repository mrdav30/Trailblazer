//=======================================================================
// FormationPlacement.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>Assigns an ordered batch of members to distinct, reachable stations on one publication.</summary>
/// <remarks>
/// Create a batch with <see cref="ForTopDown"/> or <see cref="ForSpatial"/>.
/// Call <see cref="Advance"/> on the simulation thread before issuing orders.
/// Members and stations keep their input indices. The first reachable free station wins.
/// A member who cannot take a free station may displace one earlier member to a free alternative.
/// This bounded pass can leave feasible exchanges undiscovered. The host owns the resulting
/// order, travel and physical occupancy. To hold places across batches, use <see cref="FormationReservations"/>.
/// </remarks>
public sealed partial class FormationPlacement
{
    private enum Search : byte { Free, Occupied, Alternative }
    private enum Availability : byte { Free, Exchangeable, Closed }

    private struct Station
    {
        public int Member;
        public Availability State;
    }

    private readonly TrailblazerWorldContext _context;
    private readonly (object Lifetime, ulong Reset, long Graph, long Spawn, uint Version, ulong Sequence) _snapshot;
    private readonly FormationReservations? _reservations;
    private readonly ulong _reservationVersion;
    private readonly FormationMember[] _members;
    private readonly NavigationCellAddress[]? _cells;
    private readonly NavigationEndpoint[]? _feet;
    private readonly PathAlgorithm _algorithm;
    private readonly NavigationWorkBudget _budget;
    private readonly int?[] _assignments;
    private readonly Station[] _stations;
    private readonly Vector3d[]? _centers;
    private NavigationGuideStatus _status = NavigationGuideStatus.Pending;
    private int _member;
    private int _firstFree;
    private int _station;
    private Search _search;
    private readonly bool _uniformFootprints;
    private int _occupied;

    private FormationPlacement(TrailblazerWorldContext context, ReadOnlySpan<FormationMember> members,
        PathAlgorithm algorithm, NavigationWorkBudget budget, FormationReservations? reservations,
        NavigationCellAddress[]? cells = null,
        NavigationEndpoint[]? feet = null)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);
        ChronicleGuard.ThrowIfArgumentOutOfRange(algorithm is not PathAlgorithm.AStar and not PathAlgorithm.FlowField,
            (int)algorithm, nameof(algorithm));
        _uniformFootprints = true;
        foreach (ref readonly var member in members)
        {
            _uniformFootprints &= member.SameFootprint(members[0]);
            ChronicleGuard.ThrowIfArgument(member.Medium == TraversalMedium.Unknown || member.IsSpatial != (feet != null),
                nameof(members), "All members must be initialized and match the placement dimension.");
        }

        if (reservations != null)
        {
            ChronicleGuard.ThrowIfArgument(!reservations.Matches(context), nameof(reservations));
            _reservationVersion = reservations.Version;
            _reservations = reservations;
        }
        _context = context;
        _snapshot = Snapshot();
        _members = members.ToArray();
        _cells = cells;
        _feet = feet;
        _algorithm = algorithm;
        _budget = budget;
        _assignments = new int?[members.Length];
        _stations = new Station[cells?.Length ?? feet!.Length];
        // A spatial station already contains its exact foot. For top-down
        // store just the resolved centers we assign, even on a long station list.
        if (cells != null)
            _centers = new Vector3d[members.Length];
    }

    // Hold no graph, lease or worker between slices. A reset can reuse version numbers.
    private (object, ulong, long, long, uint, ulong) Snapshot()
    {
        var world = _context.World;
        return (_context.ClockLifetime, _context.WorldResetCount, _context.Pathing.NavigationGraphStore.Current.GraphVersion,
            world.SpawnToken, world.Version, world.ChangeSequence);
    }

    // Reservations must stay fixed during an exchange. After success the caller
    // can claim members one by one, rechecking each against the live table.
    private bool ReservationsChanged => _status == NavigationGuideStatus.Pending
        && _reservations != null && _reservationVersion != _reservations.Version;

    /// <summary>World changes invalidate the batch. Changes to supplied reservations invalidate pending work.</summary>
    /// <remarks>A deferred pathing reset makes the batch stale immediately. Existing claims remain held.</remarks>
    public NavigationGuideStatus Status => _context.IsDisposed || !_context.World.IsActive
        // A deferred reset can close snapshot admission before replacing the old graph.
        || _context.Pathing.NavigationGraphStore.IsSafetyPending || !_snapshot.Equals(Snapshot()) || ReservationsChanged
        ? NavigationGuideStatus.Stale : _status;

    /// <summary>Gets station indices in member order. Null means no assignment in this pass.</summary>
    /// <remarks>Read on success. Copy indices into the host order before moving, and recheck final travel from accepted poses.</remarks>
    /// <exception cref="InvalidOperationException">The batch has not succeeded on the current publication.</exception>
    public ReadOnlySpan<int?> Assignments
    {
        get
        {
            ChronicleGuard.ThrowIfTrue(Status != NavigationGuideStatus.Success, message: "Finish placement before reading assignments.");
            return _assignments;
        }
    }

    /// <summary>Checks at most <paramref name="maxRouteChecks"/> member and station pairs synchronously.</summary>
    /// <remarks>
    /// When all footprints match, a reachable station that overlaps an assignment or reservation
    /// can be skipped for the rest of the pass. A route miss applies only to the current member.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The route limit is negative.</exception>
    /// <returns>
    /// Pending permits another slice. Success completes the pass, including any unassigned members.
    /// Other results stop the batch without publishing assignments. Restart with fresh inputs.
    /// Each check has its own query budget. This limit does not bound frame time.
    /// </returns>
    public NavigationGuideStatus Advance(int maxRouteChecks)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(maxRouteChecks < 0, maxRouteChecks, nameof(maxRouteChecks));
        var status = Status;
        if (status != NavigationGuideStatus.Pending)
            return status;

        while (_member < _assignments.Length && _firstFree < _stations.Length)
        {
            if (!FindCandidate())
            {
                FinishScan();
                continue;
            }
            if (maxRouteChecks == 0)
                return NavigationGuideStatus.Pending;

            maxRouteChecks--;
            status = CheckCandidate();
            if (status != NavigationGuideStatus.Success)
                return _status = status;
        }

        _status = NavigationGuideStatus.Success;
        return Status;
    }

    private NavigationGuideStatus CheckCandidate()
    {
        int actor = _search == Search.Alternative ? _stations[_occupied].Member : _member;
        var status = _cells != null
            ? CheckTopDown(_members[actor], _cells[_station], out var position)
            : CheckSpatial(_members[actor], _feet![_station], out position);
        if (status is not (NavigationGuideStatus.Success or NavigationGuideStatus.InvalidEnd or NavigationGuideStatus.NoPath))
            return status;

        if (status != NavigationGuideStatus.Success)
        {
            _station++;
            return NavigationGuideStatus.Success;
        }

        // A different challenger could fit even if this one cannot.
        if (_search == Search.Alternative)
            _stations[_occupied].State = Availability.Exchangeable;
        if (Fits(actor, position))
            Accept(actor, position);
        else
        {
            SkipOverlapForEqualBodies();
            _station++;
        }
        return NavigationGuideStatus.Success;
    }

    // Exchanges keep every occupied position. Equal bodies keep the same space,
    // and changing a reservation invalidates a pending pass.
    private void SkipOverlapForEqualBodies()
    {
        if (!_uniformFootprints)
            return;

        _stations[_station].State = Availability.Closed;
        AdvanceFirstFree();
    }

    private bool FindCandidate()
    {
        var wanted = _search == Search.Occupied ? Availability.Exchangeable : Availability.Free;
        while (_station < _stations.Length)
        {
            if (_stations[_station].State == wanted)
                return true;
            _station++;
        }
        return false;
    }

    private void FinishScan()
    {
        // Free search failed. Try occupied places in authored order, resuming
        // after the challenged place if its owner cannot move elsewhere.
        if (_search == Search.Occupied)
            NextMember();
        else
        {
            _station = _search == Search.Free ? 0 : _occupied + 1;
            _search = Search.Occupied;
        }
    }

    // Both members of an exchange must use the same station position.
    // The owner keeps it until the alternative has passed every check.
    private Vector3d AssignedPosition(int actor, int station) =>
        _feet != null ? _feet[station].Position : _centers![actor];

    internal bool TryGetSpace(FormationReservations reservations, int memberIndex, out FormationFootprint space)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(memberIndex < 0 || memberIndex >= _members.Length,
            memberIndex, nameof(memberIndex));
        space = default;
        if (Status != NavigationGuideStatus.Success || !reservations.Matches(_context)
            || (_reservations != null && reservations != _reservations)
            || _assignments[memberIndex] is not int station)
            return false;

        space = _members[memberIndex].At(AssignedPosition(memberIndex, station));
        return true;
    }

    private bool Fits(int actor, in Vector3d position)
    {
        var candidate = _members[actor].At(position);
        if (_search == Search.Alternative
            && candidate.Overlaps(_members[_member].At(AssignedPosition(actor, _occupied))))
            return false;

        for (int i = 0; i < _member; i++)
        {
            // Omit the displaced body on both sides of a proposed exchange.
            if (i == actor || _assignments[i] is not int place || place == _station)
                continue;

            if (candidate.Overlaps(_members[i].At(AssignedPosition(i, place))))
                return false;
        }
        return true;
    }

    private void Accept(int actor, in Vector3d position)
    {
        if (_search == Search.Occupied)
        {
            _occupied = _station;
            // Free places only disappear. If every alternative misses on this
            // publication, later challengers cannot move this owner either.
            _stations[_occupied].State = Availability.Closed;
            _search = Search.Alternative;
            _station = _firstFree;
            return;
        }

        // Neither side changes until both routes and both new footprints fit.
        if (_search == Search.Alternative)
            Assign(_member, _occupied, AssignedPosition(actor, _occupied));
        Assign(actor, _station, position);
        AdvanceFirstFree();
        NextMember();
    }

    private void AdvanceFirstFree()
    {
        while (_firstFree < _stations.Length && _stations[_firstFree].State != Availability.Free)
            _firstFree++;
    }

    private void Assign(int actor, int station, in Vector3d position)
    {
        _assignments[actor] = station;
        _stations[station] = new Station { Member = actor, State = Availability.Exchangeable };
        if (_centers != null)
            _centers[actor] = position;
    }

    private void NextMember()
    {
        _member++;
        _station = _firstFree;
        _search = Search.Free;
    }
}
