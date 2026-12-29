#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Particles;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Spawner;
using Content.Shared._KS14.Particles;
using Robust.Shared.Audio.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.OreVent;

/// <summary>
///     An ore vent's telegraph says when its creature comes out, as tgstation's vents do.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPopupOnDespawnSystem))]
public sealed class KsOreVentTelegraphTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    /// <summary>A generous cap on the wait for a telegraph to end, not its length.</summary>
    private const int MaxTelegraphTicks = 1800;

    private static readonly EntProtoId Telegraph = "KsOreVentTelegraphGoliath";
    private static readonly EntProtoId Observer = "MobObserver";
    private static readonly EntProtoId Spawner = "KsOreVentMobSpawnerLava";
    private static readonly ProtoId<KsParticlesPrototype> Smoke = "KsSmokeAsh";

    [Test]
    public async Task TelegraphPopsUpWhenItsCreatureEmerges()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitPost(() =>
        {
            var observerUid = SEntMan.SpawnEntity(Observer, map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, observerUid);
        });

        await RunUntilSynced();

        var expected = Client.ResolveDependency<ILocalizationManager>().GetString("ks-specific-orevent-creature-emerges");
        var popupSystem = CEntMan.System<Content.Client.Popups.PopupSystem>();

        EntityUid telegraphUid = default;
        await Server.WaitPost(() => telegraphUid = SEntMan.SpawnEntity(Telegraph, map.GridCoords));
        await Pair.RunTicksSync(5);
        Assert.That(SEntMan.EntityExists(telegraphUid), "the telegraph ended before the popup could be looked for");

        await Client.WaitAssertion(() =>
        {
            Assert.That(popupSystem.WorldLabels.Select(label => label.Text), Does.Not.Contain(expected),
                "the popup should wait for the creature, not come with the telegraph");
        });

        // The telegraph lasts until its creature comes out.
        for (var tick = 0; tick < MaxTelegraphTicks && SEntMan.EntityExists(telegraphUid); tick++)
            await Pair.RunTicksSync(1);

        Assert.That(SEntMan.EntityExists(telegraphUid), Is.False, "the telegraph never ended");
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            Assert.That(popupSystem.WorldLabels.Select(label => label.Text), Does.Contain(expected),
                "the popup should show once the creature emerges");
        });
    }

    [Test]
    public async Task SpawnerDrillsOncePerWaveNotOncePerTelegraph()
    {
        var map = await Pair.CreateTestMap();

        int AudioCount()
        {
            var count = 0;
            var query = SEntMan.AllEntityQueryEnumerator<AudioComponent>();
            while (query.MoveNext(out _, out _))
                count++;

            return count;
        }

        // A telegraph on its own makes no noise.
        var baseline = 0;
        await Server.WaitPost(() =>
        {
            baseline = AudioCount();
            SEntMan.SpawnEntity(Telegraph, map.GridCoords);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(AudioCount(), Is.EqualTo(baseline), "the telegraph itself should be silent"));

        // The spawner fires on the tick after it is made.
        await Server.WaitPost(() => SEntMan.SpawnEntity(Spawner, map.GridCoords));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(AudioCount(), Is.EqualTo(baseline + 1), "one drilling sound per wave"));
    }

    [Test]
    public async Task SpawnerSmokesForAsLongAsItLasts()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitPost(() =>
        {
            var observerUid = SEntMan.SpawnEntity(Observer, map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, observerUid);
        });

        EntityUid spawner = default;
        await Server.WaitPost(() => spawner = SEntMan.SpawnEntity(Spawner, map.GridCoords));
        await RunUntilSynced();

        var clientSpawner = Pair.ToClientUid(spawner);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetComponent<KsParticleEmitterComponent>(clientSpawner, out var emitterComponent),
                "the client emits from the spawner");
            Assert.That(emitterComponent!.Prototype?.ID, Is.EqualTo(Smoke.Id), "the smoke");
        });

        await Server.WaitPost(() => SEntMan.DeleteEntity(spawner));
        await RunUntilSynced();

        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.EntityExists(clientSpawner), Is.False, "and loses it when the wave ends"));
    }
}
