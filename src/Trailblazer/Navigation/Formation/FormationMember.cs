//=======================================================================
// FormationMember.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>Captures a member's accepted start and travel permissions for one placement order.</summary>
/// <remarks>
/// Use the same dimension for the whole batch. Member indices follow the input order.
/// Capture again if a member moves or its permissions change before assignment finishes.
/// </remarks>
public readonly struct FormationMember
{
    /// <summary>Captures a top-down center on a named map. Side-view profiles are unsupported.</summary>
    public FormationMember(string mapId, Vector2d center, NavigationAgentProfile2D profile,
        NavigationAreaPolicyKey policy, TraversalMedium medium = TraversalMedium.Solid)
    {
        ChronicleGuard.ThrowIfArgument(string.IsNullOrWhiteSpace(mapId), nameof(mapId));
        ChronicleGuard.ThrowIfArgument(profile.Mode != NavigationMode2D.TopDown, nameof(profile));
        Validate(profile.AllowedMedia, policy, medium);
        MapId = mapId;
        Center = center;
        Radius = profile.Radius;
        Capabilities = profile.Capabilities;
        Policy = policy;
        Medium = medium;
    }

    /// <summary>Captures a spatial foot. Pass a null map ID to let pathing resolve the start map.</summary>
    public FormationMember(string? mapId, Vector3d foot, NavigationAgentProfile profile,
        NavigationAreaPolicyKey policy, TraversalMedium medium = TraversalMedium.Solid)
    {
        ChronicleGuard.ThrowIfArgument(mapId != null && string.IsNullOrWhiteSpace(mapId), nameof(mapId));
        profile.Validate(nameof(profile));
        Validate(profile.AllowedMedia, policy, medium);
        MapId = mapId;
        Center = foot.ToVector2d();
        _elevation = foot.Y;
        Radius = profile.Shape.Radius;
        _height = profile.Shape.Height;
        _rootOffset = profile.Shape.RootToFootOffsetY;
        _step = profile.MaxStepUp;
        _drop = profile.MaxDropDown;
        _media = profile.AllowedMedia;
        Capabilities = profile.Capabilities;
        Policy = policy;
        Medium = medium;
    }

    private static void Validate(TraversalMedia allowed, NavigationAreaPolicyKey policy, TraversalMedium medium)
    {
        policy.Validate(nameof(policy));
        ChronicleGuard.ThrowIfArgument((allowed & NavigationCell.ToMedia(medium)) == 0, nameof(medium));
    }

    internal readonly string? MapId;
    internal readonly Vector2d Center;
    internal readonly Fixed64 Radius;
    internal readonly TraversalCapability Capabilities;
    internal readonly NavigationAreaPolicyKey Policy;
    internal readonly TraversalMedium Medium;
    private readonly Fixed64 _height;
    private readonly Fixed64 _elevation;
    private readonly Fixed64 _rootOffset;
    private readonly Fixed64 _step;
    private readonly Fixed64 _drop;
    private readonly TraversalMedia _media;

    // Spatial shapes always have positive height. A top-down circle gets
    // its plane from the published layer, even when the map is elevated.
    internal bool IsSpatial => _height > Fixed64.Zero;
    internal NavigationEndpoint SpatialStart => new(new Vector3d(Center.X, _elevation, Center.Y), MapId);
    internal NavigationAgentProfile SpatialProfile => new(new KinematicBodyShape(Radius, _height, _rootOffset),
        _step, _drop, _media, Capabilities);

    internal bool Overlaps(in Vector3d position, in FormationMember other, in Vector3d otherPosition)
    {
        // Reject separated axes before the wide squared-distance check. Both
        // the full coordinate gap and the sum of two nonnegative radii fit in ulong.
        ulong reach = (ulong)Radius.m_rawValue + (ulong)other.Radius.m_rawValue;
        if (Gap(position.X, otherPosition.X) > reach || Gap(position.Z, otherPosition.Z) > reach)
            return false;

        // A planar circle has zero height, so only equal planes can overlap.
        if (position.Y != otherPosition.Y)
        {
            var lowerHeight = position.Y < otherPosition.Y ? _height : other._height;
            if (Gap(position.Y, otherPosition.Y) >= (ulong)lowerHeight.m_rawValue)
                return false;
        }

        // Distinct points matter even with zero radius. Allow exact tangency.
        var center = position.ToVector2d();
        var otherCenter = otherPosition.ToVector2d();
        return center == otherCenter || Vector2d.CompareDistanceSquared(center, otherCenter,
            new Vector2d(Radius, default), new Vector2d(-other.Radius, default)) < 0;
    }

    private static ulong Gap(Fixed64 a, Fixed64 b) => a < b
        ? unchecked((ulong)(b.m_rawValue - a.m_rawValue))
        : unchecked((ulong)(a.m_rawValue - b.m_rawValue));
}
