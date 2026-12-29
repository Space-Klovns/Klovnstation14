using Content.Client.Wires.Visualizers;
using Content.Shared._KS14.Doors;
using Robust.Client.GameObjects;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Doors;

/// <summary>
///     Points a door's overlay layers at the effects RSI that fits its door RSI. This can't be left to YAML: a child
///     prototype that only changes the door RSI inherits its parent's layers, and spray painting only changes the
///     door RSI.
/// </summary>
public sealed partial class KsDoorEffectsSystem : EntitySystem
{
    /// <summary>
    ///     The maintenance panel as an open door shows it. The plain "panel_open" is where it sits on a closed door.
    /// </summary>
    public const string OpenDoorPanelState = "panel_open_door";

    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    private static readonly ResPath[] EffectsDirectories =
    [
        new("/Textures/_KS14/Structures/Doors/Airlocks/Effects"),
        new("/Textures/_KS14/Structures/Doors/Destiny/Effects"),
    ];

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsDoorEffectsComponent> entity, ref ComponentStartup args)
    {
        Refresh(entity.Owner);
    }

    /// <summary>
    ///     Whether this door's panel art has <see cref="OpenDoorPanelState"/>, as the fork's effects RSIs do.
    /// </summary>
    public bool HasOpenDoorPanel(Entity<SpriteComponent?> entity)
    {
        return _spriteQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) &&
               _spriteSystem.TryGetLayer(entity, WiresVisualLayers.MaintenancePanel, out var layer, logMissing: false) &&
               layer.ActualRsi?.TryGetState(OpenDoorPanelState, out _) == true;
    }

    /// <summary>
    ///     Call after changing a door's base RSI.
    /// </summary>
    public void Refresh(Entity<SpriteComponent?> entity)
    {
        if (!_spriteQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            entity.Comp.BaseRSI is not { } doorRsi ||
            !TryGetEffects(doorRsi.Path, out var effectsPath))
            return;

        var index = 0;
        foreach (var layer in entity.Comp.AllLayers)
        {
            // Setting an RSI restarts the layer's animation, so only layers that have to change are touched.
            if (layer.Rsi is { } layerRsi &&
                layerRsi.Path != effectsPath &&
                Array.IndexOf(EffectsDirectories, layerRsi.Path.Directory) >= 0)
                _spriteSystem.LayerSetRsi(entity, index, effectsPath);

            index++;
        }
    }

    private bool TryGetEffects(ResPath doorRsiPath, out ResPath effectsPath)
    {
        foreach (var effects in ProtoMan.EnumeratePrototypes<KsDoorEffectsPrototype>())
        {
            if (!effects.Doors.Contains(doorRsiPath))
                continue;

            effectsPath = effects.Effects;
            return true;
        }

        effectsPath = default;
        return false;
    }
}
