using Content.Shared._KS14.Examine;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Power;
using Robust.Shared.Network;

namespace Content.Shared._KS14.FieldGenerator;

public sealed partial class KsFieldGeneratorSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private ISharedAdminLogManager _adminLogManager = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;

    [Dependency] private EntityQuery<KsGeneratedFieldComponent> _fieldQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        InitialiseLinking();
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsFieldGeneratorComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        using (args.PushKsGroup(nameof(KsFieldGeneratorComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString("ks-field-generator-examined", ("state", entity.Comp.Enabled)));
        }
    }

    [SubscribeLocalEvent]
    private void OnActivateInWorld(Entity<KsFieldGeneratorComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled ||
            !args.Complex)
            return;

        args.Handled = true;

        // Switching on is always instant; switching off may take a do-after.
        if (entity.Comp.Enabled && entity.Comp.SwitchOffDelay > TimeSpan.Zero)
        {
            _doAfterSystem.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, entity.Comp.SwitchOffDelay, new KsFieldGeneratorSwitchOffDoAfterEvent(), entity.Owner, target: entity.Owner)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
                CancelDuplicate = false,
            });
            return;
        }

        Toggle(entity, args.User);
    }

    [SubscribeLocalEvent]
    private void OnSwitchOffDoAfter(Entity<KsFieldGeneratorComponent> entity, ref KsFieldGeneratorSwitchOffDoAfterEvent args)
    {
        if (args.Cancelled ||
            args.Handled ||
            !entity.Comp.Enabled)
            return;

        args.Handled = true;
        Toggle(entity, args.User);
    }

    private void Toggle(Entity<KsFieldGeneratorComponent> entity, EntityUid user)
    {
        SetEnabled(entity!, !entity.Comp.Enabled);
        _adminLogManager.Add(LogType.FieldGeneration, LogImpact.Medium, $"{ToPrettyString(user):user} turned {(entity.Comp.Enabled ? "on" : "off")} {ToPrettyString(entity.Owner):generator}");

        if (entity.Comp.Enabled)
        {
            // The fields and the tile cache they are found by are the server's. A client's would be entities nothing
            //     deletes.
            if (_netManager.IsServer && TryUpdateAnchoredPosition(entity, Transform(entity)))
                GenerateFields(entity);
        }
        else if (entity.Comp.LinkedGeneratorUid is { })
        {
            UnlinkAndClearFields(entity);
        }

        _popupSystem.PopupEntity(
            KsPopupMessage.Create(entity.Comp.Enabled ? "ks-field-generator-enabled" : "ks-field-generator-disabled"),
            entity.Owner,
            user
        );
    }

    private void SetEnabled(Entity<KsFieldGeneratorComponent?> entity, bool value)
    {
        if (!Resolve(entity, ref entity.Comp))
            return;

        entity.Comp.Enabled = value;
        DirtyField(entity.Owner, entity.Comp, nameof(entity.Comp.Enabled));

        _appearanceSystem.SetData(entity.Owner, KsFieldGeneratorVisuals.State, GetState(entity!));
    }

    [SubscribeLocalEvent]
    private void OnPowerChanged(Entity<KsFieldGeneratorComponent> entity, ref PowerChangedEvent args)
    {
        var wasPowered = entity.Comp.Powered;
        entity.Comp.Powered = args.Powered;

        if (wasPowered && !args.Powered) // Power was lost
        {
            if (entity.Comp.LinkedGeneratorUid is { } && _netManager.IsServer)
                _adminLogManager.Add(LogType.FieldGeneration, LogImpact.Medium, $"{ToPrettyString(entity.Owner):generator} lost power and dropped its field");

            UnlinkAndClearFields(entity);
        }
        else if (_netManager.IsServer && !wasPowered && args.Powered && entity.Comp.Enabled) // Should turn back on
        {
            var transformComponent = Transform(entity);
            if (TryUpdateAnchoredPosition(entity, transformComponent) &&
                entity.Comp.LinkedGeneratorUid is not { })
                GenerateFields(entity);
        }

        DirtyField(entity.Owner, entity.Comp, nameof(entity.Comp.Powered));
        _appearanceSystem.SetData(entity.Owner, KsFieldGeneratorVisuals.State, GetState(entity));
    }

    public static KsFieldGeneratorState GetState(KsFieldGeneratorComponent component)
    {
        var state = KsFieldGeneratorState.Off;
        if (component.Enabled)
            state = component.Powered ? KsFieldGeneratorState.On : KsFieldGeneratorState.NeedsPower;

        return state;
    }

    /// <returns>Whether the generator can be/stay enabled, regardless of power.</returns>
    public bool CanGeneratorBeEnabled(Entity<KsFieldGeneratorComponent> entity, TransformComponent? transformComponent = null) =>
        (transformComponent ?? Transform(entity)).Anchored;

    public bool CanGeneratorWork(Entity<KsFieldGeneratorComponent> entity, TransformComponent? transformComponent = null) =>
        entity.Comp.Powered && CanGeneratorBeEnabled(entity, transformComponent: transformComponent);
}
