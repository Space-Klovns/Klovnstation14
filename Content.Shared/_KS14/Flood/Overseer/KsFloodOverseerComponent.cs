using Robust.Shared.Audio;
using Content.Shared._KS14.Flood;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// The hive's leader: watches through a remote view and directs the autonomous forms.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(KsSharedFloodViewSystem))]
public sealed partial class KsFloodOverseerComponent : Component
{
    public override bool SendOnlyToOwner => true;

    /// <summary>
    /// Heard by the overseer and the Flood players around it when an order is given.
    /// </summary>
    [DataField]
    public SoundSpecifier OrderSound = KsFloodSounds.Collection("KsFloodOrder", volume: -4f);

    /// <summary>
    /// Heard by the overseer alone when it takes or leaves its view.
    /// </summary>
    [DataField]
    public SoundSpecifier ViewSound = new SoundPathSpecifier(
        "/Audio/Effects/Fluids/slosh.ogg",
        AudioParams.Default.WithVolume(-8f).WithVariation(KsFloodSounds.PitchVariation));

    /// <summary>
    /// The overseer's view. It lasts as long as the overseer, which carries it while not <see cref="Viewing"/>.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? View;

    /// <summary>
    /// Whether the overseer is looking through its <see cref="View"/>.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Viewing;

    /// <summary>
    /// The view an overseer looks through.
    /// </summary>
    [DataField]
    public EntProtoId<KsFloodViewComponent> ViewPrototype = "KsFloodView";

    /// <summary>
    /// How far from the overseer, or its view, an order can be given.
    /// </summary>
    [DataField]
    public float OrderRange = 15f;

    /// <summary>
    /// How far from where the order was given forms obey it.
    /// </summary>
    [DataField]
    public float CommandRange = 35f;

    /// <summary>
    /// How long forms try to carry out an order before they go back to what the hive needs.
    /// </summary>
    [DataField]
    public TimeSpan OrderDuration = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long forms ordered to gather somewhere stay there once they arrive. They still fight meanwhile.
    /// </summary>
    [DataField]
    public TimeSpan OrderHoldDuration = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a form ordered to attack keeps to it while its target is out of its sight.
    /// </summary>
    [DataField]
    public TimeSpan OrderTargetMemory = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How close to the ordered tile's center an enemy must be to be attacked.
    /// </summary>
    [DataField]
    public float EnemySnapRange = 0.75f;

    /// <summary>
    /// Spawned to mark a rally order.
    /// </summary>
    [DataField]
    public EntProtoId<KsFloodOrderMarkerComponent> RallyMarkerPrototype = "KsFloodRallyMarker";

    /// <summary>
    /// Spawned to mark an attack order.
    /// </summary>
    [DataField]
    public EntProtoId<KsFloodOrderMarkerComponent> AttackMarkerPrototype = "KsFloodAttackMarker";
}
