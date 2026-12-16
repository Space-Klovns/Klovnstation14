using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;

namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     The server's side of the crate pad: sets the raid each pad serves, hands the crate in its cradle over to the ride
///         out, and scores the crate to whoever it came out with, marking it delivered.
/// </summary>
public sealed partial class KsExtractionCratePadSystem : KsSharedExtractionCratePadSystem
{
    [Dependency] private KsRaidScoringSystem _scoringSystem = default!;
    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;

    /// <summary>
    ///     The pads on the raid map serve the raid that opens, from the moment its loot is stamped: a crate stamped in an
    ///         earlier raid no longer opens them.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        // All, as the loot stamping (KsRaidLootSystem): what lies on the raid map is stamped whether or not the map runs yet.
        var query = AllEntityQuery<KsExtractionCratePadComponent, TransformComponent>();
        while (query.MoveNext(out var padUid, out var padComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == args.RaidMapUid)
                SetRaidStamp((padUid, padComponent), args.RaidStamp);
        }
    }

    /// <summary>
    ///     A pad placed on a raid that has opened already (an admin's) serves that raid, as one there from the start.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsExtractionCratePadComponent> entity, ref MapInitEvent args)
    {
        // The rule's map only once it opened: one being made is not the rule's yet, and its pads are set when it opens.
        if (Transform(entity).MapUid is { } mapUid
            && _ruleSystem.TryGetRule(mapUid, out var rule)
            && rule.Comp.RaidMapUid == mapUid)
        {
            SetRaidStamp(entity, rule.Comp.RaidStamp);
        }
    }

    /// <summary>
    ///     The crate leaves the cradle, onto the pad's tile, for the ride to take aboard.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLoadCargo(Entity<KsExtractionCratePadComponent> entity, ref KsExtractionPointLoadCargoEvent args)
    {
        if (args.CargoUid == null && _itemSlotsSystem.TryEject(entity.Owner, entity.Comp.SlotId, user: null, out var crateUid))
        {
            args.CargoUid = crateUid;

            // Only once the pod is away (the ride loads cargo after launching), so a failed launch shows no beam.
            if (entity.Comp.LaunchEffect is { } effectPrototype)
                Spawn(effectPrototype, Transform(entity).Coordinates);
        }
    }

    /// <summary>
    ///     The crate is out beside its contractor, whether or not its pad still stands: delivered, so no pad takes it
    ///         again, and scored to them in their raid's ledger, before the run is counted.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnDelivered(Entity<KsRaidManifestCrateComponent> crate, ref KsExtractionCargoDeliveredEvent args)
    {
        SetDelivered(crate);

        if (!_bodyQuery.TryComp(args.MobUid, out var bodyComponent))
            return;

        // The run's own ledger, as the run is counted in (KsRaidScoringSystem.OnExtracted), not whichever comes first.
        Entity<KsRaidLedgerComponent> ledger = (args.RuleUid, EnsureComp<KsRaidLedgerComponent>(args.RuleUid));
        var score = _scoringSystem.ScoreCargo(ledger, (args.MobUid, bodyComponent), crate.Owner);
        _popupSystem.PopupEntity(KsPopupMessage.Create(crate.Comp.DeliveredMessage, ("score", score)), args.MobUid, args.MobUid);
        _audioSystem.PlayPvs(crate.Comp.DeliveredSound, args.MobUid);
    }
}
