//=======================================================================
// Navigator2D.Guidance.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Admits route commands at the controller’s idle boundary.</content>
public abstract partial class Navigator2D
{
    private TrekSpeed _guidedSpeed;
    private Func<Vector2d, TrekSpeed, TrekSpeed>? _selectGuidedSpeed;

    /// <summary>Chooses this step's motor speed from the remaining planar leg vector and requested speed.</summary>
    /// <remarks>
    /// Optional host binding for controllers with steering and a motor. Called at most once on a nonzero
    /// guided leg before movement is prepared. Read the accepted pose and return a valid speed without
    /// mutating the simulation. Stationary keeps the heading available for turning. The binding is not saved.
    /// </remarks>
    public Func<Vector2d, TrekSpeed, TrekSpeed>? SelectGuidedSpeed
    {
        get => _selectGuidedSpeed;
        set
        {
            EnsureIdle();
            GuidedSpeed.RequireModules(Modules);
            _selectGuidedSpeed = value;
        }
    }

    /// <summary>Changes the installed motor's order for the active trek between frames.</summary>
    public void SetGuidedTrekSpeed(TrekSpeed speed)
    {
        EnsureIdle();
        GuidedSpeed.RequireActive(Modules, _steering?.HasIntent == true && !HasArrived);
        _guidedSpeed = speed;
    }

    private TrekSpeed RequestedSpeed(in TrekRequest2D input) => input.HasSpeed ? input.Speed : _guidedSpeed;

    private NavigationGuideStatus ApplySpeed(bool replacing, NavigationGuideStatus status, TrekSpeed? speed)
    {
        // The first order can be retained for retry after a transient failure. Replacements
        // leave the original order intact until a lease or scheduled ticket is accepted.
        if (!replacing || status is NavigationGuideStatus.Success or NavigationGuideStatus.Pending)
            _guidedSpeed = speed ?? TrekSpeed.Fast;
        return status;
    }

    /// <summary>Gets the policy used for future guide acquisition.</summary>
    public NavigationAcquisitionMode AcquisitionMode => RequireSteering().AcquisitionMode;

    /// <summary>Changes acquisition policy, preserving any adopted guide and its connector obligations.</summary>
    public void ConfigureAcquisitionMode(NavigationAcquisitionMode mode)
    {
        EnsureIdle();
        RequireSteering().SetAcquisitionMode(mode);
    }

    /// <summary>Sets an optional fixed-frame phase for looking ahead from an already accepted route center.</summary>
    /// <remarks>
    /// Only top-down guidance in Solid can preview the next certified ordinary leg.
    /// After a deflection, steering may prove the remaining same-map leg from the
    /// accepted center before returning to the source. A null phase disables lookahead.
    /// </remarks>
    public void ConfigurePathRechecks(int intervalFrames, int? phase = null)
    {
        EnsureIdle();
        RequireSteering().SetPathRechecks(intervalFrames, phase);
    }

    /// <summary>Gets the movement group ID or -1 outside a group.</summary>
    public int MovementGroupId => _steering?.MovementGroupId ?? -1;

    /// <summary>Replaces guidance with a route from the accepted center's cell to the destination.</summary>
    /// <returns>Success or scheduled Pending accepts a replacement. A refusal leaves existing guidance intact.</returns>
    public NavigationGuideStatus ApplyGuidedTrekRequest(NavigationCellAddress destination, NavigationAreaPolicyKey policy,
        PathAlgorithm algorithm, NavigationWorkBudget budget) =>
        ApplyGuidedTrekRequest(destination, policy, algorithm, budget, -1);

    /// <summary>Replaces guidance and optionally joins a movement group or admits authored actions.</summary>
    /// <remarks>
    /// The optional motor speed defaults to Fast. Omit it for host propulsion.
    /// The destination defaults to the current medium. Changing medium requires an authored action and allowTransitions.
    /// The supplied budget bounds acquisition and each separate guided movement proof.
    /// A positive arrival radius allows reachable centers within the inclusive range of the requested
    /// destination center on its map. The accepted pose can complete the final proved leg within that range.
    /// </remarks>
    /// <returns>Success or scheduled Pending accepts a replacement. A refusal leaves existing guidance intact.</returns>
    public NavigationGuideStatus ApplyGuidedTrekRequest(NavigationCellAddress destination, NavigationAreaPolicyKey policy,
        PathAlgorithm algorithm, NavigationWorkBudget budget, int groupId = -1, bool allowTransitions = false,
        Fixed64? arrivalRadius = null, TraversalMedium? destinationMedium = null, TrekSpeed? speed = null)
    {
        EnsureIdle();
        if (speed.HasValue)
            RequireMotor();
        var steering = RequireSteering();
        bool replacing = steering.HasIntent;
        var status = steering.RequestTopDown(destination, policy, algorithm, budget, groupId, allowTransitions,
            arrivalRadius, destinationMedium);
        return ApplySpeed(replacing, status, speed);
    }

    /// <summary>Replaces guidance from the current support anchor or free cell to the destination.</summary>
    /// <remarks>
    /// The optional motor speed defaults to Fast. Omit it for host propulsion.
    /// Solid starts require the exact supported anchor. Liquid and Gas start in the cell containing the accepted center.
    /// A scheduled guide can return from a moved, grounded center on the source support before advancing.
    /// A positive arrival radius allows reachable support anchors within the inclusive range on the
    /// destination map. The accepted pose can complete the final proved leg within that range with walkable support.
    /// </remarks>
    /// <returns>Success or scheduled Pending accepts a replacement. A refusal leaves existing guidance intact.</returns>
    public NavigationGuideStatus ApplySideViewGuidedTrekRequest(NavigationCellAddress source,
        NavigationCellAddress destination, NavigationAreaPolicyKey policy, PathAlgorithm algorithm, NavigationWorkBudget budget,
        Fixed64? arrivalRadius = null, TrekSpeed? speed = null) =>
        ApplySideViewGuidedTrekRequest(source, destination, policy, algorithm, budget, allowTransitions: false,
            arrivalRadius: arrivalRadius, speed: speed);

    /// <summary>Replaces side-view guidance with optional authored actions held for host execution.</summary>
    /// <remarks>The destination defaults to the current medium. A change requires allowTransitions.
    /// Radius applies only at the destination. The motor speed defaults to Fast. Omit it for host propulsion.</remarks>
    /// <returns>Success or scheduled Pending accepts a replacement. A refusal leaves existing guidance intact.</returns>
    public NavigationGuideStatus ApplySideViewGuidedTrekRequest(NavigationCellAddress source,
        NavigationCellAddress destination, NavigationAreaPolicyKey policy, PathAlgorithm algorithm, NavigationWorkBudget budget,
        bool allowTransitions, Fixed64? arrivalRadius = null, TraversalMedium? destinationMedium = null, TrekSpeed? speed = null)
    {
        EnsureIdle();
        if (speed.HasValue)
            RequireMotor();
        var steering = RequireSteering();
        bool replacing = steering.HasIntent;
        var status = steering.RequestSideView(source, destination, policy, algorithm, budget, allowTransitions,
            arrivalRadius, destinationMedium);
        return ApplySpeed(replacing, status, speed);
    }
}
