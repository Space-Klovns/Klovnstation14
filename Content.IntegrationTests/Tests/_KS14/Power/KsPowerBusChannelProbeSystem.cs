#nullable enable
using System.Collections.Generic;
using Content.Server._KS14.Power.Bus;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Power;

/// <summary>
///     Stands in for the system that assigns bus channels: answers <see cref="KsPowerBusGetLoadChannelEvent"/> from what
///         a test put in <see cref="Answers"/> (or <see cref="NextAnswer"/>, for a load not spawned yet), and records every
///         <see cref="KsPowerBusChangedEvent"/>. The test assembly's systems are registered on both sides; only the
///         server half is used.
/// </summary>
public sealed partial class KsPowerBusChannelProbeSystem : EntitySystem
{
    public readonly Dictionary<EntityUid, int> Answers = new();

    /// <summary>
    ///     Answered for the next load that joins with no entry of its own; null for no answer.
    /// </summary>
    public int? NextAnswer;

    public readonly List<(bool Live, int Channel)> Changes = new();
    public int QueriesRaised;

    [SubscribeLocalEvent]
    private void OnGetLoadChannel(ref KsPowerBusGetLoadChannelEvent args)
    {
        QueriesRaised++;
        if (Answers.TryGetValue(args.Load, out var channel))
            args.Channel = channel;
        else if (NextAnswer is { } next)
        {
            Answers[args.Load] = next;
            args.Channel = next;
            NextAnswer = null;
        }
    }

    [SubscribeLocalEvent]
    private void OnChanged(ref KsPowerBusChangedEvent args)
    {
        Changes.Add((args.Live, args.Channel));
    }
}
