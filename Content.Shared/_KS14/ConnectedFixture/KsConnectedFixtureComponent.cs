namespace Content.Shared._KS14.ConnectedFixture;

/// <summary>
///     Keeps an anchored entity's <see cref="Fixture"/> square to its grid whichever way the entity is turned, and
///         stretches it to the edge of its tile on each side where the next tile holds another entity with the same
///         <see cref="Key"/>: a row of tables collides as one top, with no gaps between them.
/// </summary>
/// <remarks>
///     The fixture must be a <c>PolygonShape</c>; anything else is left alone. Reshaped on the server, which sends the
///         fixtures to clients.
/// </remarks>
[RegisterComponent, Access(typeof(KsConnectedFixtureSystem))]
public sealed partial class KsConnectedFixtureComponent : Component
{
    /// <summary>
    ///     The fixture to reshape.
    /// </summary>
    [DataField]
    public string Fixture = "fix1";

    /// <summary>
    ///     Its bounds where nothing joins it, in the grid's frame: unturned, south is the bottom.
    /// </summary>
    [DataField]
    public Box2 Bounds = new(-0.5f, -0.5f, 0.5f, 0.5f);

    /// <summary>
    ///     What it joins: entities with the same key.
    /// </summary>
    [DataField]
    public string Key = string.Empty;
}
