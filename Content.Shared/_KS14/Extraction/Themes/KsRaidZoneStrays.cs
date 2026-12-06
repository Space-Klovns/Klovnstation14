namespace Content.Shared._KS14.Extraction.Themes;

/// <summary>
///     A thin population of another side spread over a zone's rooms, beside its own: scavengers drifting through a
///         sector the garrison or the turrets hold. Planned before the zone's own NPCs, kept apart from them at the
///         opening, and topped up by arrivals of their own. Only rooms of the outer ring take any: strays keep out of
///         the belt and the core whatever their zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneStrays
{
    /// <summary>
    ///     Chance a room of the zone gets any at the opening.
    /// </summary>
    [DataField]
    public float RoomChance = 0.25f;

    /// <summary>
    ///     What the strays of one room may cost together, in <see cref="KsRaidNpcEntry.Cost"/>.
    /// </summary>
    [DataField]
    public float NpcBudgetPerRoom = 1f;

    [DataField(required: true)]
    public List<KsRaidNpcEntry> Npcs = new();

    /// <summary>
    ///     At the opening, none of the zone's own NPCs stands this close (tiles, Chebyshev) to a stray.
    /// </summary>
    [DataField]
    public int Separation = 8;

    /// <summary>
    ///     Rooms with a turret within this many tiles (Chebyshev) take no strays. 0: no check.
    /// </summary>
    [DataField]
    public int TurretClearance;

    /// <summary>
    ///     Only part of the strays stand at the opening, the rest arrive over the raid, apart from the zone's own
    ///         group. Null: all at the opening, none later.
    /// </summary>
    [DataField]
    public KsRaidZoneReinforcement? Reinforcement;
}
