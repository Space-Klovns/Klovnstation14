using Content.Server.GameTicking;
using Content.Shared.Objectives.Components;

namespace Content.Server._KS14.Avaria;

/// <summary>Completes when the crew's final Avaria objective has failed.</summary>
[RegisterComponent]
public sealed partial class KsAvariaPreventCrewObjectiveComponent : Component { }

public sealed partial class KsAvariaTraitorObjectiveSystem : EntitySystem
{
    [Dependency] private GameTicker _ticker = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<KsAvariaPreventCrewObjectiveComponent, ObjectiveGetProgressEvent>(OnProgress);
    }

    private void OnProgress(Entity<KsAvariaPreventCrewObjectiveComponent> entity, ref ObjectiveGetProgressEvent args)
    {
        args.Progress = 0f;
        var query = AllEntityQuery<KsAvariaDirectorComponent>();
        while (query.MoveNext(out var uid, out var director))
        {
            if (!_ticker.IsGameRuleActive(uid))
                continue;
            args.Progress = director.Outcome == KsAvariaCrewOutcome.Failed ? 1f : 0f;
            return;
        }
    }
}
