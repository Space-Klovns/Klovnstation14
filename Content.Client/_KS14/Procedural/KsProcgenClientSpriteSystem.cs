using System.IO;
using System.Linq;
using System.Text;
using Content.Shared._KS14.Procedural;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;

namespace Content.Client._KS14.Procedural;

/// <summary>Apply server-authored map Sprite declarations to the client entity copy.</summary>
public sealed partial class KsProcgenClientSpriteSystem : EntitySystem
{
    [Dependency] private ISerializationManager _serialization = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private AppearanceSystem _appearance = default!;
    private readonly HashSet<EntityUid> _pending = new();
    private readonly Dictionary<EntityUid, string> _applied = new();

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsProcgenSpriteOverrideComponent> entity, ref ComponentStartup args)
        => _pending.Add(entity.Owner);

    [SubscribeLocalEvent]
    private void OnState(Entity<KsProcgenSpriteOverrideComponent> entity, ref AfterAutoHandleStateEvent args)
        => _pending.Add(entity.Owner);

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsProcgenSpriteOverrideComponent> entity, ref ComponentShutdown args)
        => _pending.Add(entity.Owner);

    public override void FrameUpdate(float frameTime)
    {
        if (_pending.Count == 0) return;
        var pending = _pending.ToArray();
        _pending.Clear();
        foreach (var uid in pending)
        {
            if (TerminatingOrDeleted(uid))
            {
                _applied.Remove(uid);
                continue;
            }
            try
            {
                if (!TryComp(uid, out KsProcgenSpriteOverrideComponent? component))
                {
                    if (_applied.Remove(uid)) SetSprite(uid, GetDefaults(uid));
                    continue;
                }
                if (component.Image is not { } image || _applied.GetValueOrDefault(uid) == image) continue;
                MappingDataNode? fields = null;
                if (image.Length != 0)
                {
                    if (Encoding.UTF8.GetByteCount(image) > KsProcgenSpriteOverrideComponent.MaximumImageBytes)
                        throw new InvalidDataException("Copied Sprite exceeds its image limit.");
                    using var reader = new StringReader(image);
                    var documents = DataNodeParser.ParseYamlStream(reader).Take(2).ToArray();
                    if (documents.Length != 1 || documents[0].Root is not MappingDataNode mapping)
                        throw new InvalidDataException("Copied Sprite must contain one mapping.");
                    fields = mapping;
                }
                ApplyMapSprite(uid, fields);
                _applied[uid] = image;
            }
            catch (Exception exception)
            {
                Log.Error($"Could not apply copied room Sprite on {uid}: {exception}");
            }
        }
    }

    /// <summary>Apply one map override or removal with the native field merge used by map loading.</summary>
    public void ApplyMapSprite(EntityUid uid, MappingDataNode? fields)
    {
        if (fields != null && GetDefaults(uid) is { } defaults)
            fields = _serialization.CombineMappings(fields, defaults);
        SetSprite(uid, fields);
    }

    private MappingDataNode? GetDefaults(EntityUid uid)
    {
        var prototype = MetaData(uid).EntityPrototype;
        return prototype != null && _prototypes.GetPrototypeData(prototype).TryGetValue("Sprite", out var defaults)
            ? defaults : null;
    }

    private void SetSprite(EntityUid uid, MappingDataNode? fields)
    {
        if (fields == null)
        {
            RemComp<SpriteComponent>(uid);
            return;
        }
        var sprite = _serialization.Read<SpriteComponent>(fields, notNullableOverride: true);
        AddComp(uid, sprite, overwrite: true);
        if (TryComp(uid, out AppearanceComponent? appearance))
            _appearance.QueueUpdate(uid, appearance);
    }
}
