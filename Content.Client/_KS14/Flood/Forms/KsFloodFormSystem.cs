using Content.Client.DamageState;
using Content.Shared._KS14.Flood.Forms;
using Robust.Client.GameObjects;

namespace Content.Client._KS14.Flood.Forms;

/// <summary>
/// Shows a form's <see cref="KsFloodLook"/> on its sprite.
/// </summary>
public sealed partial class KsFloodFormSystem : KsSharedFloodFormSystem
{
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    [SubscribeLocalEvent]
    private void OnLookHandleState(Entity<KsFloodLookComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        if (!_spriteQuery.TryComp(entity, out var spriteComponent))
            return;

        _spriteSystem.SetScale((entity, spriteComponent), entity.Comp.Look.Scale);
        _spriteSystem.LayerSetColor((entity, spriteComponent), DamageStateVisualLayers.Base, entity.Comp.Look.Color);
    }
}
