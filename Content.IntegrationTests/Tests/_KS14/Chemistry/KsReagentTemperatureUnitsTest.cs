#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     Every reagent's boiling and melting points are in Kelvin. Upstream stored them in Celsius, so a Celsius value
///         reintroduced by a merge (anything at or below absolute zero, a melting point above the boiling point it should
///         sit under, a liquid that boils in the cold, or upstream's old number) fails here instead of quietly boiling a
///         reagent 273 K early.
/// </summary>
[TestOf(typeof(ReagentPrototype))]
public sealed class KsReagentTemperatureUnitsTest : GameTest
{
    /// <summary>
    ///     "Never boils" (UnstableMutagen): the largest float, rounded.
    /// </summary>
    private const float NeverBoilsSentinel = 340282300f;

    private const float MaximumKelvin = 10000f;

    /// <summary>
    ///     Reagents whose melting point really is above their boiling point at one atmosphere, so they sublime.
    /// </summary>
    private static readonly HashSet<ProtoId<ReagentPrototype>> Sublimers =
    [
        "WeldingFuel", // acetylene sublimes at one atmosphere
        "CarbonDioxide", // dry ice: its triple point is above one atmosphere
        "SpaceGlue", // upstream's values, kept as they are
    ];

    /// <summary>
    ///     Reagents that really do boil or melt below the freezing point of water. A positive Celsius value for anything else
    ///         mostly lands there too (upstream's ethanol boils at "78.2"), so every other one is taken for a mistake.
    /// </summary>
    private static readonly HashSet<ProtoId<ReagentPrototype>> Cryogens =
    [
        "Ammonia",
        "AmmoniaBlood", // blood freezes there, and is given no boiling point
        "AnchorlessBlood",
        "Blood",
        "CarbonDioxide",
        "Chlorine",
        "CopperBlood",
        "Fluorine",
        "Frezon",
        "Hydrogen",
        "InsectBlood",
        "KsEthane",
        "KsEthylene",
        "KsHydrogenSulfide",
        "KsRefineryGas",
        "Nitrogen",
        "NitrousOxide",
        "Oxygen",
        "Plasma",
        "SulfurBlood",
        "Tritium",
        "WeldingFuel", // acetylene
    ];

    /// <summary>
    ///     Upstream's own boiling and melting points, in Celsius, where that number could pass for kelvin: a merge that takes
    ///         upstream's side of the line brings exactly these back.
    /// </summary>
    private static readonly Dictionary<ProtoId<ReagentPrototype>, (float? Boiling, float? Melting)> UpstreamCelsius = new()
    {
        ["Acetone"] = (55.5f, null),
        ["Aluminium"] = (2327f, 660f),
        ["Bleach"] = (111f, null),
        ["Butter"] = (100f, 32f),
        ["CapsaicinOil"] = (410f, 146f),
        ["Carbon"] = (4200f, 3550f),
        ["Charcoal"] = (4200f, 3550f),
        ["CocoaPowder"] = (null, 146f),
        ["Copper"] = (2595f, 1083f),
        ["Desoxyephedrine"] = (212f, 170f),
        ["Diethylamine"] = (55.5f, null),
        ["Ephedrine"] = (255f, 36f),
        ["Ethanol"] = (78.2f, null),
        ["Fersilicite"] = (2962f, 1638f),
        ["FluorosulfuricAcid"] = (165f, null),
        ["Fluorosurfactant"] = (190f, 45f),
        ["FoamingAgent"] = (418f, 7.4f),
        ["Fresium"] = (50f, 45f),
        ["Gold"] = (2700f, 1064.76f),
        ["Ice"] = (100f, null),
        ["Iodine"] = (184.3f, 113.7f),
        ["Iron"] = (2862f, 1538f),
        ["Lithium"] = (1330f, 180.5f),
        ["Mercury"] = (356.73f, null),
        ["MuteToxin"] = (255f, 36f),
        ["Nocturine"] = (444f, 128f),
        ["NorepinephricAcid"] = (255f, 36f),
        ["Oil"] = (300f, null),
        ["Phenol"] = (55.5f, null),
        ["Phosphorus"] = (280.5f, 44.2f),
        ["PolytrinicAcid"] = (78.2f, null),
        ["Potassium"] = (759f, 65.5f),
        ["Radium"] = (1737f, 700f),
        ["Silicon"] = (3265f, 1414f),
        ["Silver"] = (2212f, 960.5f),
        ["SoapReagent"] = (100f, 60f),
        ["Sodium"] = (883f, 97.8f),
        ["SpaceCleaner"] = (147f, null),
        ["SpaceGlue"] = (250f, 380f),
        ["SpaceLube"] = (290f, 18.2f),
        ["Stimulants"] = (212f, 170f),
        ["Sugar"] = (null, 146f),
        ["Sulfur"] = (445f, 120f),
        ["SulfuricAcid"] = (337f, 10.31f),
        ["TableSalt"] = (1465f, 800.7f),
        ["TearGas"] = (255f, 36f),
        ["Theobromine"] = (554f, 351f),
        ["Thermite"] = (2977f, 2030f),
        ["UnstableMutagen"] = (null, 261f),
        ["Uranium"] = (4131f, 1133f),
        ["Water"] = (100f, null),
        ["Zinc"] = (907f, 419.5f),
    };

    [Test]
    public async Task BoilingAndMeltingPointsAreKelvin()
    {
        var server = Pair.Server;

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                foreach (var reagentPrototype in server.ProtoMan.EnumeratePrototypes<ReagentPrototype>())
                {
                    if (reagentPrototype.BoilingPoint is { } boilingPoint && boilingPoint != NeverBoilsSentinel)
                    {
                        Assert.That(boilingPoint, Is.GreaterThan(0f).And.LessThan(MaximumKelvin),
                            $"{reagentPrototype.ID}'s boiling point {boilingPoint} is not a temperature in Kelvin.");
                    }

                    if (reagentPrototype.MeltingPoint is not { } meltingPoint)
                        continue;

                    Assert.That(meltingPoint, Is.GreaterThan(0f).And.LessThan(MaximumKelvin),
                        $"{reagentPrototype.ID}'s melting point {meltingPoint} is not a temperature in Kelvin.");

                    if (reagentPrototype.BoilingPoint is { } boilingPointAgain && !Sublimers.Contains(reagentPrototype.ID))
                    {
                        Assert.That(meltingPoint, Is.LessThan(boilingPointAgain),
                            $"{reagentPrototype.ID} melts above its boiling point; one of the two is likely in Celsius.");
                    }
                }
            }
        });
    }

    [Test]
    public async Task OnlyCryogensBoilOrMeltInTheCold()
    {
        var server = Pair.Server;

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                foreach (var reagentPrototype in server.ProtoMan.EnumeratePrototypes<ReagentPrototype>())
                {
                    if (Pair.IsTestPrototype(reagentPrototype) || Cryogens.Contains(reagentPrototype.ID))
                        continue;

                    // Plenty of ordinary liquids freeze in the cold, so a melting point is only judged when it is all there is.
                    if ((reagentPrototype.BoilingPoint ?? reagentPrototype.MeltingPoint) is not { } point)
                        continue;

                    Assert.That(point, Is.GreaterThanOrEqualTo(Atmospherics.T0C),
                        $"{reagentPrototype.ID} would boil or melt at {point} K. If that is Celsius, add 273.15; if it really is that cold, add it to {nameof(Cryogens)}.");
                }
            }
        });
    }

    [Test]
    public async Task NoReagentIsBackAtUpstreamsCelsius()
    {
        var server = Pair.Server;

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                foreach (var (reagent, celsius) in UpstreamCelsius)
                {
                    var reagentPrototype = server.ProtoMan.Index(reagent);
                    AssertNotCelsius(reagent, "boiling", reagentPrototype.BoilingPoint, celsius.Boiling);
                    AssertNotCelsius(reagent, "melting", reagentPrototype.MeltingPoint, celsius.Melting);
                }
            }
        });

        static void AssertNotCelsius(ProtoId<ReagentPrototype> reagent, string which, float? point, float? celsius)
        {
            if (point is { } kelvin && celsius is { } upstream)
                Assert.That(kelvin, Is.Not.EqualTo(upstream).Within(0.01f), $"{reagent}'s {which} point is upstream's {upstream} °C again, read as kelvin.");
        }
    }
}
