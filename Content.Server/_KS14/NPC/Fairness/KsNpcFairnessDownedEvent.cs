namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     Broadcast when an NPC with <see cref="KsNpcFairnessComponent"/> goes down (alive to critical or dead), by
///         <see cref="KsNpcFairnessDownedSystem"/>: the one place that hears the mob state change, for every fairness behaviour
///         that answers a comrade's fall (<see cref="KsNpcLoneSurvivorSystem"/>, <see cref="KsNpcHesitationSystem"/>).
/// </summary>
[ByRefEvent]
public readonly record struct KsNpcFairnessDownedEvent(EntityUid DownedUid);
