#nullable enable
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using Content.Client._KS14.Particles;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.BloodSpray;
using Content.Shared._KS14.Particles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Particles;

[TestFixture]
public sealed class KsParticleBurstBenchmark : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // Mirrors the prototype ids and amounts of BloodSpraySystem.SpawnSplatterParticles as of this PR; it does not follow them.
    private readonly (ProtoId<KsParticlesPrototype> Prototype, float Amount)[] _effects =
    {
        ("KsBloodSplatterMist", 3f),
        ("KsBloodSplatterSprite", 1f),
        ("KsHeavyHitBloodExplosion", 0.15f),
        ("KsHeavyHitGibSplatter", 0.15f),
    };

    /// <summary>
    ///     Runs <paramref name="timed"/> <paramref name="warmup"/> + <paramref name="samples"/> times, measuring the
    ///         last <paramref name="samples"/>; <paramref name="before"/> and <paramref name="after"/> run around each
    ///         call, outside the measurement.
    /// </summary>
    private static (double Median, double P95, long BytesPerSample) Sample(int warmup, int samples, Action timed, Action? before = null, Action? after = null)
    {
        var times = new double[samples];
        long totalBytes = 0;
        for (var sample = -warmup; sample < samples; sample++)
        {
            before?.Invoke();
            var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            timed();
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
            if (sample >= 0)
            {
                times[sample] = elapsed;
                totalBytes += allocated;
            }

            after?.Invoke();
        }

        Array.Sort(times);
        return (times[samples / 2], times[samples * 95 / 100], totalBytes / samples);
    }

    [Test, Explicit("Sustained headless particle simulation benchmark")]
    public async Task OverlappingBursts()
    {
        var map = await Pair.CreateTestMap();
        await Client.WaitPost(() =>
        {
            var system = CEntMan.System<KsParticlesSystem>();
            var coordinates = map.CGridCoords;
            const int framesPerSecond = 120;
            const int framesPerHit = 6;
            const int samples = 3600;
            var hits = new Queue<EntityUid[]>();
            var frame = -framesPerSecond;
            var peakAlive = 0;

            var result = Sample(framesPerSecond, samples,
                () => system.FrameUpdate(1f / framesPerSecond),
                before: () =>
                {
                    if (frame % framesPerHit != 0)
                        return;

                    // FrameUpdate runs without advancing engine ticks here. Retire emitter entities after one second.
                    if (hits.Count == framesPerSecond / framesPerHit)
                    {
                        foreach (var uid in hits.Dequeue())
                            CEntMan.DeleteEntity(uid);
                    }

                    var entities = new EntityUid[_effects.Length];
                    for (var i = 0; i < entities.Length; i++)
                    {
                        var (prototype, amount) = _effects[i];
                        var uid = system.SpawnLocal(prototype, coordinates, once: true)!.Value;
                        entities[i] = uid;
                        system.SetAmount(uid, amount);
                    }
                    hits.Enqueue(entities);
                },
                after: () =>
                {
                    if (frame >= 0)
                        peakAlive = Math.Max(peakAlive, system.TotalAlive);
                    frame++;
                });

            foreach (var hit in hits)
            foreach (var uid in hit)
                CEntMan.DeleteEntity(uid);

            Assert.That(peakAlive, Is.Positive);
            TestContext.Out.WriteLine($"20 heavy hits/s, 120 frames/s, {peakAlive} peak particles, client simulation only: " +
                $"median {result.Median:F1} µs, p95 {result.P95:F1} µs.");
        });
    }

    [Test, Explicit("Headless particle burst allocation and timing benchmark")]
    public async Task HeavyHitBurst()
    {
        var map = await Pair.CreateTestMap();
        const int samples = 500;
        await Server.WaitPost(() =>
        {
            var system = SEntMan.System<BloodSpraySystem>();
            // Mirrors BloodSpraySystem.SpawnSplatterParticles (private): a rename breaks this, but only when run.
            var spawn = typeof(BloodSpraySystem).GetMethod("SpawnSplatterParticles", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Action<EntityUid, EntityCoordinates, Color, Vector2, float, float>>(system);
            var coordinates = new EntityCoordinates(map.Grid.Owner, Vector2.Zero);
            var entities = new List<EntityUid>();

            var result = Sample(30, samples,
                () => spawn(map.Grid.Owner, coordinates, Color.Red, Vector2.UnitX, 3f, 45f),
                after: () =>
                {
                    var emitters = SEntMan.AllEntityQueryEnumerator<KsParticlesComponent>();
                    while (emitters.MoveNext(out var uid, out _))
                    {
                        if (SEntMan.GetComponent<TransformComponent>(uid).ParentUid == map.Grid.Owner)
                            entities.Add(uid);
                    }

                    Assert.That(entities.Count, Is.EqualTo(_effects.Length));
                    foreach (var uid in entities)
                        SEntMan.DeleteEntity(uid);
                    entities.Clear();
                });

            TestContext.Out.WriteLine($"Server heavy-hit emitters, spawn and configuration: {result.BytesPerSample} bytes/hit; " +
                $"median {result.Median:F1} µs, p95 {result.P95:F1} µs.");
        });

        await Client.WaitPost(() =>
        {
            var system = CEntMan.System<KsParticlesSystem>();
            var coordinates = new EntityCoordinates(map.CMapUid, Vector2.Zero);
            var entities = new EntityUid[_effects.Length];

            var result = Sample(30, samples,
                () =>
                {
                    for (var i = 0; i < entities.Length; i++)
                    {
                        var (prototype, amount) = _effects[i];
                        var uid = system.SpawnLocal(prototype, coordinates, once: true)!.Value;
                        entities[i] = uid;
                        system.SetAmount(uid, amount);
                    }

                    system.FrameUpdate(0.1f);
                },
                after: () =>
                {
                    foreach (var uid in entities)
                        CEntMan.DeleteEntity(uid);
                });

            TestContext.Out.WriteLine($"Four local emitters, spawn and first frame: {result.BytesPerSample} bytes/hit; " +
                $"median {result.Median:F1} µs, p95 {result.P95:F1} µs.");
        });
    }
}
