using Content.Shared.Atmos;

namespace Content.Server._KS14.Fluidmos.Vapor;

/// <summary>
///     On a grid with vapor in its air: which tiles hold it, and whose is still spreading or condensing. Not saved, as every tile of a loaded grid
///         is looked at once.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsTileVaporSystem), typeof(KsVaporHazeSystem))]
public sealed partial class KsTileVaporComponent : Component
{
    /// <summary>
    ///     Tiles to spread every cycle until they are even with their neighbours. During a cycle <see cref="AwakeKept"/> says
    ///         which of them count.
    /// </summary>
    [ViewVariables]
    public List<TileAtmosphere> Awake = new();

    /// <summary>
    ///     Tiles that hold vapor but weren't awake when they got here. Air can cool without atmos taking notice, so each is looked at now
    ///         and then for vapor that would condense by now, and dropped if it is awake or dry.
    /// </summary>
    [ViewVariables]
    public List<TileAtmosphere> Resting = new();

    /// <summary>
    ///     Tiles handled since <see cref="KsVaporHazeSystem"/> last looked, which clears it.
    /// </summary>
    [ViewVariables]
    public List<TileAtmosphere> Handled = new();

    /// <summary>
    ///     How many tiles of <see cref="Resting"/> the cycle under way still has to look at.
    /// </summary>
    [ViewVariables]
    public int RestingLeft;

    /// <summary>
    ///     Where in <see cref="Resting"/> to go on, in this cycle or the next.
    /// </summary>
    [ViewVariables]
    public int RestingNext;

    /// <summary>
    ///     How many of <see cref="Awake"/> were awake as the cycle under way started. The ones after that joined during it.
    /// </summary>
    [ViewVariables]
    public int AwakeCount;

    /// <summary>
    ///     How many of <see cref="AwakeCount"/> the cycle has handled.
    /// </summary>
    [ViewVariables]
    public int AwakeNext;

    /// <summary>
    ///     How many of those stay awake. They are moved to the front, and what is between them and <see cref="AwakeNext"/> is
    ///         leftovers, taken out at the end of the cycle.
    /// </summary>
    [ViewVariables]
    public int AwakeKept;
}
