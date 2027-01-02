#nullable enable
using System.Linq;
using System.Numerics;
using Content.Client._KS14.CanisterOverlay;
using Content.Client._KS14.Emissive;
using Content.Client._KS14.Graphics;
using Content.Client._KS14.NightVision;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Atmos.Piping.Unary;
using Content.Shared._KS14.Emissive;
using Content.Shared._KS14.NightVision;
using Content.Shared._KS14.Trail;
using NUnit.Framework;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Graphics;

/// <summary>
///     What overlays pick to draw on a map. Maps share world coordinates and a z-level stack draws one after another into
///         one view, so an entity on another map must not be picked, and one off any grid must be.
/// </summary>
[TestFixture]
public sealed class KsOverlayMapFilterTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _trail = "KsTestOverlayMapTrail";
    private readonly EntProtoId _canister = "KsTestOverlayMapCanister";
    private readonly EntProtoId _glow = "KsTestOverlayMapGlow";
    private readonly EntProtoId _emissive = "KsTestOverlayMapEmissive";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestOverlayMapTrail
  components:
  - type: KsTrail
    sprite:
      sprite: Objects/Materials/Sheets/metal.rsi
      state: steel

- type: entity
  id: KsTestOverlayMapCanister
  components:
  - type: Appearance
  - type: GasCanisterOverlay

- type: entity
  id: KsTestOverlayMapGlow
  components:
  - type: Sprite
    sprite: Objects/Materials/Sheets/metal.rsi
    state: steel
  - type: PhosphorNightVisionGlow
    duration: 100

- type: entity
  id: KsTestOverlayMapEmissive
  components:
  - type: Sprite
    sprite: Objects/Materials/Sheets/metal.rsi
    layers:
    - state: steel
      map: [ base ]
  - type: EmissiveLayers
    layers: [ base ]
";

    /// <summary>
    ///     Spawns an entity at the same place on each of two maps. The first is the one on <paramref name="mapUid"/>.
    /// </summary>
    private (EntityUid Here, EntityUid Elsewhere) SpawnOnTwoMaps(EntProtoId prototype, EntityUid mapUid)
    {
        var otherMapUid = CEntMan.System<SharedMapSystem>().CreateMap();
        return (CEntMan.SpawnEntity(prototype, new EntityCoordinates(mapUid, 5f, 5f)),
            CEntMan.SpawnEntity(prototype, new EntityCoordinates(otherMapUid, 5f, 5f)));
    }

    [Test]
    public async Task TheMapEnumeratorSkipsOtherMaps()
    {
        var testMap = await Pair.CreateTestMap();
        await Client.WaitAssertion(() =>
        {
            var (hereUid, elsewhereUid) = SpawnOnTwoMaps(_trail, testMap.CMapUid);
            var found = new System.Collections.Generic.List<EntityUid>();
            var enumerator = CEntMan.KsEntitiesOnMap<KsTrailComponent>(testMap.MapId);
            while (enumerator.MoveNext(out var uid, out _, out _))
                found.Add(uid);

            Assert.That(found, Does.Contain(hereUid));
            Assert.That(found, Does.Not.Contain(elsewhereUid), "an entity on another map must not be drawn on this one");
        });
    }

    [Test]
    public async Task CanistersOfOtherMapsAreNotDrawn()
    {
        var testMap = await Pair.CreateTestMap();
        await Client.WaitAssertion(() =>
        {
            var (hereUid, elsewhereUid) = SpawnOnTwoMaps(_canister, testMap.CMapUid);
            var hereComponent = CEntMan.GetComponent<GasCanisterOverlayComponent>(hereUid);
            var elsewhereComponent = CEntMan.GetComponent<GasCanisterOverlayComponent>(elsewhereUid);
            hereComponent.NetworkedMoles = 100f;
            elsewhereComponent.NetworkedMoles = 100f;

            var overlay = Client.Resolve<IOverlayManager>().GetOverlay<CanisterOverlay>();
            var drawn = overlay.GatherCanisters(testMap.MapId, Angle.Zero).Select(entry => entry.Component).ToList();
            Assert.That(drawn, Does.Contain(hereComponent));
            Assert.That(drawn, Does.Not.Contain(elsewhereComponent), "a canister on another map must not be drawn on this one");
        });
    }

    [Test]
    public async Task NightVisionGlowsOfOtherMapsAreNotDrawn()
    {
        var testMap = await Pair.CreateTestMap();
        await Client.WaitAssertion(() =>
        {
            var curTime = Client.Resolve<IGameTiming>().CurTime;
            var (hereUid, elsewhereUid) = SpawnOnTwoMaps(_glow, testMap.CMapUid);
            var overlay = Client.Resolve<IOverlayManager>().GetOverlay<PhosphorNightVisionOverlay>();
            Assert.That(overlay.GatherGlows(testMap.MapId, curTime), Is.Empty, "nothing glows until it is told to");

#pragma warning disable RA0002 // lit by hand, as ejecting a cartridge would
            CEntMan.GetComponent<PhosphorNightVisionGlowComponent>(hereUid).StartTime = curTime;
            CEntMan.GetComponent<PhosphorNightVisionGlowComponent>(elsewhereUid).StartTime = curTime;
#pragma warning restore RA0002
            Assert.That(overlay.GatherGlows(testMap.MapId, curTime).Select(glow => glow.Entity.Owner), Is.EquivalentTo(new[] { hereUid }));
        });
    }

    /// <summary>
    ///     The engine keeps an entity off any grid in its map's tree, which was never asked, so it lost its glow on
    ///         leaving the grid. On a planet the map is a grid too, and must not be gathered twice.
    /// </summary>
    [Test]
    public async Task EmissivesOffAnyGridAreGathered()
    {
        await Client.WaitAssertion(() =>
        {
            var mapSystem = CEntMan.System<SharedMapSystem>();
            var overlay = Client.Resolve<IOverlayManager>().GetOverlay<EmissiveOverlay>();
            var mapUid = mapSystem.CreateMap(out var mapId);
            var emissiveUid = CEntMan.SpawnEntity(_emissive, new EntityCoordinates(mapUid, 5f, 5f));
            CEntMan.System<EmissiveTreeSystem>().FrameUpdate(0.05f);

            var bounds = new Box2Rotated(Box2.CenteredAround(new Vector2(5f, 5f), new Vector2(10f, 10f)));
            var treeUid = CEntMan.GetComponent<EmissiveLayersComponent>(emissiveUid).TreeUid;
            Assert.That(treeUid, Is.EqualTo(mapUid), "precondition: it is in its map's tree");
            Assert.That(overlay.GatherTreeUids(mapId, bounds), Is.EquivalentTo(new[] { mapUid }));

            CEntMan.EnsureComponent<MapGridComponent>(mapUid);
            Assert.That(overlay.GatherTreeUids(mapId, bounds).Count(uid => uid == mapUid), Is.EqualTo(1), "a planet is gathered once");
        });
    }
}
