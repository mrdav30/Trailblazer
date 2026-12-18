//=======================================================================
// IClimbAffordanceResolver.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Provides host-owned climb affordance snapshots to the navigation runtime.
/// </summary>
public interface IClimbAffordanceResolver
{
    /// <summary>
    /// Supplies reach and clearance for one step. Renew the same kind, ID and lifetime while attached.
    /// During a mantle, authorize the same world-space root target on every step, including retries.
    /// </summary>
    bool TryResolveClimbAffordance(TrekRequest request, TransitState currentState, out ClimbAffordanceSnapshot snapshot);
}
