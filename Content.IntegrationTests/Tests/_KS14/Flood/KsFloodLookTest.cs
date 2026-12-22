#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client.DamageState;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Infection;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// A combat form looks like the species it was made from, and still does after it is revived.
/// </summary>
[TestOf(typeof(KsFloodLookComponent))]
public sealed class KsFloodLookTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Infector = "KsFloodInfector";
    private static readonly EntProtoId Monkey = "MobMonkey";

    [Test]
    public async Task FormsKeepTheLookOfTheirSpecies()
    {
        var map = await Pair.CreateTestMap();
        var hosts = new List<(EntProtoId Host, KsFloodLook Look)>();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SProtoMan.Index(Infector).TryComp<KsFloodInfectorComponent>(out var infectorComponent, SEntMan.ComponentFactory));
            Assert.That(SProtoMan.Index(Monkey).TryComp<KsFloodHostFormComponent>(out var monkeyComponent, SEntMan.ComponentFactory));
            Assert.That(monkeyComponent!.Look, Is.Not.Null);
            Assert.That(infectorComponent!.SpeciesLooks, Is.Not.Empty);

            hosts.AddRange(infectorComponent.SpeciesLooks
                .Select(pair => (SProtoMan.Index<SpeciesPrototype>(pair.Key).Prototype, pair.Value)));
            hosts.Add((Monkey, monkeyComponent.Look!));
        });

        foreach (var (host, look) in hosts)
        {
            var formUid = EntityUid.Invalid;
            await Server.WaitAssertion(() =>
            {
                var infectorUid = SSpawnAtPosition(Infector, map.GridCoords);
                SEntMan.System<KsFloodConversionSystem>().Convert(
                    (infectorUid, SComp<KsFloodInfectorComponent>(infectorUid)), SSpawnAtPosition(host, map.GridCoords));
                formUid = FindForm();
            });
            await Pair.RunTicksSync(5);
            await AssertLook(formUid, look, $"{host}, converted");

            await Server.WaitAssertion(() =>
            {
                SEntMan.System<MobStateSystem>().ChangeMobState(formUid, MobState.Dead);
                var infectorUid = SSpawnAtPosition(Infector, map.GridCoords);
                Assert.That(SEntMan.System<KsFloodConversionSystem>().TryReanimate(
                    (infectorUid, SComp<KsFloodInfectorComponent>(infectorUid))), Is.True, $"{host} was not revived.");
                formUid = FindForm();
            });
            await Pair.RunTicksSync(5);
            await AssertLook(formUid, look, $"{host}, revived");
            await Server.WaitPost(() => SEntMan.DeleteEntity(formUid));
        }
    }

    private EntityUid FindForm()
    {
        var query = SEntMan.EntityQueryEnumerator<KsFloodLookComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!SEntMan.IsQueuedForDeletion(uid))
                return uid;
        }

        Assert.Fail("No combat form was made.");
        return default;
    }

    private async Task AssertLook(EntityUid serverUid, KsFloodLook look, string message)
    {
        await Client.WaitAssertion(() =>
        {
            var clientUid = CEntMan.GetEntity(SEntMan.GetNetEntity(serverUid));
            var spriteComponent = CEntMan.GetComponent<SpriteComponent>(clientUid);
            var spriteSystem = CEntMan.System<SpriteSystem>();
            Assert.That(spriteSystem.TryGetLayer((clientUid, spriteComponent), DamageStateVisualLayers.Base, out var layer, logMissing: false));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(spriteComponent.Scale, Is.EqualTo(look.Scale), $"{message}: wrong scale.");
                Assert.That(layer!.Color, Is.EqualTo(look.Color), $"{message}: wrong colour.");
            }
        });
    }
}
