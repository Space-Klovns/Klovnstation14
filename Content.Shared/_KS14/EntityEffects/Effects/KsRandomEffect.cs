using Content.Shared.EntityEffects;
using Content.Shared.Localizations;
using Content.Shared._KS14.Random.Helpers;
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

    /// <summary>
    ///     Keeps these picks apart from other rolls seeded from the same tick and entities.
    /// </summary>
    private const int RollSalt = 0x4B5252; // "KRR"

    protected override void Effect(Entity<MetaDataComponent> entity, ref EntityEffectEvent<KsRandomEffect> args)
    {
        var effects = args.Effect.Effects;
        if (effects.Length == 0)
            return;

        // Seeded from what client and server agree on, so the pick is predicted. The effect's own seed tells it apart
        // from another random effect, or another roll, on the same body in the same tick.
        var random = KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed(
            (int) _gameTiming.CurTick.Value,
            KsSharedRandomExtensions.GetNetId(entity.AsNullable(), EntityManager),
            args.User is { } user ? KsSharedRandomExtensions.GetNetId(user, EntityManager) : 0,
            RollSalt,
            args.Effect.Seed);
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

    /// <summary>
    ///     Mixed into the roll. Two random effects that can apply to one body in the same tick (two reagents, or one
    ///         reagent in two stages) pick the same index unless their seeds differ.
    /// </summary>
    [DataField]
    public int Seed;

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
