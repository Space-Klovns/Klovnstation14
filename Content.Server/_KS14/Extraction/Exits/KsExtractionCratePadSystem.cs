using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;

namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     The server's side of the crate pad: hands the crate in its cradle over to the ride out, and scores it to whoever it
///         came out with.
/// </summary>
public sealed partial class KsExtractionCratePadSystem : SharedKsExtractionCratePadSystem
{
    [Dependency] private KsRaidScoringSystem _scoringSystem = default!;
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
        // All, as the loot pass: what lies on the raid map is stamped whether or not the map runs yet.
        var query = AllEntityQuery<KsExtractionCratePadComponent, TransformComponent>();
        while (query.MoveNext(out var padUid, out var padComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == args.RaidMapUid)
                SetRaidIndex((padUid, padComponent), args.RaidIndex);
        }
    }

    /// <summary>
    ///     The crate leaves the cradle, onto the pad's tile, for the ride to take aboard.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLoadCargo(Entity<KsExtractionCratePadComponent> entity, ref KsExtractionPointLoadCargoEvent args)
    {
        if (args.CargoUid == null && _itemSlotsSystem.TryEject(entity.Owner, entity.Comp.SlotId, user: null, out var crateUid))
            args.CargoUid = crateUid;
    }

    /// <summary>
    ///     The crate is out beside its contractor: scored to them, before the run is counted.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPointUsed(Entity<KsExtractionCratePadComponent> entity, ref KsExtractionPointUsedEvent args)
    {
        if (args.CargoUid is not { } crateUid
            || !_scoringSystem.TryGetLedger(out var ledger)
            || !_bodyQuery.TryComp(args.MobUid, out var bodyComponent))
            return;

        var score = _scoringSystem.ScoreCargo(ledger, (args.MobUid, bodyComponent), crateUid);
        _popupSystem.PopupEntity(KsPopupMessage.Create(entity.Comp.DeliveredMessage, ("score", score)), args.MobUid, args.MobUid);
        _audioSystem.PlayPvs(entity.Comp.DeliveredSound, args.MobUid);
    }
}
