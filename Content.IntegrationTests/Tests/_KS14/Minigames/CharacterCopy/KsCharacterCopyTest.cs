#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Minigames.CharacterCopy;
using Content.Shared._KS14.Minigames.CharacterCopy;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Minigames.CharacterCopy;

/// <summary>Who a character copy is made from and what it wears, whatever the minigame asking.</summary>
[TestFixture]
[TestOf(typeof(KsCharacterCopySystem))]
public sealed class KsCharacterCopyTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsCharacterCopyTestItem
  components:
  - type: Item

- type: startingGear
  id: KsCharacterCopyTestGear
  equipment:
    pocket1: KsCharacterCopyTestItem
";

    private readonly ProtoId<StartingGearPrototype> _gear = "KsCharacterCopyTestGear";
    private readonly ProtoId<SpeciesPrototype> _replaced = "Vox";
    private readonly ProtoId<SpeciesPrototype> _fallback = "Human";

    private KsCharacterCopyRules ReplaceVoxWithHuman() => new()
    {
        ReplacedSpecies = new() { _replaced },
        FallbackSpecies = _fallback,
    };

    [Test]
    public async Task AReplacedSpeciesBecomesTheFallbackWithItsNameAndOthersAreKept()
    {
        var copies = Server.EntMan.System<KsCharacterCopySystem>();

        await Server.WaitAssertion(() =>
        {
            var rules = ReplaceVoxWithHuman();
            var replaced = HumanoidCharacterProfile.RandomWithSpecies(_replaced).WithName("Skree Skree");
            var result = copies.ApplySpeciesFallback(replaced, rules);
            Assert.That(result.Species, Is.EqualTo(_fallback.Id));
            Assert.That(result.Name, Is.EqualTo("Skree Skree"));

            var kept = HumanoidCharacterProfile.RandomWithSpecies(_fallback);
            Assert.That(copies.ApplySpeciesFallback(kept, rules), Is.SameAs(kept), "other species are kept");

            var noFallback = new KsCharacterCopyRules { ReplacedSpecies = new() { _replaced } };
            Assert.That(copies.ApplySpeciesFallback(replaced, noFallback), Is.SameAs(replaced), "no fallback replaces nothing");
        });
    }

    [Test]
    public async Task ASpawnedCopyHasTheSessionsNameTheFallbackSpeciesAndTheGear()
    {
        var map = await Pair.CreateTestMap();
        var copies = Server.EntMan.System<KsCharacterCopySystem>();

        await Server.WaitAssertion(() =>
        {
            // Every species is replaced, so whatever the session's character is, it must come out as the fallback.
            var rules = new KsCharacterCopyRules
            {
                ReplacedSpecies = Server.ProtoMan.EnumeratePrototypes<SpeciesPrototype>()
                    .Where(species => species.ID != _fallback.Id)
                    .Select(species => new ProtoId<SpeciesPrototype>(species.ID))
                    .ToList(),
                FallbackSpecies = _fallback,
            };
            var session = Pair.Player!;
            var copy = copies.Spawn(session, map.GridCoords, rules, _gear);

            Assert.That(Server.EntMan.GetComponent<HumanoidProfileComponent>(copy).Species, Is.EqualTo(_fallback.Id));
            Assert.That(Server.EntMan.GetComponent<MetaDataComponent>(copy).EntityName, Is.Not.Empty);

            var inventory = Server.EntMan.System<InventorySystem>();
            Assert.That(inventory.TryGetSlotEntity(copy, "pocket1", out var pocket), Is.True, "the gear is worn");
            Assert.That(Server.EntMan.GetComponent<MetaDataComponent>(pocket!.Value).EntityPrototype!.ID, Is.EqualTo("KsCharacterCopyTestItem"));

            var bare = copies.Spawn(session, map.GridCoords, rules);
            Assert.That(inventory.TryGetSlotEntity(bare, "pocket1", out _), Is.False, "no gear given, none worn");
        });
    }
}
