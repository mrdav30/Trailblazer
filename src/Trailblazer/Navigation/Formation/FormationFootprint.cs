//=======================================================================
// FormationFootprint.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation;

/// <summary>Physical space held by an assigned member, independent of its map and route.</summary>
internal readonly struct FormationFootprint
{
    internal FormationFootprint(in Vector3d position, Fixed64 radius, Fixed64 height)
    {
        Position = position;
        Radius = radius;
        Height = height;
    }

    private readonly Vector3d Position;
    private readonly Fixed64 Radius;
    private readonly Fixed64 Height;

    internal bool Overlaps(in FormationFootprint other)
    {
        // Reject separated axes before the wide squared-distance check. Both
        // the full coordinate gap and the sum of two nonnegative radii fit in ulong.
        ulong reach = (ulong)Radius.m_rawValue + (ulong)other.Radius.m_rawValue;
        if (Gap(Position.X, other.Position.X) > reach || Gap(Position.Z, other.Position.Z) > reach)
            return false;

        // A plane can cut a column or meet its base. Its top face is clear.
        if (Position.Y != other.Position.Y)
        {
            var lowerHeight = Position.Y < other.Position.Y ? Height : other.Height;
            if (Gap(Position.Y, other.Position.Y) >= (ulong)lowerHeight.m_rawValue)
                return false;
        }

        // Distinct points matter even with zero radius. Allow exact tangency.
        var center = Position.ToVector2d();
        var otherCenter = other.Position.ToVector2d();
        return center == otherCenter || Vector2d.CompareDistanceSquared(center, otherCenter,
            new Vector2d(Radius, default), new Vector2d(-other.Radius, default)) < 0;
    }

    private static ulong Gap(Fixed64 a, Fixed64 b) => a < b
        ? unchecked((ulong)(b.m_rawValue - a.m_rawValue))
        : unchecked((ulong)(a.m_rawValue - b.m_rawValue));
}
