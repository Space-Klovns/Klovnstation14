namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Broadcast after each count of the hive.
/// </summary>
/// <param name="Living">Every living member, players included.</param>
/// <param name="Units">Living members other than infectors that no player controls.</param>
/// <param name="Infectors">Living infectors that no player controls.</param>
/// <param name="Growing">Growths that will release a carrier.</param>
/// <param name="Carpet">Carpet tiles, on stations and elsewhere.</param>
/// <param name="StationCarpet">One carpet tile of every station that has any.</param>
[ByRefEvent]
public readonly record struct KsFloodHiveCensusEvent(
    int Living,
    int Units,
    int Infectors,
    int Growing,
    int Carpet,
    IReadOnlyDictionary<EntityUid, EntityUid> StationCarpet);
