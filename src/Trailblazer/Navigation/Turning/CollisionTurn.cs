//=======================================================================
// CollisionTurn.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Navigation.Turning;

/// <summary>Shared admission policy for an idle turn. Each host supplies its own movement plane.</summary>
internal struct CollisionTurn<T> where T : struct
{
    private Fixed64 _radius;
    private Fixed64 _minimumTravel;
    private int _minimumFrameRate;

    internal Fixed64 Radius
    {
        readonly get => _radius;
        set
        {
            _radius = value;
            _minimumFrameRate = 0;
        }
    }

    internal Func<bool>? Predicate;
    internal T Travel;
    internal bool Armed;
    internal bool Evaluating { get; private set; }

    internal void Clear()
    {
        Armed = false;
        Travel = default;
    }

    internal void Report(T travel)
    {
        Armed = true;
        Travel = travel;
    }

    private Fixed64 MinimumTravel(int frameRate)
    {
        // Only the radius and positive frame rate determine this threshold.
        // Recheck displacement and host permission on every eligible frame.
        if (frameRate != _minimumFrameRate)
        {
            _minimumTravel = Radius / frameRate * Fixed64.Half;
            _minimumFrameRate = frameRate;
        }
        return _minimumTravel;
    }

    internal bool MeetsMinimumTravel(int frameRate, Fixed64 x, Fixed64 y, Fixed64 z = default)
    {
        var minimum = MinimumTravel(frameRate);
        // One component can prove admission. Smaller components can still
        // reach the threshold together, so compare their exact squared length.
        return FixedMath.Abs(x) >= minimum || FixedMath.Abs(y) >= minimum || FixedMath.Abs(z) >= minimum
            || Vector3d.CompareMagnitudeSquared(new Vector3d(x, y, z), new Vector3d(minimum, default, default)) >= 0;
    }

    internal bool Allows(TrailblazerWorldContext context, bool navigatorOwned, in StandaloneTurnFrame frame)
    {
        if (Predicate == null)
            return true;

        // A veto may pause, cancel or request a turn. The caller rechecks intent
        // after this returns. Navigator validates its own epoch before submission.
        Evaluating = true;
        try
        {
            bool allowed = Predicate();
            if (!navigatorOwned)
                frame.Validate(context);
            return allowed;
        }
        finally
        {
            Evaluating = false;
        }
    }

    internal readonly void RequireOutsideCallback() =>
        ChronicleGuard.ThrowIfTrue(Evaluating, message: "Cannot replace collision evidence from its veto callback.");
}
