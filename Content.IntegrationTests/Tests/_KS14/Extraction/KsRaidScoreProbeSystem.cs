#nullable enable
using System.Collections.Generic;
using Content.Server._KS14.Extraction.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Records every score change the scoring system announces. The test assembly's systems are registered on both
///         sides; only the server half sees the event.
/// </summary>
public sealed partial class KsRaidScoreProbeSystem : EntitySystem
{
    public readonly List<(NetUserId UserId, int Score)> Changes = new();

    [SubscribeLocalEvent]
    private void OnScoreChanged(ref KsRaidScoreChangedEvent args)
    {
        Changes.Add((args.UserId, args.Score));
    }
}
