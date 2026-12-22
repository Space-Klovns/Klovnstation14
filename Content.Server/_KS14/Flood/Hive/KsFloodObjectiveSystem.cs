using Content.Server.GameTicking;
using Content.Server.Objectives.Systems;
using Content.Server.Roles;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Objectives.Components;
using Content.Shared.Roles;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Timer = Robust.Shared.Timing.Timer;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Gives players who enter a Flood body their role, briefing and objective, and reports the outcome at round end.
/// </summary>
public sealed partial class KsFloodObjectiveSystem : EntitySystem
{
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private NumberObjectiveSystem _numberObjectiveSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private SharedRoleSystem _roleSystem = default!;

    private static readonly EntProtoId MindRole = "KsMindRoleFlood";
    private static readonly EntProtoId SpreadObjective = "KsFloodSpreadObjective";
    private static readonly SoundSpecifier JoinSound = new SoundPathSpecifier("/Audio/_KS14/Flood/join.ogg");

    [SubscribeLocalEvent]
    private void OnMindAdded(Entity<KsFloodFormComponent> entity, ref MindAddedMessage args)
    {
        var joining = !_roleSystem.MindHasRole<KsFloodRoleComponent>(args.Mind);

        // GhostRoleSystem grants its roles after TransferTo. Check again after that call returns.
        var bodyUid = entity.Owner;
        var mindUid = args.Mind.Owner;
        Timer.Spawn(0, () =>
        {
            if (!TerminatingOrDeleted(bodyUid) &&
                _mindSystem.TryGetMind(bodyUid, out var currentMindUid, out var mindComponent) &&
                currentMindUid == mindUid)
                JoinHive((currentMindUid, mindComponent));
        });

        if (joining)
            _audioSystem.PlayEntity(JoinSound, bodyUid, bodyUid);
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
            _roleSystem.MindAddRole(mind, MindRole, mind: mind.Comp);

        if (!_mindSystem.TryGetObjectiveComp<KsFloodSpreadConditionComponent>(mind, out _, mind.Comp))
            _mindSystem.TryAddObjective(mind, mind.Comp, SpreadObjective);
    }
}
