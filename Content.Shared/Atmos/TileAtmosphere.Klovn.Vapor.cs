using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.Fluidmos.Vapor;

namespace Content.Shared.Atmos;

public sealed partial class TileAtmosphere
{
    /// <summary>
    ///     The atmos cycle this tile last shared its vapor in, so that no pair of neighbours shares twice in one.
    /// </summary>
    [ViewVariables]
    [Access(Other = AccessPermissions.ReadWriteExecute)]
    public int KsVaporCycle;

    /// <summary>
    ///     Which of the grid's lists of tiles with vapor this one is in, so that nobody has to search them.
    /// </summary>
    [ViewVariables]
    [Access(Other = AccessPermissions.ReadWriteExecute)]
    public KsTileVaporLists KsVaporLists;

    /// <summary>
    ///     The fluid this tile's haze was last worked out from, and its version then: while both are the same, so is the haze.
    /// </summary>
    [Access(Other = AccessPermissions.ReadWriteExecute)]
    public (KsFluidMixture? Fluid, int Version) KsHazeSource;
}
