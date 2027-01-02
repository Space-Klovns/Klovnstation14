using System.Collections.Generic;
using Content.Server.Radio;
using Content.Shared.Chat;
using Content.Shared.Radio.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Language;

/// <summary>
///     What each radio with a speaker said aloud.
/// </summary>
public sealed partial class KsSpokenTextProbeSystem : EntitySystem
{
    public readonly List<(EntityUid Uid, string Message)> Spoken = new();

    /// <summary>
    ///     Who each message received said was speaking, null for its source, by what also has a <see cref="TelecomExemptComponent"/>.
    /// </summary>
    public readonly List<string> NamesReceived = new();

    [SubscribeLocalEvent]
    private void OnSpoke(EntityUid uid, RadioSpeakerComponent component, EntitySpokeEvent args) // a class event: no Entity<T> handler
    {
        Spoken.Add((uid, args.Message));
    }

    [SubscribeLocalEvent]
    private void OnReceived(Entity<TelecomExemptComponent> entity, ref RadioReceiveEvent args)
    {
        NamesReceived.Add(args.KsSpeakerName);
    }
}
