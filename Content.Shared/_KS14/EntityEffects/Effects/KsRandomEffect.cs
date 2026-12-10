using Content.Shared.EntityEffects;
using Content.Shared.Localizations;
using Content.Shared.Random.Helpers;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.EntityEffects.Effects;

/// <summary>
///     Applies one of its effects, picked at random each time, so a reagent can alternate between symptoms instead of
///         rolling each one separately.
/// </summary>
/// <inheritdoc cref="EntityEffectSystem{T,TEffect}"/>
public sealed partial class KsRandomEffectEntityEffectSystem : EntityEffectSystem<MetaDataComponent, KsRandomEffect>
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedEntityEffectsSystem _entityEffectsSystem = default!;

    protected override void Effect(Entity<MetaDataComponent> entity, ref EntityEffectEvent<KsRandomEffect> args)
    {
        var effects = args.Effect.Effects;
        if (effects.Length == 0)
            return;

        var random = SharedRandomExtensions.PredictedRandom(_gameTiming, GetNetEntity(entity.Owner), args.User is { } user ? GetNetEntity(user) : null);
        _entityEffectsSystem.TryApplyEffect(entity.Owner, effects[random.Next(effects.Length)], args.Scale, args.User);
    }
}

/// <inheritdoc cref="EntityEffect"/>
public sealed partial class KsRandomEffect : EntityEffectBase<KsRandomEffect>
{
    /// <summary>
    ///     The effects to pick from, each as likely as the others.
    /// </summary>
    [DataField(required: true)]
    public EntityEffect[] Effects = [];

    public override string? EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
    {
        var texts = new List<string>();
        foreach (var effect in Effects)
        {
            if (effect.EntityEffectGuidebookText(prototype, entSys) is { } text)
                texts.Add(text);
        }

        return texts.Count == 0
            ? null
            : Loc.GetString("ks-entity-effect-guidebook-random", ("chance", Probability), ("effects", ContentLocalizationManager.FormatListToOr(texts)));
    }
}
