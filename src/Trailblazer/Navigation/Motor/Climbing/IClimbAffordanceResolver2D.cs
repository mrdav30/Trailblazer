//=======================================================================
// IClimbAffordanceResolver2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Motor;

/// <summary>Samples a side-view ladder or ledge at the accepted body center for one fixed step.</summary>
/// <remarks>Use a stable selection order. Do not mutate the motor or advance the world during the callback.</remarks>
public interface IClimbAffordanceResolver2D
{
    /// <summary>Returns fresh attachment and exit clearance evidence, or false to release the actor.</summary>
    bool TryResolveClimbAffordance(NavigationPose2D pose, out ClimbAffordanceSnapshot2D snapshot);
}
