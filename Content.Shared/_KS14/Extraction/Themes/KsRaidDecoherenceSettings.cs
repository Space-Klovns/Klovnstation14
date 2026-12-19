using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared.Damage;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes;

/// <summary>
///     Raw bluespace, the void around the facility: what it does to whatever is left in it. Anything parented straight
///         to the raid map is in it. Off the facility's grid there is no gravity, so the engine already makes it float.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidDecoherenceSettings
{
    /// <summary>
    ///     How often a mob's decoherence is stepped; every rate below is per second and applied in steps this long.
    /// </summary>
    [DataField]
    public TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Level 0 to 1, per second spent outside the facility. At 1 the mob is re-localised.
    /// </summary>
    [DataField]
    public float GainPerSecond = 0.04f;

    /// <summary>
    ///     Level lost per second back in the facility; the decoherence is gone at 0.
    /// </summary>
    [DataField]
    public float DecayPerSecond = 0.01f;

    /// <summary>
    ///     Per second outside, at level 1, scaled linearly by the level, so it ramps up the longer a mob stays out.
    /// </summary>
    [DataField]
    public DamageSpecifier DamagePerSecond = new();

    /// <summary>
    ///     Dealt on re-localisation, into a room of the deepest zone.
    /// </summary>
    [DataField]
    public DamageSpecifier RelocationDamage = new();

    /// <summary>
    ///     What shows where a re-localised mob vanishes and where it comes out.
    /// </summary>
    [DataField]
    public ProtoId<KsRaidTravelEffectsPrototype> RelocationEffects = "KsRaidTravelEffectsDecoherence";

    /// <summary>
    ///     How long a re-localised mob is paralysed; what it held is dropped.
    /// </summary>
    [DataField]
    public TimeSpan RelocationStun = TimeSpan.FromSeconds(6);

    /// <summary>
    ///     A loose item outside the facility for this long is gone for good.
    /// </summary>
    [DataField]
    public TimeSpan ItemLossDelay = TimeSpan.FromSeconds(5);
}
