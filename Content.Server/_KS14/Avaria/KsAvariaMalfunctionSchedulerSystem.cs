using Content.Server.GameTicking.Rules;
using Content.Shared.GameTicking.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.Avaria;

[RegisterComponent]
public sealed partial class KsAvariaMalfunctionSchedulerComponent : Component
{
    [DataField] public float MinimumInterval = 300f;
    [DataField] public float MaximumInterval = 600f;
    [DataField] public List<EntProtoId> Events = new();
    [ViewVariables] public float Remaining;
}

/// <summary>Schedules Avaria's local equipment failures independently of the ordinary station event pool.</summary>
public sealed partial class KsAvariaMalfunctionSchedulerSystem : GameRuleSystem<KsAvariaMalfunctionSchedulerComponent>
{
    protected override void Started(EntityUid uid, KsAvariaMalfunctionSchedulerComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        ResetTimer(component);
    }

    protected override void ActiveTick(EntityUid uid, KsAvariaMalfunctionSchedulerComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);
        component.Remaining -= frameTime;
        if (component.Remaining > 0f)
            return;

        ResetTimer(component);
        if (component.Events.Count > 0)
            GameTicker.StartGameRule(RobustRandom.Pick(component.Events));
    }

    private void ResetTimer(KsAvariaMalfunctionSchedulerComponent component)
    {
        var minimum = Math.Max(1f, component.MinimumInterval);
        var maximum = Math.Max(minimum, component.MaximumInterval);
        component.Remaining = RobustRandom.NextFloat(minimum, maximum);
    }
}
