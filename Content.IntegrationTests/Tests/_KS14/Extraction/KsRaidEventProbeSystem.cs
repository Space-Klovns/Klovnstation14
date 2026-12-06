#nullable enable
using System.Collections.Generic;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     What the probe saw of one extraction event: its kind, the raid index where the event has one (else -1), and
///         whether the raid map was a live entity when the event was raised. Deployed and Extracted also give the mob,
///         and the map it was on as the event was raised.
/// </summary>
public readonly record struct KsRaidEventRecord(
    KsRaidEventKind Kind,
    int RaidIndex,
    EntityUid MapUid,
    bool MapExists,
    EntityUid MobUid = default,
    EntityUid? MobMapUid = null);

public enum KsRaidEventKind : byte
{
    Started,
    Warning,
    Ending,
    Ended,
    Deployed,
    Extracted,
}

/// <summary>
///     Records every extraction event, and how many raid maps exist at most at once. The test assembly's systems are
///         registered on both sides; only the server half is used.
/// </summary>
public sealed partial class KsRaidEventProbeSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;

    public readonly List<KsRaidEventRecord> Records = new();

    /// <summary>
    ///     The most raid maps seen at any one tick.
    /// </summary>
    public int MostMapsAtOnce;

    /// <summary>
    ///     Every raid map seen at the end of any tick, kept or discarded.
    /// </summary>
    public readonly HashSet<EntityUid> MapsSeen = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // The raid map component is the server's alone.
        if (!_netManager.IsServer)
            return;

        var count = 0;
        var query = AllEntityQuery<KsRaidMapComponent>();
        while (query.MoveNext(out var mapUid, out _))
        {
            count++;
            MapsSeen.Add(mapUid);
        }

        MostMapsAtOnce = Math.Max(MostMapsAtOnce, count);
    }

    public void Clear()
    {
        Records.Clear();
        MostMapsAtOnce = 0;
        MapsSeen.Clear();
    }

    [SubscribeLocalEvent]
    private void OnStarted(ref KsRaidStartedEvent args)
    {
        Records.Add(new KsRaidEventRecord(KsRaidEventKind.Started, args.RaidIndex, args.RaidMapUid, Exists(args.RaidMapUid)));
    }

    [SubscribeLocalEvent]
    private void OnWarning(ref KsRaidWarningEvent args)
    {
        Records.Add(new KsRaidEventRecord(KsRaidEventKind.Warning, -1, args.RaidMapUid, Exists(args.RaidMapUid)));
    }

    [SubscribeLocalEvent]
    private void OnEnding(ref KsRaidEndingEvent args)
    {
        Records.Add(new KsRaidEventRecord(KsRaidEventKind.Ending, args.RaidIndex, args.RaidMapUid, Exists(args.RaidMapUid)));
    }

    [SubscribeLocalEvent]
    private void OnEnded(ref KsRaidEndedEvent args)
    {
        Records.Add(new KsRaidEventRecord(KsRaidEventKind.Ended, args.RaidIndex, args.RaidMapUid, Exists(args.RaidMapUid)));
    }

    [SubscribeLocalEvent]
    private void OnDeployed(ref KsRaidDeployedEvent args)
    {
        Records.Add(new KsRaidEventRecord(KsRaidEventKind.Deployed, -1, args.RaidMapUid, Exists(args.RaidMapUid), args.MobUid, Transform(args.MobUid).MapUid));
    }

    [SubscribeLocalEvent]
    private void OnExtracted(ref KsRaidExtractedEvent args)
    {
        // The rule cycle test raises one with no mob.
        var mobMapUid = Exists(args.MobUid) ? Transform(args.MobUid).MapUid : null;
        Records.Add(new KsRaidEventRecord(KsRaidEventKind.Extracted, -1, EntityUid.Invalid, false, args.MobUid, mobMapUid));
    }
}
