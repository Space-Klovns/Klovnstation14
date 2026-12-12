using Content.Server._KS14.Extraction.Generation;

namespace Content.Server._KS14.Extraction.Population;

/// <summary>
///     Which reinforcement group a room's NPCs count towards: its sector on a quartered map, else its zone, and
///         whether they are the zone's strays (a group apart from its own NPCs over the same rooms).
/// </summary>
/// <param name="Sector">The room's sector; -1 on a map that is not quartered.</param>
/// <param name="Zone">The room's zone when it has no sector; -1 when it has one, so rooms of one sector share a key.</param>
/// <param name="Strays">Whether this is the group of a zone's strays.</param>
public readonly record struct KsRaidReinforcementGroupKey(int Sector, int Zone, bool Strays)
{
    public static KsRaidReinforcementGroupKey Of(KsRaidRoom room, bool strays)
    {
        return room.Sector >= 0
            ? new KsRaidReinforcementGroupKey(room.Sector, Zone: -1, strays)
            : new KsRaidReinforcementGroupKey(Sector: -1, room.Zone, strays);
    }
}
