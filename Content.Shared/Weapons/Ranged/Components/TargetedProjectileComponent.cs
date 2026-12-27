using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameStates;

namespace Content.Shared.Weapons.Ranged.Components;

[RegisterComponent, NetworkedComponent /* KS14: AutoGenerateComponentState removed, hand-written state in SharedGunSystem.Klovn.TargetedProjectile.cs */]
[Access(typeof(SharedGunSystem))]
public sealed partial class TargetedProjectileComponent : Component
{
    [DataField /* KS14: AutoNetworkedField removed: it logged errors for a deleted Target */]
    public EntityUid Target;
}
