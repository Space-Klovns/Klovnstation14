namespace Content.Shared.Atmos;

public sealed partial class TileAtmosphere
{
    /// <summary>
    ///     The atmos cycle this tile last shared its vapor in, so that no pair of neighbours shares twice in one.
    /// </summary>
    [ViewVariables]
    [Access(Other = AccessPermissions.ReadWriteExecute)]
    public int KsVaporCycle;
}
