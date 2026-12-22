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
    internal Fixed64 Radius;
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

    internal readonly Fixed64 MinimumTravel(int frameRate) => Radius / frameRate * Fixed64.Half;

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
