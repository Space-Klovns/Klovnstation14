using System.Linq;
using Content.Shared.Administration.Logs;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Database;
using Content.Shared.FixedPoint;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Chemistry.SmokeMachine;

/// <summary>
///     The smoke machine's settings, window and safety cut-offs. Shared, so the window's buttons are predicted; the
///         server puffs the smoke, which only exists there.
/// </summary>
public abstract partial class KsSharedSmokeMachineSystem : EntitySystem
{
    [Dependency] protected IGameTiming GameTiming = default!;
    [Dependency] protected SharedSolutionContainerSystem SolutionContainerSystem = default!;
    [Dependency] private ISharedAdminLogManager _adminLogManager = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        Subs.BuiEvents<KsSmokeMachineComponent>(KsSmokeMachineUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnUiOpened);
            subs.Event<KsSmokeMachineTogglePowerMessage>(OnTogglePower);
            subs.Event<KsSmokeMachineSetSettingMessage>(OnSetSetting);
            subs.Event<KsSmokeMachinePurgeMessage>(OnPurge);
        });
    }

    /// <summary>
    ///     How many tiles a puff at this setting fills: the diamond of radius setting * <see cref="KsSmokeMachineComponent.RangePerSetting"/>.
    /// </summary>
    public static int PuffTiles(KsSmokeMachineComponent component)
    {
        var radius = component.Setting * component.RangePerSetting;
        return 1 + 2 * radius * (radius + 1);
    }

    /// <summary>
    ///     Units of the tank used per second of running at the current setting.
    /// </summary>
    public static FixedPoint2 UsePerSecond(KsSmokeMachineComponent component)
    {
        return component.UsePerSecondPerSetting * component.Setting;
    }

    /// <summary>
    ///     Whether the machine may run: anchored, powered and with something in its tank.
    /// </summary>
    public bool CanRun(Entity<KsSmokeMachineComponent> entity)
    {
        return Transform(entity).Anchored
            && _powerReceiverSystem.IsPowered(entity.Owner)
            && SolutionContainerSystem.TryGetSolution(entity.Owner, entity.Comp.Solution, out _, out var tank)
            && tank.Volume > 0;
    }

    public void SetOn(Entity<KsSmokeMachineComponent> entity, bool on)
    {
        if (entity.Comp.On == on)
            return;

        entity.Comp.On = on;
        if (on)
        {
            entity.Comp.NextPuff = GameTiming.CurTime;
            entity.Comp.NextDrain = GameTiming.CurTime + entity.Comp.DrainInterval;
        }

        Dirty(entity);
        _appearanceSystem.SetData(entity.Owner, KsSmokeMachineVisuals.Running, on);
        UpdateUserInterface(entity);
    }

    private void OnUiOpened(Entity<KsSmokeMachineComponent> entity, ref BoundUIOpenedEvent args)
    {
        UpdateUserInterface(entity);
    }

    /// <summary>
    ///     The ChemMaster's click, at its volume; predicted, so the player hears it at once.
    /// </summary>
    private void Click(Entity<KsSmokeMachineComponent> entity, EntityUid user)
    {
        _audioSystem.PlayPredicted(entity.Comp.ClickSound, entity.Owner, user, AudioParams.Default.WithVolume(-2f));
    }

    private void OnTogglePower(Entity<KsSmokeMachineComponent> entity, ref KsSmokeMachineTogglePowerMessage args)
    {
        Click(entity, args.Actor);
        if (entity.Comp.On)
        {
            SetOn(entity, false);
            return;
        }

        if (!CanRun(entity))
            return;

        SetOn(entity, true);

        if (SolutionContainerSystem.TryGetSolution(entity.Owner, entity.Comp.Solution, out _, out var tank))
        {
            var contents = string.Join(", ", tank.Contents.Select(quantity => $"{quantity.Quantity}u {quantity.Reagent.Prototype}"));
            _adminLogManager.Add(LogType.Action, LogImpact.High,
                $"{ToPrettyString(args.Actor):player} activated {ToPrettyString(entity):device} containing {contents}");
        }
    }

    private void OnSetSetting(Entity<KsSmokeMachineComponent> entity, ref KsSmokeMachineSetSettingMessage args)
    {
        Click(entity, args.Actor);
        if (args.Setting < 1 || args.Setting > entity.Comp.MaxSetting)
            return;

        entity.Comp.Setting = args.Setting;
        Dirty(entity);
        UpdateUserInterface(entity);
    }

    private void OnPurge(Entity<KsSmokeMachineComponent> entity, ref KsSmokeMachinePurgeMessage args)
    {
        Click(entity, args.Actor);
        if (SolutionContainerSystem.TryGetSolution(entity.Owner, entity.Comp.Solution, out var tank))
            SolutionContainerSystem.RemoveAllSolution(tank.Value);
    }

    [SubscribeLocalEvent]
    private void OnSolutionChanged(Entity<KsSmokeMachineComponent> entity, ref SolutionChangedEvent args)
    {
        UpdateUserInterface(entity);
    }

    [SubscribeLocalEvent]
    private void OnAnchorChanged(Entity<KsSmokeMachineComponent> entity, ref AnchorStateChangedEvent args)
    {
        if (!args.Anchored)
            SetOn(entity, false);
    }

    [SubscribeLocalEvent]
    private void OnPowerChanged(Entity<KsSmokeMachineComponent> entity, ref PowerChangedEvent args)
    {
        if (!args.Powered)
            SetOn(entity, false);
    }

    [SubscribeLocalEvent]
    private void OnAfterState(Entity<KsSmokeMachineComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        UpdateUserInterface(entity);
    }

    public void UpdateUserInterface(Entity<KsSmokeMachineComponent> entity)
    {
        var state = new KsSmokeMachineBuiState
        {
            On = entity.Comp.On,
            Setting = entity.Comp.Setting,
            MaxSetting = entity.Comp.MaxSetting,
            RangePerSetting = entity.Comp.RangePerSetting,
        };

        if (SolutionContainerSystem.TryGetSolution(entity.Owner, entity.Comp.Solution, out _, out var tank))
        {
            state.Volume = tank.Volume;
            state.MaxVolume = tank.MaxVolume;
            state.Contents = tank.Contents.ToList();
        }

        _userInterfaceSystem.SetUiState(entity.Owner, KsSmokeMachineUiKey.Key, state);
    }
}
