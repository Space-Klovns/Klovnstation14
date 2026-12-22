using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Population;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Extraction.Npcs;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Every NPC a raid readies (<see cref="KsRaidPopulationSystem.PrepareNpc"/>), whoever placed it, takes the raid's
///         damage multiplier; one that was never readied takes damage as it is.
/// </summary>
public sealed class KsRaidNpcDamageTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    // Upstream's: a plain human, no gear, so both take the same hit before the multiplier.
    private static readonly EntProtoId NpcPrototype = "MobHuman";
    private static readonly ProtoId<DamageTypePrototype> BluntType = "Blunt";

    [Test]
    public async Task ReadiedNpcTakesTheRaidMultiplier()
    {
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;
        await Server.WaitPost(() =>
        {
            var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
            gridUid = MakeGrid(Server.EntMan, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(6, 6)).Owner;
            GiveGravity(Server.EntMan, gridUid);
        });

        EntityUid readiedUid = default;
        EntityUid controlUid = default;
        await Server.WaitPost(() =>
        {
            readiedUid = Server.EntMan.SpawnAttachedTo(NpcPrototype, new EntityCoordinates(gridUid, new Vector2(0f, 0f)));
            controlUid = Server.EntMan.SpawnAttachedTo(NpcPrototype, new EntityCoordinates(gridUid, new Vector2(3f, 0f)));
            Server.System<KsRaidPopulationSystem>().PrepareNpc(readiedUid);

            var damage = new DamageSpecifier(Server.ProtoMan.Index(BluntType), FixedPoint2.New(10));
            var damageableSystem = Server.System<DamageableSystem>();
            damageableSystem.TryChangeDamage(readiedUid, damage);
            damageableSystem.TryChangeDamage(controlUid, damage);
        });

        await Server.WaitAssertion(() =>
        {
            var multiplier = Server.ResolveDependency<IConfigurationManager>().GetCVar(KsCCVars.ExtractionNpcDamageMultiplier)
                             * Server.EntMan.GetComponent<KsRaidNpcDamageComponent>(readiedUid).Multiplier;
            Assert.That(multiplier, Is.Not.EqualTo(1f), "precondition: the multiplier changes something");

            var readiedTotal = (float) Server.System<DamageableSystem>().GetTotalDamage(readiedUid);
            var controlTotal = (float) Server.System<DamageableSystem>().GetTotalDamage(controlUid);
            Assert.That(controlTotal, Is.GreaterThan(0f), "control: the hit landed");
            Assert.That(readiedTotal, Is.EqualTo(controlTotal * multiplier).Within(0.02f), "a readied NPC takes the raid's multiplier");
        });
    }
}
