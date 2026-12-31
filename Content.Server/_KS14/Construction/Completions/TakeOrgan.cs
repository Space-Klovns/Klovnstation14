using Content.Shared.Construction;
using Robust.Shared.Prototypes;
using Content.Shared._KS14.Klovnmed;
using Content.Shared.Body;
using Content.Server.Hands.Systems;
using Robust.Server.Containers;
using Content.Shared._KS14.Deferral;
using Content.Server.Chat.Systems;
using Content.Shared.Chat.Prototypes;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;

namespace Content.Server._KS14.Construction.Completions;

/// <summary>
///     Takes an organ out of the body, into the user's hand. Surgery's removals also hurt the body, make it bleed and
///         scream. Putting the part back undoes none of it: it is tended like any other wound.
/// </summary>
[DataDefinition]
public sealed partial class TakeOrgan : IGraphAction
{
    [Dependency] private HandsSystem _handsSystem = default!;
    [Dependency] private BodyHierarchySystem _bodyHierarchySystem = default!;
    [Dependency] private ContainerSystem _containerSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedBloodstreamSystem _bloodstreamSystem = default!;
    [Dependency] private ChatSystem _chatSystem = default!;

    [DataField(required: true)]
    public ProtoId<OrganCategoryPrototype> Category = "";

    /// <summary>
    ///     Dealt to the body as the organ comes out.
    /// </summary>
    [DataField]
    public DamageSpecifier? Damage;

    /// <summary>
    ///     How much more the body bleeds as the organ comes out.
    /// </summary>
    [DataField]
    public float Bleed;

    /// <summary>
    ///     What the body does as the organ comes out, awake or not, as a scream.
    /// </summary>
    [DataField]
    public ProtoId<EmotePrototype>? Emote;

    public void PerformAction(EntityUid uid, EntityUid? userUid, IEntityManager entityManager)
    {
        if (!_bodyHierarchySystem.TryGetOrgan(uid, Category, out var organEntity) ||
            !_containerSystem.TryGetContainingContainer(organEntity.Value.Owner, out var organContainer))
            return;

        // Before the organ is out: some emotes need it (KsOrganEmoteBlocker), a scream the head.
        if (Emote is { } emote)
            _chatSystem.TryEmoteWithChat(uid, emote.Id, ignoreActionBlocker: true, forceEmote: true);

        _containerSystem.Remove(organEntity.Value.Owner, organContainer, force: true, destination: entityManager.GetComponent<TransformComponent>(uid).Coordinates);

        if (Damage != null)
            _damageableSystem.ChangeDamage(uid, Damage, origin: userUid);

        if (Bleed > 0f)
            _bloodstreamSystem.TryModifyBleedAmount(uid, Bleed);

        // This needs to be deferred to next tick because lol the organ isnt removed from body on client and thus cant be inserted into hand
        // yet otherwise 220 things break :joy: thank you rt
        if (userUid is { })
            SynchronousDeferralSystem.Defer(() =>
            {
                _handsSystem.TryPickupAnyHand(userUid.Value, organEntity.Value, animateUser: true);
            });
    }
}
