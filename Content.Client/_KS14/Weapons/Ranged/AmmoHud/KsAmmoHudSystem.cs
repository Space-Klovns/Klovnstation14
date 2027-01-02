using Content.Client._KS14.Graphics;
using Content.Client.CombatMode;
using Content.Client.Overlays;
using Content.Client.Weapons.Ranged.Components;
using Content.Client.Weapons.Ranged.Systems;
using Content.Shared._KS14.IoC;
using Content.Shared._KS14.Weapons.Ranged.AmmoHud;
using Content.Shared.Inventory.Events;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Client.Graphics;
using Robust.Shared.IoC;

namespace Content.Client._KS14.Weapons.Ranged.AmmoHud;

/// <summary>
///     Works out what <see cref="KsAmmoHudOverlay"/> shows a player whose eyewear counts their ammunition
///         (<see cref="KsShowAmmoHudComponent"/>).
/// </summary>
public sealed partial class KsAmmoHudSystem : EquipmentHudSystem<KsShowAmmoHudComponent>
{
    [Dependency] private CombatModeSystem _combatModeSystem = default!;
    [Dependency] private GunSystem _gunSystem = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private SystemCollectionHookManager _systemCollectionHookManager = default!;
    [Dependency] private EntityQuery<AmmoCounterComponent> _ammoCounterQuery = default!;

    /// <summary>
    ///     The rounds in the gun and how many it can hold, or null while there is nothing to show.
    /// </summary>
    public (int Count, int Capacity)? Ammo { get; private set; }

    public Color Color { get; private set; }

    public override void Initialize()
    {
        base.Initialize();

        _systemCollectionHookManager.HookAction(OnDependenciesReady);
    }

    private void OnDependenciesReady(IDependencyCollection dependencyCollection)
    {
        var overlay = new KsAmmoHudOverlay();
        dependencyCollection.InjectDependencies(overlay, oneOff: true);
        _overlayManager.AddOverlay(overlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlayManager.KsRemoveAndDisposeOverlay<KsAmmoHudOverlay>();
    }

    protected override void UpdateInternal(RefreshEquipmentHudEvent<KsShowAmmoHudComponent> args)
    {
        base.UpdateInternal(args);

        Color = args.Components[0].Color;
    }

    protected override void DeactivateInternal()
    {
        base.DeactivateInternal();

        Ammo = null;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        Ammo = IsActive ? GetAmmo() : null;
    }

    private (int Count, int Capacity)? GetAmmo()
    {
        if (!_combatModeSystem.IsInCombatMode() || !_gunSystem.KsTryGetLocalAimedGun(out var gun, out _))
            return null;

        // Only of a gun whose rounds the hands' own display counts: another keeps them to itself. An underbarrel weapon
        //      is counted by the gun it is in.
        if (!_ammoCounterQuery.HasComp(gun) && !_ammoCounterQuery.HasComp(Transform(gun).ParentUid))
            return null;

        var ev = new GetAmmoCountEvent();
        RaiseLocalEvent(gun, ref ev);
        // Not the event's count: it has the spent rounds a gun keeps in it as well.
        return (_gunSystem.KsGetLiveAmmoCount(gun), ev.Capacity);
    }
}
