using Content.Shared.Maps;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Rule;

/// <summary>
///     On the map of a hub a rule loaded (<see cref="KsExtractionRuleComponent.HubMap"/>), which stays when the rule
///         ends: a rule started later with the same hub takes this one rather than loading a second.
/// </summary>
[RegisterComponent, Access(typeof(KsExtractionRuleSystem))]
public sealed partial class KsExtractionHubMapComponent : Component
{
    /// <summary>
    ///     The game map the hub was loaded from.
    /// </summary>
    [ViewVariables]
    public ProtoId<GameMapPrototype> GameMap;

    /// <summary>
    ///     The hub's station, or null if none of its grids is one.
    /// </summary>
    [ViewVariables]
    public EntityUid? Station;
}
