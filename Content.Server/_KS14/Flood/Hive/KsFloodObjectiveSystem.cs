using Content.Server._KS14.ChatLine;
using Content.Server._KS14.FirstTime;
using Content.Server.GameTicking;
using Content.Server.Objectives.Systems;
using Content.Server.Roles;
using Content.Shared._KS14.Flood;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Objectives.Components;
using Content.Shared.Roles;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Gives players who enter a Flood body their role, briefing and objective, and reports the outcome at round end.
/// </summary>
public sealed partial class KsFloodObjectiveSystem : EntitySystem
{
    [Dependency] private KsChatLineSystem _chatLineSystem = default!;
    [Dependency] private KsFirstTimeSystem _firstTimeSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private NumberObjectiveSystem _numberObjectiveSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private SharedRoleSystem _roleSystem = default!;

    private static readonly EntProtoId MindRole = "KsMindRoleFlood";
    private static readonly EntProtoId SpreadObjective = "KsFloodSpreadObjective";
    private static readonly SoundSpecifier JoinSound = KsFloodSounds.Path("/Audio/_KS14/Flood/join.ogg");

    private const string JoinedKey = "ks-flood-joined";

    private readonly List<(EntityUid MindUid, EntityUid BodyUid, bool Joining)> _joining = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        foreach (var (mindUid, bodyUid, joining) in _joining)
        {
            if (!TerminatingOrDeleted(bodyUid) &&
                _mindSystem.TryGetMind(bodyUid, out var currentMindUid, out var mindComponent) &&
                currentMindUid == mindUid)
            {
                JoinHive((currentMindUid, mindComponent));
                if (joining)
                    Greet(bodyUid);
            }
        }

        _joining.Clear();
    }

    [SubscribeLocalEvent]
    private void OnMindAdded(Entity<KsFloodFormComponent> entity, ref MindAddedMessage args)
    {
        // Once a round for each player: every Flood ghost role they take comes with a new mind.
        var joining = !_roleSystem.MindHasRole<KsFloodRoleComponent>(args.Mind) &&
                      args.Mind.Comp.UserId is { } userId &&
                      _firstTimeSystem.TryClaim(userId, JoinedKey);

        // GhostRoleSystem grants its roles after TransferTo, so granting here would give a ghost two Flood roles.
        _joining.Add((args.Mind.Owner, entity.Owner, joining));

        if (joining)
            _audioSystem.PlayEntity(JoinSound, entity, entity);
    }

    [SubscribeLocalEvent]
    private void OnGetBriefing(Entity<KsFloodRoleComponent> entity, ref GetBriefingEvent args)
    {
        args.Append(Loc.GetString("ks-flood-goal"));
        args.Append(Loc.GetString("ks-flood-rules"));
    }

    [SubscribeLocalEvent]
    private void OnGetProgress(Entity<KsFloodSpreadConditionComponent> entity, ref ObjectiveGetProgressEvent args)
    {
        var target = _numberObjectiveSystem.GetTarget(entity.Owner);
        args.Progress = target <= 0 ? 1f : Math.Min(1f, (float)_hiveSystem.GetState().InfectedHosts / target);
    }

    [SubscribeLocalEvent]
    private void OnRoundEndTextAppend(RoundEndTextAppendEvent args)
    {
        var state = _hiveSystem.GetState();
        if (state.OutbreakStarted || state.InfectedHosts > 0)
            args.AddLine(Loc.GetString("ks-flood-round-end", ("count", state.InfectedHosts)));
    }

    private void JoinHive(Entity<MindComponent> mind)
    {
        _hiveSystem.StartOutbreak();
        if (!_roleSystem.MindHasRole<KsFloodRoleComponent>(mind.Owner))
            // Silent, or a mind with a job is told its job all over again. Greet() says what matters.
            _roleSystem.MindAddRole(mind, MindRole, mind: mind.Comp, silent: true);

        if (!_mindSystem.TryGetObjectiveComp<KsFloodSpreadConditionComponent>(mind, out _, mind.Comp))
            _mindSystem.TryAddObjective(mind, mind.Comp, SpreadObjective);
    }

    private void Greet(EntityUid bodyUid)
    {
        if (TryComp<ActorComponent>(bodyUid, out var actorComponent))
            _chatLineSystem.Send(Filter.SinglePlayer(actorComponent.PlayerSession), KsPopupMessage.Create("ks-flood-greeting"));
    }
}
