#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.TeslaGate;
using Content.Shared._KS14.TeslaGate;
using Content.Shared.Power.EntitySystems;
using NUnit.Framework;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.TeslaGate;

/// <summary>
///     What a tesla gate sounds like: its first zap after being switched or powered on must be heard, as every later one.
///         The gate here is the test's own; the sounds are read back from it.
/// </summary>
[TestFixture]
[TestOf(typeof(TeslaGateSystem))]
public sealed class KsTeslaGateSoundTest : GameTest
{
    private readonly EntProtoId _gate = "KsTestSoundGate";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestSoundGate
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Appearance
  - type: PointLight
    enabled: false
  - type: ApcPowerReceiver
    needsPower: false
  - type: TeslaGate
    enabled: true
    pulseInterval: 1
    shockLength: 0.5
    shockSound:
      path: /Audio/Effects/Lightning/lightningshock.ogg
    startingSound:
      path: /Audio/Effects/poster_being_set.ogg
";

    private int Ticks(TimeSpan duration)
        => (int) Math.Ceiling(duration.TotalSeconds * Server.Timing.TickRate) + 2;

    /// <summary>Every sound played during the ticks, by resolved file name, in the order it began.</summary>
    private async Task<List<string>> Record(int ticks)
    {
        var sounds = new List<string>();
        var seen = new HashSet<EntityUid>();
        for (var i = 0; i < ticks; i++)
        {
            await Server.WaitPost(() =>
            {
                var query = SEntMan.EntityQueryEnumerator<AudioComponent>();
                while (query.MoveNext(out var uid, out var audio))
                {
                    if (seen.Add(uid))
                        sounds.Add(audio.FileName);
                }
            });
            await Pair.RunTicksSync(1);
        }

        return sounds;
    }

    [Test]
    public async Task FirstZapAfterPowerOrTheSwitchComesOnIsHeard()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid gate = default;
        await Server.WaitPost(() =>
        {
            gate = SEntMan.SpawnEntity(_gate, new EntityCoordinates(testMap.Grid.Owner, 0.5f, 0.5f));
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(gate, true);
        });
        await Pair.RunTicksSync(5);

        var gateComponent = SComp<TeslaGateComponent>(gate);
        Assert.That(gateComponent.CurrentlyShocking, Is.False, "precondition: an unpowered gate does not shock");

        await Server.WaitPost(() => SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(gate, false));
        var sounds = await Record(Ticks(gateComponent.PulseInterval * 1.5));

        Assert.That(sounds, Has.Some.Contain("lightningshock"), "the first zap after power came on made no sound");

        await Server.WaitPost(() => SEntMan.System<SharedTeslaGateSystem>().Disable((gate, gateComponent)));
        await Pair.RunTicksSync(Ticks(gateComponent.PulseInterval));
        await WaitOutTheZaps();

        await Server.WaitPost(() => SEntMan.System<SharedTeslaGateSystem>().Enable((gate, gateComponent)));
        sounds = await Record(Ticks(gateComponent.PulseInterval * 1.5));

        Assert.That(sounds, Has.Some.Contain("lightningshock"), "the first zap after the gate was switched on made no sound");
    }

    /// <summary>A zap still playing from before would count as the next one.</summary>
    private async Task WaitOutTheZaps()
    {
        for (var i = 0; i < 30 * Server.Timing.TickRate; i++)
        {
            if (!(await Record(1)).Any(sound => sound.Contains("lightningshock")))
                return;
        }

        Assert.Fail("precondition: the zaps from before the gate was switched off never ended");
    }
}
