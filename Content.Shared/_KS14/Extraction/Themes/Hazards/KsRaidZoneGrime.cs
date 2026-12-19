using Content.Shared.Decals;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Hazards;

/// <summary>
///     Soot and dirt scattered over the floor of a zone: each floor tile, rooms and corridors alike, gets a decal of
///         each list at that list's density.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneGrime
{
    /// <summary>
    ///     Burn marks, one drawn evenly per tile that gets one.
    /// </summary>
    [DataField]
    public List<ProtoId<DecalPrototype>> Decals = new();

    /// <summary>
    ///     The chance that a floor tile gets one of <see cref="Decals"/>.
    /// </summary>
    [DataField]
    public float Density;

    [DataField]
    public List<ProtoId<DecalPrototype>> DirtDecals = new();

    /// <summary>
    ///     The chance that a floor tile gets one of <see cref="DirtDecals"/>.
    /// </summary>
    [DataField]
    public float DirtDensity;

    /// <summary>
    ///     Each decal is turned a random number of quarter turns, so neighbouring ones do not line up.
    /// </summary>
    [DataField]
    public bool RandomRotation = true;
}
