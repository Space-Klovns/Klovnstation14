#nullable enable
using System.Collections.Generic;
using Content.Shared._KS14.Signal.SignalSpeaker.Components;
using Content.Shared.Chat;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Signal;

/// <summary>
///     What each signal speaker said aloud.
/// </summary>
public sealed partial class KsSignalSpeakerProbeSystem : EntitySystem
{
    public readonly List<(EntityUid Uid, string Message)> Spoken = new();

    [SubscribeLocalEvent]
    private void OnSpoke(EntityUid uid, SignalSpeakerComponent component, EntitySpokeEvent args) // a class event: no Entity<T> handler
    {
        Spoken.Add((uid, args.Message));
    }
}
