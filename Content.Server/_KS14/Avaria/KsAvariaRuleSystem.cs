using Content.Server.Body.Components;
using Content.Server.GameTicking.Rules;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;

namespace Content.Server._KS14.Avaria;

[RegisterComponent]
public sealed partial class KsAvariaRuleComponent : Component
{
    [DataField] public float AirConsumptionMultiplier = 160f;
}

public sealed partial class KsAvariaRuleSystem : GameRuleSystem<KsAvariaRuleComponent>
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn);
    }

    private void OnSpawn(PlayerSpawnCompleteEvent args)
    {
        if (!HasComp<RespiratorComponent>(args.Mob))
            return;

        var rules = EntityQueryEnumerator<KsAvariaRuleComponent, GameRuleComponent>();
        while (rules.MoveNext(out var uid, out var avaria, out var rule))
        {
            if (!GameTicker.IsGameRuleActive(uid, rule))
                continue;

            EnsureComp<KsAirConsumptionComponent>(args.Mob).Multiplier = avaria.AirConsumptionMultiplier;
            break;
        }
    }
}
