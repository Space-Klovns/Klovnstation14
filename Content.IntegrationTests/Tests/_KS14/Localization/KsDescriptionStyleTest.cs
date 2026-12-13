#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Localizations;
using NUnit.Framework;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;
using YamlDotNet.RepresentationModel;

namespace Content.IntegrationTests.Tests._KS14.Localization;

/// <summary>
///     The description standard for fork content (skill <c>localization</c>, "Descriptions and examine layers"): a
///         description says what a thing is, in a sentence or two, and holds no number a component also defines, since
///         that goes stale when the component is retuned and the stats have their own examine verbs.
/// </summary>
[TestFixture]
public sealed class KsDescriptionStyleTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly string[] Cultures = ["en-US", "ru-RU"];

    /// <summary>The folders of fork prototypes. Other forks' and upstream's are not ours to rewrite.</summary>
    private static readonly string[] ForkRoots = ["/Prototypes/_KS14", "/Prototypes/_KsModule"];

    /// <summary>
    ///     Entities whose description is the only place the player reads the mechanic: actions, objectives, status
    ///         effects and loadout entries.
    /// </summary>
    private static readonly Regex ExemptComponent = new(
        @"^(\w*Action|Objective|ScenarioObjective|Loadout|\w*StatusEffect)$", RegexOptions.Compiled);

    /// <summary>The longest description, in characters: one or two sentences. Russian runs longer.</summary>
    private static readonly Dictionary<string, int> MaxLength = new() { ["en-US"] = 250, ["ru-RU"] = 350 };

    /// <summary>Digits that are not a stat: a calibre, a year, an id-like name.</summary>
    private static readonly Regex[] AllowedNumber =
    [
        // A calibre: .50 AE, 5.56x45mm, 7,62x39 мм, 12 gauge, 12 калибра, 10-го калибра, 40mm.
        new(@"\.\d+|\d+([.,]\d+)?\s?x\s?\d+|\d+([.,]\d+)?(-го|-)?\s?(mm|мм|gauge|калибр\w*)", RegexOptions.Compiled | RegexOptions.IgnoreCase),
        // A year, or how long ago: after 2028, 670 years ago.
        new(@"\b\d{4}\b|\d+ (years|лет)", RegexOptions.Compiled),
        // An id-like name: U-43, Mike-458, Майк-458, M90, Mk2, mk 1, Lecter 8.
        new(@"\b\p{L}+-?\d+\p{L}*\b|\b(mk|Mk|MK)\s?\d+|(?<=\S\s|«)\p{Lu}\p{Ll}+\s\d+\b", RegexOptions.Compiled),
    ];

    private static readonly Regex SentenceBreak = new(@"(?<=[.!?])\s+", RegexOptions.Compiled);

    /// <summary>A sentence that lists a kit's contents may count them.</summary>
    private static readonly Regex KitSentence = new(
        @"\b(Comes|Contains|Includes)\b|Включает|входят|комплект", RegexOptions.Compiled);

    /// <summary>
    ///     Prototypes allowed to break the rules, each with why. Keep it short: a new entry is a description that
    ///         should probably change instead.
    /// </summary>
    private const string ModulePending = "its description is in the private _KsModule; fix it there, in its own PR";
    private const string UpstreamText = "the description is upstream's; the fork file only partials another field of it";
    private const string Quote = "the number is part of a joke, a quote or in-world text";

    private static readonly Dictionary<string, string> Allowlist = new()
    {
        ["KsMagazineAntiMaterielFieldCommander"] = ModulePending,
        ["KsWeaponLightMachineGunL6FieldCommander"] = ModulePending,
        ["KsWeaponPistolMk1FieldCommander"] = ModulePending,
        ["PortableGeneratorJrPacman"] = UpstreamText,
        ["WeaponSniperMosin"] = UpstreamText,
        ["KsMobDodgenn"] = Quote,
        ["KsMobDodgennBoss"] = Quote,
        ["KsMobDodgennBossPhaseTwo"] = Quote,
        ["KsWireStart"] = Quote,
        ["ScenarioVendorBundleNanoplantSyndieSniper"] = Quote,
        ["ScenarioVendorBundleTiderfallSyndieSniper"] = Quote,
    };

    private IEnumerable<string> ForkEntityIds()
    {
        var resources = Server.ResolveDependency<IResourceManager>();

        foreach (var root in ForkRoots)
        {
            foreach (var path in resources.ContentFindFiles(new ResPath(root)))
            {
                if (path.Extension != "yml")
                    continue;

                YamlStream stream;
                try
                {
                    stream = resources.ContentFileReadYaml(path);
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (var document in stream.Documents)
                {
                    if (document.RootNode is not YamlSequenceNode sequence)
                        continue;

                    foreach (var node in sequence.Children.OfType<YamlMappingNode>())
                    {
                        if (!node.Children.TryGetValue("type", out var type) || ((YamlScalarNode)type).Value != "entity")
                            continue;

                        if (node.Children.TryGetValue("abstract", out var isAbstract) &&
                            ((YamlScalarNode)isAbstract).Value == "true")
                            continue;

                        if (node.Children.TryGetValue("id", out var id) && id is YamlScalarNode { Value: { } value })
                            yield return value;
                    }
                }
            }
        }
    }

    private static IEnumerable<string> Problems(string description, string culture = "en-US")
    {
        if (description.Length > MaxLength[culture])
            yield return $"is {description.Length} characters, over {MaxLength[culture]}";

        foreach (var sentence in SentenceBreak.Split(description))
        {
            if (!sentence.Any(char.IsDigit) || KitSentence.IsMatch(sentence))
                continue;

            var rest = sentence;
            foreach (var allowed in AllowedNumber)
                rest = allowed.Replace(rest, " ");

            if (rest.Any(char.IsDigit))
                yield return $"has a number: \"{sentence}\"";
        }
    }

    [Test]
    public async Task ForkDescriptionsHoldNoStatsAndStayShort()
    {
        await Server.WaitAssertion(() =>
        {
            var localization = Server.ResolveDependency<ContentLocalizationManager>();
            var prototypes = Server.ProtoMan;
            var failures = new List<string>();
            var checkedCount = 0;

            foreach (var id in ForkEntityIds().Distinct())
            {
                if (!prototypes.TryIndex<EntityPrototype>(id, out var prototype) || Allowlist.ContainsKey(id))
                    continue;

                if (prototype.Components.Keys.Any(name => ExemptComponent.IsMatch(name)))
                    continue;

                checkedCount++;

                foreach (var culture in Cultures)
                {
                    string description;
                    using (localization.BeginCultureScope(culture))
                        description = localization.GetLocalizedPrototypeDescription(prototype);

                    failures.AddRange(Problems(description, culture).Select(problem => $"{id} ({culture}) {problem}"));
                }
            }

            Assert.That(checkedCount, Is.GreaterThan(0), "No fork prototype was checked, so the walk is broken.");
            Assert.That(failures, Is.Empty,
                "These descriptions break the standard (skill localization, \"Descriptions and examine layers\"). " +
                "Rewrite the description, or add the id to the allowlist with a reason:\n" + string.Join('\n', failures));
        });
    }

    [TestCase("It reaches 50 tiles away.", true)]
    [TestCase("Takes 5 syringes at a time.", true)]
    [TestCase("Uses .50 AE ammo.", false)]
    [TestCase("Uses 12 gauge ammo.", false)]
    [TestCase("The Mike-458 is a rifle.", false)]
    [TestCase("Comes with 3 magazines.", false)]
    [TestCase("Draws about 8 joules of energy per second.", true)]
    public void DetectsStatsButNotCalibresKitsOrNames(string description, bool shouldFlag)
    {
        Assert.That(Problems(description).Any(), Is.EqualTo(shouldFlag), description);
    }
}
