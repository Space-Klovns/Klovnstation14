using Content.Shared._KS14.Light;
using Content.Client.Light.Visualizers;
using Content.Shared.Light;
using Robust.Client.GameObjects;

namespace Content.Client._KS14.Light;

/// <summary>
///     Tints the lamp (glow) layer of a light to the colour the server sets for it (<see cref="KsAlarmLightVisuals.LampColor"/>),
///         so a light an alarm turns red looks red, not only lights red. Runs on appearance changes alone.
/// </summary>
public sealed partial class KsAlarmLightVisualizerSystem : EntitySystem
{
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;

    // After the stock visualizer, which sets the same layer from the point light's colour: this one has the last word.
    [SubscribeLocalEvent(after: [typeof(PoweredLightVisualizerSystem)])]
    private void OnAppearanceChange(Entity<SpriteComponent> entity, ref AppearanceChangeEvent args)
    {
        if (!_appearanceSystem.TryGetData<Color>(entity.Owner, KsAlarmLightVisuals.LampColor, out var color, args.Component)
            || !_spriteSystem.LayerExists(entity.AsNullable(), PoweredLightLayers.Glow))
            return;

        _spriteSystem.LayerSetColor(entity.AsNullable(), PoweredLightLayers.Glow, color);
    }
}
