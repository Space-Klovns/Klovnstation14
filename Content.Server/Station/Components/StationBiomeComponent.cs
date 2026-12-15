using Content.Server.Station.Systems;
using Content.Shared.Parallax.Biomes;
using Robust.Shared.Prototypes;

namespace Content.Server.Station.Components;

/// <summary>
/// Runs EnsurePlanet against the largest grid on Mapinit.
/// </summary>
[RegisterComponent, Access(typeof(StationBiomeSystem))]
public sealed partial class StationBiomeComponent : Component
{
    // KS14 Start: a generated planet instead of a biome
    // [DataField(required: true)]
    // public ProtoId<BiomeTemplatePrototype> Biome = "Grasslands";
    [DataField(required: true)]
    public ProtoId<Content.Shared._KS14.Planet.KsPlanetPrototype> Planet = "PlainsPlanet";
    // KS14 End

    // If null, its random
    [DataField]
    public int? Seed = null;

    // KS14 Start: the planet's own map components light it
    // [DataField]
    // public Color MapLightColor = Color.Black;
    // KS14 End
}
