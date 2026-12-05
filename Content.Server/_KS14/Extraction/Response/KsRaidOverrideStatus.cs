using System.Numerics;
using Content.Server._KS14.Extraction.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Home;
using Content.Shared._KS14.Extraction.Response;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Response;

/// <summary>
///     What the override is doing now (<see cref="KsRaidOverrideSystem.GetStatus"/>). Times are from now.
/// </summary>
public readonly record struct KsRaidOverrideStatus(
    KsRaidOverrideStage Stage,
    TimeSpan? WindUpLeft,
    int Crew,
    TimeSpan? OriginalRemaining,
    TimeSpan? Remaining,
    bool HasConsole);
