#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Robust.Server.Audio;
using Robust.Shared;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.IntegrationTests.Tests._KS14.ZLevel;

/// <summary>
///     A sound on the z-level above is sent to whoever listens under it, for as long as they do.
/// </summary>
/// <remarks>
///     With net.pvs on, which pooled pairs otherwise run without: everything would be sent to everyone.
/// </remarks>
public sealed class KsZLevelAudioPvsTest : KsZLevelTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const float SendRange = 10f;
    private static readonly Vector2 FarAway = new(500f, 0f);

    [Test]
    public async Task TestALoopAboveIsSentOnlyWhileListenedTo()
    {
        await OverrideCVar(Side.Server, CVars.NetPVS, true);
        await OverrideCVar(Side.Server, KsCCVars.ZLevelAudioLeakLevels, 1);
        await OverrideCVar(Side.Server, KsCCVars.ZLevelAudioLeakSendRange, SendRange);

        var stack = await CreateStack();
        var server = Pair.Server;
        var audioSystem = server.System<AudioSystem>();
        var sound = new ResolvedPathSpecifier("/Audio/Effects/Footsteps/hull1.ogg");
        var loop = AudioParams.Default.WithLoop(true);
        EntityUid viewerUid = default, aboveUid = default, farUid = default, filteredUid = default;

        await server.WaitPost(() =>
        {
            viewerUid = server.EntMan.SpawnEntity(null, stack.UnderFloorCoords);
            server.PlayerMan.SetAttachedEntity(Pair.Player!, viewerUid);

            aboveUid = audioSystem.PlayPvs(sound, stack.SupportedCoords, loop)!.Value.Entity;
            farUid = audioSystem.PlayPvs(sound, new EntityCoordinates(stack.UpperMapUid, FarAway), loop)!.Value.Entity;
            filteredUid = audioSystem.PlayStatic(sound, Filter.SinglePlayer(Pair.Player!), stack.SupportedCoords, false, loop)!.Value.Entity;
        });

        Assert.That(await WaitUntilSent(aboveUid, sent: true), Is.True, "a sound right above the listener should reach them");
        Assert.That(await IsSent(farUid), Is.False, "a sound above but out of range should not");

        await server.WaitPost(() => server.System<SharedTransformSystem>()
            .SetMapCoordinates(viewerUid, new MapCoordinates(-FarAway, stack.LowerMapId)));

        Assert.That(await WaitUntilSent(aboveUid, sent: false), Is.True, "a loop is still sent to a listener long gone from under it");
        Assert.That(await IsSent(filteredUid), Is.True, "a sound played to that player alone should still reach them");
    }

    private async Task<bool> WaitUntilSent(EntityUid serverUid, bool sent)
    {
        for (var tick = 0; tick < 120; tick++)
        {
            await Pair.RunTicksSync(1);
            if (await IsSent(serverUid) == sent)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether the client is being sent the entity: leaving PVS detaches one there rather than deleting it.
    /// </summary>
    private async Task<bool> IsSent(EntityUid serverUid)
    {
        var sent = false;
        await Pair.Client.WaitPost(() =>
        {
            var entManager = Pair.Client.EntMan;
            sent = entManager.TryGetEntity(Pair.Server.EntMan.GetNetEntity(serverUid), out var clientUid) &&
                   (entManager.GetComponent<MetaDataComponent>(clientUid.Value).Flags & MetaDataFlags.Detached) == 0;
        });
        return sent;
    }
}
