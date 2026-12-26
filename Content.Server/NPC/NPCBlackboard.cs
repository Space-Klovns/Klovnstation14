using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Content.Server.Hands.Systems;
using Content.Shared.Access.Systems;
using Content.Shared.ActionBlocker;
using Content.Shared.Hands.Components;
using Content.Shared.Interaction;
using Content.Shared.Inventory.VirtualItem;
using JetBrains.Annotations;
using Robust.Shared.Map; // KS14
using Robust.Shared.Utility;

namespace Content.Server.NPC;

[DataDefinition]
public sealed partial class NPCBlackboard : IEnumerable<KeyValuePair<string, object>>
{
    /// <summary>
    /// Global defaults for NPCs
    /// </summary>
    private static readonly Dictionary<string, object> BlackboardDefaults = new()
    {
        {"BufferRange", 10f},
        {"FollowCloseRange", 3f},
        {"FollowRange", 7f},
        {"IdleRange", 7f},
        {"InteractRange", SharedInteractionSystem.InteractionRange},
        {"MaximumIdleTime", 7f},
        {MedibotInjectRange, 4f},
        {WeldbotWeldRange, 4f}, // Einstein Engines
        {FillbotPickupRange, 10f}, // Einstein Engines
        {PlantbotServiceRange, 4f}, // Einstein Engines
        {MeleeMissChance, 0.3f},
        {"MeleeRange", 1f},
        {"MinimumIdleTime", 2f},
        {"MovementRangeClose", 0.2f},
        {"MovementRange", 1.5f},
        {"RangedRange", 10f},
        {"RotateSpeed", float.MaxValue},
        {"VisionRadius", 10f},
        {"AggroVisionRadius", 10f},
    };

    /// <summary>
    /// The specific blackboard for this NPC.
    /// </summary>
    private Dictionary<string, object> _blackboard /* KS14: not readonly, copied on write */ = new();

    // KS14 start
    /// <summary>
    ///     Whether <see cref="_blackboard"/> is also another blackboard's, so it has to be copied before being written.
    /// </summary>
    private bool _ksShared;
    // KS14 end

    /// <summary>
    /// Should we allow setting values on the blackboard. This is true when we are planning.
    /// <remarks>
    /// The effects get stored separately so they can potentially be re-applied during execution.
    /// </remarks>
    /// </summary>
    public bool ReadOnly = false;

    public void Clear()
    {
        KsEnsureOwned(); // KS14
        _blackboard.Clear();
    }

    public NPCBlackboard ShallowClone()
    {
        // KS14 start: the dictionary is shared until either side writes, as most clones are never written
        _ksShared = true;
        return new NPCBlackboard { _blackboard = _blackboard, _ksShared = true };
        // KS14 end
    }

    // KS14 start
    private void KsEnsureOwned()
    {
        if (!_ksShared)
            return;

        _blackboard = new Dictionary<string, object>(_blackboard);
        _ksShared = false;
    }
    // KS14 end

    [Pure]
    public bool ContainsKey(string key)
    {
        return _blackboard.ContainsKey(key);
    }

    // KS14 start
    /// <summary>
    ///     Whether there is a value at <paramref name="key"/> that <see cref="TryGetValue{T}"/> would hand out: not an
    ///         entity, or coordinates on one, that is deleted or being deleted (<see cref="KsIsGone"/>). What a plan asks
    ///         with, so that it agrees with the read that follows: asked with <see cref="ContainsKey(string)"/>, a branch
    ///         gated on a key naming a deleted entity planned, its operator failed on the read, the failure replanned at
    ///         once onto the same branch, and every branch below it never got a turn.
    /// </summary>
    [Pure]
    public bool ContainsKey(string key, IEntityManager entManager)
    {
        return _blackboard.TryGetValue(key, out var value) && !KsIsGone(value, entManager);
    }
    // KS14 end

    /// <summary>
    /// Get the blackboard data for a particular key.
    /// </summary>
    [Pure]
    public T GetValue<T>(string key)
    {
        return (T)_blackboard[key];
    }

    /// <summary>
    /// Tries to get the blackboard data for a particular key. Returns default if not found
    /// </summary>
    [Pure]
    public T? GetValueOrDefault<T>(string key, IEntityManager entManager)
    {
        if (_blackboard.TryGetValue(key, out var value) && !KsIsGone(value, entManager)) // KS14: not a deleted entity
        {
            return (T)value;
        }

        if (TryGetEntityDefault(key, out value, entManager))
        {
            return (T)value;
        }

        if (BlackboardDefaults.TryGetValue(key, out value))
        {
            return (T)value;
        }

        return default;
    }

    // KS14 start
    /// <summary>
    ///     Whether <paramref name="data"/> is an entity, or coordinates on one, that is deleted or being deleted. The
    ///         blackboard keeps whatever was written to it, and an entity written by one plan can be gibbed, deleted or
    ///         gone with its grid before the next reads it: handing it out makes every reader that calls into a system
    ///         with it (EnsureComp, transforms) throw, and a throw in an operator aborts the NPC update for every NPC
    ///         after it, every tick, until the key is gone. Read as missing instead: a type test and a lookup.
    /// </summary>
    private static bool KsIsGone(object data, IEntityManager entManager)
    {
        var uid = data switch
        {
            EntityUid entityUid => entityUid,
            EntityCoordinates coordinates => coordinates.EntityId,
            _ => EntityUid.Invalid,
        };

        // Not an entity, or one written as invalid on purpose: as it ever was.
        if (!uid.IsValid())
            return false;

        return !entManager.TryGetComponent(uid, out MetaDataComponent? metaDataComponent) ||
            metaDataComponent.EntityLifeStage >= EntityLifeStage.Terminating;
    }
    // KS14 end

    /// <summary>
    /// Tries to get the blackboard data for a particular key.
    /// </summary>
    public bool TryGetValue<T>(string key, [NotNullWhen(true)] out T? value, IEntityManager entManager)
    {
        if (_blackboard.TryGetValue(key, out var data) && !KsIsGone(data, entManager)) // KS14: not a deleted entity
        {
            value = (T)data;
            return true;
        }

        if (TryGetEntityDefault(key, out data, entManager))
        {
            value = (T)data;
            return true;
        }

        if (BlackboardDefaults.TryGetValue(key, out data))
        {
            value = (T)data;
            return true;
        }

        value = default;
        return false;
    }

    public void SetValue(string key, object value)
    {
        if (ReadOnly)
        {
            AssertReadonly();
            return;
        }

        KsEnsureOwned(); // KS14
        _blackboard[key] = value;
    }

    private void AssertReadonly()
    {
        DebugTools.Assert(false, $"Tried to write to an NPC blackboard that is readonly!");
    }

    // KS14 start
    /// <summary>
    ///     Whether <paramref name="key"/> is worked out from the entity each time it is read, in <see cref="TryGetEntityDefault"/>.
    ///         A value stored under one of these hides that for good: right for the planner, which is working out what
    ///         will be true, and wrong for the blackboard the NPC runs on, which has to say what is true.
    /// </summary>
    public static bool IsComputedKey(string key)
    {
        return key is Access or ActiveHand or ActiveHandFree or CanMove or FreeHands or Inventory or OwnerCoordinates;
    }
    // KS14 end

    private bool TryGetEntityDefault(string key, [NotNullWhen(true)] out object? value, IEntityManager entManager)
    {
        value = default;
        EntityUid owner;

        // KS14 start: most keys read here are plain defaults, which need no systems looked up
        if (!IsComputedKey(key))
            return false;

        var handSys = key is ActiveHand or ActiveHandFree or FreeHands or Inventory
            ? entManager.System<HandsSystem>()
            : null!;
        // KS14 end

        switch (key)
        {
            case Access:
                {
                    if (!TryGetValue(Owner, out owner, entManager))
                    {
                        return false;
                    }

                    var access = entManager.EntitySysManager.GetEntitySystem<AccessReaderSystem>();
                    value = access.FindAccessTags(owner);
                    return true;
                }
            case ActiveHand:
                {
                    if (!TryGetValue(Owner, out owner, entManager) ||
                        handSys.GetActiveHand(owner) is not { } activeHand)
                    {
                        return false;
                    }

                    value = activeHand;
                    return true;
                }
            case ActiveHandFree:
                {
                    if (!TryGetValue(Owner, out owner, entManager) ||
                        !entManager.TryGetComponent<HandsComponent>(owner, out var hands) ||
                        handSys.GetActiveHand(owner) is not { } activeHand)
                    {
                        return false;
                    }

                    value = handSys.HandIsEmpty((owner, hands), activeHand);
                    return true;
                }
            case CanMove:
                {
                    if (!TryGetValue(Owner, out owner, entManager))
                    {
                        return false;
                    }

                    var blocker = entManager.EntitySysManager.GetEntitySystem<ActionBlockerSystem>();
                    value = blocker.CanMove(owner);
                    return true;
                }
            case FreeHands:
                {
                    if (!TryGetValue(Owner, out owner, entManager) ||
                        !entManager.TryGetComponent<HandsComponent>(owner, out var hands) ||
                        handSys.GetActiveHand(owner) is null)
                    {
                        return false;
                    }

                    var handos = new List<string>();

                    foreach (var id in hands.Hands.Keys)
                    {
                        if (handSys.GetHeldItem((owner, hands), id) is { } heldUid &&
                            !entManager.HasComponent<VirtualItemComponent>(heldUid)) // KS14: dont consider hands with virtual items as occupied, otherwise alot of wielding problems appear
                            continue;

                        handos.Add(id);
                    }

                    value = handos;
                    return true;
                }
            case Inventory:
                {
                    if (!TryGetValue(Owner, out owner, entManager) ||
                        !entManager.TryGetComponent<HandsComponent>(owner, out var hands) ||
                        handSys.GetActiveHand(owner) is null)
                    {
                        return false;
                    }

                    var handos = new List<string>();

                    foreach (var id in hands.Hands.Keys)
                    {
                        if (!handSys.HandIsEmpty((owner, hands), id))
                            continue;

                        handos.Add(id);
                    }

                    value = handos;
                    return true;
                }
            case OwnerCoordinates:
                {
                    if (!TryGetValue(Owner, out owner, entManager))
                    {
                        return false;
                    }

                    if (entManager.TryGetComponent<TransformComponent>(owner, out var xform))
                    {
                        value = xform.Coordinates;
                        return true;
                    }

                    return false;
                }
            default:
                return false;
        }
    }

    public bool Remove<T>(string key)
    {
        DebugTools.Assert(!_blackboard.ContainsKey(key) || _blackboard[key] is T);
        // KS14 start: removing a key that is not there is common, and copies nothing
        if (!_blackboard.ContainsKey(key))
            return false;

        KsEnsureOwned();
        // KS14 end
        return _blackboard.Remove(key);
    }

    public string GetVisionRadiusKey(IEntityManager entMan)
    {
        return TryGetValue<EntityUid>("Target", out _, entMan)
            ? AggroVisionRadius
            : VisionRadius;
    }

    // I Ummd and Ahhd about using strings vs enums and decided on tags because
    // if a fork wants to do their own thing they don't need to touch the enum.

    /*
    * Constants to make development easier
    */

    public const string Access = "Access";
    public const string ActiveHand = "ActiveHand";
    public const string ActiveHandFree = "ActiveHandFree";
    public const string CanMove = "CanMove";
    public const string FreeHands = "FreeHands";
    public const string FollowTarget = "FollowTarget";
    public const string Inventory = "Inventory";
    public const string MedibotInjectRange = "MedibotInjectRange";
    public const string WeldbotWeldRange = "WeldbotWeldRange"; // Einstein Engines
    public const string FillbotPickupRange = "FillbotPickupRange"; // Einstein Engines
    public const string PlantbotServiceRange = "PlantbotServiceRange"; // Einstein Engines

    public const string MeleeMissChance = "MeleeMissChance";

    public const string Owner = "Owner";
    public const string OwnerCoordinates = "OwnerCoordinates";
    public const string MovementTarget = "MovementTarget";

    /// <summary>
    /// Can the NPC click open entities such as doors.
    /// </summary>
    public const string NavInteract = "NavInteract";

    /// <summary>
    /// Can the NPC pry open doors for steering.
    /// </summary>
    public const string NavPry = "NavPry";

    /// <summary>
    /// Can the NPC smash obstacles for steering.
    /// </summary>
    public const string NavSmash = "NavSmash";

    /// <summary>
    /// Can the NPC climb obstacles for steering.
    /// </summary>
    public const string NavClimb = "NavClimb";

    // KS14 start
    /// <summary>
    ///     Can the NPC push loose obstacles out of its way for steering.
    /// </summary>
    public const string NavPush = "NavPush";

    /// <summary>
    ///     With <see cref="NavClimb"/>, can the NPC also climb things that break when climbed onto, such as glass tables.
    ///         Off unless set: it walks round them. See <c>PathFlags.ClimbingBreakables</c>.
    /// </summary>
    public const string NavClimbBreakables = "NavClimbBreakables";
    // KS14 end

    /// <summary>
    /// Default key storage for a movement pathfind.
    /// </summary>
    public const string PathfindKey = "MovementPathfind";

    public const string RotateSpeed = "RotateSpeed";
    public const string UtilityTarget = "UtilityTarget";

    private const string VisionRadius = "VisionRadius";
    private const string AggroVisionRadius = "AggroVisionRadius";

    /// <summary>
    /// A configurable "order" enum that can be given to an NPC from an external source.
    /// </summary>
    public const string CurrentOrders = "CurrentOrders";

    /// <summary>
    /// A configurable target that's ordered by external sources.
    /// </summary>
    public const string CurrentOrderedTarget = "CurrentOrderedTarget";

    public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
    {
        return _blackboard.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}
