#nullable enable
using System.Numerics;
using Content.Server.NPC.HTN;
using Content.Server.Humanoid.Systems;
using Content.Shared.Humanoid.Prototypes;
using Content.Server._KS14.NPC.Fairness;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The raid NT paramilitary always on its own plays defensive through the operative's HTN (<c>gun.yml</c>, <c>root.yml</c>,
///         <c>solo.yml</c> of the module), as the scavenger does (<see cref="KsRaidScavengerSoloTest"/>): it does not close in
///         on a hostile it has a line of fire to, and a hostile lost far off it watches for instead of going to look.
///         Live mobs of the module's settings, so that the hooks in the operative's compounds are exercised.
/// </summary>
public sealed class KsRaidOperativeSoloTest : KsRaidSoloTestBase
{
    // The module's.
    private readonly ProtoId<RandomHumanoidSettingsPrototype> _settings = "KsRaidOperativeNtArmedPistol";
    private readonly ProtoId<HTNCompoundPrototype> _operativeRoot = "KsOperativeNtWrapperCombatCompound";

    protected override EntProtoId MobPrototype => default;
    protected override EntProtoId HostilePrototype => SyndicateMob;
    protected override ProtoId<HTNCompoundPrototype> ModuleRoot => _operativeRoot;

    protected override EntityUid SpawnMobUngodded(EntityUid gridUid, float x, float y)
    {
        return Server.EntMan.System<RandomHumanoidSystem>().SpawnRandomHumanoid(_settings, new EntityCoordinates(gridUid, new Vector2(x, y)), "test");
    }

    /// <summary>
    ///     A hostile in sight far off: one always on its own does not walk up to it (it takes cover that keeps a shot).
    /// </summary>
    [Test]
    public async Task TestSoloOperativeDoesNotCloseIn()
    {
        IgnoreWithoutModule();

        var gridUid = await MakeOpenGrid(new Vector2i(-8, -10), new Vector2i(40, 10));
        EntityUid soloUid = default, hostileUid = default;
        await Server.WaitPost(() =>
        {
            // A wall column ending beside the operative: a corner to take cover at.
            for (var y = 1; y <= 7; y++)
                Server.EntMan.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(9.5f, y + 0.5f)));

            hostileUid = SpawnHostile(gridUid, 0.5f, 0.5f);
            soloUid = SpawnMob(gridUid, 7.5f, 0.5f);
            Face(soloUid, hostileUid);
        });

        var log = new PlanLog();
        await Sample(240, (soloUid, log));

        Assert.Multiple(() =>
        {
            Assert.That(log.ClosedIn, Is.False, $"one on its own should not walk up to the hostile\n{log.Text}");
            Assert.That(log.TookCover, Is.True, $"it should have taken cover with a shot\n{log.Text}");
        });
    }

    /// <summary>
    ///     The hostile lost behind a wall, last seen past the check range: the operative watches the way in and does not go to
    ///         look. (Last seen near, it goes and looks: the scavenger's test covers the settings, this the operative's branch.)
    /// </summary>
    [Test]
    public async Task TestSoloOperativeWatchesAFarLostContact()
    {
        IgnoreWithoutModule();

        var gridUid = await MakeOpenGrid(new Vector2i(-8, -10), new Vector2i(40, 10));
        EntityUid hostileUid = default, soloUid = default;
        float checkRange = 0f;
        var wallX = 0f;
        var transformSystem = Server.EntMan.System<SharedTransformSystem>();
        await Server.WaitPost(() =>
        {
            soloUid = SpawnMob(gridUid, 2.5f, 0.5f);
            checkRange = Server.EntMan.GetComponent<KsNpcFairnessComponent>(soloUid).Solo!.CheckRange;

            var hostileX = 2.5f + checkRange + 1.5f; // in its sight: the operatives see less far than the scavengers
            wallX = hostileX + 1f;
            for (var y = -8; y <= 8; y++)
                Server.EntMan.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(wallX, y + 0.5f)));

            hostileUid = SpawnHostile(gridUid, hostileX, 0.5f);
            Face(soloUid, hostileUid);
        });

        await WaitForReaction(soloUid, hostileUid);
        var distanceWhenLost = 0f;
        await Server.WaitPost(() =>
        {
            distanceWhenLost = (transformSystem.GetWorldPosition(soloUid) - transformSystem.GetWorldPosition(hostileUid)).Length();
            transformSystem.SetCoordinates(hostileUid, new EntityCoordinates(gridUid, new Vector2(wallX + 4f, -3.5f)));
        });

        var log = new PlanLog();
        await Sample(300, (soloUid, log));

        if (distanceWhenLost <= checkRange)
            Assert.Inconclusive($"the operative strafed to {distanceWhenLost} tiles from the spot, inside its check range of {checkRange}");

        Assert.Multiple(() =>
        {
            Assert.That(log.Watched, Is.True, $"it should have watched the way in\n{log.Text}");
            Assert.That(log.Searched, Is.False, $"and not gone to look\n{log.Text}");
        });
    }

    /// <summary>
    ///     What it watches is where the hostile it lost was last seen: with its threat snapshot stale (behind it, here), the
    ///         operative's watch still faces the lost contact. (Not red without the root's seeding of the snapshot from the lost
    ///         contact: the operative's combat branches refresh the snapshot until the moment sight is lost, so the stale one
    ///         never survives to the watch. It guards the facing, and the seeding is there for the plan that gets there without one.)
    /// </summary>
    [Test]
    public async Task TestSoloOperativeWatchesWhereTheLostContactWas()
    {
        IgnoreWithoutModule();

        var gridUid = await MakeOpenGrid(new Vector2i(-12, -10), new Vector2i(40, 10));
        EntityUid hostileUid = default, soloUid = default;
        float checkRange = 0f;
        var wallX = 0f;
        var transformSystem = Server.EntMan.System<SharedTransformSystem>();
        await Server.WaitPost(() =>
        {
            soloUid = SpawnMob(gridUid, 2.5f, 0.5f);
            checkRange = Server.EntMan.GetComponent<KsNpcFairnessComponent>(soloUid).Solo!.CheckRange;
            var hostileX = 2.5f + checkRange + 1.5f;
            wallX = hostileX + 1f;
            for (var y = -8; y <= 8; y++)
                Server.EntMan.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(wallX, y + 0.5f)));

            hostileUid = SpawnHostile(gridUid, hostileX, 0.5f);
            Face(soloUid, hostileUid);
        });

        await WaitForReaction(soloUid, hostileUid);
        var lostAt = Vector2.Zero;
        await Server.WaitPost(() =>
        {
            lostAt = transformSystem.GetWorldPosition(hostileUid);
            // A snapshot of the hostile's spot left from earlier: behind the operative.
            Server.EntMan.GetComponent<HTNComponent>(soloUid).Blackboard.SetValue("LastKnownThreatCoordinates",
                new EntityCoordinates(gridUid, new Vector2(-10f, 0.5f)));
            transformSystem.SetCoordinates(hostileUid, new EntityCoordinates(gridUid, new Vector2(wallX + 4f, -3.5f)));
        });

        var log = new PlanLog();
        await Sample(300, (soloUid, log));

        var offBy = Angle.Zero;
        await Server.WaitPost(() =>
        {
            var toLostAt = (lostAt - transformSystem.GetWorldPosition(soloUid)).ToWorldAngle();
            offBy = Angle.ShortestDistance(transformSystem.GetWorldRotation(soloUid), toLostAt).Reduced();
        });

        Assert.Multiple(() =>
        {
            Assert.That(log.Watched, Is.True, $"it should have watched the way in\n{log.Text}");
            Assert.That(Math.Abs(offBy.Degrees), Is.LessThan(60), $"and faced where the hostile was lost, not the stale snapshot\n{log.Text}");
        });
    }
}
