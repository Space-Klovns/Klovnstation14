using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Hallucinations;

/// <summary>
///     What a hallucination zone does to a player, by how long they have been in it.
/// </summary>
[Prototype]
public sealed partial class KsHallucinationProfilePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     In ascending order of <see cref="KsHallucinationStage.After"/>.
    /// </summary>
    [DataField(required: true)]
    public List<KsHallucinationStage> Stages = new();

    /// <summary>
    ///     The last stage reached after this long in the zone, or null if the first isn't reached yet.
    /// </summary>
    public KsHallucinationStage? GetStage(TimeSpan timeInZone)
    {
        KsHallucinationStage? current = null;
        foreach (var stage in Stages)
        {
            if (stage.After > timeInZone)
                break;

            current = stage;
        }

        return current;
    }
}

[DataDefinition]
public sealed partial class KsHallucinationStage
{
    /// <summary>
    ///     Time in the zone at which this stage begins.
    /// </summary>
    [DataField]
    public TimeSpan After;

    [DataField(required: true)]
    public TimeSpan MinInterval;

    [DataField(required: true)]
    public TimeSpan MaxInterval;

    /// <summary>
    ///     The events of this stage, with their weights.
    /// </summary>
    [DataField(required: true)]
    public Dictionary<ProtoId<KsHallucinationPrototype>, float> Pool = new();
}
