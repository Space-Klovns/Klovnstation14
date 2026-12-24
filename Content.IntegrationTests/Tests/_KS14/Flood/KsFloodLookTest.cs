#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.DamageState;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Infection;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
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

    [TestCase("KsFloodStalker")]
    [TestCase("KsFloodVanguard")]
    public async Task FormsWithTheirOwnLookKeepItThroughAFullState(string formId)
    {
        var map = await Pair.CreateTestMap();
        var formUid = EntityUid.Invalid;
        await Server.WaitPost(() => formUid = SSpawnAtPosition(formId, map.GridCoords));
        await Pair.RunTicksSync(5);

        var look = new KsFloodLook();
        await Client.WaitAssertion(() =>
        {
            var (spriteComponent, color) = GetSprite(formUid);
            look = new KsFloodLook { Color = color, Scale = spriteComponent.Scale };
            using (Assert.EnterMultipleScope())
            {
                Assert.That(look.Color, Is.Not.EqualTo(Color.White), $"{formId} has no tint to lose.");
                Assert.That(look.Scale, Is.Not.EqualTo(Vector2.One), $"{formId} has no size to lose.");
            }
        });

        // A full state sends every component, unchanged ones included.
        await Client.ExecuteCommand("fullstatereset");
        await Pair.RunTicksSync(10);
        await AssertLook(formUid, look, $"{formId}, after a full state");
        await Server.WaitPost(() => SEntMan.DeleteEntity(formUid));
    }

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
            foreach (var (host, look) in hosts)
                Assert.That((look.Color, look.Scale), Is.Not.EqualTo((Color.White, Vector2.One)), $"{host} has no look to keep.");

            // Room for one form at a time, whatever the hive's cap is tuned to.
#pragma warning disable RA0002 // No setter.
            SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.PopulationCap = 10;
#pragma warning restore RA0002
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

    private (SpriteComponent Sprite, Color BaseColor) GetSprite(EntityUid serverUid)
    {
        var clientUid = CEntMan.GetEntity(SEntMan.GetNetEntity(serverUid));
        var spriteComponent = CEntMan.GetComponent<SpriteComponent>(clientUid);
        var spriteSystem = CEntMan.System<SpriteSystem>();
        Assert.That(spriteSystem.TryGetLayer((clientUid, spriteComponent), DamageStateVisualLayers.Base, out var layer, logMissing: false));
        return (spriteComponent, layer!.Color);
    }

    private async Task AssertLook(EntityUid serverUid, KsFloodLook look, string message)
    {
        await Client.WaitAssertion(() =>
        {
            var (spriteComponent, color) = GetSprite(serverUid);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(spriteComponent.Scale, Is.EqualTo(look.Scale), $"{message}: wrong scale.");
                Assert.That(color, Is.EqualTo(look.Color), $"{message}: wrong colour.");
            }
        });
    }
}
