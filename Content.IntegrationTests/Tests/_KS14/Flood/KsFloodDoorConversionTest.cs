using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Npc.Abilities;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Doors.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// That carpet works its way into the doors beside it, and that a larger hive converts the station faster.
/// </summary>
[TestOf(typeof(KsFloodDoorDigestionSystem))]
public sealed class KsFloodDoorConversionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId Airlock = "Airlock";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Pane = "WindowReinforcedDirectional";
    private static readonly EntProtoId Window = "Window";
    private static readonly Vector2i Beside = new(1, 0);

    private TestMapData _map = default!;
    private EntityUid _doorUid;

    private const float DigestSeconds = 6f;
    private const float PassSeconds = 0.5f;

    private EntityCoordinates At(Vector2i tile)
        => SEntMan.System<SharedMapSystem>().GridTileToLocal(_map.Grid, _map.Grid.Comp, tile);

    private bool IsConverted()
        => SEntMan.Deleted(_doorUid) && SEntMan.Count<KsFloodDoorComponent>() == 1;

    /// <summary>
    /// A door with carpet next to it, and a living form far enough off to leave both alone.
    /// </summary>
    private async Task<EntityUid> CreateDoor(EntProtoId door, int conversionSpeed = 1, bool alive = true)
    {
        _map = await Pair.CreateTestMap();
        EntityUid carpetUid = default;
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedMapSystem>().SetTile(_map.Grid, Beside, _map.Tile.Tile);
            _doorUid = SSpawnAtPosition(door, At(Vector2i.Zero));
            carpetUid = SSpawnAtPosition(KsSharedFloodCarpetSystem.CarpetPrototype, At(Beside));

            var hive = SEntMan.System<KsFloodHiveSystem>().EnsureHive();
#pragma warning disable RA0002 // The live tuning is too slow to wait for.
            hive.Comp.DoorDigestion = new KsFloodDoorDigestion
            {
                Whitelist = hive.Comp.DoorDigestion.Whitelist,
                Blacklist = hive.Comp.DoorDigestion.Blacklist,
                Replacement = hive.Comp.DoorDigestion.Replacement,
                Duration = TimeSpan.FromSeconds(DigestSeconds),
                Interval = TimeSpan.FromSeconds(PassSeconds),
            };
            hive.Comp.MaxConversionSpeed = conversionSpeed;
            hive.Comp.MaxConversionSpeedCarpet = 1;
#pragma warning restore RA0002

            if (alive)
                SSpawnAtPosition(Constructor, new EntityCoordinates(_map.MapUid, 50f, 50f));

            // The next pass was scheduled by the live interval.
            SEntMan.System<KsFloodDoorDigestionSystem>().RequestPass();
        });
        return carpetUid;
    }

    [TestCase(1)]
    [TestCase(3)]
    public async Task CarpetConvertsADoorFasterForALargerHive(int speed)
    {
        await CreateDoor(Airlock, speed);
        var expected = DigestSeconds / speed;
        await Pair.RunSeconds(expected - PassSeconds * 2f);
        await Server.WaitAssertion(() => Assert.That(IsConverted(), Is.False, "Converted too soon."));
        await Pair.RunSeconds(PassSeconds * 4f);
        await Server.WaitAssertion(() => Assert.That(IsConverted(), "The door was not converted in time."));
    }

    [TestCase("AirlockExternal")]
    [TestCase("AirlockShuttle")]
    [TestCase("HighSecDoor")]
    [TestCase("Windoor")]
    [TestCase("Firelock")]
    [TestCase("BlastDoor")]
    public async Task SomeDoorsAreNeverConverted(string door)
    {
        await CreateDoor(door);
        await Server.WaitAssertion(() =>
        {
            var constructor = SSpawnAtPosition(Constructor, At(Beside));
            Assert.That(SEntMan.System<KsFloodWallConversionSystem>().TryGetConversion(constructor, _doorUid, out _), Is.False);
            SEntMan.DeleteEntity(constructor);
        });
        await Pair.RunSeconds(DigestSeconds + PassSeconds * 3f);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(_doorUid), $"Carpet converted {door}."));
    }

    [Test]
    public async Task ClearingTheCarpetUndoesTheWork()
    {
        var carpetUid = await CreateDoor(Airlock);
        await Pair.RunSeconds(DigestSeconds / 2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodDigestedDoorComponent>(_doorUid), "The carpet never started.");
            SEntMan.DeleteEntity(carpetUid);
        });
        await Pair.RunSeconds(PassSeconds * 3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodDigestedDoorComponent>(_doorUid), Is.False, "The door kept its progress.");
        });
    }

    [Test]
    public async Task ADoorRecoversOnceTheHiveIsDeadAndTheCarpetGone()
    {
        var carpetUid = await CreateDoor(Airlock);
        await Pair.RunSeconds(DigestSeconds / 2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodDigestedDoorComponent>(_doorUid), "The carpet never started.");
            foreach (var form in SEntMan.AllEntities<KsFloodFormComponent>().ToList())
                SEntMan.DeleteEntity(form);

            Assert.That(SEntMan.System<KsFloodHiveSystem>().HasLivingForms(), Is.False);
            SEntMan.DeleteEntity(carpetUid);
        });
        await Pair.RunSeconds(PassSeconds * 3f);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<KsFloodDigestedDoorComponent>(_doorUid), Is.False, "The door stayed half digested."));
    }

    // From the carpet's tile, the door is to the west.
    [TestCase(-90, false)]
    [TestCase(90, true)]
    public async Task CarpetBehindAPaneLeavesTheDoorAlone(int degrees, bool converts)
    {
        await CreateDoor(Airlock);
        await Server.WaitPost(() => SEntMan.SpawnAttachedTo(Pane, At(Beside), rotation: Angle.FromDegrees(degrees)));
        await Pair.RunSeconds(DigestSeconds + PassSeconds * 3f);
        await Server.WaitAssertion(() => Assert.That(IsConverted(), Is.EqualTo(converts)));
    }

    [Test]
    public async Task ConstructorsConvertAirlocks()
    {
        await CreateDoor(Airlock);
        await Server.WaitAssertion(() =>
        {
            var constructor = SSpawnAtPosition(Constructor, At(Beside));
            Assert.That(SEntMan.System<KsFloodWallConversionSystem>().TryGetConversion(constructor, _doorUid, out var conversion));
            Assert.That(SProtoMan.Index(conversion!.Replacement).HasComp<KsFloodDoorComponent>(SEntMan.ComponentFactory));
        });
    }

    [Test]
    public async Task CarpetOfADeadHiveDoesNothing()
    {
        await CreateDoor(Airlock, alive: false);
        await Pair.RunSeconds(DigestSeconds + PassSeconds * 3f);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(_doorUid), "Dead tissue converted a door."));
    }

    [Test]
    public async Task ADoorWaitsForWhoeverIsInIt()
    {
        await CreateDoor(Airlock);
        EntityUid humanUid = default;
        await Server.WaitPost(() => SEntMan.System<SharedDoorSystem>().StartOpening(_doorUid));
        // Until it stands open, a door pushes out whoever is in it.
        await Pair.RunSeconds(DigestSeconds / 3f);
        await Server.WaitPost(() => humanUid = SSpawnAtPosition(Human, At(Vector2i.Zero)));
        await Pair.RunSeconds(DigestSeconds + PassSeconds * 3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(_doorUid), "The door closed on somebody for good.");
            SEntMan.DeleteEntity(humanUid);
        });
        await Pair.RunSeconds(PassSeconds * 3f);
        await Server.WaitAssertion(() => Assert.That(IsConverted(), "The door was not converted once it was clear."));
    }

    [Test]
    public async Task ALargerHiveConvertsWallsFaster()
    {
        await CreateDoor(Airlock, conversionSpeed: 3);
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<KsFloodWallConversionSystem>();
            var constructor = SSpawnAtPosition(Constructor, At(Beside));
            var window = SSpawnAtPosition(Window, At(Beside));
            Assert.That(system.TryGetConversion(constructor, window, out var conversion));
            Assert.That(system.GetDuration(conversion!), Is.EqualTo(conversion!.Duration / 3).Within(TimeSpan.FromMilliseconds(1)));

            foreach (var carpet in SEntMan.AllEntities<KsFloodCarpetComponent>().ToList())
                SEntMan.DeleteEntity(carpet);

            Assert.That(system.GetDuration(conversion), Is.EqualTo(conversion.Duration), "Burning the carpet did not slow it.");
        });
    }
}
