using Content.Server._KS14.Extraction.Generation;

namespace Content.Server._KS14.Extraction.Population;

/// <summary>
///     On a raid map whose theme has zones with <see cref="Content.Shared._KS14.Extraction.Themes.KsRaidZoneReinforcement"/>:
///         the groups kept up and when each next gets an arrival. Made by the population, run by
///         <see cref="KsRaidReinforcementSystem"/>; gone when the raid ends.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsRaidReinforcementSystem), typeof(KsRaidPopulationSystem))]
public sealed partial class KsRaidReinforcementStateComponent : Component
{
    [ViewVariables]
    public EntityUid RuleUid;

    /// <summary>
    ///     Keyed by <see cref="KsRaidReinforcementGroup.KeyOf"/>.
    /// </summary>
    [ViewVariables]
    public Dictionary<int, KsRaidReinforcementGroup> Groups = new();

    /// <summary>
    ///     The mobs deployed onto the map; arrivals stay out of their sight and away from them.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> Contractors = new();

    /// <summary>
    ///     When each group still being kept up is next due; a group stopped (too near the end) has no entry.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public Dictionary<int, TimeSpan> GroupNextArrival = new();

    /// <summary>
    ///     The earliest of <see cref="GroupNextArrival"/>, cached from it; meaningless while that is empty. Read-only in
    ///         VV, as a write there would disagree with the groups' own times.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan NextArrival;
}

/// <summary>
///     One sector of a quartered map, or one zone of any other: the rooms it covers, the number of NPCs the layout
///         planned for it (<see cref="Target"/>) and the live ones counting towards it.
/// </summary>
public sealed class KsRaidReinforcementGroup
{
    /// <summary>
    ///     The key in <see cref="KsRaidReinforcementStateComponent.Groups"/>.
    /// </summary>
    public int Key;

    /// <summary>
    ///     Index into the theme's zones.
    /// </summary>
    public int Zone;

    /// <summary>
    ///     A group of the zone's <see cref="Content.Shared._KS14.Extraction.Themes.KsRaidZone.Strays"/>, kept up apart
    ///         from the zone's own group over the same rooms.
    /// </summary>
    public bool Strays;

    public int Target;

    public readonly List<KsRaidRoom> Rooms = new();

    public readonly HashSet<EntityUid> Members = new();

    public static int KeyOf(KsRaidRoom room, bool strays)
    {
        return (room.Sector >= 0 ? room.Sector : 1000 + room.Zone) + (strays ? 2000 : 0);
    }
}
