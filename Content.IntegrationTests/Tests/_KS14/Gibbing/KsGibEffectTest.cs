using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Gibbing;
using Content.Shared.Gibbing;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Gibbing;

[TestFixture]
public sealed class KsGibEffectTest : GameTest
{
    private readonly EntProtoId _withEffect = "KsTestGibWithEffect";
    private readonly EntProtoId _withoutEffect = "KsTestGibWithoutEffect";
    private readonly EntProtoId _effect = "KsTestGibEffect";

    // Counted too, so that an effect spawned regardless of the component is caught.
    private readonly EntProtoId _humanoidEffect = "EffectGib";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestGibEffect

- type: entity
  id: KsTestGibWithoutEffect

- type: entity
  id: KsTestGibWithEffect
  components:
  - type: KsGibEffect
    effect: KsTestGibEffect
";

    /// <summary>
    ///     Mechanism: gibbing spawns the effect the entity names, and nothing for an entity naming none.
    /// </summary>
    [Test]
    public async Task TestEffectOnlySpawnsWhenNamed()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var gibbingSystem = SEntMan.System<GibbingSystem>();

            gibbingSystem.Gib(SEntMan.SpawnEntity(_withoutEffect, map.GridCoords));
            Assert.That(CountEffects(), Is.Zero, "An entity naming no gib effect spawned one.");

            gibbingSystem.Gib(SEntMan.SpawnEntity(_withEffect, map.GridCoords));
            Assert.That(CountEffects(), Is.EqualTo(1), "The named gib effect did not spawn.");
        });
    }

    /// <summary>
    ///     Content: the humanoid gib effect is on every species, and on nothing that isn't humanoid.
    /// </summary>
    [Test]
    public async Task TestOnlyHumanoidsHaveGibEffect()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var species in SProtoMan.EnumeratePrototypes<SpeciesPrototype>())
                {
                    Assert.That(SProtoMan.Index(species.Prototype).TryComp<KsGibEffectComponent>(out _, SEntMan.ComponentFactory),
                        $"Species {species.ID} has no gib effect.");
                }

                foreach (var prototype in SProtoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (!prototype.TryComp<KsGibEffectComponent>(out _, SEntMan.ComponentFactory) || prototype.ID == _withEffect.Id)
                        continue;

                    Assert.That(prototype.TryComp<HumanoidProfileComponent>(out _, SEntMan.ComponentFactory),
                        $"{prototype.ID} has the humanoid gib effect without being humanoid.");
                }
            });
        });
    }

    private int CountEffects()
    {
        var count = 0;
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent>();
        while (query.MoveNext(out var metaDataComponent))
        {
            var id = metaDataComponent.EntityPrototype?.ID;
            if (id == _effect.Id || id == _humanoidEffect.Id)
                count++;
        }

        return count;
    }
}
