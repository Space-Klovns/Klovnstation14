using System.Numerics;
using Content.Server._KS14.Extraction.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Home;
using Content.Shared._KS14.Extraction.Response;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Response;

public sealed partial class KsRaidOverrideSystem
{
    /// <summary>
    ///     A squad has reached the core: its members become the crew, working from the console.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnArrived(ref KsRaidResponseArrivedEvent args)
    {
        if (!_stateQuery.TryComp(args.RaidMapUid, out var stateComponent)
            || !_overrideQuery.TryComp(stateComponent.RuleUid, out var overrideComponent)
            || stateComponent.Stage == KsRaidOverrideStage.Done)
            return;

        foreach (var memberUid in args.Members)
        {
            if (TerminatingOrDeleted(memberUid) || _mobStateSystem.IsDead(memberUid))
                continue;

            EnsureComp<KsRaidOverrideCrewComponent>(memberUid).RaidMapUid = args.RaidMapUid;
            stateComponent.Crew.Add(memberUid);

            if (overrideComponent.HomeOnConsole && stateComponent.ConsoleUid != null)
                _npcHomeSystem.SetHome(memberUid, stateComponent.ConsoleFront);
        }

        // Their own cut, put right from the core, so the console has power to work with. Anyone else's stays as it is.
        if (overrideComponent.RestorePower
            && !stateComponent.PowerRestored
            && _responseStateQuery.TryComp(args.RaidMapUid, out var responseStateComponent)
            && responseStateComponent.PowerCut == KsRaidResponsePowerCut.Cut
            && !_raidPowerSystem.IsPowered(args.RaidMapUid)
            && _raidPowerSystem.TrySwitchPower(args.RaidMapUid, on: true))
        {
            stateComponent.PowerRestored = true;
            _raidAnnouncementSystem.Announce(args.RaidMapUid, KsPopupMessage.Create(PowerRestoredMessage));
        }

        TryBeginWindUp((args.RaidMapUid, stateComponent), overrideComponent);
    }

    /// <summary>
    ///     A member of the crew died. A class event, so the handler keeps its (uid, component, args) shape.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCrewMobStateChanged(EntityUid uid, KsRaidOverrideCrewComponent component, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            RemoveCrew((uid, component));
    }

    /// <summary>
    ///     A member of the crew was deleted, or gibbed.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCrewShutdown(Entity<KsRaidOverrideCrewComponent> entity, ref ComponentShutdown args)
    {
        RemoveCrew(entity);
    }

    private void RemoveCrew(Entity<KsRaidOverrideCrewComponent> crew)
    {
        if (!_stateQuery.TryComp(crew.Comp.RaidMapUid, out var stateComponent)
            || !stateComponent.Crew.Remove(crew.Owner)
            || stateComponent.Crew.Count != 0
            || stateComponent.Forced
            || TerminatingOrDeleted(crew.Comp.RaidMapUid))
            return;

        Abort((crew.Comp.RaidMapUid, stateComponent), AbortReason.CrewLost);
    }

    private bool HasCrewWithin(KsRaidOverrideStateComponent stateComponent, EntityUid consoleUid, float range)
    {
        var consolePosition = _transformSystem.GetWorldPosition(consoleUid);
        var rangeSquared = range * range;
        foreach (var crewUid in stateComponent.Crew)
        {
            if (TerminatingOrDeleted(crewUid) || _mobStateSystem.IsDead(crewUid))
                continue;

            if ((_transformSystem.GetWorldPosition(crewUid) - consolePosition).LengthSquared() <= rangeSquared)
                return true;
        }

        return false;
    }
}
