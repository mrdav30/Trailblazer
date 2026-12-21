//=======================================================================
// NavigationProfilePublication.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.ExceptionServices;

namespace Trailblazer.Navigation;

/// <summary>Limits a replacement callback to its own synchronous physical commit.</summary>
internal struct NavigationProfilePublication
{
    private bool _closed;
    private bool _published;

    internal void Publish()
    {
        ChronicleGuard.ThrowIfTrue(_closed | _published, message: "The host publisher belongs to one synchronous commit.");
        _published = true;
    }

    internal void Close() => _closed = true;

    // Both envelopes are already committed when listeners run. Surface both
    // notification failures without hiding the first one or retrying publication.
    internal readonly NavigationProfileReplacementStatus Complete(NavigationProfileReplacementStatus status,
        Exception? navigationFailure, Exception? physicalFailure)
    {
        bool accepted = status == NavigationProfileReplacementStatus.Applied;
        ChronicleGuard.ThrowIfTrue(accepted != _published, message: "The host must publish exactly once on acceptance.");
        if (!accepted)
            return status;
        if (navigationFailure != null && physicalFailure != null)
            throw new AggregateException(navigationFailure, physicalFailure);
        if ((navigationFailure ?? physicalFailure) is Exception failure)
            ExceptionDispatchInfo.Capture(failure).Throw();
        return NavigationProfileReplacementStatus.Applied;
    }
}
