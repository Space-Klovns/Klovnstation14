#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Perception;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.NPC;
using Content.Shared.Inventory;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: the raid's NanoTrasen paramilitary are set up as their comments say. They notice a hostile within their
///         <c>VisionRadius</c> and not beyond it, and that radius keeps them from noticing a player from off the side of
///         the player's screen; and every spare magazine the pistol troopers' gear packs ends up in their bag. The module's
///         data is not static, so the YAML linter does not demand it of public checkouts; without the module the tests
///         are ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidNtOperativeContentTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    /// <summary>
    ///     Half the long side of the smallest screen a player has, in tiles (21 tiles wide): a hostile further than this
    ///         to the side of the player is off their screen.
    /// </summary>
    private const float HalfScreenWidth = 10.5f;

    private const string VisionRadiusKey = "VisionRadius";

    // The module's: instance fields, as the YAML linter checks only static ids.
    private readonly EntProtoId _moduleRule = "KsExtractionRule";
    private readonly ProtoId<NpcFactionPrototype> _contractor = "KsContractor";
    private readonly ProtoId<NpcFactionPrototype> _nanoTrasenOperative = "KsNanoTrasenOperative";
    private readonly ProtoId<StartingGearPrototype> _pistolGear = "KsRaidOperativeNtPistolGear";

    private readonly EntProtoId[] _pistolTroopers =
    [
        "KsRaidSpawnerOperativeNtArmedPistol",
        "KsRaidSpawnerOperativeNtCorePistol",
        "KsRaidSpawnerOperativeNtTechnician",
    ];

    private static readonly EntProtoId TargetPrototype = "MobHuman";

    /// <summary>
    ///     Every NanoTrasen NPC the raids place notices a hostile a tile inside its <c>VisionRadius</c> and not one a tile
    ///         beyond it, and that radius is no more than half a screen's width.
    /// </summary>
    [Test]
    public async Task TestRaidNtDoNotNoticeFromOffScreen()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore("The raid's NPCs are module data and the module is not here.");
            return;
        }

        var checkedNanoTrasen = 0;
        foreach (var npc in GetRaidNpcs())
        {
            var (npcUid, _) = await SpawnScene(npc, distance: null);
            if (!SEntMan.System<NpcFactionSystem>().IsMember(npcUid, _nanoTrasenOperative))
                continue;

            checkedNanoTrasen++;
            var visionRadius = SEntMan.GetComponent<HTNComponent>(npcUid).Blackboard.GetValueOrDefault<float>(VisionRadiusKey, SEntMan);

            Assert.Multiple(() =>
            {
                Assert.That(visionRadius, Is.GreaterThan(1f), $"{npc.Id}: has no sight range to test");
                Assert.That(visionRadius, Is.LessThanOrEqualTo(HalfScreenWidth),
                    $"{npc.Id}: sees {visionRadius} tiles, further than a player sees to the side ({HalfScreenWidth})");
            });

            Assert.That(await Sees(npc, visionRadius - 1f), Is.True, $"{npc.Id}: should notice a hostile a tile inside its sight range {visionRadius}");
            Assert.That(await Sees(npc, visionRadius + 1f), Is.False, $"{npc.Id}: should not notice a hostile a tile beyond its sight range {visionRadius}");
        }

        Assert.That(checkedNanoTrasen, Is.GreaterThan(0), "the module's raids place no NanoTrasen paramilitary");
    }

    /// <summary>
    ///     Each pistol trooper ends up with every magazine its gear packs in its bag, none left on the floor for want of
    ///         room, and one in its gun.
    /// </summary>
    [Test]
    public async Task TestPistolTroopersCarryEveryMagazineTheirGearPacks()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore("The raid's NPCs are module data and the module is not here.");
            return;
        }

        var gear = SProtoMan.Index(_pistolGear);
        Assert.That(gear.Storage.TryGetValue("back", out var packed), Is.True, $"{_pistolGear.Id} packs nothing in the bag");
        var packedMagazines = packed!.Count(item => SProtoMan.Index(item).HasComp<BallisticAmmoProviderComponent>(SEntMan.ComponentFactory));
        Assert.That(packedMagazines, Is.GreaterThan(0), $"{_pistolGear.Id} packs no magazine");

        foreach (var trooper in _pistolTroopers)
        {
            var (npcUid, _) = await SpawnScene(trooper, distance: null);

            await Server.WaitAssertion(() =>
            {
                var inventorySystem = SEntMan.System<InventorySystem>();
                Assert.That(inventorySystem.TryGetSlotEntity(npcUid, "back", out var backUid), Is.True, $"{trooper.Id}: has no bag");
                var bagMagazines = SEntMan.GetComponent<StorageComponent>(backUid!.Value).Container.ContainedEntities
                    .Count(itemUid => SEntMan.HasComponent<BallisticAmmoProviderComponent>(itemUid));

                var gunHasMagazine = SEntMan.System<Content.Shared.Weapons.Ranged.Systems.SharedGunSystem>().TryGetGun(npcUid, out var gunEntity) &&
                    SEntMan.System<Robust.Shared.Containers.SharedContainerSystem>().TryGetContainer(gunEntity.Owner, "gun_magazine", out var magazineContainer) &&
                    magazineContainer.ContainedEntities.Count == 1;

                // Anything the bag had no room for is left where the trooper was made, on its own map.
                var mapUid = SEntMan.GetComponent<TransformComponent>(npcUid).MapUid;
                var loose = 0;
                var query = SEntMan.AllEntityQueryEnumerator<BallisticAmmoProviderComponent, TransformComponent>();
                while (query.MoveNext(out var uid, out _, out var transformComponent))
                {
                    if (transformComponent.MapUid == mapUid && transformComponent.ParentUid == transformComponent.GridUid)
                        loose++;
                }

                Assert.Multiple(() =>
                {
                    Assert.That(bagMagazines, Is.EqualTo(packedMagazines),
                        $"{trooper.Id}: its gear packs {packedMagazines} magazines, and its bag holds {bagMagazines}");
                    Assert.That(loose, Is.Zero, $"{trooper.Id}: {loose} magazines were left on the floor");
                    Assert.That(gunHasMagazine, $"{trooper.Id}: should hold a gun with a magazine in it");
                });
            });
        }
    }

    /// <summary>
    ///     Every NPC the module's raids place, found through the rule's themes.
    /// </summary>
    private List<EntProtoId> GetRaidNpcs()
    {
        Assert.That(SProtoMan.Index(_moduleRule).TryGetComponent<KsExtractionRuleComponent>(out var moduleRule, SEntMan.ComponentFactory), Is.True);
        var raidNpcs = new List<EntProtoId>();
        foreach (var raid in moduleRule!.Raids)
        {
            foreach (var themeId in raid.Themes)
            {
                foreach (var entry in SProtoMan.Index(themeId).Zones.SelectMany(zone => zone.Npcs))
                {
                    if (!raidNpcs.Contains(entry.Entity))
                        raidNpcs.Add(entry.Entity);
                }
            }
        }

        Assert.That(raidNpcs, Is.Not.Empty, "the module's raids place no NPC");
        return raidNpcs;
    }

    /// <summary>
    ///     A map of its own with the NPC at the origin, asleep so nothing moves, and, if <paramref name="distance"/> is
    ///         given, a hostile that far east of it. Returns the NPC (what a spawner made) and the hostile.
    /// </summary>
    private async Task<(EntityUid NpcUid, EntityUid TargetUid)> SpawnScene(EntProtoId npc, float? distance)
    {
        var map = await Pair.CreateTestMap();
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        EntityUid targetUid = default;
        await Server.WaitPost(() =>
        {
            var gridUid = MakeGrid(SEntMan, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-4, -4), new Vector2i(30, 4)).Owner;
            SEntMan.SpawnEntity(npc, new EntityCoordinates(gridUid, new Vector2(0.5f, 0.5f)));

            if (distance is not { } targetDistance)
                return;

            targetUid = SEntMan.SpawnEntity(TargetPrototype, new EntityCoordinates(gridUid, new Vector2(0.5f + targetDistance, 0.5f)));
            var factionSystem = SEntMan.System<NpcFactionSystem>();
            factionSystem.ClearFactions(targetUid);
            factionSystem.AddFaction(targetUid, _contractor);
        });

        // A spawner makes its mob on the next tick.
        await Pair.RunTicksSync(10);

        EntityUid npcUid = default;
        await Server.WaitPost(() =>
        {
            var query = SEntMan.AllEntityQueryEnumerator<HTNComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.MapUid == map.MapUid)
                    npcUid = uid;
            }

            Assert.That(npcUid, Is.Not.EqualTo(default(EntityUid)), $"{npc.Id} made no NPC");
            SEntMan.System<NPCSystem>().SleepNPC(npcUid);
        });

        return (npcUid, targetUid);
    }

    private async Task<bool> Sees(EntProtoId npc, float distance)
    {
        var (npcUid, targetUid) = await SpawnScene(npc, distance);
        var sees = false;
        await Server.WaitPost(() =>
        {
            var perceptionSystem = SEntMan.System<NpcPerceptionSystem>();
            perceptionSystem.UpdateNow(npcUid);
            sees = perceptionSystem.TryGetContact(npcUid, targetUid, out var contact) && contact.State == NpcContactState.Visible;
        });

        return sees;
    }
}
