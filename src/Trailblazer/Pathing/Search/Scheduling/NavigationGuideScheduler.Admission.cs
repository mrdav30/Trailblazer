//=======================================================================
// NavigationGuideScheduler.Admission.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <content>Gives waiting steering sessions a frame to submit from their current foot.</content>
internal sealed partial class NavigationGuideScheduler
{
    private NavigationAdmissionInterest? _admissionFirst;
    private NavigationAdmissionInterest? _admissionLast;
    private bool _grantFirst = true;
    private int _offeredSlots;
    private long _offeredBytes;

    // An explicit ticket has no durable owner to retry it. A steering session
    // keeps only its place here, never a snapshot of a moving start.
    private bool TryAdmit(long bytes, ref NavigationAdmissionAttempt attempt)
    {
        if (!attempt.Steering)
            return _context.IsFixedFrameOpen ? HasSurplus(bytes) : HasRequestCapacity(bytes);
        // A proposed replacement must compete as a new order, without
        // consuming or displacing the journey's existing place on refusal.
        var interest = attempt.Interest;
        if (HasRequestCapacity(bytes) && (_admissionFirst == null ||
            (!attempt.Replacement && interest?.GrantedFrame == _context.FrameCount) ||
            (_admissionFirst.GrantedFrame == _context.FrameCount && HasSurplus(bytes))))
        {
            interest?.Cancel();
            return true;
        }

        attempt.Impossible = bytes > _settings.MaxRetainedDescriptorBytes;
        if (!attempt.Impossible && !attempt.Replacement)
        {
            interest = attempt.Interest ??= new NavigationAdmissionInterest();
            interest.DescriptorBytes = bytes;
            if (interest.Owner == null)
            {
                interest.Owner = this;
                AppendAdmission(interest);
            }
        }
        return false;
    }

    // Once everyone has a turn, spare room can serve new orders, including
    // replacements. Never count an unconsumed offer as spare capacity.
    private bool HasSurplus(long bytes) =>
        _offeredSlots < _settings.MaxRetainedRequests - _count
        && bytes <= _settings.MaxRetainedDescriptorBytes - _descriptorBytes - _offeredBytes;

    private void GrantAdmissionTurns()
    {
        _offeredSlots = 0;
        _offeredBytes = 0;
        int slots = _settings.MaxRetainedRequests - _count;
        if (_admissionFirst == null || slots == 0)
            return;
        int remaining = _settings.OperationStepLimit - LastFrameOperationCount;
        if (HasBuildWork)
        {
            if (remaining == 1)
            {
                _grantFirst = !_grantFirst;
                if (_grantFirst)
                    return;
            }
            else
                remaining /= 2;
        }

        long free = _settings.MaxRetainedDescriptorBytes - _descriptorBytes;
        int turns = System.Math.Min(slots, remaining);
        // Rotate only seats actually offered. Unused turns expire after this
        // frame, so a paused actor cannot reserve the next available seat.
        for (int i = 0; i < turns; i++)
        {
            var first = _admissionFirst;
            if (first == null || first.GrantedFrame == _context.FrameCount)
                break;
            LastFrameOperationCount++;
            // A session that skipped its turn can rejoin when it steps
            // again. Don't offer a paused actor every future opening.
            if (first.GrantedFrame >= 0)
            {
                ReleaseAdmission(first);
                continue;
            }
            // After an offer, keep the next waiter first next frame.
            // With no offers, a slow collector may leave room for a smaller order.
            if (first.DescriptorBytes > free && i != 0)
                break;
            UnlinkAdmission(first);
            AppendAdmission(first);
            if (first.DescriptorBytes > free)
                break;
            _offeredSlots++;
            _offeredBytes += first.DescriptorBytes;
            free -= first.DescriptorBytes;
            first.GrantedFrame = _context.FrameCount;
        }
    }

    internal void ReleaseAdmission(NavigationAdmissionInterest interest)
    {
        lock (_sync)
        {
            if (interest.GrantedFrame == _context.FrameCount)
            {
                _offeredSlots--;
                _offeredBytes -= interest.DescriptorBytes;
            }
            UnlinkAdmission(interest);
            interest.Owner = null;
            interest.GrantedFrame = -1;
        }
    }

    private void AppendAdmission(NavigationAdmissionInterest interest)
    {
        interest.Previous = _admissionLast;
        if (_admissionLast == null)
            _admissionFirst = interest;
        else
            _admissionLast.Next = interest;
        _admissionLast = interest;
    }

    private void UnlinkAdmission(NavigationAdmissionInterest interest)
    {
        if (interest.Previous == null)
            _admissionFirst = interest.Next;
        else
            interest.Previous.Next = interest.Next;
        if (interest.Next == null)
            _admissionLast = interest.Previous;
        else
            interest.Next.Previous = interest.Previous;
        interest.Previous = interest.Next = null;
    }
}
