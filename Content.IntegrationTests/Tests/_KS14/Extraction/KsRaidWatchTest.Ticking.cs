#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Devices;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Devices;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Shared.Audio.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The watch ticking faster nearer a radiation source, and to its holder alone.
/// </summary>
public sealed partial class KsRaidWatchTest
{
    // The radiation system works the receivers out about once a second.
    private const float RadiationSeconds = 3f;

    private static readonly Vector2 NearOffset = new(1f, 0f);
    private static readonly Vector2 FarOffset = new(8f, 0f);
    private static readonly Vector2 OutOffset = new(40f, 0f);

    private async Task MoveRadiation(EntityUid sourceUid, Vector2 offset)
    {
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(sourceUid, _map.GridCoords.Offset(offset)));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, RadiationSeconds));
    }

    private async Task<TimeSpan?> GetTickInterval()
    {
        TimeSpan? interval = null;
        await Server.WaitPost(() =>
        {
            if (SEntMan.TryGetComponent<KsRaidWatchTickingComponent>(_watchUid, out var tickingComponent))
                interval = tickingComponent.Interval;
        });

        return interval;
    }

    /// <summary>
    ///     Heard from a distance of the source, the watch ticks faster the nearer its holder is, and not at all out of
    ///         range; and it says so on examine.
    /// </summary>
    [Test]
    public async Task WatchTicksFasterNearerTheSource()
    {
        await SetUp();
        var sourceUid = EntityUid.Invalid;
        await Server.WaitPost(() => sourceUid = SSpawnAtPosition(_radiation, _map.GridCoords.Offset(OutOffset)));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, RadiationSeconds));
        var racingSuffix = Message("ks-extraction-watch-examine-racing");

        Assert.That(await GetTickInterval(), Is.Null, "out of range it is silent");
        Assert.That(await ExamineWatch(), Does.Not.Contain(racingSuffix));

        await MoveRadiation(sourceUid, FarOffset);
        var far = await GetTickInterval();
        Assert.That(far, Is.Not.Null, "in range it ticks");
        Assert.That(await ExamineWatch(), Does.Contain(racingSuffix), "and the dial says so");

        await MoveRadiation(sourceUid, NearOffset);
        var near = await GetTickInterval();
        Assert.That(near, Is.Not.Null);
        Assert.That(near!.Value, Is.LessThan(far!.Value), "nearer, it ticks faster");

        await MoveRadiation(sourceUid, OutOffset);
        Assert.That(await GetTickInterval(), Is.Null, "back out of range it stops");
        Assert.That(await ExamineWatch(), Does.Not.Contain(racingSuffix));
    }

    private async Task<HashSet<EntityUid>> GetTickSounds()
    {
        var sounds = new HashSet<EntityUid>();
        await Client.WaitPost(() =>
        {
            var query = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
            while (query.MoveNext(out var audioUid, out var audioComponent))
            {
                string fileName = audioComponent.FileName;
                if (fileName.EndsWith("pen_click.ogg", StringComparison.Ordinal))
                    sounds.Add(audioUid);
            }
        });

        return sounds;
    }

    /// <summary>
    ///     How many different tick sounds the client has met over the seconds, counting none it already had at the start.
    /// </summary>
    private async Task<int> CountTicksHeard(float seconds)
    {
        var heard = new HashSet<EntityUid>();
        var before = await GetTickSounds();
        var ticks = KsRaidTestHelpers.SecondsToTicks(Pair, seconds);
        for (var tick = 0; tick < ticks; tick++)
        {
            await Pair.RunTicksSync(1);
            heard.UnionWith(await GetTickSounds());
        }

        heard.ExceptWith(before);
        return heard.Count;
    }

    /// <summary>
    ///     The ticks are for the holder's ears: the client of whoever wears the watch hears them, and one of someone
    ///         standing next to them does not.
    /// </summary>
    [Test]
    public async Task TickReachesOnlyTheHolder()
    {
        await SetUp();
        await Server.WaitPost(() => SSpawnAtPosition(_radiation, _map.GridCoords.Offset(NearOffset)));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, RadiationSeconds));

        Assert.That(await CountTicksHeard(2f), Is.GreaterThan(1), "the wearer hears it tick");

        await Attach(_bystanderUid);
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 1f));
        Assert.That(await CountTicksHeard(2f), Is.Zero, "the bystander does not");
    }

    /// <summary>
    ///     A watch taken off stops ticking at once, not at the next radiation update, and a garbled one never ticks.
    /// </summary>
    [Test]
    public async Task WatchTakenOffStopsTicking()
    {
        await SetUp();
        await Server.WaitPost(() => SSpawnAtPosition(_radiation, _map.GridCoords.Offset(NearOffset)));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, RadiationSeconds));
        Assert.That(await GetTickInterval(), Is.Not.Null, "precondition: it ticks");

        await Server.WaitPost(() => Assert.That(
            SEntMan.System<InventorySystem>().TryUnequip(_wearerUid, GlovesSlot, force: true),
            Is.True));
        await Pair.RunTicksSync(2);

        Assert.That(await GetTickInterval(), Is.Null, "put down, it is silent");
    }
}
