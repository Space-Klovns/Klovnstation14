#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.CrewVehicle.Interior;
using Content.IntegrationTests.Fixtures;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     Which sprites outside a crew vehicle its occupants' client draws again over the cabin: those that overlap the
///         hull's sprite and sort after it as the engine sorts sprites, in the engine's order, without allocating.
/// </summary>
[TestOf(typeof(KsCrewVehicleAboveHullSystem))]
public sealed class KsCrewVehicleAboveHullTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _hull = "KsCrewVehicleAboveHullTestHull";
    private readonly EntProtoId _rider = "KsCrewVehicleAboveHullTestRider";
    private readonly EntProtoId _floor = "KsCrewVehicleAboveHullTestFloor";
    private readonly EntProtoId _level = "KsCrewVehicleAboveHullTestLevel";
    private readonly EntProtoId _armedHull = "KsCrewVehicleAboveHullTestArmedHull";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsCrewVehicleAboveHullTestHull
  components:
  - type: Sprite
    sprite: _KS14/CrewVehicle/Humvee/hull.rsi
    state: humvee_base
    drawdepth: Mobs

- type: entity
  id: KsCrewVehicleAboveHullTestRider
  components:
  - type: Sprite
    sprite: Structures/Furniture/chairs.rsi
    state: chair
    drawdepth: OverMobs

- type: entity
  id: KsCrewVehicleAboveHullTestFloor
  components:
  - type: Sprite
    sprite: Structures/Furniture/chairs.rsi
    state: chair
    drawdepth: FloorObjects

# Two guns on its roof: one left under the cabin, as every vehicle weapon is unless it asks, one asking to be drawn over it.
- type: entity
  parent: KsCrewVehicleAboveHullTestHull
  id: KsCrewVehicleAboveHullTestArmedHull
  components:
  - type: KsCrewVehicleMounts
    mounts:
      hidden:
        prototype: KsCrewVehicleAboveHullTestGun
        offset: 0,0.2
      shown:
        prototype: KsCrewVehicleAboveHullTestShownGun
        offset: 0,-0.2

- type: entity
  id: KsCrewVehicleAboveHullTestGun
  components:
  - type: Sprite
    sprite: Structures/Furniture/chairs.rsi
    state: chair
    drawdepth: OverMobs
  - type: KsCrewVehicleWeapon

- type: entity
  parent: KsCrewVehicleAboveHullTestGun
  id: KsCrewVehicleAboveHullTestShownGun
  components:
  - type: KsCrewVehicleWeapon
    drawnOverCabin: true

# The hull's own depth: above it only where it sorts after it, lower on screen.
- type: entity
  id: KsCrewVehicleAboveHullTestLevel
  components:
  - type: Sprite
    sprite: Structures/Furniture/chairs.rsi
    state: chair
    drawdepth: Mobs
";

    [Test]
    public async Task OnlyWhatDrawsOverTheHullQualifies()
    {
        var testMap = await Pair.CreateTestMap();
        var origin = testMap.MapCoords.Position + new Vector2(20f, 20f);

        var serverUids = new Dictionary<string, EntityUid>();
        await Server.WaitPost(() =>
        {
            void Spawn(string name, EntProtoId prototype, Vector2 offset)
            {
                serverUids[name] = Server.EntMan.SpawnEntity(prototype, new MapCoordinates(origin + offset, testMap.MapId));
            }

            Spawn("hull", _hull, Vector2.Zero);
            Spawn("rider", _rider, new Vector2(0.2f, 0.3f));
            Spawn("second rider", _rider, new Vector2(-0.3f, 0.2f));
            Spawn("rider far off", _rider, new Vector2(12f, 0f));
            Spawn("floor", _floor, Vector2.Zero);
            Spawn("level in front", _level, new Vector2(0f, -1.3f));
            Spawn("level behind", _level, new Vector2(0f, 1.2f));
        });
        await Pair.RunTicksSync(10);

        var system = Client.System<KsCrewVehicleAboveHullSystem>();
        EntityUid ClientUid(string name) => Client.EntMan.GetEntity(Server.EntMan.GetNetEntity(serverUids[name]));

        List<string> Collect(Angle eyeRotation)
        {
            var hull = ClientUid("hull");
            var results = new List<KsCrewVehicleAboveHullSprite>();
            system.CollectAboveHull(hull, Client.EntMan.GetComponent<TransformComponent>(hull).MapID, eyeRotation, results);
            return results.Select(sprite => serverUids.First(pair => ClientUid(pair.Key) == sprite.Sprite.Owner).Key).ToList();
        }

        await Client.WaitAssertion(() =>
        {
            var upright = Collect(Angle.Zero);
            Assert.That(upright, Is.EquivalentTo(new[] { "rider", "second rider", "level in front" }),
                "over the hull: what is deeper than it, and what at its depth is lower on screen; not the floor, not " +
                "what is behind it, not what is far off");
            Assert.That(upright.IndexOf("level in front"), Is.LessThan(upright.IndexOf("rider")),
                "drawn in the engine's order: by depth first");

            // Turned half round, behind is in front.
            Assert.That(Collect(new Angle(Math.PI)), Is.EquivalentTo(new[] { "rider", "second rider", "level behind" }),
                "with the eye turned half round, what was behind the hull is in front of it");
        });

        // Over and over through one list, as each frame does: nothing allocated.
        await Client.WaitAssertion(() =>
        {
            var hull = ClientUid("hull");
            var mapId = Client.EntMan.GetComponent<TransformComponent>(hull).MapID;
            var results = new List<KsCrewVehicleAboveHullSprite>();
            for (var i = 0; i < 10; i++)
                system.CollectAboveHull(hull, mapId, Angle.Zero, results);

            // A selection that allocates does so in every round. The runtime allocates once in a while of its own accord, so
            //      the quietest round counts.
            const int rounds = 5;
            var fewest = long.MaxValue;
            for (var round = 0; round < rounds && fewest > 0; round++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 1000; i++)
                    system.CollectAboveHull(hull, mapId, Angle.FromDegrees(i), results);
                fewest = Math.Min(fewest, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            TestContext.Out.WriteLine($"CollectAboveHull: {fewest} bytes over 1000 calls");
            Assert.That(fewest, Is.Zero, "the per-frame selection allocates nothing");
        });

        // Hidden for the backdrop, then every colour exactly as it was.
        await Client.WaitAssertion(() =>
        {
            var hull = ClientUid("hull");
            var results = new List<KsCrewVehicleAboveHullSprite>();
            system.CollectAboveHull(hull, Client.EntMan.GetComponent<TransformComponent>(hull).MapID, Angle.Zero, results);
            var colors = results.Select(sprite => sprite.Sprite.Comp.Color).ToList();

            system.Hide(results);
            Assert.That(results.All(sprite => sprite.Sprite.Comp.Color.A == 0f), "hidden in the backdrop");

            system.RestoreHidden();
            Assert.That(results.Select(sprite => sprite.Sprite.Comp.Color), Is.EqualTo(colors), "shown again as they were");
        });
    }

    /// <summary>
    ///     A turned hull's bounding box takes in its empty corners: what stands there, clear of the hull's sprite, is not
    ///         drawn over the cabin, where it would skip the FOV and show through the cabin's walls. What does overlap
    ///         the turned hull still is. Its own guns are left under the cabin, unless one asks.
    /// </summary>
    [Test]
    public async Task OnlyWhatOverlapsTheTurnedHullAndIsNotItsOwnGun()
    {
        var testMap = await Pair.CreateTestMap();
        var origin = testMap.MapCoords.Position + new Vector2(20f, 20f);
        var turn = Angle.FromDegrees(45);

        var serverUids = new Dictionary<string, EntityUid>();
        await Server.WaitPost(() =>
        {
            var hull = Server.EntMan.SpawnEntity(_armedHull, new MapCoordinates(origin, testMap.MapId));
            Server.EntMan.System<SharedTransformSystem>().SetWorldRotation(hull, turn);
            serverUids["hull"] = hull;

            void Spawn(string name, Vector2 hullLocal)
            {
                serverUids[name] = Server.EntMan.SpawnEntity(_rider, new MapCoordinates(origin + turn.RotateVec(hullLocal), testMap.MapId));
            }

            // The hull's sprite is three tiles square: at 45° it is a diamond reaching 2.12 out along each axis, and
            //      so is its bounding box, whose corners are clear of it. The chair's sprite is a tile square.
            Spawn("on the hull", new Vector2(0.3f, 0.3f));
            Spawn("on its corner", new Vector2(1.3f, 1.3f));
            serverUids["in the box corner"] = Server.EntMan.SpawnEntity(_rider,
                new MapCoordinates(origin + new Vector2(2f, 2f), testMap.MapId));
        });
        await Pair.RunTicksSync(10);

        var system = Client.System<KsCrewVehicleAboveHullSystem>();
        EntityUid ClientUid(EntityUid serverUid) => Client.EntMan.GetEntity(Server.EntMan.GetNetEntity(serverUid));

        await Client.WaitAssertion(() =>
        {
            var hull = ClientUid(serverUids["hull"]);
            var results = new List<KsCrewVehicleAboveHullSprite>();
            system.CollectAboveHull(hull, Client.EntMan.GetComponent<TransformComponent>(hull).MapID, Angle.Zero, results);

            string Name(EntityUid clientUid)
            {
                foreach (var (name, serverUid) in serverUids)
                {
                    if (ClientUid(serverUid) == clientUid)
                        return name;
                }

                return Client.EntMan.GetComponent<MetaDataComponent>(clientUid).EntityPrototype?.ID ?? "?";
            }

            var names = results.Select(sprite => Name(sprite.Sprite.Owner)).ToList();
            Assert.That(names, Does.Contain("on the hull"), "precondition: what is on the turned hull is drawn over the cabin");
            Assert.That(names, Does.Contain("on its corner"), "as is what overlaps it out at its corner");
            Assert.That(names, Does.Not.Contain("in the box corner"),
                "but not what stands in its bounding box's corner, clear of the hull itself");
            Assert.That(names, Does.Not.Contain("KsCrewVehicleAboveHullTestGun"), "its own gun is left under the cabin");
            Assert.That(names, Does.Contain("KsCrewVehicleAboveHullTestShownGun"), "unless it asks to be drawn over it");
        });
    }
}
