#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.HTN;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: a raid scavenger with a melee weapon and no gun (private module) closes in on a hostile it sees and hits it,
///         through the footsoldier compound's melee branch. The mob, its gear and the weapon are the test's own, on the
///         scavenger's real parent; the HTN root is the module's.
/// </summary>
public sealed class KsRaidMeleeScavengerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // The module's.
    private readonly ProtoId<HTNCompoundPrototype> _scavengerRoot = "KsRaidFootsoldierCompound";

    // Only in this test's [TestPrototypes], so instance fields: the linter checks static ones only.
    private readonly EntProtoId _meleeScavenger = "KsTestRaidMeleeScavenger";
    private readonly EntProtoId _hostile = "KsTestRaidMeleeHostile";

    /// <summary>
    ///     Loaded into this test's pair only after the module check: the scavenger inherits a private module prototype,
    ///         so a static <c>[TestPrototypes]</c> would break the YAML linter when the module is not checked out.
    /// </summary>
    private const string Prototypes = @"
- type: startingGear
  id: KsTestRaidMeleeScavengerGear
  inhand:
  - KsTestRaidMeleeBlade

- type: entity
  parent: BaseItem
  id: KsTestRaidMeleeBlade
  components:
  - type: Item
  - type: MeleeWeapon
    attackRate: 2
    damage:
      types:
        Blunt: 5

- type: entity
  parent: KsMobRaidFootsoldier
  id: KsTestRaidMeleeScavenger
  components:
  - type: Loadout
    prototypes: [ KsTestRaidMeleeScavengerGear ]

- type: entity
  parent: KsSquadTestMobNanoTrasen
  id: KsTestRaidMeleeHostile
  components:
  - type: Injurable
    damageContainer: Biological
";

    private static void LoadPrototypes(IPrototypeManager prototypes)
    {
        var changes = new Dictionary<Type, HashSet<string>>();
        prototypes.LoadString(Prototypes, overwrite: true, changed: changes);
        prototypes.ResolveResults();
        prototypes.ReloadPrototypes(changes);
    }

    [Test]
    public async Task TestMeleeScavengerClosesInAndHitsTheHostile()
    {
        if (!Server.ProtoMan.HasIndex(_scavengerRoot))
            Assert.Ignore("the raid scavengers are in the private _KsModule submodule, which is not present");

        await Server.WaitPost(() => LoadPrototypes(SProtoMan));
        await Client.WaitPost(() => LoadPrototypes(CProtoMan));
        await Pair.RunTicksSync(2);

        var entManager = Server.EntMan;
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, hostileUid = default, scavengerUid = default;

        await Server.WaitPost(() =>
        {
            var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-8, -8), new Vector2i(24, 8)).Owner;
            GiveGravity(entManager, gridUid);
            hostileUid = entManager.SpawnAttachedTo(_hostile, new EntityCoordinates(gridUid, new Vector2(0.5f, 0.5f)));
            scavengerUid = entManager.SpawnAttachedTo(_meleeScavenger, new EntityCoordinates(gridUid, new Vector2(8.5f, 0.5f)));
        });

        var damageableSystem = entManager.System<DamageableSystem>();
        var hurt = FixedPoint2.Zero;
        for (var tick = 0; tick < 600 && hurt == FixedPoint2.Zero; tick += 10)
        {
            await Pair.RunTicksSync(10);
            await Server.WaitPost(() => hurt = damageableSystem.GetTotalDamage(hostileUid));
        }

        Assert.That(hurt, Is.GreaterThan(FixedPoint2.Zero), "the melee scavenger should close in on the hostile and hit it");
    }
}
