#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Hive;
using Content.Shared.StatusEffectNew;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestOf(typeof(KsFloodLeadershipSystem))]
public sealed class KsFloodLeadershipTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _combatPrototype = "KsFloodCombat";
    private readonly EntProtoId _severedPrototype = "KsFloodSevered";

    [Test]
    public async Task SecondLossSlowsUntilTheNewRecovery()
    {
        var map = await Pair.CreateTestMap();
        EntityUid formUid = default;
        await Server.WaitPost(() =>
        {
            formUid = SEntMan.SpawnEntity(_combatPrototype, map.GridCoords);
            SEntMan.System<KsFloodLeadershipSystem>().LoseOverseer();
        });
        await RunSeconds(5);
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<KsFloodLeadershipSystem>().LoseOverseer();

            var statusEffectsSystem = SEntMan.System<StatusEffectsSystem>();
            Assert.That(statusEffectsSystem.TryGetTime(formUid, _severedPrototype, out var time), Is.True);
            Assert.That(time.EndEffectTime, Is.EqualTo(SEntMan.System<KsFloodHiveSystem>().GetState().RecoverAt),
                "The slowdown should last as long as the recovery does.");
        });
    }
}
