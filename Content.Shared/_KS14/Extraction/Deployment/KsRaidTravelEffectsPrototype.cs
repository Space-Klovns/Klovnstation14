using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     What shows where something leaves and where it arrives when it travels (<see cref="KsRaidTraveledEvent"/>).
///         Every such prototype plays, so a theme or a test adds its own without touching the others.
/// </summary>
[Prototype]
public sealed partial class KsRaidTravelEffectsPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     Spawned where the traveller was.
    /// </summary>
    [DataField]
    public List<EntProtoId> Departure = new();

    /// <summary>
    ///     Kept on a fixture for as long as someone holds on to it (<see cref="KsRaidChargeStartedEvent"/>).
    /// </summary>
    [DataField]
    public List<EntProtoId> Charge = new();

    /// <summary>
    ///     Spawned where the traveller now is.
    /// </summary>
    [DataField]
    public List<EntProtoId> Arrival = new();
}
