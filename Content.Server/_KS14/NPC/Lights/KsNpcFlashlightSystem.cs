using Content.Server._KS14.Light;
using Content.Server._KS14.NPC.Hiding;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Systems;
using Content.Server._KS14.NPC.Utility;
using Content.Server.Light.EntitySystems;
using Content.Shared.Clothing;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Light.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Lights;

/// <summary>
///     Switches a <see cref="KsNpcFlashlightComponent"/> NPC's worn flashlight on and off: on where it finds it hard to
///         see, off where it is lit, while it hides, once it has stood idle, and in a fight as its rule says. Looked at on
///         a throttle, since the light at a point has no change event. Which light it wears is kept in
///         <c>KsNpcFlashlightSystem.Carried.cs</c>. A plain system rather than an HTN operator: the light is a reflex that
///         holds across every plan.
/// </summary>
public sealed partial class KsNpcFlashlightSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _robustRandom = default!;
    [Dependency] private HandheldLightSystem _handheldLightSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcLightDetectionSystem _lightDetectionSystem = default!;
    [Dependency] private NpcPerceptionSystem _perceptionSystem = default!;
    [Dependency] private SharedPointLightSystem _pointLightSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<HandheldLightComponent> _handheldLightQuery = default!;
    [Dependency] private EntityQuery<NpcHidingComponent> _hidingQuery = default!;
    [Dependency] private EntityQuery<NpcPerceptionComponent> _perceptionQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    /// <summary>
    ///     What one check makes of an NPC's light.
    /// </summary>
    private enum Want : byte
    {
        /// <summary>Leave it as it is.</summary>
        None,
        On,
        Off,
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        var enumerator = EntityQueryEnumerator<KsNpcFlashlightComponent>();

        while (enumerator.MoveNext(out var uid, out var flashlightComponent))
        {
            if (!NpcThrottle.TryConsume(ref flashlightComponent.NextCheck, now, flashlightComponent.CheckInterval))
                continue;

            CheckNow((uid, flashlightComponent), now);
        }
    }

    /// <summary>
    ///     Ordered after whatever puts on its starting gear, and after the item slots, which put a light's cell in on map
    ///         init too.
    /// </summary>
    [SubscribeLocalEvent(after: [typeof(LoadoutSystem), typeof(ItemSlotsSystem), typeof(HandheldLightSystem)])]
    private void OnMapInit(Entity<KsNpcFlashlightComponent> entity, ref MapInitEvent args)
    {
        var now = _gameTiming.CurTime;

        // Spread across the interval, so a squad spawned together does not all look on the same tick.
        entity.Comp.NextCheck = NpcThrottle.Spread(now, entity.Comp.CheckInterval, _robustRandom);

        // Spawned idle: one that stands where it spawned never lights up for its first few seconds just for spawning.
        entity.Comp.LastActiveAt = now - entity.Comp.IdleTime;

        FindCarriedLight(entity);
    }

    private void CheckNow(Entity<KsNpcFlashlightComponent> entity, TimeSpan now)
    {
        if (entity.Comp.LightUid is not { } lightUid || !_handheldLightQuery.TryComp(lightUid, out var handheldLightComponent))
            return;

        // A corpse's light is left as it was: a lit body in a dark corridor is a fair tell.
        if (!_mobStateSystem.IsAlive(entity.Owner))
            return;

        if (IsMoving(entity.Owner, entity.Comp.ActiveSpeed))
            entity.Comp.LastActiveAt = now;

        if (now < entity.Comp.NextSwitch)
            return;

        var want = GetWant(entity, lightUid, handheldLightComponent.Activated, now);
        ApplyWant(entity, (lightUid, handheldLightComponent), want, now);
    }

    /// <summary>
    ///     What the NPC wants of its light now, by its rules in order: hiding, fighting, idling, then the light where it
    ///         stands.
    /// </summary>
    private Want GetWant(Entity<KsNpcFlashlightComponent> entity, EntityUid lightUid, bool lightOn, TimeSpan now)
    {
        if (entity.Comp.OffWhenConcealed && IsConcealed(entity.Owner))
            return Want.Off;

        if (_perceptionSystem.InCombatContact(entity.Owner))
        {
            switch (entity.Comp.CombatRule)
            {
                case KsNpcFlashlightCombatRule.Keep:
                    return Want.None;
                case KsNpcFlashlightCombatRule.Off:
                    return Want.Off;
            }
        }

        if (entity.Comp.IdleOff && IsIdle(entity, now))
            return Want.Off;

        return GetWantByLight(entity, lightUid, lightOn);
    }

    /// <summary>
    ///     On below the dark level, off above the lit one, as it was between the two.
    /// </summary>
    private Want GetWantByLight(Entity<KsNpcFlashlightComponent> entity, EntityUid lightUid, bool lightOn)
    {
        var onBelowLevel = entity.Comp.OnBelowLevel ?? _perceptionQuery.CompOrNull(entity.Owner)?.DarkAimLightLevel;
        if (onBelowLevel is not { } level || !TryGetSampleLevel(entity, lightUid, lightOn, out var sampleLevel))
            return Want.None;

        var seenLevel = _perceptionSystem.GetSeenLightLevel(entity.Owner, sampleLevel);

        if (seenLevel < level)
            return Want.On;

        return seenLevel > level * entity.Comp.OffAboveFactor ? Want.Off : Want.None;
    }

    /// <summary>
    ///     The light where the NPC stands, without its own: sampled just behind its light's cone, where the light gives
    ///         nothing by the engine's own maths. A light that lights every way can't be left out, so while it is on there
    ///         is no sample; while it is off, the NPC's own place is.
    /// </summary>
    private bool TryGetSampleLevel(Entity<KsNpcFlashlightComponent> entity, EntityUid lightUid, bool lightOn, out float level)
    {
        level = 0f;
        var point = _transformSystem.GetMapCoordinates(lightUid);

        if (TryGetBlindSpotDirection(lightUid, out var direction))
            point = point.Offset(direction.ToWorldVec() * entity.Comp.SampleBehindDistance);
        else if (lightOn)
            return false;

        level = _lightDetectionSystem.GetLightLevel(point);
        return true;
    }

    private bool TryGetBlindSpotDirection(EntityUid lightUid, out Angle direction)
    {
        direction = Angle.Zero;
        if (!_pointLightSystem.TryGetLight(lightUid, out var pointLightComponent))
            return false;

        ProtoMan.TryIndex(pointLightComponent.LightMask, out var mask);
        return KsLightMaskBlindSpot.TryGetDirection(pointLightComponent,
            mask,
            _transformSystem.GetWorldRotation(lightUid),
            out direction);
    }

    /// <summary>
    ///     Switches the light as wanted, if it isn't already, and holds it so for a while. Both ways click, through the
    ///         stock light: in a dark corridor, players hear an NPC light up.
    /// </summary>
    private void ApplyWant(Entity<KsNpcFlashlightComponent> entity, Entity<HandheldLightComponent> light, Want want, TimeSpan now)
    {
        if (want == Want.None || (want == Want.On) == light.Comp.Activated)
            return;

        if (want == Want.Off)
        {
            _handheldLightSystem.TurnOff(light);
            entity.Comp.NextSwitch = now + entity.Comp.MinOffTime;
            return;
        }

        entity.Comp.NextSwitch = now + (_handheldLightSystem.TurnOn(entity.Owner, light)
            ? entity.Comp.MinOnTime
            : entity.Comp.FailedRetry);
    }

    /// <summary>
    ///     Hiding in a closet, or holding still on purpose: playing dead, holding a spot.
    /// </summary>
    private bool IsConcealed(EntityUid uid)
    {
        if (_hidingQuery.HasComp(uid))
            return true;

        var ev = new NpcGetDeliberateHoldEvent();
        RaiseLocalEvent(uid, ref ev);
        return ev.Holding;
    }

    /// <summary>
    ///     Stood still, with no hostile seen or heard of, for its <see cref="KsNpcFlashlightComponent.IdleTime"/>.
    /// </summary>
    private bool IsIdle(Entity<KsNpcFlashlightComponent> entity, TimeSpan now)
    {
        return now - entity.Comp.LastActiveAt >= entity.Comp.IdleTime
            && !_perceptionSystem.HasRecentContact(entity.Owner, entity.Comp.IdleTime);
    }

    private bool IsMoving(EntityUid uid, float activeSpeed)
    {
        return _physicsQuery.TryComp(uid, out var physicsComponent)
            && physicsComponent.LinearVelocity.LengthSquared() > activeSpeed * activeSpeed;
    }
}
