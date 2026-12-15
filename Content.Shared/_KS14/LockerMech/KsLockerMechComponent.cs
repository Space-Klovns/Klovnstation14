using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.LockerMech;

/// <summary>Enables the built-in tension belt on a locker mech chassis.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsLockerMechComponent : Component
{
    [DataField, AutoNetworkedField]
    public float TipRange = 1.5f;

    [DataField, AutoNetworkedField]
    public FixedPoint2 EnergyCost = 5;

    [DataField, AutoNetworkedField]
    public TimeSpan WindUp = TimeSpan.FromSeconds(4);

    [DataField, AutoNetworkedField]
    public TimeSpan Recovery = TimeSpan.FromSeconds(2.2);

    [DataField, AutoNetworkedField]
    public TimeSpan VictimKnockdown = TimeSpan.FromSeconds(3);

    [DataField, AutoNetworkedField]
    public float VictimRange = 0.4f;

    [DataField, AutoNetworkedField]
    public DamageSpecifier Impact = new() { DamageDict = { ["Blunt"] = 12 } };

    [DataField, AutoNetworkedField]
    public DamageSpecifier Miss = new() { DamageDict = { ["Blunt"] = 8 } };

    [DataField, AutoNetworkedField]
    public float BlockingFallbackSize = 0.95f;
}
