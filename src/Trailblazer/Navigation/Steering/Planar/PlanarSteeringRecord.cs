//=======================================================================
// PlanarSteeringRecord.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <summary>Stages the durable settings and route shared by both planar hosts.</summary>
internal struct PlanarSteeringRecord
{
    internal TraversalMedium Medium;
    internal int VisibilityInterval;
    internal int? VisibilityPhase;
    internal string? AcceptedMap;
    internal NavigationAcquisitionMode AcquisitionMode;
    internal Fixed64 GroupFactor;
    internal Fixed64 AvoidFactor;
    internal GroupBehaviorWeights BehaviorWeights;
    internal PlanarTrek? Trek;
    internal NavigationCellAddress FormationGoal;

    internal void LookOptions(IChronicler chronicler)
    {
        RecordValues.Look(chronicler, ref AcceptedMap, "AcceptedMap", null);
        RecordValues.Look(chronicler, ref AcquisitionMode, "AcquisitionMode", NavigationAcquisitionMode.Immediate);
        RecordValues.Look(chronicler, ref VisibilityInterval, "VisibilityInterval", 0);
        RecordValues.Look(chronicler, ref VisibilityPhase, "VisibilityPhase", null);
        RecordValues.Look(chronicler, ref GroupFactor, "GroupFactor", LocalSteering.DefaultGroupFactor);
        RecordValues.Look(chronicler, ref AvoidFactor, "AvoidFactor", LocalSteering.DefaultAvoidFactor);
        RecordValues.Look(chronicler, ref BehaviorWeights, "BehaviorWeights", default);
        RecordNullableDeep.Look(chronicler, ref Trek, "Trek");
        if (Trek.HasValue)
            PlanarTrek.LookAddress(chronicler, ref FormationGoal, "Formation");
    }
}
