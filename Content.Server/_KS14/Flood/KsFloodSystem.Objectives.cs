using Content.Shared._KS14.Flood;
using Content.Server.GameTicking;
using Content.Server.Objectives.Systems;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood;

[RegisterComponent]
public sealed partial class KsFloodSpreadConditionComponent : Component;

public sealed partial class KsFloodSystem
{
    [Dependency] private NumberObjectiveSystem _numbers = default!;

    private static readonly EntProtoId SpreadObjective = "KsFloodSpreadObjective";

    // One score for the entire hive, including infections by autonomous forms.
    private int _infectedHosts;
    private bool _outbreakStarted;

    private void JoinHive(EntityUid mindId, MindComponent mind)
    {
        _outbreakStarted = true;
        if (!_roles.MindHasRole<KsFloodRoleComponent>(mindId))
            _roles.MindAddRole(mindId, Role, mind: mind);

        if (!_mind.TryGetObjectiveComp<KsFloodSpreadConditionComponent>(mindId, out _, mind))
            _mind.TryAddObjective(mindId, mind, SpreadObjective);
    }

    [SubscribeLocalEvent]
    private void OnProgress(Entity<KsFloodSpreadConditionComponent> objective, ref ObjectiveGetProgressEvent args)
    {
        var target = _numbers.GetTarget(objective.Owner);
        args.Progress = target <= 0 ? 1f : Math.Min(1f, (float)_infectedHosts / target);
    }

    [SubscribeLocalEvent]
    private void OnRoundEnd(RoundEndTextAppendEvent args)
    {
        if (_outbreakStarted || _infectedHosts > 0)
            args.AddLine(Loc.GetString("ks-flood-round-end", ("count", _infectedHosts)));
    }
}
