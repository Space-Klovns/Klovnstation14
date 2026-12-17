using Content.Server.Defusable.Components;
using Content.Server.StationEvents.Events;
using Content.Server.Wires;
using Content.Shared._KS14.Atmos.ChemicalFire;
using Content.Shared.GameTicking.Components;
using Content.Shared.Station.Components;
using Robust.Shared.Audio;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.StationEvents;

[RegisterComponent]
public sealed partial class KsWireMalfunctionRuleComponent : Component;

[RegisterComponent]
public sealed partial class KsChemicalFireMalfunctionRuleComponent : Component;

public abstract partial class KsEquipmentMalfunctionRuleSystem<T> : StationEventSystem<T> where T : IComponent
{
    protected void Announce(LocId message)
    {
        var players = Filter.Empty().AddWhere(GameTicker.UserHasJoinedGame);
        ChatSystem.DispatchFilteredAnnouncement(players, Loc.GetString(message), playSound: false);
        Audio.PlayGlobal(new SoundPathSpecifier("/Audio/Announcements/attention.ogg"), players, true);
    }
}

public sealed partial class KsWireMalfunctionRuleSystem : KsEquipmentMalfunctionRuleSystem<KsWireMalfunctionRuleComponent>
{
    [Dependency] private WiresSystem _wires = default!;

    protected override void Started(EntityUid uid, KsWireMalfunctionRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (!TryGetRandomStation(out var station))
            return;

        var candidates = new List<Entity<WiresComponent>>();
        var query = EntityQueryEnumerator<WiresComponent, TransformComponent>();
        while (query.MoveNext(out var target, out var wires, out var transform))
        {
            if (transform.Anchored && !HasComp<DefusableComponent>(target) && transform.GridUid is { } grid &&
                CompOrNull<StationMemberComponent>(grid)?.Station == station)
                candidates.Add((target, wires));
        }

        RobustRandom.Shuffle(candidates);
        foreach (var candidate in candidates)
        {
            if (_wires.KsTryMalfunction(candidate, candidate.Comp))
            {
                Announce("ks-avaria-wire-malfunction-announcement");
                break;
            }
        }
    }
}

public sealed partial class KsChemicalFireMalfunctionRuleSystem : KsEquipmentMalfunctionRuleSystem<KsChemicalFireMalfunctionRuleComponent>
{
    [Dependency] private SharedChemicalFireSystem _fire = default!;

    protected override void Started(EntityUid uid, KsChemicalFireMalfunctionRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (TryFindRandomTile(out _, out _, out _, out var coordinates) &&
            _fire.SpawnChemicalFire("ChemicalFire", coordinates) != null)
            Announce("ks-avaria-fire-malfunction-announcement");
    }
}
