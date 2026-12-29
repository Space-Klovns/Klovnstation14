#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Server._KS14.Power;
using Content.Server._KS14.Power.Bus;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared._KS14.Power;
using Content.Shared._KS14.Power.Bus;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Power;

/// <summary>
///     The raid's power chain, built by hand from its live prototypes on a strip of floor: generator, HV cable,
///         substation, MV cable, area power receiver, LV cable, bus relay. The relay's bus channel follows the
///         generator's switch, the relay's own switch and the APC breaker within a few ticks both ways, and each cut
///         cable darkens it. The raid's cables and machines do not arc flash, the stock ones still do.
/// </summary>
[TestFixture]
public sealed partial class KsRaidPowerChainTest : GameTest
{
    private static readonly EntProtoId Generator = "KsRaidPlantGeneratorHv";
    private static readonly EntProtoId Substation = "KsRaidSubstation";
    private static readonly EntProtoId Apc = "KsRaidApc";
    private static readonly EntProtoId Relay = "KsRaidBusRelay";
    private static readonly EntProtoId HvCable = "KsRaidCableHv";
    private static readonly EntProtoId MvCable = "KsRaidCableMv";
    private static readonly EntProtoId LvCable = "CableApcExtension";

    /// <summary>
    ///     The channel the relay is put on; not 0, so the test also sees that the plain bus is not what it feeds.
    /// </summary>
    private const int RelayChannel = 3;

    /// <summary>
    ///     The most ticks the relay may take to follow a change. Measured lags are a fraction of this.
    /// </summary>
    private const int MaxLagTicks = 30;

    private const int StartTicks = 120;

    // Tiles along y 0: generator 0, HV on 0-2, substation 2, MV on 2-4, APC 4, LV on 4-6, relay 6.
    private const int SubstationX = 2;
    private const int ApcX = 4;
    private const int RelayX = 6;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestChainHeavyLoad
  components:
  - type: Transform
    anchored: true
  - type: ApcPowerReceiver
    powerLoad: 1
  - type: ExtensionCableReceiver
    receptionRange: 0
";

    private readonly EntProtoId _heavyLoad = "KsTestChainHeavyLoad";

    private sealed class Chain
    {
        public Entity<MapGridComponent> Grid;
        public EntityUid MapUid;
        public EntityUid GeneratorUid;
        public EntityUid SubstationUid;
        public EntityUid ApcUid;
        public EntityUid RelayUid;
        public EntityUid LoadUid;
    }

    /// <summary>
    ///     Builds the chain. With <paramref name="loaded"/> a load on the LV cable draws half of what a tick of the smaller
    ///         battery can pass, so a cut empties the batteries within a few ticks whatever their size: a battery holds its
    ///         charge for as long as the load draws it, and an idle chain on live-sized batteries outlasts the lag limit.
    /// </summary>
    private async Task<Chain> BuildChain(bool loaded = true)
    {
        var testMap = await Pair.CreateTestMap();
        var chain = new Chain { Grid = testMap.Grid, MapUid = testMap.MapUid };

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x <= RelayX + 1; x++)
                mapSystem.SetTile(testMap.Grid, new Vector2i(x, 0), testMap.Tile.Tile);

            // Air, for the fires an arc flash starts.
            var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            mixture.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            mixture.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
            SEntMan.System<AtmosphereSystem>().SetMapAtmosphere(testMap.MapUid, space: false, mixture);
            SEntMan.EnsureComponent<GridAtmosphereComponent>(testMap.Grid.Owner);

            EntityCoordinates At(int x) => mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, 0));

            for (var x = 0; x <= SubstationX; x++)
                SEntMan.SpawnAtPosition(HvCable, At(x));
            for (var x = SubstationX; x <= ApcX; x++)
                SEntMan.SpawnAtPosition(MvCable, At(x));
            for (var x = ApcX; x <= RelayX; x++)
                SEntMan.SpawnAtPosition(LvCable, At(x));

            chain.GeneratorUid = SEntMan.SpawnAtPosition(Generator, At(0));
            chain.SubstationUid = SEntMan.SpawnAtPosition(Substation, At(SubstationX));
            chain.ApcUid = SEntMan.SpawnAtPosition(Apc, At(ApcX));
            chain.RelayUid = SEntMan.SpawnAtPosition(Relay, At(RelayX));
            SEntMan.System<KsPowerBusSystem>().SetChannel((chain.RelayUid, SComp<KsPowerBusSourceComponent>(chain.RelayUid)), RelayChannel);
        });

        if (loaded)
            await AddHalfTickLoad(chain);

        await Pair.RunTicksSync(StartTicks);
        return chain;
    }

    private async Task AddHalfTickLoad(Chain chain)
    {
        await Server.WaitPost(() =>
        {
            var smallest = Math.Min(SComp<BatteryComponent>(chain.SubstationUid).MaxCharge, SComp<BatteryComponent>(chain.ApcUid).MaxCharge);
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var loadUid = SEntMan.SpawnAtPosition(_heavyLoad, mapSystem.GridTileToLocal(chain.Grid.Owner, chain.Grid.Comp, new Vector2i(5, 0)));
            SEntMan.System<SharedPowerReceiverSystem>().SetLoad(loadUid, smallest * Server.Timing.TickRate / 2f);
            chain.LoadUid = loadUid;
        });
    }

    private bool RelayLive(Chain chain)
    {
        return SEntMan.System<KsPowerBusSystem>().IsLive(chain.MapUid, RelayChannel);
    }

    /// <summary>
    ///     Ticks until the relay's channel is <paramref name="live"/>, or -1 if it is not within the limit.
    /// </summary>
    private async Task<int> TicksUntilRelay(Chain chain, bool live, int maxTicks = MaxLagTicks)
    {
        for (var tick = 0; tick <= maxTicks; tick++)
        {
            var now = false;
            await Server.WaitPost(() => now = RelayLive(chain));
            if (now == live)
                return tick;

            await Pair.RunTicksSync(1);
        }

        return -1;
    }

    private async Task AssertFollows(Chain chain, System.Action cause, System.Action undo, string what)
    {
        await Server.WaitPost(cause);
        var down = await TicksUntilRelay(chain, live: false);
        Assert.That(down, Is.GreaterThanOrEqualTo(0), $"the relay should go down within {MaxLagTicks} ticks of {what}");

        await Server.WaitPost(undo);
        var up = await TicksUntilRelay(chain, live: true);
        Assert.That(up, Is.GreaterThanOrEqualTo(0), $"the relay should come back within {MaxLagTicks} ticks of undoing {what}");
        TestContext.Out.WriteLine($"lag: {what}: down {down} ticks, up {up} ticks");
    }

    private EntityUid CableAt(Chain chain, int x, EntProtoId prototype)
    {
        var anchored = SEntMan.System<SharedMapSystem>().GetAnchoredEntitiesEnumerator(chain.Grid.Owner, chain.Grid.Comp, new Vector2i(x, 0));
        while (anchored.MoveNext(out var uid))
        {
            if (SEntMan.GetComponent<MetaDataComponent>(uid.Value).EntityPrototype?.ID == prototype.Id)
                return uid.Value;
        }

        return EntityUid.Invalid;
    }

    /// <summary>
    ///     Each cause is undone, and the relay seen live again, before the next.
    /// </summary>
    [Test]
    public async Task TheRelayStartsLiveAndFollowsEverySwitch()
    {
        var chain = await BuildChain();
        await Server.WaitAssertion(() => Assert.That(RelayLive(chain), Is.True, "the chain should have the relay live"));

        var switchSystem = Server.System<KsPowerSwitchSystem>();
        var apcSystem = Server.System<ApcSystem>();
        await AssertFollows(chain, () => switchSystem.SetOn(chain.GeneratorUid, false), () => switchSystem.SetOn(chain.GeneratorUid, true), "the generator switch");
        await AssertFollows(chain, () => switchSystem.SetOn(chain.RelayUid, false), () => switchSystem.SetOn(chain.RelayUid, true), "the relay switch");
        await AssertFollows(chain, () => apcSystem.ApcToggleBreaker(chain.ApcUid), () => apcSystem.ApcToggleBreaker(chain.ApcUid), "the APC breaker");
    }

    [Test]
    [TestCase(1, "HV")]
    [TestCase(3, "MV")]
    [TestCase(5, "LV")]
    public async Task TheRelayFollowsACutCable(int x, string kind)
    {
        var chain = await BuildChain();
        var prototype = kind switch { "HV" => HvCable, "MV" => MvCable, _ => LvCable };
        await AssertFollows(
            chain,
            () => SEntMan.DeleteEntity(CableAt(chain, x, prototype)),
            () => SEntMan.SpawnAtPosition(prototype, SEntMan.System<SharedMapSystem>().GridTileToLocal(chain.Grid.Owner, chain.Grid.Comp, new Vector2i(x, 0))),
            $"cutting the {kind} cable");
    }

    /// <summary>
    ///     With nothing else on the chain, the relay's own draw still empties the batteries: a sector with nothing running in
    ///         it goes dark too. How long that takes comes from the live batteries and the relay's load.
    /// </summary>
    [Test]
    public async Task AnIdleChainGoesDarkToo()
    {
        var chain = await BuildChain(loaded: false);
        var switchSystem = Server.System<KsPowerSwitchSystem>();
        var maxTicks = 0;
        await Server.WaitAssertion(() =>
        {
            Assert.That(RelayLive(chain), Is.True, "precondition: the relay is live");
            var charge = SComp<BatteryComponent>(chain.SubstationUid).MaxCharge + SComp<BatteryComponent>(chain.ApcUid).MaxCharge;
            var load = SComp<ApcPowerReceiverComponent>(chain.RelayUid).Load;
            Assert.That(load, Is.GreaterThan(0f), "the relay draws no power, so an idle chain never empties");
            maxTicks = (int)(2f * charge / load * Server.Timing.TickRate) + MaxLagTicks;
            switchSystem.SetOn(chain.GeneratorUid, false);
        });

        Assert.That(await TicksUntilRelay(chain, live: false, maxTicks: maxTicks), Is.GreaterThanOrEqualTo(0),
            $"an idle chain should go dark within {maxTicks} ticks of its generator");
        await Server.WaitPost(() => switchSystem.SetOn(chain.GeneratorUid, true));
        Assert.That(await TicksUntilRelay(chain, live: true, maxTicks: maxTicks), Is.GreaterThanOrEqualTo(0), "the relay should come back");
    }

    /// <summary>
    ///     Not a check of the live sizes: the lag of the chain per battery size (substation and APC alike, full), written
    ///         to the test output. A battery holds its charge for as long as the load draws it, so the lag is the
    ///         size over the load. TheRelayStartsLiveAndFollowsEverySwitch checks the live sizes.
    /// </summary>
    [Explicit("A measurement of lag by battery size, not a check of the live sizes.")]
    [TestCase(100f)]
    [TestCase(250f)]
    [TestCase(500f)]
    [TestCase(1000f)]
    [TestCase(2500f)]
    [TestCase(5000f)]
    [TestCase(10000f)]
    public async Task MeasureLagPerBatterySize(float size)
    {
        var chain = await BuildChain(loaded: false);
        var batterySystem = Server.System<SharedBatterySystem>();
        var switchSystem = Server.System<KsPowerSwitchSystem>();
        await Server.WaitPost(() =>
        {
            foreach (var uid in new[] { chain.SubstationUid, chain.ApcUid })
            {
                batterySystem.SetMaxCharge(uid, size);
                batterySystem.SetCharge(uid, size);
            }
        });

        await Pair.RunTicksSync(StartTicks);
        await Server.WaitPost(() => switchSystem.SetOn(chain.GeneratorUid, false));
        var down = await TicksUntilRelay(chain, live: false, maxTicks: 600);
        await Server.WaitPost(() => switchSystem.SetOn(chain.GeneratorUid, true));
        var up = await TicksUntilRelay(chain, live: true, maxTicks: 600);
        TestContext.Out.WriteLine($"LAG size {size} J: down {down} ticks, up {up} ticks");
        Assert.That(down, Is.GreaterThanOrEqualTo(0), "the relay never went down");
        Assert.That(up, Is.GreaterThanOrEqualTo(0), "the relay never came back");
    }

    /// <summary>
    ///     The other side of a small battery: it caps what the chain passes in a tick at its size. With a load on the LV
    ///         cable of half what a tick of the smaller battery can pass, the load and the relay stay powered, and the
    ///         relay still follows the generator switch. The load is derived from the live batteries.
    /// </summary>
    [Test]
    public async Task TheChainPassesALoadOfHalfWhatItsBatteriesCanInATick()
    {
        var chain = await BuildChain();
        var switchSystem = Server.System<KsPowerSwitchSystem>();
        var loadUid = chain.LoadUid;
        await Pair.RunTicksSync(StartTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedPowerReceiverSystem>().IsPowered(loadUid), Is.True, "the load should be powered");
            Assert.That(RelayLive(chain), Is.True, "the relay should stay live under the load");
        });

        await AssertFollows(chain, () => switchSystem.SetOn(chain.GeneratorUid, false), () => switchSystem.SetOn(chain.GeneratorUid, true), "the generator switch under load");
    }
}
