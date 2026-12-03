namespace Content.Shared.Tiles;

public sealed partial class ProtectedGridComponent
{
    /// <summary>
    ///     No tile of the grid can change at all, by any route: what is there stays, and nothing is added. Whatever
    ///         stands on a tile (walls included) is untouched by this and can be destroyed as usual. Set through
    ///         <see cref="ProtectedGridSystem.SetTilesLocked"/>.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public bool TilesLocked;
}
