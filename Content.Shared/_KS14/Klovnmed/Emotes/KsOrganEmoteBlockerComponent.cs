using Content.Shared.Body;
using Content.Shared.Chat.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Klovnmed.Emotes;

/// <summary>
///     Blocks emotes while the body is missing an organ, such as vocal emotes without a head.
/// </summary>
[RegisterComponent, Access(typeof(KsOrganEmoteBlockerSystem))]
public sealed partial class KsOrganEmoteBlockerComponent : Component
{
    /// <summary>
    ///     The organ the emotes need. Null blocks nothing.
    /// </summary>
    [DataField]
    public ProtoId<OrganCategoryPrototype>? RequiredOrganCategory;

    /// <summary>
    ///     Emotes whose category is exactly one of these are blocked. Categories are compared whole rather than by
    ///         their flags, as <see cref="EmoteCategory.General"/> overlaps all of them.
    /// </summary>
    [DataField]
    public HashSet<EmoteCategory> BlockedCategories = [EmoteCategory.Vocal];

    /// <summary>
    ///     Emotes blocked whatever their category.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<EmotePrototype>> BlockedEmotes = [];
}
