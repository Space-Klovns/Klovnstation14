using System.Numerics;
using Content.Shared._KS14.Plumbing.LiquidPump;
using Content.Shared._Starlight.Plumbing;
using Robust.Client.GameObjects;

namespace Content.Client._KS14.Plumbing.LiquidPump;

/// <summary>
///     Lifts the pump sprite onto its source only while it is anchored there.
/// </summary>
public sealed partial class KsLiquidPumpVisualsSystem : VisualizerSystem<KsLiquidPumpComponent>
{
    protected override void OnAppearanceChange(EntityUid uid, KsLiquidPumpComponent component, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null)
            return;

        var onSource = AppearanceSystem.TryGetData<bool>(uid, KsLiquidPumpVisuals.OnSource, out var value, args.Component) && value;
        var offset = component.LayerOffset + (onSource ? component.SourceOffset : Vector2.Zero);
        SpriteSystem.LayerSetOffset((uid, args.Sprite), PlumbingVisualLayers.Base, offset);
    }
}
