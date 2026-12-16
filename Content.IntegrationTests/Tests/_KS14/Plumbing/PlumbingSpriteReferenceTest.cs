#nullable enable
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     Plumbing variants point at existing RSI states: the ported art lives under _KS14 and no prototype still
///     references the removed Starlight plumbing RSIs.
/// </summary>
[TestFixture]
public sealed class PlumbingSpriteReferenceTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, PreloadClientResources = true };

    [Test]
    public async Task EveryPlumbingVariantSpriteResolvesItsStates()
    {
        var client = Pair.Client;
        var protoMan = client.ResolveDependency<IPrototypeManager>();
        var factory = client.ResolveDependency<IComponentFactory>();

        await client.WaitAssertion(() =>
        {
            var checkedPrototypes = 0;

            using (Assert.EnterMultipleScope())
            {
                foreach (var prototype in protoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (prototype.Abstract)
                        continue;

                    var isPlumbing = prototype.ID.StartsWith("Plumbing") || prototype.ID.StartsWith("KsPlumbing");
                    if (!isPlumbing || !prototype.TryComp<SpriteComponent>(out var sprite, factory))
                        continue;

                    checkedPrototypes++;
                    Assert.That(sprite.BaseRSI, Is.Not.Null, $"{prototype.ID}: has no base RSI.");
                    var basePath = sprite.BaseRSI?.Path.ToString() ?? string.Empty;
                    Assert.That(basePath, Does.Not.Contain("_Starlight/Structures/Piping/Plumbing"),
                        $"{prototype.ID}: still uses the removed Starlight plumbing art.");
                    if (basePath.Contains("/Structures/Piping/Plumbing/"))
                    {
                        Assert.That(basePath, Does.StartWith("/Textures/_KS14/Structures/Piping/Plumbing/"),
                            $"{prototype.ID}: plumbing art is not under _KS14: {basePath}");
                    }

                    foreach (var layer in sprite.AllLayers)
                    {
                        var state = layer.RsiState;
                        if (!state.IsValid)
                            continue;

                        var rsi = layer.ActualRsi;
                        Assert.That(rsi, Is.Not.Null, $"{prototype.ID}: layer state '{state.Name}' has no RSI.");
                        if (rsi == null)
                            continue;

                        Assert.That(rsi.Path.ToString(), Does.Not.Contain("_Starlight/Structures/Piping/Plumbing"),
                            $"{prototype.ID}: layer uses removed Starlight plumbing art.");
                        Assert.That(rsi.TryGetState(state, out _), Is.True,
                            $"{prototype.ID}: {rsi.Path} has no state '{state.Name}'.");
                    }
                }

                foreach (var prototype in protoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (prototype.Abstract || !prototype.TryComp<SpriteComponent>(out var sprite, factory))
                        continue;

                    Assert.That(sprite.BaseRSI?.Path.ToString() ?? string.Empty,
                        Does.Not.Contain("_Starlight/Structures/Piping/Plumbing"),
                        $"{prototype.ID}: references removed Starlight plumbing art.");
                }
            }

            Assert.That(checkedPrototypes, Is.GreaterThan(0), "No plumbing prototypes were checked.");
        });
    }
}
