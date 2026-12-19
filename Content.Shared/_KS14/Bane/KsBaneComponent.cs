using Content.Shared.Damage;
using Content.Shared.Whitelist;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Bane;

/// <summary>
///     Deals extra damage to whitelisted targets, both in melee and when thrown. tgstation's
///         <c>/datum/component/bane</c>.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsBaneComponent : Component
{
    [DataField(required: true)]
    public EntityWhitelist Whitelist = new();

    [DataField(required: true)]
    public DamageSpecifier Damage = new();

    /// <summary>
    ///     What the whitelist picks out, in the words of the examine text and the Damage verb: "mining fauna". A noun
    ///         on its own, so each language can place it in its own sentence.
    /// </summary>
    [DataField(required: true)]
    public LocId TargetName;
}
