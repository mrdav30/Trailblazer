//=======================================================================
// TurnRequests.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Turning;

/// <summary>
/// One active goal and one buffered successor. Each owns its rate override.
/// Zero selects live tuning. The dimensional controller supplies the units.
/// </summary>
internal struct TurnRequests<T> where T : struct
{
    internal T Target;
    internal bool TargetReached;
    internal Fixed64 ActiveRate;
    internal T? PendingTarget;
    internal Fixed64 PendingRate;

    internal void Buffer(T target, Fixed64 rate)
    {
        PendingTarget = target;
        PendingRate = rate;
    }

    internal void Start(T target, Fixed64 rate)
    {
        Target = target;
        TargetReached = false;
        ActiveRate = rate;
        ClearPending();
    }

    // Only commit promotes a request or spends collision evidence. Both dimensions
    // compare the resulting goal against their native accepted orientation.
    internal void Commit<TTravel>(TurnStep step, in T next, ref CollisionTurn<TTravel> collision)
        where TTravel : struct
    {
        if (step == TurnStep.Start)
        {
            Start(next, PendingRate);
            return;
        }

        collision.Clear();
        if (step == TurnStep.BufferCollision)
            Buffer(next, default);
        else if (step != TurnStep.ConsumeCollision)
            Start(next, default);
    }

    internal void Stop()
    {
        TargetReached = true;
        ActiveRate = default;
    }

    internal void Cancel()
    {
        Stop();
        ClearPending();
    }

    private void ClearPending()
    {
        PendingTarget = null;
        PendingRate = default;
    }
}
