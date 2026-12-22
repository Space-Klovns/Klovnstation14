#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Localization;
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
///         description says what a thing is, in a sentence or two, and holds no number or rule a component also
///         defines, since that goes stale when the component is retuned and the stats have their own examine verbs.
/// </summary>
[TestFixture]
public sealed class KsDescriptionStyleTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly string[] Cultures = ["en-US", "ru-RU"];

    /// <summary>The folders of fork prototypes. Other forks' and upstream's are not ours to rewrite.</summary>
    private static readonly string[] ForkRoots = ["/Prototypes/_KS14", "/Prototypes/_KsModule"];

    /// <summary>
    ///     Components whose description is the only place the player reads the mechanic: actions, objectives, status
    ///         effects and loadout entries. Only the number rule is waived for them.
    /// </summary>
    private static readonly HashSet<string> MechanicOnlyComponents =
    [
        "Action",
        "EntityTargetAction",
        "InstantAction",
        "TargetAction",
        "WorldTargetAction",
        "KsCrewVehicleSelectWeaponAction",
        "Objective",
        "ScenarioObjective",
        "Loadout",
        "StatusEffect",
        "HemophiliaStatusEffect",
        "KsAudioStatusEffect",
        "KsPostShaderStatusEffect",
        "KsShaderStatusEffect",
        "ModifiedMobThresholdsStatusEffect",
        "WeightlessnessStatusEffect",
    ];

    /// <summary>The longest description, in characters: one or two sentences. Russian runs longer.</summary>
    private static readonly Dictionary<string, int> MaxLength = new() { ["en-US"] = 250, ["ru-RU"] = 350 };

    /// <summary>Digits that are not a stat: a calibre, a year, an id-like name.</summary>
    private static readonly Regex[] AllowedNumber =
    [
        // A calibre: .50 AE, 5.56x45mm, 7,62x39 мм, 12 gauge, 12 калибра, 10-го калибра, 40mm.
        new(@"\.\d+|\d+([.,]\d+)?\s?x\s?\d+|\d+([.,]\d+)?(-го|-)?\s?(mm|мм|gauge|калибр\w*)", RegexOptions.Compiled | RegexOptions.IgnoreCase),
        // A recent year.
        new(@"\b(?:19|20)\d{2}\b", RegexOptions.Compiled),
        // An id-like name: U-43, Mike-458, Майк-458, M90, XL8, Mk2, mk 1.
        new(@"\b\p{L}+-\d+\p{L}*\b|\b(?:mk|Mk|MK)\s?\d+\b|\b[A-Z]{1,4}\d+[A-Za-z]?\b", RegexOptions.Compiled),
    ];

    private static readonly Regex SentenceBreak = new(@"(?<=[.!?])\s+", RegexOptions.Compiled);

    private static readonly Regex TerminalPunctuation = new(@"[.!?][""'»)\]]?$", RegexOptions.Compiled);

    /// <summary>
    ///     A sentence that lists a kit's contents may count them, but only when the clause is the kit list itself and
    ///         the number is not a measurement.
    /// </summary>
    private static readonly Regex KitSentence = new(
        @"^\s*(?:Comes with|Contains|Includes|Включает|Входит в комплект|В комплект входят|В комплект входит|Комплект включает)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex DigitRuns = new(@"\d+", RegexOptions.Compiled);

    private static readonly Regex MeasurementAfterNumber = new(
        @"^\s*(?:[-–—]\s*)?(?:seconds?\b|sec\b|minutes?\b|min\b|hours?\b|hour\b|h\b|s\b|%|percent\b|mm\b|cm\b|m\b|km\b|tiles?\b|joules?\b|watts?\b|damage\b|health\b|hp\b|units?\b|uses?\b|times?\b|x\b|секунд\w*|минут\w*|час\w*|сек\b|урон\w*|ед\w*|раз\w*)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>A number stated in words instead of digits.</summary>
    private static readonly Regex WordNumber = new(
        @"\b(?:twice|thrice|half|double|triple|quadruple|one and a half|two times|three times|four times|five times|ten times)\b(?!-)|\b(?:вдвое|втрое|вчетверо|половин\w*|полутор\w*|дважды|трижды|четырежды)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>How-to instructions and rules a component implements belong in examine lines, not descriptions.</summary>
    private static readonly Regex HowToEnglish = new(
        @"\b(?:must|needs? to|has to)\s+(?:be|not)\b|\b(?:do not|don't)\s+(?!want\b)\w+|\b(?:log in|use it|use this|use your|right-click|left-click|click on|press the|hand it|check it|switch it|walk over|throw it in|put it in|spray it|plug it in|keep upright|apply it|scan it|you can use|not included)\b|\bcan be (?:attached|locked|switched|salvaged|scanned|pulled apart|taken apart|claimed)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex HowToRussian = new(
        @"\bнеобходим(?:о|а|ы|ых|ого|ой)?\b|\bнужно\b|\bдолж(?:ен|на|но|ны)\b|\bне смешивать\b|\b(?:используйте|примените|войдите|нажмите|вставьте|подключите|присоедините|держите|перережьте|положите|бросьте|просканируйте|сверните|разберите)\b|\bдля работы (?:необходим|должен|требуется)\w*|\bможно (?:подключить|присоединить|заблокировать|переключить|спасти)\b|\bне должно\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    ///     Prototypes allowed to break the rules, each with why. Keep it short: a new entry is a description that
    ///         should probably change instead.
    /// </summary>
    private const string ModulePending = "its description is in the private _KsModule; fix it there, in its own PR";
    private const string Quote = "the number is part of a joke, a quote or in-world text";

    private static readonly Dictionary<string, string> Allowlist = new()
    {
        ["KsMagazineAntiMaterielFieldCommander"] = ModulePending,
        ["KsWeaponLightMachineGunL6FieldCommander"] = ModulePending,
        ["KsWeaponPistolMk1FieldCommander"] = ModulePending,
        ["KsOperativeActionDive"] = ModulePending,
        ["KsWeaponRifleLecterXL8Redacted"] = ModulePending,
        ["KsMobDodgenn"] = Quote,
        ["KsMobDodgennBoss"] = Quote,
        ["KsMobDodgennBossPhaseTwo"] = Quote,
        ["KsWireStart"] = Quote,
        ["ClothingNeckRaiderPin"] = Quote,
        ["ScenarioVendorBundleNanoplantSyndieSniper"] = Quote,
        ["ScenarioVendorBundleTiderfallSyndieSniper"] = Quote,
        // The module's own pending descriptions (cannot be fixed from this repository's public tree).
        ["KsFcActionMoveControlledNpc"] = ModulePending,
        ["KsFcActionSelectControlledNpc"] = ModulePending,
        ["KsOrganOperativeNtHead"] = ModulePending,
        ["KsPersonnelShieldGen"] = ModulePending,
        ["KsPersonnelShieldGenEnabled"] = ModulePending,
        ["KsWeaponMinigunEliteOperative"] = ModulePending,
        ["KsWeaponRifleLecterXL8EliteOperative"] = ModulePending,
        ["KsWeaponRifleLecterXL8EliteOperativeRaid"] = ModulePending, // inherits KsWeaponRifleLecterXL8EliteOperative's
        ["KsWeaponRifleLecterXL8RedactedRaid"] = ModulePending, // inherits KsWeaponRifleLecterXL8Redacted's
        ["KsWeaponShotgunBulldogBreacher"] = ModulePending,
        ["KsWeaponShotgunBulldogFieldCommander"] = ModulePending,
        ["KsWeaponSniperHristovFieldCommander"] = ModulePending,
        ["MobHallucination"] = ModulePending,
        ["MobHallucinationSpeczone"] = ModulePending,
        ["MobHallucinationSpeczoneNonDeleting"] = ModulePending,
        ["MobHallucinationSpeczoneNonDeletingBluelab"] = ModulePending,
        ["MobHallucinationSpeczoneNonDeletingPoyezd"] = ModulePending,
        ["KsMobCasimera"] = ModulePending,
        ["KsMobCasimeraMirage"] = ModulePending,
        ["KsMobNightmare"] = ModulePending,
        ["ReinforcedPlasmaWindowBluelabsAtmosSetpiece"] = ModulePending,
    };

    private IEnumerable<(string Id, bool HasOwnDescription)> ForkEntityIds(List<string> failures)
    {
        var resources = Server.ResolveDependency<IResourceManager>();

        foreach (var root in ForkRoots)
        {
            foreach (var path in resources.ContentFindFiles(new ResPath(root)))
            {
                if (path.Extension != "yml")
                    continue;

                // Partial files modify upstream or other fork prototypes; those prototypes are not ours to describe.
                if (path.ToString().Contains("/Partials/", StringComparison.Ordinal))
                    continue;

                YamlStream stream;
                try
                {
                    stream = resources.ContentFileReadYaml(path);
                }
                catch (Exception exception)
                {
                    failures.Add($"could not parse {path}: {exception.Message}");
                    continue;
                }

                foreach (var document in stream.Documents)
                {
                    if (document.RootNode is not YamlSequenceNode sequence)
                    {
                        failures.Add($"{path} is not a prototype list");
                        continue;
                    }

                    foreach (var node in sequence.Children.OfType<YamlMappingNode>())
                    {
                        if (!node.Children.TryGetValue("type", out var type) || ((YamlScalarNode)type).Value != "entity")
                            continue;

                        if (node.Children.TryGetValue("abstract", out var isAbstract) &&
                            ((YamlScalarNode)isAbstract).Value == "true")
                            continue;

                        if (node.Children.TryGetValue("id", out var id))
                        {
                            var hasOwnDescription = node.Children.TryGetValue("description", out _);
                            if (id is YamlScalarNode { Value: { } value })
                            {
                                yield return (value, hasOwnDescription);
                            }
                            else if (id is YamlMappingNode idMapping
                                     && idMapping.Children.TryGetValue("values", out var valuesNode)
                                     && valuesNode is YamlSequenceNode values)
                            {
                                foreach (var variantId in values.Children.OfType<YamlScalarNode>())
                                {
                                    if (variantId.Value is { } variantValue)
                                        yield return (variantValue, hasOwnDescription);
                                }
                            }
                            else
                            {
                                failures.Add($"{path} has an entity with no id");
                            }
                        }
                    }
                }
            }
        }
    }

    private sealed class LocaleFiles
    {
        public readonly KsFluentMessageIndex Patterns = new();
        public readonly HashSet<string> Keys = new(StringComparer.Ordinal);
    }

    private static LocaleFiles BuildLocaleIndex(IResourceManager resources, string culture)
    {
        var files = new LocaleFiles();
        foreach (var path in resources.ContentFindFiles(new ResPath($"/Locale/{culture}")))
        {
            if (!path.Filename.EndsWith(".ftl", StringComparison.OrdinalIgnoreCase))
                continue;

            var text = resources.ContentFileReadAllText(path);
            files.Patterns.AddResource(text);
            foreach (var line in text.Split('\n'))
            {
                if (!line.StartsWith("ent-", StringComparison.Ordinal))
                    continue;
                var equals = line.IndexOf('=');
                if (equals > 4)
                    files.Keys.Add(line[..equals].TrimEnd());
            }
        }

        return files;
    }

    private static IEnumerable<string> LocaleEntryProblems(string key, bool hasEnglishName, bool hasRussianName,
        bool needsDescription, bool hasEnglishDescription, bool hasRussianDescription)
    {
        if (!hasEnglishName)
            yield return $"has no native en-US {key} entry";
        if (!hasRussianName)
            yield return $"has no native ru-RU {key} entry";
        if (!needsDescription)
            yield break;
        if (!hasEnglishDescription)
            yield return $"has no native en-US {key}.desc entry";
        if (!hasRussianDescription)
            yield return $"has no native ru-RU {key}.desc entry";
    }

    private static IEnumerable<string> SentenceProblems(string sentence, bool allowMechanicNumbers = false)
    {
        if (!sentence.Any(char.IsDigit) || allowMechanicNumbers)
            yield break;

        var rest = sentence;
        foreach (var allowed in AllowedNumber)
            rest = allowed.Replace(rest, " ");

        if (!rest.Any(char.IsDigit))
            yield break;

        if (KitSentence.IsMatch(sentence))
        {
            var isMeasurement = DigitRuns.Matches(rest).Cast<Match>().Any(match =>
                MeasurementAfterNumber.IsMatch(rest.Substring(match.Index + match.Length)));
            if (!isMeasurement)
                yield break;
        }

        yield return $"has a number: \"{sentence}\"";
    }

    private static IEnumerable<string> Problems(string description, string culture = "en-US",
        bool allowMechanicNumbers = false)
    {
        if (description.Length > MaxLength[culture])
            yield return $"is {description.Length} characters, over {MaxLength[culture]}";

        if (string.IsNullOrWhiteSpace(description))
            yield break;

        var trimmed = description.Trim();
        if (!TerminalPunctuation.IsMatch(trimmed))
            yield return $"does not end with a full stop: \"{trimmed}\"";

        var sentences = SentenceBreak.Split(trimmed);
        if (sentences.Length > 2)
            yield return $"has {sentences.Length} sentences: \"{trimmed}\"";

        var wordNumber = WordNumber.Match(trimmed);
        if (wordNumber.Success)
            yield return $"has a stated quantity: \"{wordNumber.Value}\"";

        foreach (var howTo in new[] { HowToEnglish, HowToRussian })
        {
            var match = howTo.Match(trimmed);
            if (match.Success)
                yield return $"has how-to text: \"{match.Value}\"";
        }

        foreach (var sentence in sentences)
        {
            foreach (var problem in SentenceProblems(sentence, allowMechanicNumbers))
                yield return problem;
        }
    }

    private static int SentenceCount(string description)
    {
        var trimmed = description.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? 0 : SentenceBreak.Split(trimmed).Length;
    }

    [Test]
    public async Task ForkDescriptionsHoldNoStatsAndStayShort()
    {
        await Server.WaitAssertion(() =>
        {
            var localization = Server.ResolveDependency<ContentLocalizationManager>();
            var resources = Server.ResolveDependency<IResourceManager>();
            var prototypes = Server.ProtoMan;
            var indexes = Cultures.ToDictionary(culture => culture, culture => BuildLocaleIndex(resources, culture));
            var failures = new List<string>();
            var parseFailures = new List<string>();
            var seenIds = new HashSet<string>();
            var modulePresent = resources.ContentFindFiles(new ResPath("/Prototypes/_KsModule")).Any();
            var checkedCount = 0;

            foreach (var (id, hasOwnDescription) in ForkEntityIds(parseFailures))
            {
                if (!seenIds.Add(id))
                    continue;

                if (!prototypes.TryIndex<EntityPrototype>(id, out var prototype))
                {
                    failures.Add($"{id}: not indexed as an entity prototype");
                    continue;
                }

                if (Allowlist.ContainsKey(id))
                    continue;

                var key = prototype.CustomLocalizationID ?? $"ent-{id}";
                var needsDescription = hasOwnDescription;
                failures.AddRange(LocaleEntryProblems(key,
                    indexes["en-US"].Keys.Contains(key),
                    indexes["ru-RU"].Keys.Contains(key),
                    needsDescription,
                    indexes["en-US"].Patterns.HasPattern(key + ".desc"),
                    indexes["ru-RU"].Patterns.HasPattern(key + ".desc"))
                    .Select(problem => $"{id} {problem}"));

                var allowMechanicNumbers = prototype.Components.Keys.Any(MechanicOnlyComponents.Contains);
                checkedCount++;

                var descriptions = new Dictionary<string, string>();
                foreach (var culture in Cultures)
                {
                    string description;
                    using (localization.BeginCultureScope(culture))
                        description = localization.GetLocalizedPrototypeDescription(prototype);
                    descriptions[culture] = description;

                    failures.AddRange(Problems(description, culture, allowMechanicNumbers)
                        .Select(problem => $"{id} ({culture}) {problem}"));
                }

                if (!string.IsNullOrWhiteSpace(descriptions["en-US"]) &&
                    !string.IsNullOrWhiteSpace(descriptions["ru-RU"]) &&
                    SentenceCount(descriptions["en-US"]) != SentenceCount(descriptions["ru-RU"]))
                {
                    failures.Add($"{id}: has {SentenceCount(descriptions["en-US"])} sentences in en-US " +
                        $"but {SentenceCount(descriptions["ru-RU"])} in ru-RU");
                }
            }

            failures.InsertRange(0, parseFailures);
            failures.AddRange(Allowlist.Keys.Except(seenIds)
                .Where(id => modulePresent || Allowlist[id] != ModulePending)
                .Select(id => $"{id} is in Allowlist but is not a fork entity prototype"));

            Assert.That(checkedCount, Is.GreaterThan(0), "No fork prototype was checked, so the walk is broken.");
            Assert.That(failures, Is.Empty,
                "These descriptions break the standard (skill localization, \"Descriptions and examine layers\"). " +
                "Rewrite the description, or add the id to the allowlist with a reason:\n" + string.Join('\n', failures));
        });
    }

    [TestCase("It reaches 50 tiles away.", true)]
    [TestCase("Takes 5 syringes at a time.", true)]
    [TestCase("It holds twice as much.", true)]
    [TestCase("Он вмещает вдвое больше.", true)]
    [TestCase("Must be linked to a controller.", true)]
    [TestCase("Do not mix with epinephrine.", true)]
    [TestCase("One sentence. Two sentences. Three sentences.", true)]
    [TestCase("A sentence without its full stop", true)]
    [TestCase("Contains a 5-second timer.", true)]
    [TestCase("Deals 1500 damage.", true)]
    [TestCase("Uses .50 AE ammo.", false)]
    [TestCase("Uses 12 gauge ammo.", false)]
    [TestCase("The Mike-458 is a rifle.", false)]
    [TestCase("Comes with 3 magazines.", false)]
    [TestCase("Draws about 8 joules of energy per second.", true)]
    public void DetectsStatsButNotCalibresKitsOrNames(string description, bool shouldFlag)
    {
        Assert.That(Problems(description).Any(), Is.EqualTo(shouldFlag), description);
    }

    [Test]
    public void RequiresNativeLocaleEntriesInBothCultures()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LocaleEntryProblems("ent-Test", hasEnglishName: false, hasRussianName: true,
                    needsDescription: false, hasEnglishDescription: false, hasRussianDescription: false).Any(),
                Is.True, "missing en-US entry must be caught");
            Assert.That(LocaleEntryProblems("ent-Test", hasEnglishName: true, hasRussianName: false,
                    needsDescription: false, hasEnglishDescription: false, hasRussianDescription: false).Any(),
                Is.True, "missing ru-RU entry must be caught");
            Assert.That(LocaleEntryProblems("ent-Test", true, true, needsDescription: true,
                    hasEnglishDescription: true, hasRussianDescription: false).Any(),
                Is.True, "missing ru-RU description must be caught");
            Assert.That(LocaleEntryProblems("ent-Test", true, true, needsDescription: true,
                    hasEnglishDescription: true, hasRussianDescription: true), Is.Empty);
        });
    }
}
