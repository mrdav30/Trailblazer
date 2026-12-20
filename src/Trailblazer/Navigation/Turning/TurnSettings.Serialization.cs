//=======================================================================
// TurnSettings.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Turning;

/// <content>Stages the same mode and rate for standalone and Navigator-owned turns.</content>
public readonly partial struct TurnSettings
{
    internal TurnSettings Record(IChronicler chronicler, bool immediateOnly = false)
    {
        var mode = Mode;
        var rate = Rate;
        // Both zero values are meaningful. Use invalid defaults so a missing
        // field cannot silently turn a gradual step into an instant turn or a pause.
        RecordValues.Look(chronicler, ref mode, "TurnMode", (TurnMode)255);
        RecordValues.Look(chronicler, ref rate, "TurnRate", Fixed64.MinValue);
        ChronicleGuard.ThrowIfTrue(mode is not (TurnMode.Immediate or TurnMode.Interpolated or TurnMode.AngularSpeed)
            || (immediateOnly && mode != TurnMode.Immediate),
            message: "The saved turn mode is not supported by this actor.");
        ChronicleGuard.ThrowIfTrue(rate < Fixed64.Zero || (mode == TurnMode.Immediate && rate != Fixed64.Zero),
            message: "The saved turn rate must be nonnegative and zero for immediate turns.");
        return new TurnSettings(mode, rate);
    }
}
