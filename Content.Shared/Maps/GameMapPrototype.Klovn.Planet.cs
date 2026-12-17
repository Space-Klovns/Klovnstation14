using Content.Shared._KS14.Planet;
using Robust.Shared.Prototypes;

namespace Content.Shared.Maps;

public sealed partial class GameMapPrototype
{
    /// <summary>
    ///     A planet to put the map's grids on. The map then should be a grid (<see cref="IsGrid"/>): its grids are
    ///         centred on the origin and the planet is laid out around them.
    /// </summary>
    [DataField]
    public ProtoId<KsPlanetPrototype>? KsPlanet;
}
