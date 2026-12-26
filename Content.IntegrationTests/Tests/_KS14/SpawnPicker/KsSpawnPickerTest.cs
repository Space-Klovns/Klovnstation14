#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.SpawnPicker;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.SpawnPicker;

[TestOf(typeof(KsSpawnPickerSystem))]
public sealed class KsSpawnPickerTest : GameTest
{
    // Crew are found across the whole map, so each test gets its own pair.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const int Picks = 30;

    private readonly EntProtoId _human = "MobHuman";
    private readonly EntProtoId _ghost = "MobObserver";
    private readonly EntProtoId _wall = "WallSolid";
    private readonly EntProtoId _window = "Window";
    private readonly EntProtoId _secureDoor = "AirlockArmoryLocked";
    private readonly EntProtoId _openDoor = "AirlockMaintLocked";
    private readonly EntProtoId _plainDoor = "Airlock";

    private TestMapData _map = default!;
    private KsSpawnPickerSystem _picker = default!;
    private bool _breathable;

    private static KsSpawnPickerSettings Settings() => new()
    {
        MinCrewDistance = 6f,
        FallbackCrewDistance = 2f,
        SightRange = 0f,
        IdealCrewDistance = 10f,
        ChoiceSpacing = 0f,
        TopChoices = 1000,
        RandomCandidates = 200,
        SecureAccess = new() { "Armory" },
    };

    private Entity<MapGridComponent> Grid => _map.Grid;

    private async Task Build(int width, int height)
    {
        _map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            _picker = SEntMan.System<KsSpawnPickerSystem>();
            KsSpawnTestRoom.Lay(SEntMan, Grid, _map.Tile.Tile, width, height);
            _breathable = true;
        });
    }

    private EntityUid Spawn(EntProtoId id, int x, int y) => KsSpawnTestRoom.Spawn(SEntMan, Grid, id, x, y);

    private async Task<EntityUid> AddCrew(int x, int y, EntProtoId? id = null)
    {
        var session = await Server.AddDummySession();
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            uid = Spawn(id ?? _human, x, y);
            Server.PlayerMan.SetAttachedEntity(session, uid);
        });
        return uid;
    }

    private static KsSpawnRequest Request(KsSpawnPickerSettings settings, params Vector2i[] suggestions)
        => new(settings, _ => true, new List<Vector2i>(suggestions));

    // The grid is given an atmosphere of its own again as it changes, one where new floor is a vacuum.
    private void UseMapAir() => KsSpawnTestRoom.SetBreathable(SEntMan, _map.MapUid, Grid, _breathable);

    private (Vector2i Tile, KsSpawnTier Tier)? Pick(KsSpawnRequest request)
    {
        UseMapAir();
        if (!_picker.TryPick(Grid, request, out var pick))
            return null;

        return (SEntMan.System<SharedMapSystem>().TileIndicesFor(Grid, Grid, pick.Coordinates), pick.Tier);
    }

    private KsSpawnRefusal? Check(int x, int y, KsSpawnPickerSettings settings)
    {
        UseMapAir();
        return _picker.Check(Grid, new Vector2i(x, y), Request(settings), KsSpawnPickerSystem.GetRules(settings, KsSpawnTier.Full));
    }

    [Test]
    public async Task KeepsItsDistanceFromCrew()
    {
        await Build(16, 1);
        await AddCrew(0, 0);
        await Server.WaitAssertion(() =>
        {
            for (var i = 0; i < Picks; i++)
            {
                var pick = Pick(Request(Settings()));
                Assert.That(pick?.Tier, Is.EqualTo(KsSpawnTier.Full));
                Assert.That(pick!.Value.Tile.X, Is.GreaterThanOrEqualTo(6));
            }
        });
    }

    [Test]
    public async Task CrewSeeThroughWindowsButNotWalls()
    {
        await Build(16, 1);
        await AddCrew(0, 0);
        var window = EntityUid.Invalid;
        await Server.WaitPost(() => window = Spawn(_window, 4, 0));
        await RunTicksSync(5);
        var settings = Settings();
        settings.SightRange = 20f;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Check(10, 0, settings), Is.EqualTo(KsSpawnRefusal.Crew));
            SEntMan.DeleteEntity(window);
            Spawn(_wall, 4, 0);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var unreachedAllowed = KsSpawnPickerSystem.GetRules(settings, KsSpawnTier.Secure) with { MinCrewDistance = 6f };
            Assert.That(_picker.Check(Grid, new Vector2i(10, 0), Request(settings), unreachedAllowed), Is.Null);
        });
    }

    [Test]
    public async Task OnlyTheLivingCrewCount()
    {
        await Build(16, 1);
        var body = await AddCrew(10, 0);
        await AddCrew(10, 0, _ghost);
        var excluded = await AddCrew(10, 0);
        await Server.WaitPost(() => SEntMan.System<Content.Shared.Mobs.Systems.MobStateSystem>()
            .ChangeMobState(body, Content.Shared.Mobs.MobState.Dead));
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var request = new KsSpawnRequest(Settings(), uid => uid != excluded, new List<Vector2i>());
            var rules = KsSpawnPickerSystem.GetRules(Settings(), KsSpawnTier.Full);
            Assert.That(_picker.Check(Grid, new Vector2i(10, 0), request, rules), Is.Not.EqualTo(KsSpawnRefusal.Crew));
            Assert.That(Check(10, 0, Settings()), Is.EqualTo(KsSpawnRefusal.Crew), "a living player counts");
        });
    }

    [Test]
    public async Task BadAirIsOnlyALastResort()
    {
        await Build(8, 1);
        _breathable = false;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Check(3, 0, Settings()), Is.EqualTo(KsSpawnRefusal.BadAir));
            Assert.That(Pick(Request(Settings()))?.Tier, Is.EqualTo(KsSpawnTier.AnyAir));
        });
    }

    [Test]
    public async Task LatticeAndMissingTilesAreNeverPicked()
    {
        await Build(3, 1);
        await Server.WaitAssertion(() =>
        {
            var lattice = new Tile(Server.ResolveDependency<Robust.Shared.Map.ITileDefinitionManager>()["Lattice"].TileId);
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 3; x < 30; x++)
                mapSystem.SetTile(Grid, Grid, new Vector2i(x, 0), lattice);

            mapSystem.SetTile(Grid, Grid, new Vector2i(40, 0), _map.Tile.Tile);
            for (var i = 0; i < Picks; i++)
                Assert.That(Pick(Request(Settings()))!.Value.Tile.X, Is.LessThan(3));
        });
    }

    [Test]
    public async Task SecureDoorsCloseOffEverythingBehindThem()
    {
        // Open room, an outer door at x = 4, a room, a plain door at x = 8 and the innermost room.
        await Build(12, 1);
        var outer = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            outer = Spawn(_secureDoor, 4, 0);
            Spawn(_plainDoor, 8, 0);
            // The open side is the larger one, and there are no late join points.
            KsSpawnTestRoom.Lay(SEntMan, Grid, _map.Tile.Tile, 12, 1);
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -10; x < 0; x++)
                mapSystem.SetTile(Grid, Grid, new Vector2i(x, 0), _map.Tile.Tile);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Check(6, 0, Settings()), Is.EqualTo(KsSpawnRefusal.Secure));
            Assert.That(Check(10, 0, Settings()), Is.EqualTo(KsSpawnRefusal.Secure));
            Assert.That(Check(1, 0, Settings()), Is.Null);
            SEntMan.DeleteEntity(outer);
            Spawn(_openDoor, 4, 0);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Check(6, 0, Settings()), Is.Null);
            Assert.That(Check(10, 0, Settings()), Is.Null);
        });
    }

    [Test]
    public async Task CrewNearbyIsToldBeforeASecureDoor()
    {
        await Build(12, 1);
        await Server.WaitPost(() => Spawn(_secureDoor, 4, 0));
        await AddCrew(8, 0);
        await Server.WaitAssertion(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -10; x < 0; x++)
                mapSystem.SetTile(Grid, Grid, new Vector2i(x, 0), _map.Tile.Tile);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Check(11, 0, Settings()), Is.EqualTo(KsSpawnRefusal.Crew), "cheap to tell");
            var far = Settings();
            far.MinCrewDistance = 1f;
            Assert.That(Check(11, 0, far), Is.EqualTo(KsSpawnRefusal.Secure), "precondition: behind the door");
        });
    }

    [Test]
    public async Task ASuggestionWinsButSkipsNoRule()
    {
        await Build(30, 1);
        var settings = Settings();
        settings.TopChoices = 1;
        settings.SuggestionRange = 0f;
        settings.SuggestionWeight = 100f;
        settings.DistanceWeight = 1f;
        settings.QuietWeight = 1f;
        settings.RoomWeight = 1f;
        settings.VentWeight = 1f;
        // The end of the corridor has the least room, so it only wins on the suggestion.
        var suggested = new Vector2i(0, 0);
        await Server.WaitAssertion(() => Assert.That(Pick(Request(settings, suggested))?.Tile, Is.EqualTo(suggested)));
        await AddCrew(1, 0);
        await Server.WaitAssertion(() => Assert.That(Pick(Request(settings, suggested))?.Tile, Is.Not.EqualTo(suggested)));
    }

    [Test]
    public async Task RulesAreGivenUpOneAtATime()
    {
        await Build(5, 1);
        await AddCrew(0, 0);
        await Server.WaitAssertion(() =>
        {
            // Nothing is 6 tiles from the crew here, but some is 2.
            var pick = Pick(Request(Settings()));
            Assert.That(pick?.Tier, Is.EqualTo(KsSpawnTier.NearCrew));
            Assert.That(pick!.Value.Tile.X, Is.GreaterThanOrEqualTo(2));

            // Wholly in sight, nowhere is ever good enough.
            var seen = Settings();
            seen.SightRange = 20f;
            Assert.That(Pick(Request(seen)), Is.Null);

            // Behind a secure door is better than nowhere.
            Spawn(_secureDoor, 3, 0);
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -8; x < 0; x++)
                mapSystem.SetTile(Grid, Grid, new Vector2i(x, 0), _map.Tile.Tile);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var far = Settings();
            far.FallbackCrewDistance = 4f;
            far.MinCrewDistance = 4f;
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -8; x < 0; x++)
                mapSystem.SetTile(Grid, Grid, new Vector2i(x, 0), Tile.Empty);

            // The side with the crew is now the reached one, and only past the door is far enough.
            mapSystem.SetTile(Grid, Grid, new Vector2i(-1, 0), _map.Tile.Tile);
            var pick = Pick(Request(far));
            Assert.That(pick?.Tier, Is.EqualTo(KsSpawnTier.Secure));
            Assert.That(pick!.Value.Tile, Is.EqualTo(new Vector2i(4, 0)));
        });
    }
}
