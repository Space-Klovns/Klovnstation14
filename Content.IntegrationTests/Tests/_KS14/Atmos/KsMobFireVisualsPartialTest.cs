#nullable enable
using Content.Client.Atmos.Components;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;
using Robust.Client.ResourceManagement;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     Burning mobs wear tgstation's fire through the partials in <c>_KS14/Entities/Mobs/Partials/fire_visuals.yml</c>,
///         in states its RSI has. FireVisuals is client-only, so the client's prototypes are the ones checked.
/// </summary>
[TestFixture]
public sealed class KsMobFireVisualsPartialTest : GameTest
{
    private const string KsFireRsi = "_KS14/Mobs/Effects/onfire.rsi";

    // Burns with the one generic fire every other mob has.
    private static readonly EntProtoId GenericFireMob = "MobSnail";

    // One concrete mob under each prototype the partials change.
    private static readonly EntProtoId[] PartialMobs =
    [
        "MobHuman",
        "MobSkeletonPerson",
        "MobMonkey",
        "MobMothroach",
        "MobMouse",
        "MobHamster",
        "MobArgocyteSlurva",
        "MobRatServant",
        "MobSnail",
    ];

    [Test]
    public async Task MobsBurnWithTgFireInStatesItHas()
    {
        var client = Pair.Client;
        var componentFactory = client.ResolveDependency<IComponentFactory>();
        var resourceCache = client.ResolveDependency<IResourceCache>();

        await client.WaitAssertion(() =>
        {
            var rsiPath = SpriteSpecifierSerializer.TextureRoot / KsFireRsi;
            Assert.That(resourceCache.TryGetResource<RSIResource>(rsiPath, out var rsiResource), $"no RSI at {rsiPath}");

            using (Assert.EnterMultipleScope())
            {
                // The partials applied, and merged into upstream's prototypes rather than replacing them.
                foreach (var id in PartialMobs)
                {
                    var prototype = CProtoMan.Index(id);
                    Assert.That(prototype.TryGetComponent(out FireVisualsComponent? fireVisuals, componentFactory), $"{id} has no FireVisuals");
                    Assert.That(fireVisuals?.Sprite, Is.EqualTo(KsFireRsi), $"{id} does not burn with tgstation's fire");
                    Assert.That(prototype.TryGetComponent(out SpriteComponent? _, componentFactory), $"{id} lost upstream's sprite");
                }

                // Every state a mob asks of the RSI is there: a state left over from upstream's RSI would draw nothing.
                var checkedPrototypes = 0;
                CProtoMan.Index(GenericFireMob).TryGetComponent(out FireVisualsComponent? genericFireVisuals, componentFactory);
                var genericState = genericFireVisuals?.NormalState;
                foreach (var prototype in CProtoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (prototype.Abstract ||
                        !prototype.TryGetComponent(out FireVisualsComponent? fireVisuals, componentFactory) ||
                        fireVisuals.Sprite != KsFireRsi)
                        continue;

                    checkedPrototypes++;

                    // Only humanoids and monkeys grow into a big fire, and theirs starts as their own small one.
                    if (fireVisuals.AlternateState != null)
                        Assert.That(fireVisuals.NormalState, Is.Not.EqualTo(genericState), $"{prototype.ID} starts out in the generic fire");

                    foreach (var state in new[] { fireVisuals.NormalState, fireVisuals.AlternateState })
                    {
                        if (state != null)
                            Assert.That(rsiResource!.RSI.TryGetState(state, out _), $"{prototype.ID}: {rsiPath} has no state '{state}'");
                    }
                }

                Assert.That(checkedPrototypes, Is.GreaterThan(0), "no prototype burns with tgstation's fire");
            }
        });
    }
}
