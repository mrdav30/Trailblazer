//=======================================================================
// NavigationAdmissionAttempt.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Separates explicit tickets and transactional replacements from durable steering retries.</summary>
internal struct NavigationAdmissionAttempt
{
    internal readonly bool Steering;
    internal readonly bool Replacement;
    internal NavigationAdmissionInterest? Interest;
    internal bool Impossible;

    internal NavigationAdmissionAttempt(NavigationAdmissionInterest? interest, bool replacement = false)
    {
        Steering = true;
        Replacement = replacement;
        Interest = interest;
    }
}
