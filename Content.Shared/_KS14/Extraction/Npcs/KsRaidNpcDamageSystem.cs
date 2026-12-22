using Content.Shared._KS14.CCVar;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.Configuration;

namespace Content.Shared._KS14.Extraction.Npcs;

/// <summary>
///     Scales the harm raid NPCs take (<see cref="KsRaidNpcDamageComponent"/>), so they go down in fewer hits.
/// </summary>
public sealed partial class KsRaidNpcDamageSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;

    private float _serverMultiplier = 1f;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.ExtractionNpcDamageMultiplier, value => _serverMultiplier = value, true);
    }

    /// <summary>
    ///     What harm to <paramref name="entity"/> is multiplied by.
    /// </summary>
    public float GetMultiplier(Entity<KsRaidNpcDamageComponent> entity)
    {
        return MathF.Max(0f, _serverMultiplier * entity.Comp.Multiplier);
    }

    // A by-value event, so no Entity<T> handler (RA0054).
    [SubscribeLocalEvent]
    private void OnDamageModify(EntityUid uid, KsRaidNpcDamageComponent component, DamageModifyEvent args)
    {
        var multiplier = GetMultiplier((uid, component));
        if (multiplier == 1f)
            return;

        // Harm only: healing isn't scaled.
        var damage = new DamageSpecifier(args.Damage);
        foreach (var (type, amount) in args.Damage.DamageDict)
        {
            if (amount > FixedPoint2.Zero)
                damage.DamageDict[type] = amount * multiplier;
        }

        args.Damage = damage;
    }
}
