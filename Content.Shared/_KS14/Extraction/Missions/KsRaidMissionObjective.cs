using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Missions;

/// <summary>
///     What a mission asks of contractors. Data only: the system of each kind listens for its own domain event and
///         claims. Sent to clients inside <see cref="KsRaidMissionEntry"/>, so a kind carries nothing a client may
///         not see, and says how to show itself through <see cref="Describe"/>: no client code per kind.
/// </summary>
[ImplicitDataDefinitionForInheritors, Serializable, NetSerializable]
public abstract partial class KsRaidMissionObjective
{
    public abstract KsRaidMissionDisplay Describe();
}

/// <summary>
///     How a board shows an objective: a locale string (formatted by each client, with the subject's name as
///         <c>$subject</c>) and the prototype whose sprite and name go with it.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct KsRaidMissionDisplay(LocId Text, EntProtoId? Subject = null);
