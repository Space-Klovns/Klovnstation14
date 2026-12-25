using Content.Shared.GameTicking.Components;
using Content.Shared.Station.Components;
using Content.Server.StationEvents.Events;
using Content.Server._KS14.StationEvents.Components;
using Content.Shared.Light.Components;
using Content.Server.Light.EntitySystems;
using Content.Server.AlertLevel;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Content.Shared.Light.EntitySystems;

namespace Content.Server._KS14.StationEvents.Events;

public sealed partial class NightshiftRule : StationEventSystem<NightshiftRuleComponent>
{
    [Dependency] private PoweredLightSystem _poweredLightSystem = default!;
    [Dependency] private LightBulbSystem _bulbSystem = default!;
    [Dependency] private AlertLevelSystem _alertLevelSystem = default!;

    [Dependency] private EntityQuery<StationMemberComponent> _stationMemberQuery = default!;
    [Dependency] private EntityQuery<NightshiftBulbComponent> _nightshiftBulbQuery = default!;
    [Dependency] private EntityQuery<NightshiftLightComponent> _nightshiftLightQuery = default!;
    [Dependency] private EntityQuery<NightshiftExemptBulbComponent> _nightshiftExemptBulbQuery = default!;
    [Dependency] private EntityQuery<NightshiftExemptLightComponent> _nightshiftExemptLightQuery = default!;

    [SubscribeLocalEvent(before: [typeof(SharedPoweredLightSystem)])]
    private void OnRemoved(Entity<NightshiftLightComponent> light, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != SharedPoweredLightSystem.LightBulbContainer)
            return;

        RemComp<NightshiftBulbComponent>(args.Entity);
    }

    [SubscribeLocalEvent(before: [typeof(SharedPoweredLightSystem)])]
    private void OnInserted(Entity<NightshiftLightComponent> light, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID != SharedPoweredLightSystem.LightBulbContainer)
            return;

        if (light.Comp.OwningRuleUid is not { } ruleUid ||
            _nightshiftExemptBulbQuery.HasComponent(args.Entity) ||
            !TryComp<LightBulbComponent>(args.Entity, out var bulbComponent))
            return;

        TintBulb((args.Entity, bulbComponent), (ruleUid, Comp<NightshiftRuleComponent>(ruleUid)));
    }

    [SubscribeLocalEvent]
    private void OnAlertLevelChanged(AlertLevelChangedEvent args)
    {
        var ruleQuery = EntityQueryEnumerator<NightshiftRuleComponent>();
        while (ruleQuery.MoveNext(out var ruleUid, out var ruleComponent))
        {
            if (args.Station != ruleComponent.StationUid)
                continue;

            if (ruleComponent.DangerousAlertLevels.Contains(args.AlertLevel))
            {
                if (ruleComponent.Enabled)
                    Disable((ruleUid, ruleComponent));
            }
            else if (!ruleComponent.Enabled)
                Enable((ruleUid, ruleComponent));
        }
    }

    [SubscribeLocalEvent]
    private void OnNightshiftLightShutdown(Entity<NightshiftLightComponent> entity, ref ComponentShutdown args)
    {
        if (entity.Comp.OwningRuleUid is not { })
            return;

        Comp<NightshiftRuleComponent>(entity.Comp.OwningRuleUid.Value).Lights.Remove(entity);
        if (Terminating(entity))
            return;

        if (_poweredLightSystem.GetBulb(entity.Owner) is { } bulbUid)
            RemComp<NightshiftBulbComponent>(bulbUid);
    }

    [SubscribeLocalEvent]
    private void OnNightshiftBulbShutdown(Entity<NightshiftBulbComponent> entity, ref ComponentShutdown args)
    {
        if (entity.Comp.OwningRuleUid is not { })
            return;

        Comp<NightshiftRuleComponent>(entity.Comp.OwningRuleUid.Value).Bulbs.Remove(entity);
        if (Terminating(entity))
            return;

        _bulbSystem.SetColor(entity.Owner, entity.Comp.OriginalColor);
        _poweredLightSystem.UpdateLight(Transform(entity.Owner).ParentUid);
    }

    /// <summary>
    ///     Whether a nightshift that hasn't ended owns the station. It owns every light it affects, so a station has at
    ///         most one.
    /// </summary>
    private bool HasNightshift(EntityUid stationUid)
    {
        // An ended rule keeps its component but gives up its station.
        var ruleQuery = EntityQueryEnumerator<NightshiftRuleComponent>();
        while (ruleQuery.MoveNext(out var ruleComponent))
        {
            if (ruleComponent.StationUid == stationUid)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Starts a nightshift on a station of the caller's choosing, unless one is already running there.
    /// </summary>
    /// <param name="ruleProto">A game rule with a <see cref="NightshiftRuleComponent"/>.</param>
    public bool TryStart(EntProtoId ruleProto, EntityUid stationUid)
    {
        if (HasNightshift(stationUid))
            return false;

        var ruleUid = GameTicker.AddGameRule(ruleProto);
        Comp<NightshiftRuleComponent>(ruleUid).StationUid = stationUid;

        return GameTicker.StartGameRule(ruleUid);
    }

    private void Enable(Entity<NightshiftRuleComponent> ruleEntity)
    {
        ruleEntity.Comp.Enabled = true;
        var stationUid = ruleEntity.Comp.StationUid;
        var lightQuery = EntityQueryEnumerator<PoweredLightComponent, TransformComponent>();

        while (lightQuery.MoveNext(out var lightUid, out var poweredLightComponent, out var transformComponent))
        {
            if (_nightshiftExemptLightQuery.HasComponent(lightUid))
                continue;

            // let's not arm the nuke if it isn't on station
            if (_stationMemberQuery.CompOrNull(transformComponent.ParentUid)?.Station != stationUid ||
                _poweredLightSystem.GetBulb(lightUid, poweredLightComponent) is not { } bulbUid ||
                _nightshiftExemptBulbQuery.HasComponent(bulbUid) ||
                !TryComp<LightBulbComponent>(bulbUid, out var bulbComponent) ||
                bulbComponent.State != LightBulbState.Normal)
                continue;

            ruleEntity.Comp.Lights.Add(lightUid);
            var nightshiftLightComponent = AddComp<NightshiftLightComponent>(lightUid);
            nightshiftLightComponent.OwningRuleUid = ruleEntity;

            TintBulb((bulbUid, bulbComponent), ruleEntity);
            _poweredLightSystem.UpdateLightWithBulb((lightUid, poweredLightComponent), (bulbUid, bulbComponent), enabled: null /* use power state to determine this */);
        }
    }

    /// <summary>
    ///     Gives a bulb the rule's colour, remembering its own for when it leaves the light or the nightshift ends.
    /// </summary>
    private void TintBulb(Entity<LightBulbComponent> bulbEntity, Entity<NightshiftRuleComponent> ruleEntity)
    {
        ruleEntity.Comp.Bulbs.Add(bulbEntity);

        var nightshiftBulbComponent = AddComp<NightshiftBulbComponent>(bulbEntity);
        nightshiftBulbComponent.OwningRuleUid = ruleEntity;
        nightshiftBulbComponent.OriginalColor = bulbEntity.Comp.Color;

        _bulbSystem.SetColor(bulbEntity, ruleEntity.Comp.Color, bulb: bulbEntity.Comp);
    }

    private void Disable(Entity<NightshiftRuleComponent> ruleEntity)
    {
        foreach (var bulbUid in ruleEntity.Comp.Bulbs)
        {
            var nightshiftBulbComponent = _nightshiftBulbQuery.GetComponent(bulbUid);
            nightshiftBulbComponent.OwningRuleUid = null;

            _bulbSystem.SetColor(bulbUid, nightshiftBulbComponent.OriginalColor);
            _poweredLightSystem.UpdateLight(Transform(bulbUid).ParentUid);

            RemComp(bulbUid, nightshiftBulbComponent);
        }
        ruleEntity.Comp.Bulbs.Clear();

        foreach (var lightUid in ruleEntity.Comp.Lights)
        {
            var nightshiftLightComponent = _nightshiftLightQuery.GetComponent(lightUid);
            nightshiftLightComponent.OwningRuleUid = null;

            RemComp(lightUid, nightshiftLightComponent);
        }
        ruleEntity.Comp.Lights.Clear();

        ruleEntity.Comp.Enabled = false;
    }

    protected override void Started(EntityUid ruleUid, NightshiftRuleComponent ruleComponent, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(ruleUid, ruleComponent, gameRule, args);

        // Allow overwriting it
        EntityUid? stationUid = ruleComponent.StationUid;
        if (stationUid == EntityUid.Invalid)
        {
            if (!TryGetRandomStation(out stationUid, filter: uid => !HasNightshift(uid)))
                return;
        }

        ruleComponent.StationUid = stationUid.Value;

        // During a dangerous alert it waits: OnAlertLevelChanged enables it once that is over.
        if (TryComp<AlertLevelComponent>(ruleComponent.StationUid, out var alertLevelComponent) &&
            ruleComponent.DangerousAlertLevels.Contains(_alertLevelSystem.GetLevel(ruleComponent.StationUid, alertLevelComponent)))
            return;

        Enable((ruleUid, ruleComponent));
    }

    protected override void Ended(EntityUid ruleUid, NightshiftRuleComponent ruleComponent, GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        base.Ended(ruleUid, ruleComponent, gameRule, args);

        if (ruleComponent.Enabled)
            Disable((ruleUid, ruleComponent));

        ruleComponent.StationUid = EntityUid.Invalid;
    }
}
