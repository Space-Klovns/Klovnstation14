using Content.Server._KS14.Extraction.Events;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;

namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     Keeps a toll gate's lamp true: a sensor fixture follows the contractors who come and go, and a change of anyone's
///         scrip, of a nearby contractor's life, of the ledger or of the gate's price works the colour out again.
///         Nothing runs between.
/// </summary>
public sealed partial class KsExtractionTollLampSystem : EntitySystem
{
    [Dependency] private KsExtractionTollSystem _tollSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedPointLightSystem _pointLightSystem = default!;
    [Dependency] private FixtureSystem _fixtureSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<KsExtractionTollComponent> _tollQuery = default!;

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsExtractionTollLampComponent> lamp, ref MapInitEvent args)
    {
        var physicsComponent = EnsureComp<PhysicsComponent>(lamp);
        var fixturesComponent = EnsureComp<FixturesComponent>(lamp);

        // Not hard: it only senses. It collides with whatever a mob is.
        _fixtureSystem.TryCreateFixture(
            lamp,
            new PhysShapeCircle(lamp.Comp.Radius),
            KsExtractionTollLampComponent.FixtureId,
            hard: false,
            collisionLayer: (int) CollisionGroup.None,
            collisionMask: (int) CollisionGroup.MobLayer,
            manager: fixturesComponent,
            body: physicsComponent);
        _physicsSystem.SetBodyType(lamp, BodyType.Static, manager: fixturesComponent, body: physicsComponent);
        _physicsSystem.SetCanCollide(lamp, true, manager: fixturesComponent, body: physicsComponent);

        Refresh(lamp);
    }

    [SubscribeLocalEvent]
    private void OnStartCollide(Entity<KsExtractionTollLampComponent> lamp, ref StartCollideEvent args)
    {
        if (args.OurFixtureId != KsExtractionTollLampComponent.FixtureId
            || !_bodyQuery.HasComp(args.OtherEntity)
            || !lamp.Comp.Nearby.Add(args.OtherEntity))
            return;

        Refresh(lamp);
    }

    [SubscribeLocalEvent]
    private void OnEndCollide(Entity<KsExtractionTollLampComponent> lamp, ref EndCollideEvent args)
    {
        if (args.OurFixtureId != KsExtractionTollLampComponent.FixtureId || !lamp.Comp.Nearby.Remove(args.OtherEntity))
            return;

        Refresh(lamp);
    }

    /// <summary>
    ///     A contractor's balance moved: the lamps they stand near show it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnScripChanged(ref KsRaidScripChangedEvent args)
    {
        RefreshNear(args.BodyUid);
    }

    /// <summary>
    ///     Refreshes the lamps the body is near.
    /// </summary>
    private void RefreshNear(EntityUid bodyUid)
    {
        var query = EntityQueryEnumerator<KsExtractionTollLampComponent>();
        while (query.MoveNext(out var lampUid, out var lampComponent))
        {
            if (lampComponent.Nearby.Contains(bodyUid))
                Refresh((lampUid, lampComponent));
        }
    }

    /// <summary>
    ///     A body died or came back: a dead one near the gate is not counted.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        if (_bodyQuery.HasComp(args.Target))
            RefreshNear(args.Target);
    }

    [SubscribeLocalEvent]
    private void OnPriceChanged(Entity<KsExtractionTollLampComponent> lamp, ref KsExtractionTollPriceChangedEvent args)
    {
        Refresh(lamp);
    }

    /// <summary>
    ///     The ledger, and so the key of the scrip, may have changed: after the gates took it, as the lamp reads it from them.
    /// </summary>
    [SubscribeLocalEvent(after: [typeof(KsExtractionTollSystem)])]
    private void OnLedgerChanged(ref KsRaidLedgerChangedEvent args)
    {
        var query = EntityQueryEnumerator<KsExtractionTollLampComponent>();
        while (query.MoveNext(out var lampUid, out var lampComponent))
        {
            Refresh((lampUid, lampComponent));
        }
    }

    private void Refresh(Entity<KsExtractionTollLampComponent> lamp)
    {
        var state = GetState(lamp);
        _appearanceSystem.SetData(lamp, KsExtractionTollLampVisuals.State, state);

        if (!lamp.Comp.Colors.TryGetValue(state, out var color))
            return;

        // One colour for the light and the lamp layer (the client paints it), so the two never disagree.
        _pointLightSystem.SetColor(lamp, color);
        _appearanceSystem.SetData(lamp, KsExtractionTollLampVisuals.Color, color);
    }

    private KsExtractionTollLampState GetState(Entity<KsExtractionTollLampComponent> lamp)
    {
        if (!_tollQuery.TryComp(lamp, out var tollComponent))
            return KsExtractionTollLampState.Amber;

        var able = 0;
        var total = 0;
        foreach (var bodyUid in lamp.Comp.Nearby)
        {
            // A dead contractor pays for nothing: one broke corpse must not turn the lamp blue.
            if (TerminatingOrDeleted(bodyUid) || _mobStateSystem.IsDead(bodyUid))
                continue;

            total++;
            if (_tollSystem.CanPay((lamp, tollComponent), bodyUid))
                able++;
        }

        if (able == 0)
            return KsExtractionTollLampState.Amber;

        return able == total ? KsExtractionTollLampState.Green : KsExtractionTollLampState.Blue;
    }
}
