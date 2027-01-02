#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Hallucinations;
using Content.Shared._KS14.Hallucinations.Kinds;
using Content.Shared.Dataset;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Hallucinations;

/// <summary>
///     Every hallucination there is, a private module's included when it is checked out.
/// </summary>
[TestFixture]
public sealed class KsHallucinationContentTest : GameTest
{
    private static readonly string[] Cultures = ["en-US", "ru-RU"];

    public override PoolSettings PoolSettings => new() { Connected = true };

    [Test]
    public async Task FiguresCanBeClickedAndNotCollidedWith()
    {
        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var (hallucination, figure) in Hallucinations().SelectMany(FiguresOf))
                {
                    var components = CProtoMan.Index(figure).Components;
                    Assert.That(components.ContainsKey("Clickable"), Is.True, $"{hallucination}: {figure} has no Clickable");
                    Assert.That(components.ContainsKey("Fixtures"), Is.False, $"{hallucination}: {figure} has Fixtures");
                }
            });
        });
    }

    [Test]
    public async Task LinesAreWrittenInEveryLanguage()
    {
        await Server.WaitAssertion(() =>
        {
            var resources = Server.ResolveDependency<IResourceManager>();
            var datasets = Hallucinations()
                .Select(hallucination => hallucination.Kind)
                .OfType<KsSpeechHallucination>()
                .Select(speech => speech.Lines)
                .Distinct()
                .ToList();

            Assert.Multiple(() =>
            {
                foreach (var culture in Cultures)
                {
                    // The files themselves: asking the localisation manager would fall back to English.
                    var keys = MessageKeys(resources, culture);
                    foreach (var dataset in datasets)
                    {
                        foreach (string line in SProtoMan.Index(dataset).Values)
                        {
                            Assert.That(keys.Contains(line), Is.True, $"{dataset}: no {culture} entry for {line}");
                        }
                    }
                }
            });
        });
    }

    [Test]
    public async Task ProfileStagesAreInOrderAndTheirIntervalsAreRanges()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var profile in SProtoMan.EnumeratePrototypes<KsHallucinationProfilePrototype>())
                {
                    if (Pair.IsTestPrototype(profile))
                        continue;

                    for (var i = 0; i < profile.Stages.Count; i++)
                    {
                        var stage = profile.Stages[i];
                        Assert.That(stage.MinInterval, Is.LessThanOrEqualTo(stage.MaxInterval),
                            $"{profile.ID}: stage {i} has minInterval above maxInterval");

                        if (i > 0)
                        {
                            Assert.That(stage.After, Is.GreaterThan(profile.Stages[i - 1].After),
                                $"{profile.ID}: stage {i} doesn't begin after the one before it");
                        }
                    }
                }
            });
        });
    }

    private IEnumerable<KsHallucinationPrototype> Hallucinations()
        => SProtoMan.EnumeratePrototypes<KsHallucinationPrototype>().Where(prototype => !Pair.IsTestPrototype(prototype));

    private static IEnumerable<(string Hallucination, EntProtoId Figure)> FiguresOf(KsHallucinationPrototype prototype)
    {
        var figure = prototype.Kind switch
        {
            KsFigureHallucination shown => shown,
            KsSpeechHallucination speech => speech.Figure,
            _ => null,
        };

        if (figure != null)
            yield return (prototype.ID, figure.Figure);
    }

    private static HashSet<string> MessageKeys(IResourceManager resources, string culture)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in resources.ContentFindFiles(new ResPath($"/Locale/{culture}")))
        {
            if (path.Extension != "ftl")
                continue;

            foreach (var line in resources.ContentFileReadAllText(path).Split('\n'))
            {
                var equals = line.IndexOf('=');
                if (equals > 0 && char.IsAsciiLetter(line[0]))
                    keys.Add(line[..equals].TrimEnd());
            }
        }

        return keys;
    }
}
