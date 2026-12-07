#nullable enable
using System.Linq;
using Content.Server._KS14.Procedural;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Power.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenNodeScopeTests
{
    [Test]
    public async Task LivePowerWatcherSamplesNativeDeliveryAndRejectsIncorrectProvider()
    {
        (MapId Map, EntityUid Grid, EntityUid[] Members) scene = (default, default, []);
        KsProcgenLivePowerResult? observed = null;
        KsProcgenLivePowerTarget target = null!;
        try
        {
            await AssertOnServer(() =>
            {
                scene = PowerScene();
                var receiver = scene.Members.Last();
                var provider = SEntMan.GetComponent<ExtensionCableReceiverComponent>(receiver).Provider!.Value.Owner;
                target = new(receiver, provider, 5, scene.Members[0]);
                var supply = SEntMan.GetComponent<PowerSupplierComponent>(scene.Members[0]);
                supply.MaxSupply = 100_000;
                supply.SupplyRampTolerance = supply.MaxSupply;
                supply.Enabled = true;
                var batteries = Server.System<BatterySystem>();
                foreach (var uid in new[] { scene.Members[3], scene.Members[6] })
                    batteries.SetCharge((uid, SEntMan.GetComponent<BatteryComponent>(uid)), 0);
                SEntMan.GetComponent<ApcPowerReceiverComponent>(receiver).Load = target.MinimumWatts;

                var watches = Server.System<KsProcgenLivePowerSystem>();
                Assert.That(watches.TryStart(null, scene.Grid, [target], 20, 4, result => observed = result, out var issue), Is.False);
                Assert.That(issue, Is.EqualTo("LivePowerRunningGridRequired"));
                Server.System<SharedMapSystem>().SetPaused(scene.Map, false);
                Assert.That(watches.TryStart(null, scene.Grid, [target], 20, 4, result => observed = result, out issue), Is.True, issue);
            });

            await Pair.RunTicksSync(27);
            await AssertOnServer(() =>
            {
                Assert.That(observed, Is.Not.Null);
                Assert.That(observed!.IssueCode, Is.Null);
                Assert.That(observed.AllLoadsMet, Is.True);
                Assert.That(observed.Samples, Is.EqualTo(4));
                Assert.That(observed.LastSample!.Value.Value - observed.FirstSample!.Value.Value, Is.EqualTo(3));
                Assert.That(observed.Deliveries.Single().LowestWatts, Is.EqualTo(5).Within(0.001));
                var source = observed.Deliveries.Single().SourceWindow;
                Assert.That(source, Is.Not.Null);
                Assert.That(source!.Apc, Is.EqualTo(scene.Members[6]));
                Assert.That(source.Substation, Is.EqualTo(scene.Members[3]));
                Assert.That(source.SourceJoules, Is.Positive);
                Assert.That(source.SourceSustained, Is.True, source.ToString());

                SEntMan.GetComponent<PowerSupplierComponent>(scene.Members[0]).Enabled = false;
                observed = null;
                Assert.That(Server.System<KsProcgenLivePowerSystem>().TryStart(null, scene.Grid,
                    [target], 0, 2, result => observed = result, out var issue), Is.True, issue);
            });

            await Pair.RunTicksSync(3);
            await AssertOnServer(() =>
            {
                Assert.That(observed!.IssueCode, Is.Null);
                Assert.That(observed.AllLoadsMet, Is.True, "Converter reserve still powers the receiver.");
                var source = observed.Deliveries.Single().SourceWindow!;
                Assert.That(source.SourceJoules, Is.Zero);
                Assert.That(source.SourceSustained, Is.False);
                Assert.That(source.SubstationFlowJoules, Is.Negative);

                observed = null;
                Assert.That(Server.System<KsProcgenLivePowerSystem>().TryStart(null, scene.Grid,
                    [target with { MinimumWatts = 10, Source = null }], 0, 2,
                    result => observed = result, out var issue), Is.True, issue);
            });

            await Pair.RunTicksSync(3);
            await AssertOnServer(() =>
            {
                Assert.That(observed!.IssueCode, Is.Null);
                Assert.That(observed.AllLoadsMet, Is.False);
                Assert.That(observed.Deliveries.Single().UnmetSamples, Is.EqualTo(2));
                Assert.That(SEntMan.GetComponent<ApcPowerReceiverComponent>(target.Receiver).Load, Is.EqualTo(5));

                var other = scene.Members.Skip(7).Take(2).Single(uid => uid != target.Provider);
                observed = null;
                Assert.That(Server.System<KsProcgenLivePowerSystem>().TryStart(null, scene.Grid,
                    [target with { Provider = other, Source = null }], 0, 1, result => observed = result, out var issue), Is.True, issue);
            });

            await Pair.RunTicksSync(2);
            await AssertOnServer(() =>
            {
                Assert.That(observed!.IssueCode, Is.EqualTo("LivePowerProviderDrift"));
                Assert.That(observed.Samples, Is.Zero);
                Assert.That(observed.Deliveries.Single().LowestWatts, Is.Null);
            });
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                Server.System<KsProcgenLivePowerSystem>().Cancel(null);
                if (scene.Members.Length != 0)
                    Server.System<SharedMapSystem>().DeleteMap(scene.Map);
            });
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task HostedTrialRunsOnlyItsDetachedMapAndRetiresTheWholeScene(bool cancel)
    {
        (MapId Map, EntityUid Grid, EntityUid[] Members) scene = (default, default, []);
        (MapId Map, EntityUid Grid, EntityUid[] Members) original = (default, default, []);
        KsProcgenHostedPowerResult? observed = null;
        var rechecks = 0;
        var lightingAttempts = 0;
        try
        {
            await AssertOnServer(() =>
            {
                var before = SEntMan.GetEntities().ToHashSet();
                scene = PowerScene();
                var allocations = SEntMan.GetEntities().Where(uid => !before.Contains(uid)).ToArray();
                original = PowerScene();
                var source = scene.Members[0];
                var supplier = SEntMan.GetComponent<PowerSupplierComponent>(source);
                supplier.MaxSupply = 100_000;
                supplier.SupplyRampTolerance = supplier.MaxSupply;
                supplier.Enabled = true;
                var receiver = scene.Members.Last();
                var port = SEntMan.GetComponent<ExtensionCableReceiverComponent>(receiver).Provider!.Value.Owner;
                SEntMan.GetComponent<ApcPowerReceiverComponent>(receiver).Load = 5;
                var batteries = Server.System<BatterySystem>();
                foreach (var uid in new[] { scene.Members[3], scene.Members[6] })
                    batteries.SetCharge((uid, SEntMan.GetComponent<BatteryComponent>(uid)), 0);
                var maps = Server.System<SharedMapSystem>();
                Assert.That(maps.TryGetMap(scene.Map, out var root), Is.True);
                var trial = new KsProcgenHostedPowerTrial(source)
                {
                    Scene = new(scene.Map, root!.Value, scene.Grid, "HostedRuntime",
                        allocations,
                        [new(receiver, port, 5, source)], 20, 4,
                        RecheckSource: () =>
                        {
                            rechecks++;
                            Assert.That(maps.TryGetMap(scene.Map, out _), Is.False);
                            Assert.That(maps.IsPaused(original.Map), Is.True);
                            return null;
                        },
                        MeasureLighting: () => ++lightingAttempts == 1
                            ? new(4, 3, 1, 1, 1, 0, null, [new("test", 4, 3, 2)], 1, 1)
                            : new(0, 0, 1, 0, 0, 0, "HostedLightSampleBudget", [])),
                };
                Assert.That(Server.System<KsProcgenHostedPowerRunSystem>().TryStart(null, trial,
                    result => observed = result, out var issue), Is.True, issue);
                Assert.That(trial.Scene, Is.Null, "The map now belongs to the running trial.");
                Assert.That(maps.IsPaused(original.Map), Is.True);
                Assert.That(maps.IsPaused(scene.Map), Is.False);
                Assert.That(Server.System<KsProcgenLivePowerSystem>().Cancel(null), Is.False);
                if (cancel)
                    Assert.That(Server.System<KsProcgenHostedPowerRunSystem>().Cancel(null), Is.True);
            });
            await Pair.RunTicksSync(27);
            await AssertOnServer(() =>
            {
                Assert.That(observed, Is.Not.Null);
                if (cancel)
                {
                    Assert.That(observed!.IssueCode, Is.EqualTo("HostedPowerTrialCancelled"));
                    Assert.That(observed.Observation, Is.Null);
                    Assert.That(rechecks, Is.Zero);
                    Assert.That(lightingAttempts, Is.Zero);
                    Assert.That(observed.Lighting, Is.Null);
                }
                else
                {
                    Assert.That(observed!.IssueCode, Is.Null);
                    Assert.That(observed.Observation!.Samples, Is.EqualTo(4));
                    Assert.That(observed.Observation.Deliveries.Single().SourceWindow!.SourceSustained, Is.True);
                    Assert.That(rechecks, Is.EqualTo(1));
                    Assert.That(lightingAttempts, Is.EqualTo(2));
                    var lighting = observed.Lighting!;
                    Assert.That(lighting.IssueCode, Is.EqualTo("HostedLightSampleBudget"));
                    Assert.That(lighting.Samples, Is.EqualTo(1));
                    Assert.That(lighting.SamplesMeetingTargets, Is.EqualTo(1));
                    Assert.That(lighting.Latest.RoomCoverage.Single().LitCells, Is.EqualTo(3));
                }
                var maps = Server.System<SharedMapSystem>();
                Assert.That(maps.TryGetMap(scene.Map, out _), Is.False);
                Assert.That(scene.Members.Any(SEntMan.EntityExists), Is.False);
                Assert.That(maps.IsPaused(original.Map), Is.True);
                Assert.That(original.Members.All(SEntMan.EntityExists), Is.True);
            });
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                Server.System<KsProcgenHostedPowerRunSystem>().Cancel(null);
                var maps = Server.System<SharedMapSystem>();
                if (scene.Members.Length != 0 && maps.TryGetMap(scene.Map, out _))
                    maps.DeleteMap(scene.Map);
                if (original.Members.Length != 0 && maps.TryGetMap(original.Map, out _))
                    maps.DeleteMap(original.Map);
            });
        }
    }

}
