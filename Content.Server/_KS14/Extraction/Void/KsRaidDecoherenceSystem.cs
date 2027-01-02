using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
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
    [Dependency] private KsRaidMapQuerySystem _mapQuerySystem = default!;
    [Dependency] private KsRaidTravelSystem _travelSystem = default!;
    [Dependency] private SharedStunSystem _stunSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private EntityQuery<KsRaidDecoherenceComponent> _decoherenceQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;

    private static readonly LocId RelocatedMessage = "ks-extraction-decoherence-relocated";

    // Transient work: what moved onto or off a raid map since the last update, and the copy being worked through.
    private readonly HashSet<EntityUid> _moved = new();
    private readonly List<EntityUid> _working = new();

    /// <summary>
    ///     Whether the mob is out in raw bluespace now.
    /// </summary>
    public bool IsExposed(EntityUid mobUid)
    {
        return _decoherenceQuery.TryComp(mobUid, out var decoherenceComponent) && decoherenceComponent.Exposed;
    }

    /// <summary>
    ///     How far the mob has decohered, 0 to 1.
    /// </summary>
    public float GetLevel(EntityUid mobUid)
    {
        return _decoherenceQuery.TryComp(mobUid, out var decoherenceComponent) ? Math.Max(0f, decoherenceComponent.Level) : 0f;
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

    /// <summary>
    ///     A mob that stops decohering while still out there (deleted, or taken off the raid map) is no longer exposed.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnDecoherenceShutdown(Entity<KsRaidDecoherenceComponent> mob, ref ComponentShutdown args)
    {
        SetExposed(mob, false);
    }

    /// <summary>
    ///     The only way <see cref="KsRaidDecoherenceComponent.Exposed"/> changes, so its change is always told.
    /// </summary>
    private void SetExposed(Entity<KsRaidDecoherenceComponent> mob, bool exposed)
    {
        if (mob.Comp.Exposed == exposed)
            return;

        mob.Comp.Exposed = exposed;
        var ev = new KsRaidExposureChangedEvent(mob.Owner, exposed);
        RaiseLocalEvent(ref ev);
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
            _raidMapQuery.TryComp(parentUid, out var raidMapComponent);

            if (_mobStateQuery.HasComp(uid))
                SetMobExposed(uid, raidMapComponent, now);
            else if (_itemQuery.HasComp(uid))
                SetItemExposed(uid, raidMapComponent, now);
        }

        _working.Clear();
    }

    /// <param name="raidMapComponent">The raid map the mob is parented to; null when it is not.</param>
    private void SetMobExposed(EntityUid mobUid, KsRaidMapComponent? raidMapComponent, TimeSpan now)
    {
        if (raidMapComponent == null)
        {
            if (_decoherenceQuery.TryComp(mobUid, out var leavingDecoherenceComponent))
                SetExposed((mobUid, leavingDecoherenceComponent), false);

            return;
        }

        if (!TryGetSettings(raidMapComponent, out var settings))
            return;

        if (!_decoherenceQuery.TryComp(mobUid, out var decoherenceComponent))
        {
            decoherenceComponent = AddComp<KsRaidDecoherenceComponent>(mobUid);
            decoherenceComponent.NextUpdate = now + settings.UpdateInterval;
        }

        SetExposed((mobUid, decoherenceComponent), true);
    }

    /// <param name="raidMapComponent">The raid map the item is parented to; null when it is not.</param>
    private void SetItemExposed(EntityUid itemUid, KsRaidMapComponent? raidMapComponent, TimeSpan now)
    {
        if (raidMapComponent == null)
        {
            RemComp<KsRaidDecoheringItemComponent>(itemUid);
            return;
        }

        if (HasComp<KsRaidDecoheringItemComponent>(itemUid) || !TryGetSettings(raidMapComponent, out var settings))
            return;

        AddComp<KsRaidDecoheringItemComponent>(itemUid).DeleteAt = now + settings.ItemLossDelay;
    }

    private void UpdateMobs(TimeSpan now)
    {
        var query = EntityQueryEnumerator<KsRaidDecoherenceComponent, TransformComponent>();
        while (query.MoveNext(out var mobUid, out var decoherenceComponent, out var transformComponent))
        {
            if (now < decoherenceComponent.NextUpdate || decoherenceComponent.LifeStage > ComponentLifeStage.Running)
                continue;

            // Off the raid map altogether (extracted, or the raid is over): nothing more to do.
            if (transformComponent.MapUid is not { } mapUid
                || !_raidMapQuery.TryComp(mapUid, out var raidMapComponent)
                || !TryGetSettings(raidMapComponent, out var settings))
            {
                RemCompDeferred(mobUid, decoherenceComponent);
                continue;
            }

            decoherenceComponent.NextUpdate = now + settings.UpdateInterval;
            var seconds = (float) settings.UpdateInterval.TotalSeconds;

            if (!decoherenceComponent.Exposed)
            {
                decoherenceComponent.Level -= settings.DecayPerSecond * seconds;
                if (decoherenceComponent.Level <= 0f)
                    RemCompDeferred(mobUid, decoherenceComponent);

                continue;
            }

            decoherenceComponent.Level = Math.Min(1f, decoherenceComponent.Level + settings.GainPerSecond * seconds);

            if (!settings.DamagePerSecond.Empty)
                _damageableSystem.TryChangeDamage(mobUid, settings.DamagePerSecond * (decoherenceComponent.Level * seconds), ignoreResistances: true);

            if (decoherenceComponent.Level >= 1f)
                Relocate((mobUid, decoherenceComponent), (mapUid, raidMapComponent), settings);
        }
    }

    /// <summary>
    ///     Puts a fully decohered mob back at the pocket's energy minimum, a room of the deepest zone: dropped, stunned
    ///         and hurt. Nowhere to put it, and it stays as it is until the next update.
    /// </summary>
    private void Relocate(Entity<KsRaidDecoherenceComponent> mob, Entity<KsRaidMapComponent> raidMap, KsRaidDecoherenceSettings settings)
    {
        if (!_mapQuerySystem.TryPickRelocationTile(raidMap.AsNullable(), out var destination)
            || !_travelSystem.TryTravel(mob.Owner, destination, settings.RelocationEffects))
            return;

        mob.Comp.Level = 0f;
        SetExposed(mob, false);

        _stunSystem.TryUpdateParalyzeDuration(mob.Owner, settings.RelocationStun);

        if (!settings.RelocationDamage.Empty)
            _damageableSystem.TryChangeDamage(mob.Owner, settings.RelocationDamage, ignoreResistances: true);

        _popupSystem.PopupEntity(KsPopupMessage.Create(RelocatedMessage), mob.Owner, mob.Owner, type: PopupType.LargeCaution);
    }

    private void UpdateItems(TimeSpan now)
    {
        var query = EntityQueryEnumerator<KsRaidDecoheringItemComponent>();
        while (query.MoveNext(out var itemUid, out var decoheringItemComponent))
        {
            if (now >= decoheringItemComponent.DeleteAt)
                QueueDel(itemUid);
        }
    }

    private bool TryGetSettings(KsRaidMapComponent raidMapComponent, [NotNullWhen(true)] out KsRaidDecoherenceSettings? settings)
    {
        settings = ProtoMan.TryIndex(raidMapComponent.Theme, out var theme) ? theme.Decoherence : null;
        return settings != null;
    }
}
