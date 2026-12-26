#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Clothing.Systems;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Outfit;

/// <summary>
///     Every outfit the Set Outfit menu offers, twice over, on a player whose client is watching.
/// </summary>
[TestFixture]
[TestOf(typeof(OutfitSystem))]
public sealed class KsSetOutfitSweepTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";

    [Test]
    public async Task EveryOutfitLeavesTheTargetInPlace()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid mobUid = default;
        await Server.WaitPost(() =>
        {
            mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, mobUid);
        });
        await Pair.RunTicksSync(5);
        var clientMobUid = ToClientUid(mobUid);

        var gears = GetMenuGears();
        Assert.That(gears, Is.Not.Empty);
        foreach (var gear in gears)
        {
            for (var i = 0; i < 2; i++)
            {
                await Server.WaitAssertion(() =>
                    Assert.That(SEntMan.System<OutfitSystem>().SetOutfit(mobUid, gear), $"{gear} can be set"));
                await Pair.RunTicksSync(3);
                await Server.WaitAssertion(() =>
                {
                    Assert.That(SEntMan.EntityExists(mobUid), $"{gear} deleted its target on the server");
                    Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(mobUid), $"{gear} took the player out of its body");
                });
                await Client.WaitAssertion(() =>
                {
                    Assert.That(CEntMan.EntityExists(clientMobUid), $"{gear} deleted its target on the client");
                    Assert.That(Client.Session?.AttachedEntity, Is.EqualTo(clientMobUid), $"{gear} took the client out of its body");
                });
            }

            // What came off would pile up, and slow down every outfit after it.
            await Server.WaitPost(() => DeleteFloorItems(mobUid));
        }
    }

    /// <summary>
    ///     The same set the menu lists: all of them but those that belong to a loadout.
    /// </summary>
    private List<string> GetMenuGears()
    {
        var loadoutGears = SProtoMan.EnumeratePrototypes<LoadoutPrototype>().Select(loadout => loadout.StartingGear?.Id).ToHashSet();
        return SProtoMan.EnumeratePrototypes<StartingGearPrototype>()
            .Select(gear => gear.ID)
            .Where(gearId => !loadoutGears.Contains(gearId) && !Pair.IsTestPrototype<StartingGearPrototype>(gearId))
            .Order()
            .ToList();
    }

    private void DeleteFloorItems(EntityUid mobUid)
    {
        var mobTransform = SEntMan.GetComponent<TransformComponent>(mobUid);
        var children = SEntMan.GetComponent<TransformComponent>(mobTransform.ParentUid).ChildEnumerator;
        var floorUids = new List<EntityUid>();
        while (children.MoveNext(out var childUid))
        {
            if (childUid != mobUid && SEntMan.HasComponent<Content.Shared.Item.ItemComponent>(childUid))
                floorUids.Add(childUid);
        }

        foreach (var floorUid in floorUids)
        {
            SEntMan.DeleteEntity(floorUid);
        }
    }
}
