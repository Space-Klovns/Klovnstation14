using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.LockerMech;

/// <summary>Enables the built-in tension belt on a locker mech chassis.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class KsLockerMechComponent : Component
{
    [DataField, AutoNetworkedField]
    public float TipRange = 1.5f;

    [DataField, AutoNetworkedField]
    public FixedPoint2 EnergyCost = 5;

    [DataField, AutoNetworkedField]
    public TimeSpan WindUp = TimeSpan.FromSeconds(4);

    /// <summary>How long the pilot is stunned after toppling, and the mech lies on its side.</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan Recovery = TimeSpan.FromSeconds(2.2);

    /// <summary>How long the sprite takes to tip over.</summary>
    [DataField]
    public TimeSpan FallTime = TimeSpan.FromSeconds(0.15);

    /// <summary>How long the sprite takes to stand back up, at the end of <see cref="Recovery"/>.</summary>
    [DataField]
    public TimeSpan RiseTime = TimeSpan.FromSeconds(0.2);

    /// <summary>Played where the mech lands, whether or not it lands on anyone.</summary>
    [DataField]
    public SoundSpecifier? ToppleSound = new SoundCollectionSpecifier("MetalSlam");

    /// <summary>When the mech last toppled, if it ever has.</summary>
    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan? ToppledAt;

    /// <summary>World direction of the last topple.</summary>
    [ViewVariables, AutoNetworkedField]
    public Angle ToppleDirection;

    // Server-authoritative only (victims are resolved on the server), so these stay
    // YAML-set but un-networked. DamageSpecifier in particular has no networked precedent.
    [DataField]
    public TimeSpan VictimKnockdown = TimeSpan.FromSeconds(3);

    [DataField]
    public float VictimRange = 0.4f;

    [DataField]
    public DamageSpecifier Impact = new() { DamageDict = { ["Blunt"] = 12 } };

    [DataField]
    public DamageSpecifier Miss = new() { DamageDict = { ["Blunt"] = 8 } };

    [DataField, AutoNetworkedField]
    public float BlockingFallbackSize = 0.95f;
}
