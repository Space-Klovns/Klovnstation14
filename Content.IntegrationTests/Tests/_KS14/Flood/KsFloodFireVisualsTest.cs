#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client.Atmos.Components;
using Content.Client.Atmos.EntitySystems;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Flood.Carrier;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Atmos;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// Every form burns with its own flames, and a burning corpse with the flames of a lying body.
/// </summary>
[TestOf(typeof(FireVisualizerSystem))]
public sealed class KsFloodFireVisualsTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task FormsBurnWithTheirOwnStates()
    {
        var map = await Pair.CreateTestMap();
        var mobs = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            var forms = SProtoMan.EnumeratePrototypes<Robust.Shared.Prototypes.EntityPrototype>()
                .Where(prototype => !prototype.Abstract
                    && !Pair.IsTestPrototype(prototype)
                    && prototype.Components.ContainsKey(SEntMan.ComponentFactory.GetComponentName<KsFloodFormComponent>()));
            foreach (var prototype in forms)
            {
                mobs.Add(SSpawnAtPosition(prototype.ID, map.GridCoords));
            }
        });
        Assert.That(mobs, Is.Not.Empty);
        await Pair.RunTicksSync(5);

        // Between the two numbers of stacks used here, wherever a form's big flames are tuned to start.
        await Client.WaitPost(() =>
        {
            foreach (var serverUid in mobs)
                CEntMan.GetComponent<FireVisualsComponent>(CEntMan.GetEntity(SEntMan.GetNetEntity(serverUid))).FireStackAlternateState = 3;
        });
        await Server.WaitPost(() =>
        {
            var appearanceSystem = SEntMan.System<SharedAppearanceSystem>();
            foreach (var uid in mobs)
            {
                appearanceSystem.SetData(uid, FireVisuals.OnFire, true);
                appearanceSystem.SetData(uid, FireVisuals.FireStacks, 1f);
            }
        });
        await Pair.RunTicksSync(5);
        await AssertFireStates(mobs, component => component.NormalState);

        await Server.WaitPost(() =>
        {
            foreach (var uid in mobs)
                SEntMan.System<SharedAppearanceSystem>().SetData(uid, FireVisuals.FireStacks, 100f);
        });
        await Pair.RunTicksSync(5);
        await AssertFireStates(mobs, component => component.AlternateState);

        await Server.WaitPost(() =>
        {
            // A carrier leaves no corpse, and the infectors it bursts into would take the others.
            foreach (var uid in mobs.Where(uid => SEntMan.HasComponent<KsFloodCarrierComponent>(uid)).ToList())
            {
                SEntMan.DeleteEntity(uid);
                mobs.Remove(uid);
            }

            foreach (var uid in mobs)
                SEntMan.System<MobStateSystem>().ChangeMobState(uid, MobState.Dead);
        });
        await Pair.RunTicksSync(5);
        // An infector is deleted as it dies.
        await Server.WaitPost(() => mobs.RemoveAll(uid => SEntMan.Deleted(uid)));
        Assert.That(mobs, Is.Not.Empty);
        await AssertFireStates(mobs, component => component.KsDeadAlternateState ?? component.AlternateState);

        await Server.WaitPost(() =>
        {
            foreach (var uid in mobs)
                SEntMan.System<SharedAppearanceSystem>().SetData(uid, FireVisuals.FireStacks, 1f);
        });
        await Pair.RunTicksSync(5);
        await AssertFireStates(mobs, component => component.KsDeadState ?? component.NormalState);
    }

    private async Task AssertFireStates(List<EntityUid> mobs, Func<FireVisualsComponent, string?> expected)
    {
        await Client.WaitAssertion(() =>
        {
            var spriteSystem = CEntMan.System<SpriteSystem>();
            foreach (var serverUid in mobs)
            {
                var uid = CEntMan.GetEntity(SEntMan.GetNetEntity(serverUid));
                var name = CEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID;
                var component = CEntMan.GetComponent<FireVisualsComponent>(uid);
                var sprite = CEntMan.GetComponent<SpriteComponent>(uid);
                Assert.That(spriteSystem.LayerMapTryGet((uid, sprite), FireVisualLayers.Fire, out var index, logMissing: false), name);
                var layer = (SpriteComponent.Layer)sprite[index];
                var rsi = layer.ActualRsi!;

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(rsi.Path.ToString(), Does.Contain("_KS14/Flood/onfire"), name);
                    foreach (var state in new[] { component.NormalState, component.AlternateState, component.KsDeadState, component.KsDeadAlternateState })
                    {
                        if (state != null)
                            Assert.That(rsi.TryGetState(state, out _), $"{name}: no state {state}");
                    }

                    var lyingSprite = CEntMan.GetComponent<Content.Client.DamageState.DamageStateVisualsComponent>(uid).States;
                    var hasLyingSprite = !lyingSprite[MobState.Alive].Values.SequenceEqual(lyingSprite[MobState.Dead].Values);
                    // An infector is deleted as it dies, so it never burns lying down.
                    var burnsLying = hasLyingSprite && !CEntMan.HasComponent<KsFloodInfectorComponent>(uid);
                    Assert.That(component.KsDeadState != null, Is.EqualTo(burnsLying), $"{name}: dead flames");
                    Assert.That(component.KsDeadAlternateState != null, Is.EqualTo(burnsLying), $"{name}: big dead flames");
                    Assert.That(layer.Visible, name);
                    Assert.That(layer.State.Name, Is.EqualTo(expected(component)), name);
                    // A tint on the whole sprite would colour the flames too.
                    Assert.That(sprite.Color, Is.EqualTo(Robust.Shared.Maths.Color.White), name);
                }
            }
        });
    }
}
