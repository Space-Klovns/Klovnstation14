using Content.Shared._KS14.Extraction.Exits;
using Robust.Client.GameObjects;

namespace Content.Client._KS14.Extraction.Exits;

/// <summary>
///     The client's side of the toll gate: paints the lamp layer the colour the server's lamp chose.
/// </summary>
public sealed partial class KsExtractionTollSystem : KsSharedExtractionTollSystem
{
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;

    [SubscribeLocalEvent]
    private void OnAppearanceChange(Entity<KsExtractionTollComponent> toll, ref AppearanceChangeEvent args)
    {
        if (args.Sprite is not { } spriteComponent
            || !_appearanceSystem.TryGetData<Color>(toll, KsExtractionTollLampVisuals.Color, out var color, args.Component))
            return;

        _spriteSystem.LayerSetColor((toll, spriteComponent), KsExtractionTollLampLayers.Lamp, color);
    }
}
