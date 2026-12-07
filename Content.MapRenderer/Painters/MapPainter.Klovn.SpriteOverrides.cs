using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Content.Client._KS14.Procedural;
using Content.MapRenderer._KS14.Procedural;
using Robust.Shared.GameObjects;

namespace Content.MapRenderer.Painters;

public sealed partial class MapPainter
{
    private IReadOnlyList<ProcgenSpriteMapInput.Override> _procgenSpriteOverrides = [];

    private async Task ApplyProcgenSpriteOverrides()
    {
        if (_procgenSpriteOverrides.Count == 0) return;
        var client = _pair!.Client;
        await client.WaitPost(() =>
        {
            var entities = client.EntMan;
            var sprites = client.System<KsProcgenClientSpriteSystem>();
            foreach (var entry in _procgenSpriteOverrides)
            {
                if (!entities.TryGetEntity(entry.Entity, out var clientUid))
                    throw new InvalidDataException($"The renderer client has no entity for exported Sprite {entry.Entity}.");
                sprites.ApplyMapSprite(clientUid.Value, entry.Sprite);
            }
        });
        _procgenSpriteOverrides = [];
    }
}
