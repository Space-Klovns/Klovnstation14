using System.Numerics;
using Content.Shared._KS14.Plumbing.LiquidPump;
using Content.Shared._Starlight.Plumbing;
using Robust.Client.GameObjects;

namespace Content.Client._KS14.Plumbing.LiquidPump;

/// <summary>
///     Lifts the pump sprite onto its geyser only while it is anchored there.
/// </summary>
public sealed partial class KsLiquidPumpVisualsSystem : VisualizerSystem<KsLiquidPumpComponent>
{
    protected override void OnAppearanceChange(EntityUid uid, KsLiquidPumpComponent component, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null)
            return;

        var onGeyser = AppearanceSystem.TryGetData<bool>(uid, KsLiquidPumpVisuals.OnGeyser, out var value, args.Component) && value;
        var offset = component.LayerOffset + (onGeyser ? component.GeyserOffset : Vector2.Zero);
        SpriteSystem.LayerSetOffset((uid, args.Sprite), PlumbingVisualLayers.Base, offset);
    }
}
