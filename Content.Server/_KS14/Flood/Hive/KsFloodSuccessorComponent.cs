using Content.Shared.Actions.Components;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// May take over a hive that has no overseer: has the action for it only while that is possible, and is told when
/// it becomes so.
/// </summary>
[RegisterComponent, Access(typeof(KsFloodSuccessionSystem))]
public sealed partial class KsFloodSuccessorComponent : Component
{
    [DataField]
    public EntProtoId<InstantActionComponent> Action = "KsFloodActionEvolveOverseer";

    /// <summary>
    /// The action's entity, kept while it is taken away so that it comes back with its cooldown.
    /// </summary>
    [DataField]
    public EntityUid? ActionUid;

    /// <summary>
    /// Whether the action is granted.
    /// </summary>
    [DataField]
    public bool Offered;

    /// <summary>
    /// Whether a player has been told of the current offer.
    /// </summary>
    [DataField]
    public bool Notified;

    [DataField]
    public SoundSpecifier Sound = new SoundPathSpecifier("/Audio/_KS14/Flood/join.ogg");
}
