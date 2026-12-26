#nullable enable
using System;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Flood.Biomass;
using Content.Client.Actions;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using static Robust.Shared.Input.Binding.PointerInputCmdHandler;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// Aiming a Flood structure: a refused click keeps the aim, and the preview tells where it would be refused.
/// </summary>
[TestOf(typeof(Content.Client._KS14.Flood.Biomass.KsFloodBuildingSystem))]
public sealed class KsFloodAimTest : KsFloodActionTest
{
    // Actions of a range that reaches the near clicks and not the far ones.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodActionWall
  id: KsTestFloodActionWall
  components:
  - type: TargetAction
    range: 2

- type: entity
  parent: KsFloodActionSporeTrap
  id: KsTestFloodActionSporeTrap
  components:
  - type: TargetAction
    range: 2

- type: entity
  parent: KsFloodConstructor
  id: KsTestFloodConstructor
  components:
  - type: ActionGrant
    actions:
    - KsTestFloodActionWall
    - KsTestFloodActionSporeTrap
";

    protected override string PlayerPrototype => "KsTestFloodConstructor";

    private static readonly EntProtoId Wall = "KsFloodWall";
    private static readonly EntProtoId Spores = "KsFloodSporeTrap";

    private async Task LayFloor()
    {
        await Server.WaitPost(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var transformComponent = SEntMan.GetComponent<TransformComponent>(SPlayer);
            var gridUid = transformComponent.GridUid!.Value;
            var gridComponent = SEntMan.GetComponent<MapGridComponent>(gridUid);
            var center = maps.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
            var tile = maps.GetTileRef(gridUid, gridComponent, center).Tile;
            for (var x = -3; x <= 3; x++)
            {
                for (var y = -3; y <= 3; y++)
                    maps.SetTile(gridUid, gridComponent, center + new Vector2i(x, y), tile);
            }
        });
        await RunTicks(10);
    }

    private EntityUid BuildAction(EntProtoId structure)
    {
        var actions = CEntMan.System<ActionsSystem>();
        return actions.GetClientActions()
            // The constructor keeps the live actions too, and only the test's have the range pinned.
            .Single(a => actions.GetEvent(a.Owner) is KsFloodBuildActionEvent ev && ev.Prototype.Id == structure.Id &&
                         CEntMan.GetComponent<MetaDataComponent>(a.Owner).EntityPrototype!.ID.StartsWith("KsTest"))
            .Owner;
    }

    /// <summary>
    /// Coordinates a number of tiles from the player, on the client.
    /// </summary>
    private EntityCoordinates Aim(float x, float y = 0f)
        => CEntMan.GetComponent<TransformComponent>(CPlayer).Coordinates.Offset(new Vector2(x, y));

    /// <summary>
    /// Clicks with an action aimed, as the action bar does, and returns whether that ends the aim.
    /// </summary>
    private async Task<bool> Click(EntProtoId structure, float x)
    {
        var endsAim = false;
        await Client.WaitAssertion(() =>
        {
            var actionUid = BuildAction(structure);
            var targetComponent = CEntMan.GetComponent<TargetActionComponent>(actionUid);
            Assert.That(targetComponent.Repeat || targetComponent.DeselectOnMiss, Is.False);

            var input = new PointerInputCmdArgs(ClientSession, Aim(x), default, default, BoundKeyState.Down, null!);
            var ev = new ActionTargetAttemptEvent(
                input,
                (CPlayer, CEntMan.GetComponent<ActionsComponent>(CPlayer)),
                CEntMan.GetComponent<ActionComponent>(actionUid));
            CEntMan.EventBus.RaiseLocalEvent(actionUid, ref ev);
            Assert.That(ev.Handled);
            endsAim = ev.FoundTarget;
        });
        await RunTicks(10);
        return endsAim;
    }

    [Test]
    public async Task OnlyABuildThatHappensEndsTheAim()
    {
        await LayFloor();

        Assert.That(await Click(Wall, 3f), Is.False, "A refused build ended the aim.");
        Assert.That(await Click(Wall, 1f), Is.True, "A build left the aim up.");
    }

    /// <remarks>
    /// Airtightness is server-only, and a tiny fan has no collision to tell it by.
    /// </remarks>
    [Test]
    public async Task PreviewShowsAnAirtightBlockerAsRefused()
    {
        await LayFloor();
        await Server.WaitPost(() => SEntMan.SpawnAtPosition(
            "AtmosDeviceFanTiny",
            SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Offset(new Vector2(1f, 0f))));
        await RunTicks(10);

        await Client.WaitAssertion(() =>
        {
            var system = CEntMan.System<Content.Client._KS14.Flood.Biomass.KsFloodBuildingSystem>();
            Assert.That(system.TryGetPreview(BuildAction(Wall), CPlayer, Aim(1f), out var preview));
            Assert.That(preview.Allowed, Is.False);
        });
    }

    [Test]
    public async Task PreviewShowsWhereAStructureWouldGoAndWhetherItMay()
    {
        await LayFloor();

        await Client.WaitAssertion(() =>
        {
            var system = CEntMan.System<Content.Client._KS14.Flood.Biomass.KsFloodBuildingSystem>();
            Assert.That(Client.ResolveDependency<IOverlayManager>().HasOverlay<KsFloodBuildPreviewOverlay>());

            var wallUid = BuildAction(Wall);
            Assert.That(system.TryGetPreview(wallUid, CPlayer, Aim(1.2f, 0.1f), out var near));
            Assert.That(system.TryGetPreview(wallUid, CPlayer, Aim(3f), out var far));
            Assert.That(system.TryGetPreview(wallUid, CPlayer, Aim(0f), out var occupied));
            Assert.Multiple(() =>
            {
                Assert.That(near.Allowed, Is.True);
                Assert.That(far.Allowed, Is.False, "Out of range was shown as allowed.");
                Assert.That(occupied.Allowed, Is.False, "A wall on the builder was shown as allowed.");
                // A wall fills its tile.
                Assert.That(near.Spot.Position.X - MathF.Floor(near.Spot.Position.X), Is.EqualTo(0.5f).Within(0.001f));
            });

            // A trap lies where it is aimed.
            var target = Aim(1.2f, 0.1f);
            Assert.That(system.TryGetPreview(BuildAction(Spores), CPlayer, target, out var trap));
            var transformSystem = CEntMan.System<SharedTransformSystem>();
            Assert.That(
                (transformSystem.ToMapCoordinates(trap.Spot).Position - transformSystem.ToMapCoordinates(target).Position).Length(),
                Is.LessThan(0.001f));
        });
    }
}
