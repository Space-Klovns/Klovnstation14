using Content.Shared.Maps;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Rule;

/// <summary>
///     On a hub station the round loads itself (the extraction preset's map pool), not one a rule loads
///         (<see cref="KsExtractionRuleComponent.HubMap"/>): its map is marked a hub
///         (<see cref="KsExtractionHubMapComponent"/>) once the station is set up, so the hub's rules (pacification)
///         hold there as well.
/// </summary>
[RegisterComponent, Access(typeof(KsExtractionRuleSystem))]
public sealed partial class KsExtractionHubStationComponent : Component
{
    /// <summary>
    ///     The game map this hub station comes from: a rule naming the same hub takes this one rather than loading a second.
    /// </summary>
    [DataField(required: true)]
    public ProtoId<GameMapPrototype> GameMap;
}
