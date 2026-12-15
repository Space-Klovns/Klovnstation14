using Content.Shared.Access.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Emag.Systems;
using Content.Shared.Examine;
using Content.Shared.Forensics.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Localizations;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Stacks;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.WallHealer;

/// <summary>
///     Runs <see cref="KsWallHealerComponent"/>: putting hands in and taking them out, treating patients from the pools,
///         recharging them, and handing out and restocking supplies. Popups show over whoever acted or felt
///         something; only the station's own answers (refusals, out of stock) show over the station.
///     What players do is predicted. The recharge is worked out when it is read, from when it started, so it needs no
///         update; the server only watches stations marked <see cref="KsActiveWallHealerComponent"/>. Someone else's
///         hand going in is left to the server.
/// </summary>
public sealed partial class KsWallHealerSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private ContentLocalizationManager _contentLocalizationManager = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedBloodstreamSystem _bloodstreamSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private EmagSystem _emagSystem = default!;
    [Dependency] private SharedForensicsSystem _forensicsSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedIdCardSystem _idCardSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private SharedStackSystem _stackSystem = default!;

    [Dependency] private EntityQuery<BloodstreamComponent> _bloodstreamQuery = default!;
    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<HandsComponent> _handsQuery = default!;
    [Dependency] private EntityQuery<InjurableComponent> _injurableQuery = default!;
    [Dependency] private EntityQuery<KsActiveWallHealerComponent> _activeQuery = default!;
    [Dependency] private EntityQuery<StackComponent> _stackQuery = default!;

    /// <summary>
    ///     Hands someone else put in during the do-after update, to begin treating in ours: (healer, patient, inserter).
    /// </summary>
    private readonly List<(EntityUid Healer, EntityUid Patient, EntityUid Inserter)> _pendingInserts = new();

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsWallHealerComponent> healer, ref MapInitEvent args)
    {
        _containerSystem.EnsureContainer<Container>(healer, healer.Comp.SupplyContainerId);

        // A saved station keeps its amounts, unless its pools have changed since.
        if (healer.Comp.PoolAmounts.Count != healer.Comp.Pools.Count)
        {
            healer.Comp.PoolAmounts.Clear();
            foreach (var pool in healer.Comp.Pools)
                healer.Comp.PoolAmounts.Add(pool.Capacity * healer.Comp.InitialFill);
        }

        Dirty(healer);
        RaisePoolsChanged(healer);

        if (_powerReceiverSystem.IsPowered(healer.Owner))
            StartRecharging(healer);
    }

    [SubscribeLocalEvent]
    private void OnInit(Entity<KsWallHealerComponent> healer, ref ComponentInit args)
    {
        // A station loaded mid-recharge from a save, whose start is from another round's clock.
        if (_netManager.IsClient || healer.Comp.RechargeStart is not { } rechargeStart)
            return;

        if (rechargeStart > _gameTiming.CurTime)
        {
            healer.Comp.RechargeStart = _gameTiming.CurTime;
            Dirty(healer);
        }

        if (GetRechargeTime(healer) is { } rechargeTime)
            WatchRecharge(healer, rechargeTime);
    }

    [SubscribeLocalEvent]
    private void OnPowerChanged(Entity<KsWallHealerComponent> healer, ref PowerChangedEvent args)
    {
        // The client raises it while applying the receiver's state; the station's own state follows from the server.
        if (_gameTiming.ApplyingState)
            return;

        if (!args.Powered)
            StopRecharging(healer);
        else if (healer.Comp.Patient == null)
            StartRecharging(healer);
    }

    [SubscribeLocalEvent]
    private void OnGotEmagged(Entity<KsWallHealerComponent> healer, ref GotEmaggedEvent args)
    {
        if (!_emagSystem.CompareFlag(args.Type, EmagType.Interaction)
            || _emagSystem.CheckFlag(healer, EmagType.Interaction))
            return;

        args.Handled = true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Recharging is nobody's doing, so it is not predicted, and neither is someone else's hand going in.
        if (_netManager.IsClient)
            return;

        foreach (var (healerUid, patientUid, inserterUid) in _pendingInserts)
        {
            if (TryComp<KsWallHealerComponent>(healerUid, out var pendingHealerComponent) && !TerminatingOrDeleted(patientUid))
                BeginTreatment((healerUid, pendingHealerComponent), patientUid, inserterUid);
        }

        _pendingInserts.Clear();

        var curTime = _gameTiming.CurTime;
        var query = EntityQueryEnumerator<KsActiveWallHealerComponent, KsWallHealerComponent>();
        while (query.MoveNext(out var uid, out var activeComponent, out var healerComponent))
        {
            var healer = new Entity<KsWallHealerComponent>(uid, healerComponent);

            if (healerComponent.Patient is { } patient)
            {
                // A patient deleted, or a do-after gone, without its cancellation reaching us.
                if (!IsTreating(healer, patient))
                    EndTreatment(healer);

                continue;
            }

            if (activeComponent.RechargedAt is { } rechargedAt && curTime < rechargedAt)
                continue;

            // Recharged, or nothing left to watch. A full station stops recharging, so clients stop looking at it.
            if (activeComponent.RechargedAt != null)
            {
                StopRecharging(healer);

                // Full by now, whatever rounding left.
                for (var i = 0; i < healerComponent.Pools.Count && i < healerComponent.PoolAmounts.Count; i++)
                    healerComponent.PoolAmounts[i] = MathF.Max(healerComponent.PoolAmounts[i], healerComponent.Pools[i].Capacity);

                RaisePoolsChanged(healer);
                _audioSystem.PlayPvs(healerComponent.RechargedSound, uid);
            }

            RemCompDeferred<KsActiveWallHealerComponent>(uid);
        }
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsWallHealerComponent> healer, ref ExaminedEvent args)
    {
        using (args.PushGroup(nameof(KsWallHealerComponent)))
        {
            args.PushMarkup(Loc.GetString("ks-wall-healer-examine-supplies",
                ("count", GetSupplyCount(healer)),
                ("item", GetLocalizedSupplyName(healer))));

            if (healer.Comp.Patient is { } patient && !TerminatingOrDeleted(patient))
                args.PushMarkup(Loc.GetString("ks-wall-healer-examine-patient", ("patient", patient)));
        }
    }
}
