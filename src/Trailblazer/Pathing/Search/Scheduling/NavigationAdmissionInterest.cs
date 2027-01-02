//=======================================================================
// NavigationAdmissionInterest.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>One reusable place in the ticket admission queue, owned by a waiting steering session.</summary>
internal sealed class NavigationAdmissionInterest
{
    internal NavigationGuideScheduler? Owner;
    internal NavigationAdmissionInterest? Previous;
    internal NavigationAdmissionInterest? Next;
    internal long DescriptorBytes;
    internal long GrantedFrame = -1;

    internal void Cancel() => Owner?.ReleaseAdmission(this);
}
