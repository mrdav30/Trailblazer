//=======================================================================
// TransitState.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Reports the physical conditions accepted by a spatial motor.</summary>
/// <remarks>
/// A motor keeps this view live across steps and profile changes. Use <see cref="ToTrekCondition"/>
/// to retain a value snapshot. Only an accepted step advances <see cref="PreviousState"/>.
/// </remarks>
public class TransitState
{
    private TrekCondition _current;

    /// <summary>Gets the physical medium, independent of the guide cursor.</summary>
    public TraversalMedium Medium => _current.Medium;

    /// <summary>Gets the Y coordinate of the active surface, including the water level in Liquid.</summary>
    public Fixed64 SurfaceLevel => _current.SurfaceLevel;

    /// <summary>Gets the ceiling height, or the maximum fixed-point value without a ceiling.</summary>
    public Fixed64 CeilingLevel => _current.CeilingLevel;

    /// <summary>Gets the support sample, including a floor reported underneath water.</summary>
    public GroundCondition? GroundState => _current.GroundState;

    /// <summary>Gets the solid support normal. Outside Solid, movement uses world up.</summary>
    public Vector3d SurfaceNormal { get; private set; }

    /// <summary>Gets the inclination of the active solid surface in degrees.</summary>
    public Fixed64 SlopeAngle { get; private set; }

    /// <summary>Gets the starting contact of the last accepted step, or null before the first commit.</summary>
    public TrekCondition? PreviousState { get; private set; }

    /// <summary>Gets the previous medium, or Unknown when there is no previous sample.</summary>
    public TraversalMedium PreviousMedium => PreviousState?.Medium ?? TraversalMedium.Unknown;

    internal TransitState() => _current = new TrekCondition();

    /// <summary>Creates a detached view of an initial contact.</summary>
    public TransitState(TrekCondition condition) => Refresh(condition);

    /// <summary>Creates a detached view of two contacts.</summary>
    public TransitState(TrekCondition condition, TrekCondition? previous) => Restore(condition, previous);

    internal void Restore(in TrekCondition condition, TrekCondition? previous)
    {
        PreviousState = previous;
        Refresh(condition);
    }

    internal void Advance(in TrekCondition condition)
    {
        PreviousState = _current;
        Refresh(condition);
    }

    internal void Refresh(in TrekCondition condition)
    {
        _current = condition;
        if (Medium == TraversalMedium.Solid)
        {
            SurfaceNormal = condition.GroundState?.SurfaceNormal ?? Vector3d.Zero;
            // Exact level support is common on landings and ordinary steps. Keep every incline on the angle path.
            SlopeAngle = SurfaceNormal == Vector3d.Up ? Fixed64.Zero : Vector3d.Angle(Vector3d.Up, SurfaceNormal);
        }
        else
        {
            SurfaceNormal = Vector3d.Up;
            SlopeAngle = Fixed64.Zero;
        }
    }

    /// <summary>
    /// Calculates the signed angle of the current surface slope relative to the specified movement direction.
    /// </summary>
    /// <param name="moveDirection">
    /// The movement direction vector used to determine the orientation relative to the slope.
    /// If this value is <see cref="Vector3d.Zero"/>, the method treats the movement as oriented downhill.
    /// </param>
    /// <returns>
    /// The signed slope angle in degrees.
    /// A negative value indicates movement downhill, and a positive value indicates movement uphill.
    /// Returns zero if the surface is flat. Contour travel retains the positive
    /// surface inclination so support and slope-speed limits still apply.
    /// </returns>
    public Fixed64 GetSignedSlopeAngle(Vector3d moveDirection)
    {
        if (SlopeAngle == Fixed64.Zero)
            return Fixed64.Zero;

        // Treat downhill as gravity-biased when idle.
        if (moveDirection == Vector3d.Zero)
            return -SlopeAngle;

        moveDirection.Y = Fixed64.Zero;
        int projection = Vector3d.CompareProjection(moveDirection, Vector3d.Zero, SurfaceNormal);
        return projection > 0 ? -SlopeAngle : SlopeAngle;
    }

    /// <summary>Checks whether the accepted root lies below the active liquid surface, even without Water installed.</summary>
    /// <param name="rootY">The Y coordinate of the host's accepted root in world units.</param>
    public bool IsSubmerged(Fixed64 rootY) => Medium == TraversalMedium.Liquid && rootY < SurfaceLevel;

    /// <summary>Copies the current contact, including any sampled platform.</summary>
    public TrekCondition ToTrekCondition() => _current;
}
