namespace Content.Server.Explosion.EntitySystems;

public abstract partial class ExplosionTileFlood
{
    /// <summary>
    ///     Whether the explosion got onto <paramref name="tile"/>, rather than only up to what is airtight on it.
    /// </summary>
    public bool KsEnters(Vector2i tile) => ProcessedTiles.Contains(tile) || EnteredBlockedTiles.Contains(tile);

    /// <summary>
    ///     Whether <paramref name="tile"/> is part of the explosion, as one that it got onto or only up to.
    /// </summary>
    public bool KsTouches(Vector2i tile) => KsEnters(tile) || UnenteredBlockedTiles.Contains(tile);
}
