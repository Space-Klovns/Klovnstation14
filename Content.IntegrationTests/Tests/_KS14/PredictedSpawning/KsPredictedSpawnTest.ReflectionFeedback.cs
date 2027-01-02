#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.PredictedSpawning;
using Content.Client.Popups;
using Content.Shared._KS14.PredictedSpawning;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Reflect;
using Robust.Client.GameObjects;
using Robust.Shared;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.PredictedSpawning;

/// <summary>
///     What the shooter is shown of their own shot's reflections: each one once, and one bullet throughout.
/// </summary>
public sealed partial class KsPredictedSpawnTest
{
    /// <summary>
    ///     Everything the shooter's client has shown of reflections since it was made, and where their bullet was each tick.
    /// </summary>
    private sealed class ReflectionWatch
    {
        public readonly Dictionary<object, int> PopupRepeats = new();
        public readonly HashSet<EntityUid> Sounds = new();
        public readonly List<int> VisibleBullets = new();
        public float LongestStep;
        public int ServerReflections;
        public int KeptReflections;

        private Vector2? _lastPosition;

        public int Popups => PopupRepeats.Values.Sum();

        /// <summary>
        ///     From the first tick the bullet is seen to the last.
        /// </summary>
        public List<int> Seen => VisibleBullets.SkipWhile(count => count == 0).Reverse().SkipWhile(count => count == 0).ToList();

        public void AddPosition(Vector2? position)
        {
            if (position is { } there && _lastPosition is { } last)
                LongestStep = MathF.Max(LongestStep, Vector2.Distance(there, last));

            _lastPosition = position;
        }
    }

    private async Task<(NetEntity Gun, Vector2 Position, float StepLength)> PrepareReflectedShot(int tickBias)
    {
        var clientConfigurationManager = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => clientConfigurationManager.SetCVar(CVars.NetPredictTickBias, tickBias));

        var gunNetEntity = await PrepareGun();
        var position = Vector2.Zero;
        var stepLength = 0f;
        await Server.WaitPost(() =>
        {
            position = SEntMan.System<SharedTransformSystem>().GetWorldPosition(SPlayer);
            stepLength = SEntMan.GetComponent<GunComponent>(SEntMan.GetEntity(gunNetEntity)).ProjectileSpeedModified * TickPeriod;
        });
        return (gunNetEntity, position, stepLength);
    }

    private EntityUid SpawnReflector(Vector2 position)
    {
        return SEntMan.SpawnEntity(_testReflector, new MapCoordinates(position, MapData.MapId));
    }

    private async Task WatchTick(ReflectionWatch watch)
    {
        await RunTicks(1);
        await Server.WaitPost(() =>
        {
            var enumerator = SEntMan.EntityQueryEnumerator<KsPredictedSpawnComponent, ProjectileComponent>();
            while (enumerator.MoveNext(out _, out var predictedSpawnComponent, out _))
            {
                watch.ServerReflections = Math.Max(watch.ServerReflections, predictedSpawnComponent.Reflections);
            }
        });
        await Client.WaitPost(() =>
        {
            var text = Client.ResolveDependency<ILocalizationManager>().GetString("reflect-shot");
            foreach (var label in Client.System<PopupSystem>().WorldLabels.Where(label => label.Text.Contains(text)))
            {
                watch.PopupRepeats[label] = label.Repeats;
            }

            var sound = ((SoundPathSpecifier)new ReflectComponent().SoundOnReflect!).Path.ToString();
            var audioEnumerator = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
            while (audioEnumerator.MoveNext(out var audioUid, out var audioComponent))
            {
                var fileName = audioComponent.FileName;
                if (fileName == sound)
                    watch.Sounds.Add(audioUid);
            }

            if (TryGetKeptCopy() is { } keptUid)
                watch.KeptReflections = Math.Max(watch.KeptReflections, CEntMan.GetComponent<KsPredictedSpawnComponent>(keptUid).Reflections);

            watch.VisibleBullets.Add(CountVisibleBullets());
            watch.AddPosition(FindVisibleBulletPosition());
        });
    }

    private Vector2? FindVisibleBulletPosition()
    {
        var enumerator = CEntMan.EntityQueryEnumerator<ProjectileComponent, SpriteComponent, TransformComponent>();
        while (enumerator.MoveNext(out var uid, out _, out var spriteComponent, out var transformComponent))
        {
            if (spriteComponent.Visible && transformComponent.MapID == MapId)
                return CEntMan.System<SharedTransformSystem>().GetWorldPosition(uid);
        }

        return null;
    }

    private static void AssertOneBulletThroughout(ReflectionWatch watch)
    {
        Assert.That(watch.Seen, Is.Not.Empty.And.All.EqualTo(1), $"the shooter did not see one bullet throughout: {string.Join(", ", watch.VisibleBullets)}");
    }

    /// <summary>
    ///     A shot sent straight back at its shooter, off one wall, or where two meet: it overlaps both, and is turned away by
    ///         them as one. The bullet neither doubles nor jumps back to fly the same way again.
    /// </summary>
    [Test]
    public async Task ShotSentBackIsShownReflectedOnce([Values(2, ReflectionTickBias)] int tickBias, [Values] bool atSeam)
    {
        var (gunNetEntity, shooterPosition, stepLength) = await PrepareReflectedShot(tickBias);
        await Server.WaitPost(() =>
        {
            var wallPosition = shooterPosition + new Vector2(12f * stepLength, 0f);
            if (!atSeam)
            {
                SpawnReflector(wallPosition);
                return;
            }

            SpawnReflector(wallPosition + new Vector2(0f, 0.5f));
            SpawnReflector(wallPosition - new Vector2(0f, 0.5f));
        });
        await RunTicks(tickBias + 2);

        var watch = new ReflectionWatch();
        await Shoot(gunNetEntity, shooterPosition + new Vector2(100f * stepLength, 0f));
        for (var tick = 0; tick < 90; tick++)
        {
            await WatchTick(watch);
        }

        Assert.That(watch.ServerReflections, Is.GreaterThan(0), "precondition: the server's bullet was reflected");
        Assert.Multiple(() =>
        {
            Assert.That(watch.ServerReflections, Is.EqualTo(1), "what stands beside the reflector turned the bullet round again");
            Assert.That(watch.Popups, Is.EqualTo(1), "the shooter was not shown one popup");
            Assert.That(watch.Sounds, Has.Count.EqualTo(1), "the shooter was not played one sound");
            AssertOneBulletThroughout(watch);
            Assert.That(watch.LongestStep, Is.LessThan(2.5f * stepLength), "the bullet the shooter sees jumped");
        });
    }

    /// <summary>
    ///     A shot bounced back and forth between two walls: every one of its reflections is shown, and once.
    /// </summary>
    [Test]
    public async Task ShotReflectedAgainAndAgainIsShownEachTimeOnce()
    {
        var (gunNetEntity, shooterPosition, stepLength) = await PrepareReflectedShot(ReflectionTickBias);
        var nearX = shooterPosition.X + 6f * stepLength;
        await Server.WaitPost(() => SpawnReflector(new Vector2(nearX + (ReflectionTickBias - 1) * stepLength, shooterPosition.Y)));
        await RunTicks(ReflectionTickBias + 2);

        var watch = new ReflectionWatch();
        var nearSpawned = false;
        await Shoot(gunNetEntity, shooterPosition + new Vector2(100f * stepLength, 0f));
        for (var tick = 0; tick < 90; tick++)
        {
            await WatchTick(watch);
            await Server.WaitPost(() =>
            {
                // Once the server's bullet is past where it goes, and before this client's own gets back there.
                var bulletUid = FindBullets(SEntMan, SPlayer).FirstOrDefault();
                if (nearSpawned || !bulletUid.Valid || SEntMan.System<SharedTransformSystem>().GetWorldPosition(bulletUid).X <= nearX + 1f)
                    return;

                nearSpawned = true;
                SpawnReflector(new Vector2(nearX, shooterPosition.Y));
            });
        }

        Assert.That(watch.ServerReflections, Is.GreaterThan(2), "precondition: the server's bullet was reflected again and again");
        Assert.Multiple(() =>
        {
            Assert.That(watch.KeptReflections, Is.GreaterThanOrEqualTo(watch.ServerReflections), "the shooter's own bullet fell behind the server's");
            Assert.That(watch.Popups, Is.EqualTo(watch.KeptReflections), "the shooter was not shown one popup for each reflection");
            Assert.That(watch.Sounds, Has.Count.EqualTo(watch.KeptReflections), "the shooter was not played one sound for each reflection");
            AssertOneBulletThroughout(watch);
        });
    }

    /// <summary>
    ///     A shot only the server's copy of is reflected, by something the shooter's own had passed: they are shown that, once,
    ///         and from then on the server's bullet in place of their own.
    /// </summary>
    [Test]
    public async Task ShotOnlyTheServerReflectsIsShownToItsShooter()
    {
        var (gunNetEntity, shooterPosition, stepLength) = await PrepareReflectedShot(ReflectionTickBias);

        var watch = new ReflectionWatch();
        var reflectorSpawned = false;
        var shownComingBack = false;
        await Shoot(gunNetEntity, shooterPosition + new Vector2(100f * stepLength, 0f));
        for (var tick = 0; tick < 90; tick++)
        {
            await WatchTick(watch);
            await Server.WaitPost(() =>
            {
                var bulletUid = FindBullets(SEntMan, SPlayer).FirstOrDefault();
                if (reflectorSpawned || !bulletUid.Valid)
                    return;

                var bulletX = SEntMan.System<SharedTransformSystem>().GetWorldPosition(bulletUid).X;
                if (bulletX < shooterPosition.X + 8f * stepLength)
                    return;

                reflectorSpawned = true;
                SpawnReflector(new Vector2(bulletX + 3f * stepLength, shooterPosition.Y));
            });
            await Client.WaitPost(() =>
            {
                var enumerator = CEntMan.EntityQueryEnumerator<KsHiddenServerCopyComponent, SpriteComponent>();
                while (enumerator.MoveNext(out var uid, out _, out var spriteComponent))
                {
                    shownComingBack |= spriteComponent.Visible && GetVelocity(CEntMan, uid).X < 0f;
                }
            });
        }

        Assert.That(watch.ServerReflections, Is.EqualTo(1), "precondition: the server's bullet was reflected");
        Assert.That(watch.KeptReflections, Is.Zero, "precondition: the shooter's own bullet was not");
        Assert.Multiple(() =>
        {
            Assert.That(watch.Popups, Is.EqualTo(1), "the shooter was not shown one popup");
            Assert.That(watch.Sounds, Has.Count.EqualTo(1), "the shooter was not played one sound");
            Assert.That(shownComingBack, "the shooter never saw the bullet that came back");
            AssertOneBulletThroughout(watch);
        });
    }
}
