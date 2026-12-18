using Content.Server.GameTicking.Rules;
using Content.Server.GameTicking;
using Content.Server.Shuttles.Systems;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Content.Shared.Roles;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.Avaria;

/// <summary>Controls the introduction, warning and onset of an Avaria disaster.</summary>
[RegisterComponent, Access(typeof(KsAvariaDirectorSystem))]
public sealed partial class KsAvariaDirectorComponent : Component
{
    [DataField] public List<EntProtoId> Threats = new();
    [DataField] public float AnnouncementDelay = 300f;
    [DataField] public float DisasterDelay = 900f;

    [ViewVariables(VVAccess.ReadOnly)] public EntityUid? SelectedThreat;
    [ViewVariables(VVAccess.ReadOnly)] public float Elapsed;
    [ViewVariables(VVAccess.ReadOnly)] public bool Announced;
    [ViewVariables(VVAccess.ReadOnly)] public bool Started;
    [ViewVariables(VVAccess.ReadOnly)] public KsAvariaCrewOutcome Outcome;
}

public enum KsAvariaCrewOutcome : byte
{
    Undecided,
    Succeeded,
    Failed,
}

/// <summary>A disaster rule's warning, chosen when that rule is added.</summary>
[RegisterComponent]
public sealed partial class KsAvariaThreatComponent : Component
{
    [DataField] public string Announcement = string.Empty;
}

/// <summary>Sent when the crew is warned, before the disaster starts.</summary>
[ByRefEvent]
public readonly struct KsAvariaThreatAnnouncedEvent { }

/// <summary>Sent immediately after a disaster is selected, before the crew is warned.</summary>
[ByRefEvent]
public readonly struct KsAvariaThreatSelectedEvent { }

public sealed partial class KsAvariaDirectorSystem : GameRuleSystem<KsAvariaDirectorComponent>
{
    [Dependency] private KsAvariaAnnouncementSystem _announcements = default!;
    [Dependency] private EmergencyShuttleSystem _emergency = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedRoleSystem _roles = default!;

    protected override void Started(EntityUid uid, KsAvariaDirectorComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        component.Elapsed = 0f;
        component.Announced = false;
        component.Started = false;
        component.Outcome = KsAvariaCrewOutcome.Undecided;
        if (component.Threats.Count == 0)
        {
            Log.Error("Avaria director has no disaster rules configured.");
            return;
        }

        component.SelectedThreat = GameTicker.AddGameRule(RobustRandom.Pick(component.Threats));
        var selected = new KsAvariaThreatSelectedEvent();
        RaiseLocalEvent(component.SelectedThreat.Value, ref selected);
    }

    protected override void ActiveTick(EntityUid uid, KsAvariaDirectorComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);
        if (component.SelectedThreat is not { } threat || !GameTicker.IsGameRuleAdded(threat))
            return;

        component.Elapsed += frameTime;
        if (!component.Announced && component.Elapsed >= Math.Max(0f, component.AnnouncementDelay))
        {
            component.Announced = true;
            var announced = new KsAvariaThreatAnnouncedEvent();
            RaiseLocalEvent(threat, ref announced);
            if (TryComp<KsAvariaThreatComponent>(threat, out var threatComponent) && threatComponent.Announcement.Length > 0)
                _announcements.Announce(threatComponent.Announcement, Filter.Empty().AddWhere(GameTicker.UserHasJoinedGame));
        }

        if (!component.Started && component.Elapsed >= Math.Max(component.AnnouncementDelay, component.DisasterDelay))
        {
            component.Started = true;
            GameTicker.StartGameRule(threat);
        }
    }

    protected override void Ended(EntityUid uid, KsAvariaDirectorComponent component, GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        base.Ended(uid, component, gameRule, args);
        if (component.SelectedThreat is { } threat && GameTicker.IsGameRuleAdded(threat))
            GameTicker.EndGameRule(threat);
    }

    protected override void AppendRoundEndText(EntityUid uid, KsAvariaDirectorComponent component, GameRuleComponent gameRule, ref RoundEndTextAppendEvent args)
    {
        base.AppendRoundEndText(uid, component, gameRule, ref args);
        if (component.Outcome != KsAvariaCrewOutcome.Undecided || !GameTicker.IsGameRuleActive(uid))
            return;
        var escaped = false;
        var minds = AllEntityQuery<MindComponent>();
        while (minds.MoveNext(out var mindUid, out var mind))
        {
            if (mind.CurrentEntity is not { } body || _roles.MindIsAntagonist(mindUid) ||
                !_mobs.IsAlive(body) || !_emergency.IsTargetEscaping(body))
                continue;
            escaped = true;
            break;
        }
        TrySetOutcome((uid, component), escaped ? KsAvariaCrewOutcome.Succeeded : KsAvariaCrewOutcome.Failed);
    }

    /// <summary>Records the first final crew outcome. Later events cannot change a concluded objective.</summary>
    public bool TrySetOutcome(Entity<KsAvariaDirectorComponent> director, KsAvariaCrewOutcome outcome)
    {
        if (outcome is not (KsAvariaCrewOutcome.Succeeded or KsAvariaCrewOutcome.Failed) ||
            !GameTicker.IsGameRuleActive(director.Owner) || director.Comp.Outcome != KsAvariaCrewOutcome.Undecided)
            return false;
        director.Comp.Outcome = outcome;
        return true;
    }
}
