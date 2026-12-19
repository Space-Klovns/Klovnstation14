using Content.Shared.Body;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Klovnmed.SurgicalWounds;

/// <summary>
///     Keeps the damage and bleeding of parts taken off by surgery, and undoes them when something is put back in the
///         part's place: the part itself, another one, or an item made into one. Dismemberment any other way leaves no
///         such wound.
/// </summary>
public sealed partial class KsSurgicalWoundsSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedBloodstreamSystem _bloodstreamSystem = default!;

    /// <summary>
    ///     Hurts <paramref name="bodyUid"/> for taking off its <paramref name="category"/>, and keeps the wound to heal
    ///         when the part is put back.
    /// </summary>
    public void AddWound(EntityUid bodyUid, ProtoId<OrganCategoryPrototype> category, DamageSpecifier? damage, float bleed, EntityUid? userUid)
    {
        if (damage == null && bleed <= 0f)
            return;

        var dealt = damage == null ? null : _damageableSystem.ChangeDamage(bodyUid, damage, origin: userUid);
        if (bleed > 0f && !_bloodstreamSystem.TryModifyBleedAmount(bodyUid, bleed))
            bleed = 0f;

        var woundsComponent = EnsureComp<KsSurgicalWoundsComponent>(bodyUid);
        if (!woundsComponent.Wounds.TryGetValue(category, out var wound))
            woundsComponent.Wounds[category] = wound = new KsSurgicalWound();

        if (dealt != null)
            wound.Damage += dealt;

        wound.Bleed += bleed;
    }

    /// <summary>
    ///     Whatever goes in a part's place heals the wound taking the part off left.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnOrganInsertedInto(Entity<KsSurgicalWoundsComponent> entity, ref OrganInsertedIntoEvent args)
    {
        if (args.OrganComponent.Category is not { } category ||
            !entity.Comp.Wounds.Remove(category, out var wound))
            return;

        if (!wound.Damage.Empty)
            _damageableSystem.ChangeDamage(entity.Owner, -wound.Damage, ignoreResistances: true, interruptsDoAfters: false);

        if (wound.Bleed > 0f)
            _bloodstreamSystem.TryModifyBleedAmount(entity.Owner, -wound.Bleed);

        if (entity.Comp.Wounds.Count == 0)
            RemCompDeferred<KsSurgicalWoundsComponent>(entity);
    }
}
