using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Planet;

/// <summary>
///     On a map whose surface is a generated planet. What the client needs of it; the layout itself stays on the server.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsSharedPlanetSystem))]
public sealed partial class KsPlanetComponent : Component
{
    [DataField, AutoNetworkedField]
    public ProtoId<KsPlanetPrototype> Prototype;

    /// <summary>
    ///     Width and height in tiles, centred on the map origin.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Vector2i Size;

    [DataField, AutoNetworkedField]
    public bool Wrap;
}
