#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Mechanism, on test data: a raid theme inherits what its abstract parent sets, a child that sets a field has its
///         own value (a list replaces the parent's, it is not merged), and the abstract parent is no theme of its own.
/// </summary>
[TestFixture]
public sealed class KsRaidThemeInheritanceTest : GameTest
{
    private readonly ProtoId<KsRaidThemePrototype> _parent = "KsTestRaidThemeInheritBase";
    private readonly ProtoId<KsRaidThemePrototype> _plainChild = "KsTestRaidThemeInheritPlain";
    private readonly ProtoId<KsRaidThemePrototype> _overridingChild = "KsTestRaidThemeInheritOverride";

    // No parent, nothing set: what a field neither sets is.
    private readonly ProtoId<KsRaidThemePrototype> _bare = "KsTestRaidThemeInheritBare";

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksRaidTheme
  abstract: true
  id: KsTestRaidThemeInheritBase
  maxNpcs: 7
  insertionCount: 3
  zones:
  - npcBudgetPerRoom: 1
  - npcBudgetPerRoom: 2

- type: ksRaidTheme
  id: KsTestRaidThemeInheritBare
  dungeon: KsTestRaidConfig
  zones:
  - npcBudgetPerRoom: 1

- type: ksRaidTheme
  parent: KsTestRaidThemeInheritBase
  id: KsTestRaidThemeInheritPlain
  dungeon: KsTestRaidConfig

- type: ksRaidTheme
  parent: KsTestRaidThemeInheritBase
  id: KsTestRaidThemeInheritOverride
  dungeon: KsTestRaidConfig
  maxNpcs: 9
  zones:
  - npcBudgetPerRoom: 5
";

    [Test]
    public async Task ChildInheritsAndOverrides()
    {
        await Server.WaitAssertion(() =>
        {
            var plain = SProtoMan.Index(_plainChild);
            Assert.That(plain.MaxNpcs, Is.EqualTo(7), "the child did not inherit maxNpcs");
            Assert.That(plain.InsertionCount, Is.EqualTo(3), "the child did not inherit insertionCount");
            Assert.That(plain.Zones.Select(zone => zone.NpcBudgetPerRoom), Is.EqualTo(new[] { 1f, 2f }),
                "the child did not inherit the parent's zones");
            Assert.That(plain.ExtractionCount, Is.EqualTo(SProtoMan.Index(_bare).ExtractionCount), "a field neither sets is not at its default");

            var overriding = SProtoMan.Index(_overridingChild);
            Assert.That(overriding.MaxNpcs, Is.EqualTo(9), "the child's own maxNpcs lost to the parent's");
            Assert.That(overriding.InsertionCount, Is.EqualTo(3), "the child lost an inherited field it did not set");
            Assert.That(overriding.Zones.Select(zone => zone.NpcBudgetPerRoom), Is.EqualTo(new[] { 5f }),
                "the child's zones were merged with the parent's, not replacing them");
        });
    }

    [Test]
    public async Task AbstractParentIsNoTheme()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(SProtoMan.EnumeratePrototypes<KsRaidThemePrototype>().Select(theme => theme.ID),
                Does.Not.Contain(_parent.Id), "the abstract parent is listed as a theme");
            Assert.That(SProtoMan.HasIndex(_parent), Is.False, "the abstract parent can be indexed");
        });
    }
}
