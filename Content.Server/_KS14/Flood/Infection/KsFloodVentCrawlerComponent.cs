namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// A form that can crawl from one vent to another on the same pipe network.
/// </summary>
[RegisterComponent]
[Access(typeof(KsFloodVentSystem))]
public sealed partial class KsFloodVentCrawlerComponent : Component
{
    /// <summary>
    /// How close it must be to a vent to enter.
    /// </summary>
    [DataField]
    public float EnterRange = 1.5f;

    /// <summary>
    /// How long it waits at the entrance before it comes out.
    /// </summary>
    [DataField]
    public TimeSpan TravelTime = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The vent that the current crawl comes out of. It stays on the server.
    /// </summary>
    [ViewVariables]
    public EntityUid? Exit;
}
