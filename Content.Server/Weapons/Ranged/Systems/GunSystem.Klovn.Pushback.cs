using System.Numerics;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;

namespace Content.Server.Weapons.Ranged.Systems;

// Partial: the grid push of KsGunPushbackComponent, which only the server does.
public sealed partial class GunSystem
{
    [Dependency] private IConfigurationManager _ksConfigurationManager = default!;

    protected override void KsPushGrid(EntityUid gridUid, Vector2 impulse, Vector2 localPosition)
    {
        // Scaled as the spray's grid push is, because grids weigh next to nothing.
        var multiplier = _ksConfigurationManager.GetCVar(CCVars.GridImpulseMultiplier);
        Physics.ApplyLinearImpulse(gridUid, impulse * multiplier, localPosition);
    }
}
