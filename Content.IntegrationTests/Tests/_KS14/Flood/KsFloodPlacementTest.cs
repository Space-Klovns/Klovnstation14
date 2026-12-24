#nullable enable
using System.Linq;
using Content.Client.Popups;
using Content.IntegrationTests.Tests._KS14.SpawnPicker;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.Flood.Overseer;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Mind;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestOf(typeof(KsFloodScoutSystem))]
public sealed class KsFloodPlacementTest : InteractionTest
{
    private const string TestScout = "KsTestFloodScout";

    private const int PlaceSeconds = 8;
    private const int WarningSeconds = 4;

    // How near crew may be, and how far they may see a scout from. The crew below stand between the two.
    private const int ExposureRange = 7;
    private const int ExposureSightRange = 13;
    private const int CrewDistance = 9;

    // Time enough to place, without a long wait for the deadline.
    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: entity
  parent: KsFloodScout
  id: {TestScout}
  components:
  - type: KsFloodScout
    placeTime: {PlaceSeconds}
    placeWarningTime: {WarningSeconds}
    exposureRange: {ExposureRange}
    exposureSightRange: {ExposureSightRange}
";

    private readonly EntProtoId _window = "Window";
    private readonly EntProtoId _human = "MobHuman";

    protected override string PlayerPrototype => TestScout;

    [Test]
    public async Task CrewSeeingThroughAWindowStopThePlacement()
    {
        var crewSession = await Server.AddDummySession();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var gridUid = MapData.Grid.Owner;
            var gridComponent = MapData.Grid.Comp;
            var centre = mapSystem.TileIndicesFor(gridUid, gridComponent, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            for (var x = 0; x <= CrewDistance; x++)
                mapSystem.SetTile(gridUid, gridComponent, centre + new Vector2i(x, 0), MapData.Tile.Tile);

            // Only a scout with a mind can become the overseer.
            var mindSystem = SEntMan.System<SharedMindSystem>();
            if (!mindSystem.TryGetMind(SPlayer, out _, out _))
                mindSystem.TransferTo(mindSystem.CreateMind(ServerSession.UserId), SPlayer);

            SEntMan.EnsureComponent<StationMemberComponent>(gridUid);
            KsSpawnTestRoom.SetBreathable(SEntMan, MapData.MapUid, gridUid);
            SEntMan.SpawnEntity(_window, mapSystem.GridTileToLocal(gridUid, gridComponent, centre + new Vector2i(3, 0)));
            var crewUid = SEntMan.SpawnEntity(_human, mapSystem.GridTileToLocal(gridUid, gridComponent, centre + new Vector2i(CrewDistance, 0)));
            Server.PlayerMan.SetAttachedEntity(crewSession, crewUid);
        });
        await RunTicks(10);

        await Server.WaitAssertion(() =>
        {
            var place = new KsFloodPlaceActionEvent { Performer = SPlayer };
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, (object)place);
            Assert.That(place.Handled, Is.False, "Crew looking through a window can see the overseer appear.");

            // With nobody to see it, nothing else stands in the way.
            Server.PlayerMan.SetAttachedEntity(crewSession, null);
            var unseen = new KsFloodPlaceActionEvent { Performer = SPlayer };
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, (object)unseen);
            Assert.That(unseen.Handled, Is.True, "precondition: the scout can place here unseen");
        });
    }

    [Test]
    public async Task ScoutThatNeverPlacesIsWarnedAndDeleted()
    {
        var scoutUid = SPlayer;
        var expected = string.Empty;
        await Client.WaitPost(() => expected = Client.ResolveDependency<ILocalizationManager>()
            .GetString("ks-flood-place-deadline", ("seconds", WarningSeconds)));

        var warned = false;
        for (var step = 0; step < 100 && !warned; step++)
        {
            await RunSeconds(0.25f);
            await Client.WaitPost(() => warned = CEntMan.System<PopupSystem>().WorldLabels
                .Any(label => label.Text.StartsWith(expected)));
        }

        Assert.That(warned, Is.True, "The deadline came without a warning.");
        Assert.That(SEntMan.EntityExists(scoutUid), Is.True, "The warning should come before the deadline.");

        // No more than the warning time is left, with some to spare.
        await RunSeconds(WarningSeconds + 2);
        Assert.That(SEntMan.EntityExists(scoutUid), Is.False, "An idle player should not keep the outbreak.");
    }
}
