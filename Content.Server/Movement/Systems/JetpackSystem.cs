// KS14: This file was reverted to https://github.com/LaCumbiaDelCoronavirus/ss14/blob/a21e8dd444ad5643e9e315dc5c4a06e30322276e/
//      which is, `allow jetpacks to stay enabled when on grids and lightly rework jetpack system #37775` on wizden Github

using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Collections;
using Robust.Shared.Timing;

namespace Content.Server.Movement.Systems;

public sealed partial class JetpackSystem : SharedJetpackSystem
{
    [Dependency] private GasTankSystem _gasTank = default!;
    [Dependency] private IGameTiming _timing = default!;

    protected override bool CanEnable(Entity<JetpackComponent> jetpack)
    {
        return TryComp<GasTankComponent>(jetpack.Owner, out var gasTank) &&
               !(gasTank.Air.KsGasAndVaporMoles /* KS14: TotalMoles -> KsGasAndVaporMoles, vapor is thrust too */ < jetpack.Comp.MoleUsage);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var toDisable = new ValueList<(EntityUid Uid, JetpackComponent Component)>();
        var query = EntityQueryEnumerator<ActiveJetpackComponent, JetpackComponent, GasTankComponent>();

        while (query.MoveNext(out var uid, out var active, out var comp, out var gasTankComp))
        {
            if (_timing.CurTime < active.TargetTime)
                continue;

            var gasTank = (uid, gasTankComp);
            active.TargetTime = _timing.CurTime + active.EffectCooldown;
            var usedAir = _gasTank.RemoveAir(gasTank, comp.MoleUsage, ksIncludeLiquid: false /* KS14: added, what is taken here is gone, and liquid gives no thrust */);

            if (usedAir == null)
                continue;

            var usedEnoughAir =
                MathHelper.CloseTo(usedAir.KsGasAndVaporMoles /* KS14: TotalMoles -> KsGasAndVaporMoles */, comp.MoleUsage, comp.MoleUsage / 100);

            if (!usedEnoughAir)
            {
                toDisable.Add((uid, comp));
            }

            _gasTank.UpdateUserInterface(gasTank);
        }

        foreach (var jetpack in toDisable)
        {
            SetEnabled(jetpack, false);
        }
    }
}
