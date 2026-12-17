#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Themes;
using NUnit.Framework;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     The live module's exit mixes are set up right: every theme keeps a plain way out, draws only extraction points,
///         draws a kind that needs power only where the theme has a plant, and every crate pad it draws has cargo to lay.
///         Content test, on the module rule's own themes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidThemePrototype))]
public sealed class KsRaidModuleExitsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false };

    private readonly EntProtoId _moduleRule = "KsExtractionRule";

    [Test]
    public void EveryModuleMixKeepsAPlainExitAndDrawsWhatItCanServe()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var factory = SEntMan.ComponentFactory;
        var mixes = 0;
        foreach (var theme in KsRaidTestHelpers.GetRuleThemes(Pair, _moduleRule))
        {
            if (theme.Exits is not { } mix)
                continue;

            mixes++;
            Assert.Multiple(() =>
            {
                Assert.That(mix.MinUnconditional, Is.GreaterThanOrEqualTo(1), $"{theme.ID}: a raid must keep a plain way out");
                Assert.That(theme.ExtractionCount - mix.Conditional, Is.GreaterThanOrEqualTo(mix.MinUnconditional),
                    $"{theme.ID}: {mix.Conditional} conditional of {theme.ExtractionCount} leaves fewer than {mix.MinUnconditional} plain");
                Assert.That(mix.Kinds, Is.Not.Empty, $"{theme.ID}: a mix with conditional exits and no kinds");

                foreach (var kind in mix.Kinds)
                {
                    var label = $"{theme.ID}: {kind.Prototype}";
                    var prototype = SProtoMan.Index(kind.Prototype);
                    Assert.That(kind.Weight, Is.GreaterThan(0f), $"{label} can never be drawn");
                    Assert.That(prototype.HasComp<KsExtractionPointComponent>(factory), Is.True, $"{label} is no extraction point");

                    if (prototype.HasComp<ApcPowerReceiverComponent>(factory))
                        Assert.That(theme.Power, Is.Not.Null, $"{label} needs power and the theme has no plant");

                    if (prototype.TryGetComponent<KsExtractionCratePadComponent>(out var padComponent, factory))
                    {
                        Assert.That(padComponent.Cargo, Is.Not.Null, $"{label} is a crate pad with no cargo laid for it");
                        Assert.That(padComponent.CargoCount, Is.GreaterThanOrEqualTo(1), $"{label} lays no crate");
                    }
                }
            });
        }

        Assert.That(mixes, Is.GreaterThan(0), "no module theme mixes its exits");
    }
}
