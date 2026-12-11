using Content.Shared.Whitelist;

namespace Content.Shared.Trigger.Components.Effects;

public sealed partial class GibOnTriggerComponent
{
    /// <summary>
    ///     Items matching this are not deleted by <see cref="DeleteItems"/>: they are dropped with the gibbed body
    ///         instead, for loot that must outlive a death acidifier (a worker's tools, say). Only the items
    ///         the body wears or holds are tested, and a matching one keeps what it contains; an item that does not
    ///         match is deleted with everything inside it. Null (the default) spares nothing.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityWhitelist? SpareItems;
}
