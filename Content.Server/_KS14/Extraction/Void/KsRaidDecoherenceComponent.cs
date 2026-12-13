namespace Content.Server._KS14.Extraction.Void;

/// <summary>
///     On a mob that has been out in raw bluespace, the void around a raid facility: how far it has decohered, and
///         whether it is out there now. Gone once it has decayed back to nothing, or the mob leaves the raid map.
///         Other areas read it (the chronometer's warning); only <see cref="KsRaidDecoherenceSystem"/> writes it.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsRaidDecoherenceSystem), Other = AccessPermissions.Read)]
public sealed partial class KsRaidDecoherenceComponent : Component
{
    /// <summary>
    ///     0 to 1. At 1 the mob is re-localised.
    /// </summary>
    [ViewVariables]
    public float Level;

    /// <summary>
    ///     Parented straight to the raid map, so in raw bluespace now; otherwise back inside and decaying.
    /// </summary>
    [ViewVariables]
    public bool Exposed;

    [ViewVariables, AutoPausedField]
    public TimeSpan NextUpdate;
}

/// <summary>
///     On a loose item out in raw bluespace: when it is lost for good, unless it is picked up or drifts back first.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsRaidDecoherenceSystem))]
public sealed partial class KsRaidDecoheringItemComponent : Component
{
    [ViewVariables, AutoPausedField]
    public TimeSpan DeleteAt;
}
