using System.Numerics;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Shared.Physics;
using Content.Server.Weapons.Ranged.Systems;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Who in a group is fighting what, as <c>NpcSquadTacticsSystem.GatherFight</c> found it: the fighters, and, by the same
///         index, where each is (<see cref="FighterCoordinates"/>) and, once asked for, whether it is armed and what its
///         shots stop at (<see cref="FighterArmed"/>, <see cref="FighterShotMasks"/>, filled by
///         <see cref="EnsureFighterTraits"/>).
/// </summary>
/// <remarks>
///     One lives on <see cref="NpcSquadGroup"/> and is emptied with it, so it is empty for a group nothing was gathered for.
///         Nothing may keep it, an index into it, or a copy, past the update, and nothing on a worker thread may read it (the
///         path jobs get their own data). The armed and shot mask lists are empty until <see cref="EnsureFighterTraits"/>,
///         which what is about to send someone somewhere (a push, ways round for a flank) calls first.
/// </remarks>
public sealed class NpcSquadFightSnapshot
{
    public readonly List<EntityUid> Fighters = new();
    public readonly List<MapCoordinates> FighterCoordinates = new();
    public readonly List<bool> FighterArmed = new();
    public readonly List<CollisionGroup> FighterShotMasks = new();
    private bool _traitsKnown;

    /// <summary>
    ///     The members that were looked at: those of the group not waiting for their meds.
    /// </summary>
    public readonly List<EntityUid> Members = new();

    /// <summary>
    ///     How many of <see cref="Members"/> are fighting each hostile.
    /// </summary>
    public readonly Dictionary<EntityUid, int> Counts = new();

    /// <summary>
    ///     The hostile most of the group was found fighting, if fighters were found at all (<see cref="HasFighters"/>).
    /// </summary>
    public EntityUid HostileUid;

    public bool HasFighters;

    public void Clear()
    {
        HostileUid = default;
        HasFighters = false;
        Fighters.Clear();
        FighterCoordinates.Clear();
        FighterArmed.Clear();
        FighterShotMasks.Clear();
        _traitsKnown = false;
        Counts.Clear();
        Members.Clear();
    }

    /// <summary>
    ///     Works out, once for this update, which fighters are armed and what their shots stop at. Only asked for by what is
    ///         about to send someone somewhere, which is rare.
    /// </summary>
    public void EnsureFighterTraits(GunSystem gunSystem, NpcLineOfFireSystem npcLineOfFireSystem)
    {
        if (_traitsKnown)
            return;

        _traitsKnown = true;
        FighterArmed.Clear();
        FighterShotMasks.Clear();

        foreach (var fighterUid in Fighters)
        {
            var armed = gunSystem.TryGetGun(fighterUid, out _);
            FighterArmed.Add(armed);
            FighterShotMasks.Add(armed ? npcLineOfFireSystem.GetShotMask(fighterUid) : default);
        }
    }

    /// <summary>
    ///     Whether an armed fighter has a line of fire to <paramref name="hostileUid"/>, at
    ///         <paramref name="hostileCoordinates"/>, from where it stands. One ray per armed fighter at most, and only asked at the moment something would start.
    /// </summary>
    public bool AnyFighterHasShot(GunSystem gunSystem,
        NpcLineOfFireSystem npcLineOfFireSystem,
        EntityUid hostileUid,
        MapCoordinates hostileCoordinates)
    {
        EnsureFighterTraits(gunSystem, npcLineOfFireSystem);

        for (var i = 0; i < Fighters.Count; i++)
        {
            if (FighterArmed[i] && npcLineOfFireSystem.IsClear(FighterCoordinates[i], hostileCoordinates, FighterShotMasks[i], hostileUid))
                return true;
        }

        return false;
    }

    public float GetNearestFighterDistance(MapCoordinates hostileCoordinates)
    {
        var nearest = float.MaxValue;
        foreach (var fighterCoordinates in FighterCoordinates)
        {
            nearest = MathF.Min(nearest, (fighterCoordinates.Position - hostileCoordinates.Position).Length());
        }

        return nearest;
    }

    public int GetFurthestFighterIndex(MapCoordinates hostileCoordinates)
    {
        var furthestIndex = 0;
        var furthest = -1f;
        for (var i = 0; i < FighterCoordinates.Count; i++)
        {
            var distance = (FighterCoordinates[i].Position - hostileCoordinates.Position).Length();
            if (distance <= furthest)
                continue;

            furthest = distance;
            furthestIndex = i;
        }

        return furthestIndex;
    }

    public int? GetNearestArmedFighterIndex(Vector2 point)
    {
        int? nearestIndex = null;
        var nearest = float.MaxValue;

        for (var i = 0; i < Fighters.Count; i++)
        {
            if (!FighterArmed[i])
                continue;

            var distance = (FighterCoordinates[i].Position - point).Length();
            if (distance >= nearest)
                continue;

            nearest = distance;
            nearestIndex = i;
        }

        return nearestIndex;
    }

    /// <summary>
    ///     Whether <paramref name="point"/> is in the way of a fighter other than the one at <paramref name="exceptIndex"/>
    ///         shooting the hostile.
    /// </summary>
    public bool IsInSquadLineOfFire(int exceptIndex, MapCoordinates hostileCoordinates, Vector2 point)
    {
        for (var i = 0; i < Fighters.Count; i++)
        {
            if (i == exceptIndex)
                continue;

            var lane = new NpcFireLane(FighterCoordinates[i].Position, hostileCoordinates.Position);
            if (NpcSquadFireLaneSystem.IsInLane(lane, point))
                return true;
        }

        return false;
    }
}
