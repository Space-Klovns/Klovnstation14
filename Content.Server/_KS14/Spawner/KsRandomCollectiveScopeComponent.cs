using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Spawner;

[RegisterComponent]
public sealed partial class KsRandomCollectiveScopeComponent : Component
{
    /// <summary>
    ///     Filled by the spawners as they start up. Not saved: a saved list holds uids that need not exist when the map
    ///         is loaded, and the spawners register themselves anyway.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntProtoId, HashSet<EntityUid>> Spawners = [];
}
