using Content.Shared.Actions.Components;
using Robust.Shared.Audio;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood.Hive;

/// <summary>
/// May take over a hive that has no overseer: has the action for it only while that is possible, and is told when
/// it becomes so. Shared so that the hive window can list the evolution.
/// </summary>
[RegisterComponent, Access(typeof(KsSharedFloodSuccessionSystem))]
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
    /// The last player told of the current offer. Not saved: a user id means nothing in another round.
    /// </summary>
    [ViewVariables]
    public NetUserId? NotifiedUserId;

    [DataField]
    public SoundSpecifier Sound = KsFloodSounds.Path("/Audio/_KS14/Flood/join.ogg");
}
