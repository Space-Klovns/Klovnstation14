using Content.Client._KS14.SpriteDepth;
using Content.Client.DamageState;
using Content.Client._KS14.Standing;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Lawnmower;
using Robust.Client.GameObjects;
using Robust.Shared.Configuration;

namespace Content.Client._KS14.Lawnmower;

/// <summary>
///     What a mower looks like on this client: its name, once emagged, and where it is drawn against its rider.
/// </summary>
public sealed partial class KsLawnmowerVisualsSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private KsSharedLawnmowerSystem _lawnMowerSystem = default!;
    [Dependency] private KsDrawDepthSystem _drawDepthSystem = default!;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_configurationManager, KsCCVars.ClientLocale, _ => RefreshNames());
    }

    // After the handlers that change a sprite's base depth, like every contributor to KsDrawDepthSystem: its own is laid
    //     again once they are done.
    [SubscribeLocalEvent(after: [typeof(DamageStateVisualizerSystem), typeof(KsDownedDrawDepthSystem)])]
    private void OnAppearanceChanged(Entity<KsLawnmowerComponent> entity, ref AppearanceChangeEvent args)
    {
        RefreshName(entity);
        _drawDepthSystem.Refresh(entity.Owner);
    }

    private void RefreshNames()
    {
        var query = EntityQueryEnumerator<KsLawnmowerComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            RefreshName((uid, component));
        }
    }

    private void RefreshName(Entity<KsLawnmowerComponent> entity)
    {
        // A mower spawned from the emagged prototype already has its localized name.
        if (_appearanceSystem.TryGetData<bool>(entity.Owner, KsLawnmowerVisuals.SafetyDisabled, out var disabled) && disabled &&
            MetaData(entity.Owner).EntityPrototype?.ID != entity.Comp.EmaggedPrototype.Id)
        {
            _lawnMowerSystem.ApplyEmaggedName(entity);
        }
    }
}
