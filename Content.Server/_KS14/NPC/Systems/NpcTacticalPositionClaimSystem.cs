using System.Numerics;
using Content.Server._KS14.NPC.Components;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared.NPC;
using Content.Shared.NPC.Systems;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Systems;

/// <summary>
/// Reservation table preventing NPCs using <see cref="Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.TacticalPositionOperator"/>
/// from converging on the same dynamically-picked camping/retreat/advance position. Backed by
/// <see cref="NpcTacticalPositionClaimComponent"/> rather than a system-owned lookup table: a claim is then
/// entity-lifetime-bound for free (deleting the owning NPC removes its claim automatically, no leak to sweep),
/// and reading every live claim reuses the same query enumerator every other NPC subsystem iterates with. Nothing
/// ticks them: a claim that no longer holds is skipped wherever claims are read, and replaced or removed by the next
/// <see cref="Claim"/> or <see cref="ReleaseClaimUnlessPlanHolds"/>.
/// </summary>
public sealed partial class NpcTacticalPositionClaimSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<NpcTacticalPositionClaimComponent> _claimQuery = default!;
    [Dependency] private EntityQuery<ActiveNPCComponent> _activeNpcQuery = default!;
    [Dependency] private EntityQuery<HTNComponent> _htnQuery = default!;
    [Dependency] private EntityQuery<NPCSteeringComponent> _steeringQuery = default!;

    /// <summary>
    /// Registers (or refreshes) a claim on behalf of <paramref name="owner"/>. <paramref name="source"/> is what makes
    /// it: an operator's claim holds for as long as its plan runs, however short the <paramref name="ttl"/>.
    /// </summary>
    public void Claim(EntityUid owner, EntityCoordinates coordinates, TimeSpan ttl, float clearanceRadius, object? source = null)
    {
        var claim = EnsureComp<NpcTacticalPositionClaimComponent>(owner);
        claim.Coordinates = coordinates;
        claim.ExpiresAt = _gameTiming.CurTime + ttl;
        claim.ClearanceRadius = clearanceRadius;
        claim.Source = source;
        claim.OnlyWhileWalking = false;
    }

    /// <summary>
    /// As <see cref="Claim"/>, for a spot <paramref name="owner"/> is only meant to take up later: a claim a plan of its own
    /// made, and still holds, stands instead. That one is where it is, or is going.
    /// </summary>
    public void ClaimUnlessPlanHolds(EntityUid owner, EntityCoordinates coordinates, TimeSpan ttl, float clearanceRadius)
    {
        if (!HasPlanClaim(owner))
            Claim(owner, coordinates, ttl, clearanceRadius);
    }

    private bool HasPlanClaim(EntityUid owner)
    {
        return _claimQuery.TryComp(owner, out var claim) && claim.Source is not null && IsLive(owner, claim);
    }

    /// <summary>
    /// The plan <paramref name="source"/> claimed for is over: <paramref name="owner"/>'s claim holds only for as long as
    /// it is still being steered to the spot, as a retreat that outlives its plan is. A claim something else made is
    /// left alone.
    /// </summary>
    public void EndClaimWithWalk(EntityUid owner, object source)
    {
        if (_claimQuery.TryComp(owner, out var claim) && ReferenceEquals(claim.Source, source))
            claim.OnlyWhileWalking = true;
    }

    /// <summary>
    /// Releases <paramref name="owner"/>'s claim early, if any, unless a plan of its own made it and still holds it. One
    /// never released just expires.
    /// </summary>
    public void ReleaseClaimUnlessPlanHolds(EntityUid owner)
    {
        if (!HasPlanClaim(owner))
            RemComp<NpcTacticalPositionClaimComponent>(owner);
    }

    /// <summary>
    /// Where <paramref name="owner"/> has claimed, if its claim still holds.
    /// </summary>
    public bool TryGetClaim(Entity<NpcTacticalPositionClaimComponent?> owner, out EntityCoordinates coordinates)
    {
        coordinates = default;
        if (!_claimQuery.Resolve(owner.Owner, ref owner.Comp, logMissing: false) || !IsLive(owner.Owner, owner.Comp))
            return false;

        coordinates = owner.Comp.Coordinates;
        return true;
    }

    private bool IsLive(EntityUid owner, NpcTacticalPositionClaimComponent claim)
    {
        return claim.OnlyWhileWalking
            ? IsWalkingTo(owner, claim.Coordinates)
            : _gameTiming.CurTime < claim.ExpiresAt || IsInPlan(owner, claim.Source);
    }

    /// <summary>
    /// Whether <paramref name="owner"/> is being steered to <paramref name="coordinates"/>. Not one that is asleep, as the
    /// dead are: nothing steers it, but nothing clears its steering either.
    /// </summary>
    private bool IsWalkingTo(EntityUid owner, EntityCoordinates coordinates)
    {
        return _activeNpcQuery.HasComp(owner) &&
            _steeringQuery.TryComp(owner, out var steeringComponent) &&
            steeringComponent.Coordinates.Equals(coordinates);
    }

    /// <summary>
    /// Whether the plan <paramref name="owner"/> is carrying out has <paramref name="source"/> for one of its operators.
    /// </summary>
    private bool IsInPlan(EntityUid owner, object? source)
    {
        if (source is null || !_htnQuery.TryComp(owner, out var htnComponent) || htnComponent.Plan is not { } plan)
            return false;

        foreach (var task in plan.Tasks)
        {
            if (ReferenceEquals(task.Operator, source))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Returns a penalty multiplier in [0, 1] for how "claimed" the given candidate position is, considering
    /// every live claim on the same grid within its (or the caller's) clearance radius. 1 = unclaimed/clear,
    /// 0 = coincides with a live claim. <paramref name="seekerUid"/>'s own claim, if given, is left out, and so are
    /// those of NPCs hostile to it: it does not know what they have picked, and need not keep out of their way.
    /// <paramref name="reservedPositions"/>, if given, count as claimed too: positions relative to what
    /// <paramref name="candidate"/> is, such as spots just handed out to NPCs whose claims are elsewhere. To leave out
    /// hostile claims but not its own, as when picking for a whole squad, give <paramref name="allyUid"/> instead.
    /// </summary>
    public float GetClaimPenalty(EntityCoordinates candidate,
        float clearanceRadius,
        EntityUid? seekerUid = null,
        List<Vector2>? reservedPositions = null,
        EntityUid? allyUid = null)
    {
        allyUid ??= seekerUid;
        var candidateMap = _transformSystem.ToMapCoordinates(candidate);
        var penalty = 1f;

        if (reservedPositions is not null)
        {
            foreach (var reservedPosition in reservedPositions)
            {
                penalty = MathF.Min(penalty, GetProximityPenalty(reservedPosition, candidate.Position, clearanceRadius));
            }
        }

        var query = EntityQueryEnumerator<NpcTacticalPositionClaimComponent>();
        while (query.MoveNext(out var claimantUid, out var claim))
        {
            if (claimantUid == seekerUid || !IsLive(claimantUid, claim))
                continue;

            var claimMap = _transformSystem.ToMapCoordinates(claim.Coordinates);

            if (claimMap.MapId != candidateMap.MapId)
                continue;

            var radius = MathF.Max(clearanceRadius, claim.ClearanceRadius);
            var claimPenalty = GetProximityPenalty(claimMap.Position, candidateMap.Position, radius);
            if (claimPenalty >= penalty || allyUid is { } ally && _npcFactionSystem.IsEntityHostile(ally, claimantUid))
                continue;

            penalty = claimPenalty;
        }

        return penalty;
    }

    /// <summary>
    /// Ramps linearly down to 0 as the candidate approaches the claimed spot, rather than a hard cutoff, so
    /// nearby-but-distinct candidates are merely discouraged instead of excluded outright.
    /// </summary>
    private static float GetProximityPenalty(Vector2 claimedPosition, Vector2 candidatePosition, float radius)
    {
        var distance = (claimedPosition - candidatePosition).Length();
        return distance >= radius ? 1f : distance / radius;
    }

    /// <summary>
    /// Snapshots every live claim's coordinates and clearance radius, for debug visualization only. Callers
    /// (see <see cref="Content.Server._KS14.NPC.Systems.NpcTacticalPositionDebugSystem"/>) are expected to
    /// only call this while a debug overlay is actually subscribed, so this allocation stays off the hot path.
    /// </summary>
    public List<(EntityCoordinates Coordinates, float ClearanceRadius)> GetAllClaimsForDebug()
    {
        var claims = new List<(EntityCoordinates, float)>();
        var query = EntityQueryEnumerator<NpcTacticalPositionClaimComponent>();

        while (query.MoveNext(out var claimantUid, out var claim))
        {
            if (IsLive(claimantUid, claim))
                claims.Add((claim.Coordinates, claim.ClearanceRadius));
        }

        return claims;
    }
}
