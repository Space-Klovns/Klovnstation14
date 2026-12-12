#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Generation.Exits;
using Content.Shared._KS14.Extraction.Themes.Exits;
using NUnit.Framework;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     The exit mix as a pure function: one seed gives one assignment, a raid always keeps its plain way out whatever the
///         numbers ask, and a mix with nothing to draw is all plain. Ids here are never spawned.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidExitMixer))]
public sealed class KsRaidExitMixerTest
{
    private readonly EntProtoId _plain = "KsTestExitMixPlain";
    private readonly EntProtoId _kindA = "KsTestExitMixA";
    private readonly EntProtoId _kindB = "KsTestExitMixB";

    private const int Seeds = 200;

    private KsRaidExitMix Mix(int conditional, int minUnconditional = 1)
    {
        return new KsRaidExitMix
        {
            Conditional = conditional,
            MinUnconditional = minUnconditional,
            Kinds =
            {
                new KsRaidExitKind { Prototype = _kindA, Weight = 2f },
                new KsRaidExitKind { Prototype = _kindB, Weight = 1f },
            },
        };
    }

    [Test]
    public void TheSameSeedGivesTheSameAssignment()
    {
        var mix = Mix(conditional: 2);
        for (var seed = 0; seed < Seeds; seed++)
        {
            var first = KsRaidExitMixer.Assign(mix, 3, _plain, new System.Random(seed));
            var second = KsRaidExitMixer.Assign(mix, 3, _plain, new System.Random(seed));
            Assert.That(second, Is.EqualTo(first), $"seed {seed}");
        }
    }

    [Test]
    public void DrawsTheConditionalKindsAndKeepsThePlainOnes()
    {
        var mix = Mix(conditional: 2);
        var seen = new HashSet<EntProtoId>();
        var plainSlots = new HashSet<int>();
        for (var seed = 0; seed < Seeds; seed++)
        {
            var assigned = KsRaidExitMixer.Assign(mix, 3, _plain, new System.Random(seed));
            Assert.That(assigned, Has.Count.EqualTo(3), "one prototype per tile");
            Assert.That(assigned.Count(prototype => prototype == _plain), Is.EqualTo(1), $"seed {seed}: two drawn, one plain");
            seen.UnionWith(assigned);
            plainSlots.Add(assigned.IndexOf(_plain));
        }

        Assert.That(seen, Is.EquivalentTo(new[] { _plain, _kindA, _kindB }), "every weighted kind should come up");
        Assert.That(plainSlots, Has.Count.EqualTo(3), "the plain point should land on any tile, not always the same one");
    }

    [TestCase(5, 1, 3)]
    [TestCase(5, 0, 3)]
    [TestCase(1, 0, 1)]
    [TestCase(2, 2, 3)]
    public void AlwaysKeepsAPlainWayOut(int conditional, int minUnconditional, int tileCount)
    {
        var mix = Mix(conditional, minUnconditional);
        var keptPlain = Math.Max(minUnconditional, 1);
        for (var seed = 0; seed < Seeds; seed++)
        {
            var assigned = KsRaidExitMixer.Assign(mix, tileCount, _plain, new System.Random(seed));
            Assert.That(assigned.Count(prototype => prototype == _plain), Is.GreaterThanOrEqualTo(Math.Min(keptPlain, tileCount)),
                $"seed {seed}: conditional {conditional}, minUnconditional {minUnconditional}, {tileCount} tiles");
        }
    }

    [Test]
    public void NothingToDrawIsAllPlain()
    {
        var noKinds = new KsRaidExitMix { Conditional = 2 };
        var noWeight = new KsRaidExitMix { Conditional = 2, Kinds = { new KsRaidExitKind { Prototype = _kindA, Weight = 0f } } };
        foreach (var mix in new[] { null, noKinds, noWeight })
        {
            var assigned = KsRaidExitMixer.Assign(mix, 3, _plain, new System.Random(1));
            Assert.That(assigned, Is.EqualTo(new List<EntProtoId> { _plain, _plain, _plain }));
        }
    }
}
