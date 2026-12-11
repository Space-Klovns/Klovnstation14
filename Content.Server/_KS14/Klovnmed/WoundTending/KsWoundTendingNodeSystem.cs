using Content.Server.Construction;
using Content.Shared._KS14.Klovnmed.WoundTending;

namespace Content.Server._KS14.Klovnmed.WoundTending;

/// <summary>
///     Mirrors the construction node into <see cref="KsWoundTendingComponent.Enabled"/>. Construction only runs on the
///         server, so this is how the client learns that the wound is open, and can predict tending it.
/// </summary>
public sealed partial class KsWoundTendingNodeSystem : EntitySystem
{
    [Dependency] private KsWoundTendingSystem _woundTendingSystem = default!;

    [SubscribeLocalEvent]
    private void OnNodeChanged(Entity<KsWoundTendingComponent> entity, ref ConstructionNodeChangedEvent args)
    {
        _woundTendingSystem.SetNode(entity.AsNullable(), args.NewNode?.Name);
    }
}
