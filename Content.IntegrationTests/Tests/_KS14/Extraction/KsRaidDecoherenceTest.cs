#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Void;
using Content.Shared._KS14.Extraction;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Stunnable;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Raw bluespace, the void around a raid facility: a mob out there decoheres and is hurt, and at full decoherence
///         lands in a room of the deepest zone, stunned; back inside, it recovers; a loose item out there is lost. On
///         the test rule's one long raid; every number comes from the test theme.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidDecoherenceSystem))]
public sealed class KsRaidDecoherenceTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;
    private readonly EntProtoId _item = KsRaidTestPrototypes.Ids.VoidItemId;

    // The subject: a real mob, with hands, gravity and status effects.
    private static readonly EntProtoId Mob = "MobHuman";

    private readonly EntProtoId _relocationMark = "KsTestRelocationMark";

    private const float GenerationCapSeconds = 120f;

    private EntityUid _mapUid;
    private EntityUid _gridUid;
    private KsRaidDecoherenceSettings _settings = default!;

    private async Task OpenRaid()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        await Server.WaitPost(() =>
        {
            _mapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            var raidMapComponent = SEntMan.GetComponent<KsRaidMapComponent>(_mapUid);
            _gridUid = raidMapComponent.GridUid;
            _settings = SProtoMan.Index(raidMapComponent.Theme).Decoherence;
        });
    }

    /// <summary>
    ///     A point in the void, <paramref name="tilesOut"/> tiles past the facility's right edge.
    /// </summary>
    private MapCoordinates Outside(float tilesOut)
    {
        var bounds = Server.System<EntityLookupSystem>().GetWorldAABB(_gridUid);
        return new MapCoordinates(new Vector2(bounds.Right + tilesOut, bounds.Center.Y), SEntMan.GetComponent<TransformComponent>(_mapUid).MapID);
    }

    private EntityCoordinates Inside()
    {
        Assert.That(Server.System<KsRaidMapQuerySystem>().TryPickInsertionTile(_mapUid, out var coordinates), Is.True, "precondition: the raid has an insertion tile");
        return coordinates;
    }

    private int TicksFor(double seconds)
    {
        return KsRaidTestHelpers.SecondsToTicks(Pair, (float) seconds);
    }

    private DamageSpecifier Damage(EntityUid mobUid)
    {
        return Server.System<DamageableSystem>().GetAllDamage(mobUid);
    }

    private float Level(EntityUid mobUid)
    {
        return Server.System<KsRaidDecoherenceSystem>().GetLevel(mobUid);
    }

    [Test]
    public async Task OutsideMobDecoheresInsideDoesNot()
    {
        await OpenRaid();

        EntityUid outsideUid = default;
        EntityUid insideUid = default;
        await Server.WaitPost(() =>
        {
            outsideUid = SEntMan.SpawnEntity(Mob, Outside(5));
            insideUid = SEntMan.SpawnAtPosition(Mob, Inside());
        });

        // Two steps of the outside mob's decoherence.
        await Pair.RunTicksSync(TicksFor(_settings.UpdateInterval.TotalSeconds * 2 + 0.2));

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(outsideUid).ParentUid, Is.EqualTo(_mapUid), "precondition: the mob is out in the void");
            Assert.That(Server.System<KsRaidDecoherenceSystem>().IsExposed(outsideUid), Is.True, "a mob in the void should be exposed");
            Assert.That(Level(outsideUid), Is.GreaterThan(0f), "and decohering");
            Assert.That((float) Damage(outsideUid).GetTotal(), Is.GreaterThan(0f), "and hurt by it");
            Assert.That(SEntMan.GetComponent<GravityAffectedComponent>(outsideUid).Weightless, Is.True, "and weightless");

            Assert.That(SEntMan.GetComponent<TransformComponent>(insideUid).GridUid, Is.EqualTo(_gridUid), "precondition: the control is in the facility");
            Assert.That(SEntMan.HasComponent<KsRaidDecoherenceComponent>(insideUid), Is.False, "the control: a mob inside does not decohere");
            Assert.That((float) Damage(insideUid).GetTotal(), Is.Zero,
                $"the control: nor is it hurt ({string.Join(", ", Damage(insideUid).DamageDict)})");
            Assert.That(SEntMan.GetComponent<GravityAffectedComponent>(insideUid).Weightless, Is.False, "the control: and it has weight");
        });
    }

    [Test]
    public async Task FullDecoherenceRelocatesToDeepestZone()
    {
        await OpenRaid();

        EntityUid mobUid = default;
        await Server.WaitPost(() => mobUid = SEntMan.SpawnEntity(Mob, Outside(5)));

        var capTicks = TicksFor(1.0 / _settings.GainPerSecond * 2 + 2);
        var moved = false;
        for (var tick = 0; tick < capTicks && !moved; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => moved = SEntMan.GetComponent<TransformComponent>(mobUid).ParentUid != _mapUid);
        }

        Assert.That(moved, Is.True, "a fully decohered mob should be taken out of the void");

        await Server.WaitAssertion(() =>
        {
            var transformComponent = SEntMan.GetComponent<TransformComponent>(mobUid);
            Assert.That(transformComponent.GridUid, Is.EqualTo(_gridUid), "it should land in the facility");

            var raidMapComponent = SEntMan.GetComponent<KsRaidMapComponent>(_mapUid);
            var gridComponent = SEntMan.GetComponent<MapGridComponent>(_gridUid);
            var tile = Server.System<SharedMapSystem>().TileIndicesFor(_gridUid, gridComponent, transformComponent.Coordinates);
            Assert.That(raidMapComponent.Rooms.Exists(room => room.Zone == raidMapComponent.DeepestZone && room.Tiles.Contains(tile)), Is.True,
                $"it should land in a room of the deepest zone, not at {tile}");

            Assert.That(SEntMan.HasComponent<StunnedComponent>(mobUid), Is.True, "it should be stunned");
            Assert.That(Level(mobUid), Is.Zero, "and its decoherence spent");
        });
    }

    [Test]
    public async Task RelocationShowsTheThemesOwnEffects()
    {
        await OpenRaid();

        EntityUid mobUid = default;
        await Server.WaitPost(() => mobUid = SEntMan.SpawnEntity(Mob, Outside(5)));

        var capTicks = TicksFor(1.0 / _settings.GainPerSecond * 2 + 2);
        var moved = false;
        for (var tick = 0; tick < capTicks && !moved; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => moved = SEntMan.GetComponent<TransformComponent>(mobUid).ParentUid != _mapUid);
        }

        Assert.That(moved, Is.True, "precondition: the mob was relocated");

        await Server.WaitAssertion(() =>
        {
            var grid = 0;
            var voidCount = 0;
            var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out _, out var meta, out var xform))
            {
                if (meta.EntityPrototype?.ID != _relocationMark.Id)
                    continue;

                if (xform.GridUid == _gridUid)
                    grid++;
                else
                    voidCount++;
            }

            Assert.That(voidCount, Is.EqualTo(1), "the mark of leaving, out in the void");
            Assert.That(grid, Is.EqualTo(1), "and the mark of arriving, in the facility");
        });
    }

    [Test]
    public async Task DecaysOnGrid()
    {
        await OpenRaid();

        EntityUid mobUid = default;
        await Server.WaitPost(() => mobUid = SEntMan.SpawnEntity(Mob, Outside(5)));

        // Out long enough to pick some up, nowhere near enough to be re-localised.
        var exposedTicks = TicksFor(0.7 / _settings.GainPerSecond);
        await Pair.RunTicksSync(exposedTicks);

        var level = 0f;
        await Server.WaitPost(() =>
        {
            level = Level(mobUid);
            SEntMan.System<SharedTransformSystem>().SetCoordinates(mobUid, Inside());
        });

        Assert.That(level, Is.GreaterThan(0f), "precondition: the mob picked up some decoherence outside");

        var capTicks = TicksFor(level / _settings.DecayPerSecond * 2 + 2);
        var falls = 0;
        var gone = false;
        for (var tick = 0; tick < capTicks && !gone; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                gone = !SEntMan.HasComponent<KsRaidDecoherenceComponent>(mobUid);
                if (gone)
                    return;

                var now = Level(mobUid);
                Assert.That(now, Is.LessThanOrEqualTo(level), "decoherence should never grow back inside");
                if (now < level)
                    falls++;

                level = now;
            });
        }

        Assert.That(falls, Is.GreaterThan(1), "decoherence should fall step by step inside");
        Assert.That(gone, Is.True, "and be gone once it reaches nothing");
    }

    [Test]
    public async Task LooseItemOutsideIsLost()
    {
        await OpenRaid();

        EntityUid outsideItemUid = default;
        EntityUid insideItemUid = default;
        EntityUid heldItemUid = default;
        await Server.WaitPost(() =>
        {
            outsideItemUid = SEntMan.SpawnEntity(_item, Outside(5));
            insideItemUid = SEntMan.SpawnAtPosition(_item, Inside());

            var holderUid = SEntMan.SpawnEntity(Mob, Outside(8));
            heldItemUid = SEntMan.SpawnEntity(_item, Outside(8));
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(holderUid, heldItemUid, checkActionBlocker: false), Is.True,
                "precondition: the mob outside holds an item");
        });

        var capTicks = TicksFor(_settings.ItemLossDelay.TotalSeconds * 2 + 1);
        var lost = false;
        for (var tick = 0; tick < capTicks && !lost; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => lost = SEntMan.Deleted(outsideItemUid));
        }

        Assert.That(lost, Is.True, "a loose item in the void should be lost");

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(insideItemUid), Is.False, "the control: an item inside is kept");
            Assert.That(SEntMan.Deleted(heldItemUid), Is.False, "and so is one held by a mob outside");
        });
    }
}
