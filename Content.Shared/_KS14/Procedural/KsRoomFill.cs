namespace Content.Shared._KS14.Procedural;

/// <summary>
///     What a raid may add to a room once it is placed. Every part is on unless a room's prototype switches it off.
/// </summary>
[DataDefinition]
public sealed partial class KsRoomFill
{
    /// <summary>
    ///     Opening population and arrivals.
    /// </summary>
    [DataField]
    public bool Npcs = true;

    /// <summary>
    ///     The zone's loot rolls.
    /// </summary>
    [DataField]
    public bool Loot = true;

    /// <summary>
    ///     The zone's light rolls.
    /// </summary>
    [DataField]
    public bool Lights = true;

    /// <summary>
    ///     Turrets, tripwires, hot rooms, breaches and security fixtures.
    /// </summary>
    [DataField]
    public bool Hazards = true;

    /// <summary>
    ///     Insertions, extractions, the response force's landing and relocation.
    /// </summary>
    [DataField]
    public bool Points = true;
}
