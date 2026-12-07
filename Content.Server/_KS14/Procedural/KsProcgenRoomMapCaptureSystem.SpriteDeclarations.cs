using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Markdown.Mapping;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureSystem
{
    private bool TryCaptureClientSprite(SourceEntity entity, EntityWork work, out string? image, out KsProcgenIssue? issue)
    {
        image = null;
        issue = null;
        if (!Factory.IsIgnored("Sprite")) return true;
        if (entity.Removed.Contains("Sprite", StringComparer.Ordinal))
        {
            image = string.Empty;
            return true;
        }
        var sprite = entity.OverrideData.SingleOrDefault(component => component.Get<ValueDataNode>("type").Value == "Sprite");
        if (sprite == null) return true;
        if (KsProcgenTaggedMapping.HasTaggedKeys(sprite))
            return Reject("RoomSpriteImageKeyMetadata", "The copied Sprite uses tagged mapping keys which cannot be emitted faithfully.", out issue);
        var fields = sprite.Copy();
        fields.Remove("type");
        using var writer = new StringWriter();
        var yaml = new YamlStream { new YamlDocument(fields.ToYaml()) };
        yaml.Save(new YamlMappingFix(new Emitter(writer)), assignAnchors: false);
        var text = writer.ToString();
        if (Encoding.UTF8.GetByteCount(text) > KsProcgenSpriteOverrideComponent.MaximumImageBytes ||
            text.Length > work.Limits.MaximumOverrideCharacters - work.OverrideCharacters)
            return Reject("RoomSpriteImageBudget", "Copied Sprite images exceed their serialization allowance.", out issue);
        work.OverrideCharacters += text.Length;
        image = text;
        return true;
    }

    private static bool TryObserveSourceSprite(string prototypeId, MappingDataNode sprite,
        KsProcgenPrototypeManifest definitions, EntityWork work, List<KsProcgenResourceReference> resources,
        CancellationToken cancellationToken, out KsProcgenIssue? issue)
    {
        issue = null;
        if (!work.SpriteDefaults.TryGetValue(prototypeId, out var defaults) && prototypeId.Length != 0)
        {
            var body = definitions.Bodies.FirstOrDefault(body => body.Kind == KsProcgenPrototypeBodyKind.Entity && body.PrototypeId == prototypeId);
            if (body == null) return Reject("UncapturedPrototypeReference", "A source sprite requires its captured prototype declaration.", out issue);
            if (body.CanonicalDeclaration.Length > work.Limits.MaximumDefaultImageCharacters - work.DefaultImageCharacters)
                return Reject("RoomEntityExtractionDefaultImageBudget", "Source sprite defaults exceed the extraction allowance.", out issue);
            work.DefaultImageCharacters += body.CanonicalDeclaration.Length;
            if (!KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(body.CanonicalDeclaration, definitions.Limits,
                    out var node, out var code, out var visited, cancellationToken: cancellationToken) || node is not MappingDataNode declaration)
                return Reject(code ?? "InvalidSourceSpriteDefaults", "A captured sprite declaration could not be decoded.", out issue);
            if (!work.SpendMany(visited)) return EntityBudget(out issue);
            if (declaration.TryGet<SequenceDataNode>("components", out var components))
                defaults = components.OfType<MappingDataNode>().FirstOrDefault(component =>
                    component.TryGet<ValueDataNode>("type", out var type) && type.Value == "Sprite");
            work.SpriteDefaults.Add(prototypeId, defaults);
        }
        var exceeded = false;
        bool Spend()
        {
            cancellationToken.ThrowIfCancellationRequested();
            return !exceeded && work.Spend();
        }
        void Observe(KsProcgenResourceReference reference)
        {
            if (work.SpriteOverrideResourceOccurrences >= definitions.Limits.Resources.MaximumReferences)
            {
                exceeded = true;
                return;
            }
            work.SpriteOverrideResourceOccurrences++;
            resources.Add(reference);
        }
        var observed = KsProcgenPrototypeManifestSystem.TryObserveSpriteImages(sprite, defaults, Spend, Observe, out issue);
        if (exceeded) return Reject("PrototypeResourceReferenceBudget", "Map sprite references exceed the capture allowance.", out issue);
        return observed;
    }
}
