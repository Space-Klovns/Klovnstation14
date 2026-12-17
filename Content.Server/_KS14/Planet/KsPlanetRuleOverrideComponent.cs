using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Planet;

/// <summary>
///     On a game rule whose antags arrive by their own shuttle in space: when the station is on a planet, there is no
///         shuttle, and they are put down on foot on the planet some way from the station instead, with
///         <see cref="ExtraItems"/> to make up for what the shuttle would have held.
/// </summary>
[RegisterComponent, Access(typeof(KsPlanetRuleOverrideSystem))]
public sealed partial class KsPlanetRuleOverrideComponent : Component
{
    /// <summary>
    ///     Tiles from the edge of the station's largest grid. The spot is always one the station can be walked to from
    ///         without breaking through anything.
    /// </summary>
    [DataField]
    public float MinDistance = 5f;

    [DataField]
    public float MaxDistance = 10f;

    /// <summary>
    ///     Given to each antag on the planet, into their bag or their hands.
    /// </summary>
    [DataField]
    public List<EntProtoId> ExtraItems = new();

    /// <summary>
    ///     Where the antags are put down, once the rule found the station on a planet. Picked once, as the location is
    ///         asked for both when the ghost role spawner is made and when it is taken.
    /// </summary>
    [ViewVariables]
    public MapCoordinates? Spot;

    /// <summary>
    ///     The station on the planet, whose nuke codes any nuke code paper in <see cref="ExtraItems"/> carries.
    /// </summary>
    [ViewVariables]
    public EntityUid? Station;
}
