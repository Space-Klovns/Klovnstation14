using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Void;

/// <summary>
///     Raw bluespace, the void around a raid facility. Whatever is parented straight to a raid map is out in it, off the
///         facility's grid: a mob there decoheres, taking damage that ramps up with it, and at full decoherence is
///         re-localised, stunned and hurt, into a room of the deepest zone; back inside, its decoherence decays. A
///         loose item left out there for a while is lost. The numbers are the raid theme's
///         <see cref="KsRaidDecoherenceSettings"/>.
/// </summary>
/// <remarks>
///     Driven by parent changes, not by looking: an entity whose parent becomes or stops being a raid map is noted,
///         and dealt with at the next update, outside the engine's move. Only mobs and items with a decoherence
///         component on them are ticked.
/// </remarks>
public sealed partial class KsRaidDecoherenceSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private KsRaidLayoutSystem _layoutSystem = default!;
    [Dependency] private KsRaidTravelSystem _travelSystem = default!;
    [Dependency] private SharedStunSystem _stunSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private EntityQuery<KsRaidDecoherenceComponent> _decoherenceQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;

    private const string RelocatedMessage = "ks-extraction-decoherence-relocated";

    // Transient work: what moved onto or off a raid map since the last update, and the copy being worked through.
    private readonly HashSet<EntityUid> _moved = new();
    private readonly List<EntityUid> _working = new();

    /// <summary>
    ///     Whether the mob is out in raw bluespace now.
    /// </summary>
    public bool IsExposed(EntityUid mobUid)
    {
        return _decoherenceQuery.TryComp(mobUid, out var decoherence) && decoherence.Exposed;
    }

    /// <summary>
    ///     How far the mob has decohered, 0 to 1.
    /// </summary>
    public float GetLevel(EntityUid mobUid)
    {
        return _decoherenceQuery.TryComp(mobUid, out var decoherence) ? Math.Max(0f, decoherence.Level) : 0f;
    }

    [SubscribeLocalEvent]
    private void OnParentChanged(ref EntParentChangedMessage args)
    {
        // Every parent change in the game comes through here: two lookups, and out.
        if (!_raidMapQuery.HasComp(args.Transform.ParentUid)
            && (args.OldParent is not { } oldParentUid || !_raidMapQuery.HasComp(oldParentUid)))
            return;

        _moved.Add(args.Entity);
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        _moved.Clear();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        ApplyMoves(now);
        UpdateMobs(now);
        UpdateItems(now);
    }

    private void ApplyMoves(TimeSpan now)
    {
        if (_moved.Count == 0)
            return;

        _working.Clear();
        _working.AddRange(_moved);
        _moved.Clear();

        foreach (var uid in _working)
        {
            if (TerminatingOrDeleted(uid))
                continue;

            var parentUid = Transform(uid).ParentUid;
            _raidMapQuery.TryComp(parentUid, out var raidMap);

            if (_mobStateQuery.HasComp(uid))
                SetMobExposed(uid, raidMap, now);
            else if (_itemQuery.HasComp(uid))
                SetItemExposed(uid, raidMap, now);
        }

        _working.Clear();
    }

    /// <param name="raidMap">The raid map the mob is parented to; null when it is not.</param>
    private void SetMobExposed(EntityUid mobUid, KsRaidMapComponent? raidMap, TimeSpan now)
    {
        if (raidMap == null)
        {
            if (_decoherenceQuery.TryComp(mobUid, out var leaving))
                leaving.Exposed = false;

            return;
        }

        if (!TryGetSettings(raidMap, out var settings))
            return;

        if (!_decoherenceQuery.TryComp(mobUid, out var decoherence))
        {
            decoherence = AddComp<KsRaidDecoherenceComponent>(mobUid);
            decoherence.NextUpdate = now + settings.UpdateInterval;
        }

        decoherence.Exposed = true;
    }

    /// <param name="raidMap">The raid map the item is parented to; null when it is not.</param>
    private void SetItemExposed(EntityUid itemUid, KsRaidMapComponent? raidMap, TimeSpan now)
    {
        if (raidMap == null)
        {
            RemComp<KsRaidDecoheringItemComponent>(itemUid);
            return;
        }

        if (HasComp<KsRaidDecoheringItemComponent>(itemUid) || !TryGetSettings(raidMap, out var settings))
            return;

        AddComp<KsRaidDecoheringItemComponent>(itemUid).DeleteAt = now + settings.ItemLossDelay;
    }

    private void UpdateMobs(TimeSpan now)
    {
        var query = EntityQueryEnumerator<KsRaidDecoherenceComponent, TransformComponent>();
        while (query.MoveNext(out var mobUid, out var decoherence, out var xform))
        {
            if (now < decoherence.NextUpdate || decoherence.LifeStage > ComponentLifeStage.Running)
                continue;

            // Off the raid map altogether (extracted, or the raid is over): nothing more to do.
            if (xform.MapUid is not { } mapUid
                || !_raidMapQuery.TryComp(mapUid, out var raidMap)
                || !TryGetSettings(raidMap, out var settings))
            {
                RemCompDeferred(mobUid, decoherence);
                continue;
            }

            decoherence.NextUpdate = now + settings.UpdateInterval;
            var seconds = (float) settings.UpdateInterval.TotalSeconds;

            if (!decoherence.Exposed)
            {
                decoherence.Level -= settings.DecayPerSecond * seconds;
                if (decoherence.Level <= 0f)
                    RemCompDeferred(mobUid, decoherence);

                continue;
            }

            decoherence.Level = Math.Min(1f, decoherence.Level + settings.GainPerSecond * seconds);

            if (!settings.DamagePerSecond.Empty)
                _damageableSystem.TryChangeDamage(mobUid, settings.DamagePerSecond * (decoherence.Level * seconds), ignoreResistances: true);

            if (decoherence.Level >= 1f)
                Relocate((mobUid, decoherence), (mapUid, raidMap), settings);
        }
    }

    /// <summary>
    ///     Puts a fully decohered mob back at the pocket's energy minimum, a room of the deepest zone: dropped, stunned
    ///         and hurt. Nowhere to put it, and it stays as it is until the next update.
    /// </summary>
    private void Relocate(Entity<KsRaidDecoherenceComponent> mob, Entity<KsRaidMapComponent> raidMap, KsRaidDecoherenceSettings settings)
    {
        if (!_layoutSystem.TryPickRelocationTile(raidMap.AsNullable(), out var destination)
            || !_travelSystem.TryTravel(mob.Owner, destination))
            return;

        mob.Comp.Level = 0f;
        mob.Comp.Exposed = false;

        _stunSystem.TryUpdateParalyzeDuration(mob.Owner, settings.RelocationStun);

        if (!settings.RelocationDamage.Empty)
            _damageableSystem.TryChangeDamage(mob.Owner, settings.RelocationDamage, ignoreResistances: true);

        _popupSystem.PopupEntity(KsPopupMessage.Create(RelocatedMessage), mob.Owner, mob.Owner, PopupType.LargeCaution);
    }

    private void UpdateItems(TimeSpan now)
    {
        var query = EntityQueryEnumerator<KsRaidDecoheringItemComponent>();
        while (query.MoveNext(out var itemUid, out var decohering))
        {
            if (now >= decohering.DeleteAt)
                QueueDel(itemUid);
        }
    }

    private bool TryGetSettings(KsRaidMapComponent raidMap, [NotNullWhen(true)] out KsRaidDecoherenceSettings? settings)
    {
        settings = ProtoMan.TryIndex(raidMap.Theme, out var theme) ? theme.Decoherence : null;
        return settings != null;
    }
}
