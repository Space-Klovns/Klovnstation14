#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Chat.Systems;
using Content.Server.Hands.Systems;
using Content.Server.Weapons.Melee;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Administration.Systems;
using Content.Shared.Atmos;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Throwing;
using Content.Shared.Warps;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Benchmarks._KS14.Round;

/// <summary>
///     Plays the crew of <see cref="KsRoundBenchmark"/>: every action is on a fixed schedule and from a seeded random, so
///         two runs ask for the same things.
/// </summary>
public sealed class KsRoundDriver(IEntityManager entities, ICommonSession[] sessions, int seed, bool cluster)
{
    private static readonly ProtoId<DamageTypePrototype> Slash = "Slash";
    private static readonly EntProtoId Gun = "WeaponPistolMk58";
    private static readonly EntProtoId Junk = "Crowbar";

    /// <summary>Tiles a player covers in a tick on top of walking, and where walls would have stopped them.</summary>
    private const float Stride = 0.1f;

    private const int LingerRadius = 4;
    private const int SwingTicks = 40;
    private const int ShootTicks = 8;
    private const int ThrowTicks = 200;
    private const int TalkTicks = 450;
    private const int HurtTicks = 300;
    private const int HealTicks = 900;
    private const int ReloadTicks = 300;
    private const int FireTicks = 600;

    private static readonly Direction[] Walks = [Direction.North, Direction.East, Direction.South, Direction.West];

    private readonly int[] _goals = new int[sessions.Length];
    private readonly Vector2[] _offsets = new Vector2[sessions.Length];
    private Vector2 _crowd;
    private int _crowdGoal = 1;
    private EntityUid _station;
    private readonly Random _random = new(seed);
    private readonly Dictionary<EntityUid, EntityUid> _guns = new();
    private readonly List<EntityUid> _npcs = new();
    private EntityCoordinates[] _places = [];
    private int _tick;

    public int Actions { get; private set; }
    public int Errors { get; private set; }
    public string? FirstError { get; private set; }

    public void Setup(List<(string Prototype, int Count)> npcs)
    {
        var station = entities.GetComponent<TransformComponent>(sessions.First(s => s.AttachedEntity != null).AttachedEntity!.Value).GridUid;
        _places = entities.AllComponentsList<WarpPointComponent>()
            .Select(warp => (warp.Component.Location, entities.GetComponent<TransformComponent>(warp.Uid).Coordinates))
            .Where(warp => warp.Coordinates.EntityId == station)
            .OrderBy(warp => warp.Location, StringComparer.Ordinal)
            .ThenBy(warp => warp.Coordinates.X)
            .ThenBy(warp => warp.Coordinates.Y)
            .Select(warp => warp.Coordinates)
            .ToArray();

        if (_places.Length == 0)
            throw new Exception("The map has no warp points to place things at");

        // A shift that has got going: the crew is all over the station, or all in one part of it, rather than at its
        //  spawn points.
        _station = station!.Value;
        _crowd = _places[0].Position;
        var transform = entities.System<SharedTransformSystem>();
        for (var i = 0; i < sessions.Length; i++)
        {
            _goals[i] = (i + 1) % _places.Length;
            _offsets[i] = new Vector2(_random.Next(-LingerRadius, LingerRadius + 1), _random.Next(-LingerRadius, LingerRadius + 1));
            if (sessions[i].AttachedEntity is { } body)
            {
                transform.SetCoordinates(body, cluster
                    ? new EntityCoordinates(_station, _crowd + _offsets[i])
                    : _places[i % _places.Length]);
            }
        }

        var spot = 0;
        foreach (var (prototype, count) in npcs)
        {
            for (var i = 0; i < count; i++)
            {
                _npcs.Add(entities.SpawnEntity(prototype, _places[spot++ * 7 % _places.Length]));
            }
        }

        Breach(station!.Value);
    }

    /// <summary>
    ///     Opens the hull in two places, for air to run out of all round.
    /// </summary>
    private void Breach(EntityUid station)
    {
        var map = entities.System<SharedMapSystem>();
        var grid = entities.GetComponent<MapGridComponent>(station);
        var hull = map.GetAllTiles(station, grid)
            .Select(tile => tile.GridIndices)
            .Where(tile => map.GetAnchoredEntities(station, grid, tile).Any(uid => entities.HasComponent<AirtightComponent>(uid)))
            .Where(tile => map.GetTileRef(station, grid, tile + Vector2i.Up).Tile.IsEmpty)
            .OrderBy(tile => tile.X)
            .ThenBy(tile => tile.Y)
            .ToList();

        foreach (var part in new[] { 0.35f, 0.65f })
        {
            var tile = hull[(int) (hull.Count * part)];

            // The hull is often two thick, so cut a slot inwards.
            for (var depth = 0; depth < 4; depth++)
            {
                foreach (var uid in map.GetAnchoredEntities(station, grid, tile + Vector2i.Down * depth).ToList())
                {
                    if (entities.HasComponent<AirtightComponent>(uid))
                        entities.DeleteEntity(uid);
                }
            }
        }
    }

    public int NpcCount() => _npcs.Count(entities.EntityExists);

    public int AliveCount()
    {
        var mobs = entities.System<MobStateSystem>();
        return sessions.Count(s => s.AttachedEntity is { } body && mobs.IsAlive(body));
    }

    public void Tick()
    {
        _tick++;

        if (cluster && Towards(_crowd, _places[_crowdGoal].Position, Stride * 0.7f, out _crowd))
            _crowdGoal = (_crowdGoal + 1) % _places.Length;

        for (var i = 0; i < sessions.Length; i++)
        {
            if (sessions[i].AttachedEntity is not { } body || !entities.HasComponent<InputMoverComponent>(body))
                continue;

            // Offset by player, so that no tick carries everyone's.
            var phase = _tick + i * 7;
            var index = i;
            Guard(() => Walk(index, body));
            Try(phase, SwingTicks, body, Swing);
            Try(phase, ThrowTicks, body, Throw);
            Try(phase, TalkTicks, body, Talk);
            Try(phase, HurtTicks, body, Hurt);
            Try(phase, HealTicks, body, Heal);

            if (i % 6 != 0)
                continue;

            Try(phase, ReloadTicks, body, Reload);
            Try(phase, ShootTicks, body, Shoot);
        }

        if (_tick % FireTicks == 0)
            Guard(() => Ignite(_places[_tick / FireTicks * 11 % _places.Length]));
    }

    private void Try(int phase, int period, EntityUid body, Action<EntityUid> action)
    {
        if (phase % period == 0)
            Guard(() => action(body));
    }

    private void Guard(Action action)
    {
        Actions++;
        try
        {
            action();
        }
        catch (Exception e)
        {
            Errors++;
            FirstError ??= e.ToString();
        }
    }

    private static bool Towards(Vector2 from, Vector2 to, float step, out Vector2 next)
    {
        var delta = to - from;
        var length = delta.Length();
        next = length <= step ? to : from + delta / length * step;
        return length <= step;
    }

    /// <summary>
    ///     Keeps a player heading somewhere, to keep what they can see changing. The movement keys are held that way for
    ///         movement to run, and they are also carried along, or a wall would end the trip.
    /// </summary>
    private void Walk(int i, EntityUid body)
    {
        var transform = entities.GetComponent<TransformComponent>(body);
        var system = entities.System<SharedTransformSystem>();
        var position = transform.ParentUid == _station
            ? transform.LocalPosition
            : Vector2.Transform(system.GetWorldPosition(transform), system.GetInvWorldMatrix(_station));
        var goal = cluster ? _crowd + _offsets[i] : _places[_goals[i]].Position;

        if (Towards(position, goal, cluster ? Stride * 1.5f : Stride, out var next) && !cluster)
            _goals[i] = (_goals[i] + 7) % _places.Length;

        system.SetCoordinates(body, new EntityCoordinates(_station, next));

        var mover = new Entity<InputMoverComponent>(body, entities.GetComponent<InputMoverComponent>(body));
        var controller = entities.System<SharedMoverController>();
        var delta = goal - position;
        var heading = MathF.Abs(delta.X) > MathF.Abs(delta.Y)
            ? delta.X > 0 ? Direction.East : Direction.West
            : delta.Y > 0 ? Direction.North : Direction.South;

        foreach (var walk in Walks)
        {
            controller.SetVelocityDirection(mover, walk, subTick: 0, enabled: walk == heading && delta.LengthSquared() > 1f);
        }
    }

    private void Swing(EntityUid body)
    {
        if (entities.TryGetComponent<MeleeWeaponComponent>(body, out var weapon))
            entities.System<MeleeWeaponSystem>().AttemptLightAttackMiss(body, body, weapon, Ahead(body, 1f));
    }

    private void Throw(EntityUid body)
    {
        var item = entities.SpawnEntity(Junk, entities.GetComponent<TransformComponent>(body).Coordinates);
        var hands = entities.System<HandsSystem>();
        if (hands.TryPickupAnyHand(body, item))
            hands.TryDrop(body, item);

        entities.System<ThrowingSystem>().TryThrow(item, Ahead(body, 5f), user: body);
    }

    private void Talk(EntityUid body)
    {
        entities.System<ChatSystem>().TrySendInGameICMessage(body, "Has anyone seen the captain's spare ID card?",
            InGameICChatType.Speak, hideChat: false);
    }

    private void Hurt(EntityUid body)
    {
        var damage = new DamageSpecifier();
        damage.DamageDict.Add(Slash, 8);
        entities.System<DamageableSystem>().TryChangeDamage(body, damage);
    }

    private void Heal(EntityUid body) => entities.System<RejuvenateSystem>().PerformRejuvenate(body);

    private void Reload(EntityUid body)
    {
        if (_guns.Remove(body, out var old))
            entities.DeleteEntity(old);

        var gun = entities.SpawnEntity(Gun, entities.GetComponent<TransformComponent>(body).Coordinates);
        _guns[body] = gun;
        var hands = entities.System<HandsSystem>();
        if (hands.TryGetActiveItem(body, out _))
            hands.TryDrop(body);

        hands.TryPickupAnyHand(body, gun);
    }

    private void Shoot(EntityUid body)
    {
        var guns = entities.System<GunSystem>();
        if (guns.TryGetGun(body, out var gun))
            guns.AttemptShoot(body, gun, Ahead(body, 6f));
    }

    private void Ignite(EntityCoordinates place)
    {
        var grid = entities.GetComponent<MapGridComponent>(place.EntityId);
        var tile = entities.System<SharedMapSystem>().TileIndicesFor(place.EntityId, grid, place);
        var air = entities.System<AtmosphereSystem>().GetTileMixture(place.EntityId, null, tile, excite: true);
        if (air == null)
            return;

        air.AdjustMoles(Gas.Plasma, 60f);
        air.AdjustMoles(Gas.Oxygen, 60f);
        air.Temperature = 700f;
    }

    private EntityCoordinates Ahead(EntityUid body, float distance)
    {
        var coordinates = entities.GetComponent<TransformComponent>(body).Coordinates;
        return coordinates.Offset(new Angle(_random.NextDouble() * Math.Tau).ToVec() * distance);
    }
}
