//=======================================================================
// NavTurning2D.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Turning;

/// <content>Restores planar turn intent between steps. The host owns the accepted pose and clock.</content>
public sealed partial class NavTurning2D
{
    // Missing or null deep records leave a fresh staging instance untouched.
    internal bool HasLoadedRecord { get; private set; }

    internal void RestoreValidatedTurn(NavTurning2D staged)
    {
        Settings = staged.Settings;
        CanTurn = staged.CanTurn;
        _requests = staged._requests;
        _collision.Armed = staged._collision.Armed;
        _collision.Travel = staged._collision.Travel;
    }

    /// <inheritdoc />
    public void RecordData(IChronicler chronicler)
    {
        RequireNoProposal();
        if (chronicler.Mode == SerializationMode.Loading)
            RequireStandalone();
        int version = 2;
        var mode = Mode;
        bool canTurn = CanTurn;
        var requests = _requests;
        var travel = _collision.Travel;

        // Spatial turns also use version 2. A distinct key prevents either reader
        // from accepting the other dimension's record through missing-field defaults.
        RecordValues.Look(chronicler, ref version, "PlanarTurnSchemaVersion", 0);
        RecordValues.Look(chronicler, ref mode, "Mode", default);
        RecordValues.Look(chronicler, ref canTurn, "CanTurn", true);
        var settings = Settings.Record(chronicler, immediateOnly: Mode == NavigationMode2D.SideView);
        RecordValues.Look(chronicler, ref requests.TargetReached, "TargetReached", true);
        RecordValues.Look(chronicler, ref requests.Target, "Target", Fixed64.MinValue);
        RecordValues.Look(chronicler, ref requests.ActiveRate, "ActiveRateRadians", Fixed64.Zero);
        RecordValues.Look(chronicler, ref requests.PendingTarget, "BufferedTarget", null);
        RecordValues.Look(chronicler, ref requests.PendingRate, "BufferedRateRadians", Fixed64.Zero);
        RecordValues.Look(chronicler, ref travel, "CollisionTravel", Vector2d.Zero);
        if (chronicler.Mode != SerializationMode.Loading)
            return;

        ChronicleGuard.ThrowIfTrue(version != 2 || mode != Mode,
            message: "The saved planar turn requires a supported schema and a matching mode.");
        ChronicleGuard.ThrowIfTrue(Mode == NavigationMode2D.SideView && travel.Y != Fixed64.Zero,
            message: "A side-view collision turn requires horizontal travel.");
        ValidateRecordedRequests(requests);
        _collision.Armed = travel != default;
        _collision.Travel = travel;
        Settings = settings;
        CanTurn = canTurn;
        _requests = requests;
        HasLoadedRecord = true;
    }

    private void ValidateRecordedRequests(in TurnRequests<Fixed64> requests)
    {
        ValidateRecordedTarget(requests.Target);
        if (requests.PendingTarget is Fixed64 pending)
            ValidateRecordedTarget(pending);
        bool topDown = Mode == NavigationMode2D.TopDown;
        ValidateRecordedRate(requests.ActiveRate, topDown && !requests.TargetReached);
        ValidateRecordedRate(requests.PendingRate, topDown && requests.PendingTarget.HasValue);
    }

    private void ValidateRecordedTarget(Fixed64 target) =>
        ChronicleGuard.ThrowIfTrue(Mode == NavigationMode2D.TopDown
            ? target < -Fixed64.Pi || target >= Fixed64.Pi
            : target != Fixed64.One && target != -Fixed64.One,
            message: "A saved turn needs a canonical angle or a horizontal facing sign.");

    private static void ValidateRecordedRate(Fixed64 rate, bool allowed) =>
        ChronicleGuard.ThrowIfTrue(rate < Fixed64.Zero || (!allowed && rate != Fixed64.Zero),
            message: "Saved angular speeds must be nonnegative. Only top-down turns can carry rate overrides.");
}
