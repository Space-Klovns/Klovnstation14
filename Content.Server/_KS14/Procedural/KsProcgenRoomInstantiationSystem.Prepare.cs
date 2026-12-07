using System.Globalization;
using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    /// <summary>Internal single-use native loading inputs; never public mutable write authority.</summary>
    internal sealed class PreparedRoom(KsProcgenRoomInstantiationSystem owner, KsProcgenRoomEntityExtraction extraction,
        KsProcgenExtractedRoomEntities room, Vector2i origin, int quarterTurns,
        List<PreparedMember> members, int imageCharacters, int preparationGraphWork)
    {
        private int _consumed;
        internal KsProcgenRoomEntityExtraction Extraction { get; } = extraction;
        internal KsProcgenExtractedRoomEntities Room { get; } = room;
        internal Vector2i Origin { get; } = origin;
        internal int QuarterTurns { get; } = quarterTurns;
        internal IReadOnlyList<PreparedMember> Members { get; } = members.AsReadOnly();
        internal int ImageCharacters { get; } = imageCharacters;
        internal int PreparationGraphWork { get; } = preparationGraphWork;
        internal IReadOnlyList<string> NativeInputPreflightGaps => Extraction.Definitions.NativeInputPreflightGaps;
        internal bool TryConsume(KsProcgenRoomInstantiationSystem consumer) =>
            ReferenceEquals(owner, consumer) && Interlocked.CompareExchange(ref _consumed, 1, 0) == 0;
    }

    /// <summary>Decode and freeze native load inputs before any terrain or entity writes.</summary>
    private bool TryPrepareObservedCore(KsProcgenRoomEntityExtraction extraction, string roomId, Vector2i origin, int quarterTurns,
        int maximumMembers, out PreparedRoom? plan, out KsProcgenIssue? issue,
        int maximumImageCharacters = 4_194_304, CancellationToken cancellationToken = default,
        KsProcgenSourceWorkLedger? sourceWork = null, KsProcgenReferenceReadbackWork? preparationWork = null)
    {
        plan = null; issue = null;
        if (extraction == null || maximumMembers is < 0 or > KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage ||
            maximumImageCharacters is < 0 or > 67_108_864 || quarterTurns is < 0 or > 3 ||
            origin.X is < -1_000_000 or > 1_000_000 || origin.Y is < -1_000_000 or > 1_000_000)
            return Reject("RoomInstantiationPreparedInput", "Room preparation needs bounded source, placement and work inputs.", out issue);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var room = extraction.Rooms.SingleOrDefault(room => room.Room.RoomAssetId == roomId);
            if (room == null) return Reject("RoomInstantiationMissingRoom", "No captured room has the requested identity.", out issue);
            if (room.Entities.Count > maximumMembers)
                return Reject("RoomInstantiationAllocationBudget", "Room identities exceed the remaining allocation allowance.", out issue);
            preparationWork ??= new(cancellationToken: cancellationToken, sourceWork: sourceWork);
            var initialGraphWork = preparationWork.Used;
            if (!TryValidateSourceGraph(room, preparationWork, cancellationToken, out issue)) return false;
            if (!_definitions.Matches(extraction.Definitions, out issue, cancellationToken: cancellationToken)) return false;
            long imageCharacters = 0;
            var prepared = new List<PreparedMember>();
            foreach (var entity in room.Entities)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!entity.HasComponentContract)
                    return Reject("RoomInstantiationComponentContractRequired", "Native room copying requires captured component membership.", out issue);
                if (!entity.HasNetworkContract)
                    return Reject("RoomInstantiationNetworkContractRequired", "Native room copying requires captured effective network declarations.", out issue);
                if (!entity.HasReferenceShapeContract)
                    return Reject("RoomInstantiationReferenceShapeContractRequired", "Native room copying requires captured reference-bearing shapes.", out issue);
                if (!entity.HasEffectiveReferenceContract)
                    return Reject("RoomInstantiationEffectiveReferenceContractRequired", "Native room copying requires captured effective default/override reference images.", out issue);
                if (!entity.HasConstructorDefaultContract)
                    return Reject("RoomInstantiationConstructorContractRequired", "Native room copying requires captured constructor defaults.", out issue);
                if (entity.UninspectedComponentTypes.Any(name => !Factory.IsIgnored(name)))
                    return Reject("RoomInstantiationUninspectedComponent", "A registered override could not be inspected before copying.", out issue);
                if (entity.RemovedComponentTypes.Any(name => name is "MetaData" or "Transform"))
                    return Reject("RoomInstantiationEssentialComponent", "Room members must retain metadata and transform components.", out issue);
                if (entity.OverrideComponentTypes.Any(name => name is "Map" or "MapGrid"))
                    return Reject("RoomInstantiationNestedFrame", "Room members cannot create nested map/grid frames.", out issue);
                EntityPrototype? prototype = null;
                KsProcgenPrototypeBody? body = null;
                if (entity.PrototypeId.Length != 0)
                {
                    body = extraction.Definitions.Bodies.Single(body => body.Kind == KsProcgenPrototypeBodyKind.Entity && body.PrototypeId == entity.PrototypeId);
                    imageCharacters += (long) body.CanonicalBody.Length + body.CanonicalMetadata.Length;
                    if (imageCharacters > maximumImageCharacters) return ImageBudget(out issue);
                    var bodyCharacters = (long) body.CanonicalBody.Length + body.CanonicalMetadata.Length;
                    if (bodyCharacters > int.MaxValue || sourceWork?.Spend(KsProcgenSourceWorkKind.ImageCharacters, (int) bodyCharacters) == false)
                        return ImageBudget(out issue);
                    if (!_definitions.TryCreatePrototypeSnapshot(extraction.Definitions, entity.PrototypeId, out prototype, out issue, cancellationToken: cancellationToken,
                            readInputWork: () => preparationWork.Spend())) return false;
                }
                if (prototype != null && (prototype.Components.ContainsKey("Map") || prototype.Components.ContainsKey("MapGrid")))
                    return Reject("RoomInstantiationNestedFrame", "Room prototypes cannot create nested map/grid frames.", out issue);
                var defaults = new Dictionary<string, MappingDataNode>(StringComparer.Ordinal);
                if (body != null && !TryReadDefaultImages(body, extraction.Definitions.Limits, out defaults, out issue,
                        cancellationToken)) return false;
                var expectedConstructors = entity.OverrideComponentTypes.Concat(["MetaData", "Transform"])
                    .Except(defaults.Keys, StringComparer.Ordinal).Except(entity.RemovedComponentTypes, StringComparer.Ordinal)
                    .Where(name => !Factory.IsIgnored(name)).ToHashSet(StringComparer.Ordinal);
                var constructors = new Dictionary<string, MappingDataNode>(StringComparer.Ordinal);
                foreach (var image in entity.ConstructorDefaults)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    imageCharacters += image.CanonicalBody.Length;
                    if (imageCharacters > maximumImageCharacters) return ImageBudget(out issue);
                    if (sourceWork?.Spend(KsProcgenSourceWorkKind.ImageCharacters, image.CanonicalBody.Length) == false) return ImageBudget(out issue);
                    if (!preparationWork.Spend()) return SourceGraphBudget(out issue);
                    if (!KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(image.CanonicalBody, extraction.Definitions.Limits,
                            out var node, out _, cancellationToken: cancellationToken) || node is not MappingDataNode component ||
                        !component.TryGet<ValueDataNode>("type", out var type) || type.Value != image.ComponentType ||
                        !component.Has("netsync") || !expectedConstructors.Contains(image.ComponentType) ||
                        !constructors.TryAdd(image.ComponentType, component))
                        return Reject("RoomInstantiationConstructorImage", "Constructor images must exactly name components absent from the prototype registry.", out issue);
                    component.Remove("type");
                }
                if (!expectedConstructors.SetEquals(constructors.Keys))
                    return Reject("RoomInstantiationConstructorImage", "Every component absent from the prototype registry needs its frozen constructor image.", out issue);
                foreach (var (name, fields) in constructors) defaults.Add(name, fields);
                var overrides = new Dictionary<string, MappingDataNode>(StringComparer.Ordinal);
                foreach (var image in entity.ComponentOverrides)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    imageCharacters += image.CanonicalBody.Length;
                    if (imageCharacters > maximumImageCharacters) return ImageBudget(out issue);
                    if (sourceWork?.Spend(KsProcgenSourceWorkKind.ImageCharacters, image.CanonicalBody.Length) == false) return ImageBudget(out issue);
                    var limits = extraction.Definitions.Limits with { MaximumNodes = 1_048_576, MaximumCharacters = 16_777_216, MaximumDepth = 128 };
                    if (!KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(image.CanonicalBody, limits, out var node, out _, cancellationToken: cancellationToken) ||
                        node is not MappingDataNode component || component.Get<ValueDataNode>("type").Value != image.ComponentType ||
                        !overrides.TryAdd(image.ComponentType, component))
                        return Reject("RoomInstantiationOverrideImage", "Captured override identities must match complete canonical mappings.", out issue);
                    component.Remove("type");
                }
                if (!entity.OverrideComponentTypes.SequenceEqual(overrides.Keys.OrderBy(name => name, StringComparer.Ordinal)))
                    return Reject("RoomInstantiationOverrideImage", "Every located override needs its captured component body.", out issue);
                if (!TryValidateOverrideReferences(entity, overrides, preparationWork, 128, cancellationToken, out issue)) return false;
                if (!overrides.TryGetValue("Transform", out var transform)) overrides.Add("Transform", transform = new());
                if (!TryPose(entity, room.Room.GridYamlUid, origin, quarterTurns,
                        out var position, out var rotation, out issue)) return false;
                transform["parent"] = new ValueDataNode(entity.ParentYamlUid.ToString(CultureInfo.InvariantCulture));
                transform["pos"] = new ValueDataNode(position.X.ToString("R", CultureInfo.InvariantCulture) + "," + position.Y.ToString("R", CultureInfo.InvariantCulture));
                transform["rot"] = new ValueDataNode(rotation.ToString("R", CultureInfo.InvariantCulture) + " rad");
                transform["anchored"] = new ValueDataNode(entity.Anchored ? "true" : "false");
                transform["noRot"] = new ValueDataNode(entity.NoLocalRotation ? "true" : "false");
                var images = new Dictionary<string, MappingDataNode>(StringComparer.Ordinal);
                foreach (var name in defaults.Keys.Where(name => !overrides.ContainsKey(name)).Concat(overrides.Keys))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (overrides.TryGetValue(name, out var authored))
                        images.Add(name, defaults.TryGetValue(name, out var parent)
                            ? KsProcgenTaggedMapping.OverlayPrepared(authored, parent) : authored);
                    else
                        images.Add(name, defaults[name]);
                }
                foreach (var name in entity.RemovedComponentTypes)
                {
                    if (!preparationWork.Spend()) return SourceGraphBudget(out issue);
                    images.Remove(name);
                }
                if (!TryValidateOverrideReferences(entity, images, preparationWork, 128, cancellationToken, out issue,
                        effectiveImages: true)) return false;
                var required = images.Keys.Except(entity.RemovedComponentTypes, StringComparer.Ordinal)
                    .Concat(["MetaData", "Transform"]).Where(name => !Factory.IsIgnored(name)).ToHashSet(StringComparer.Ordinal);
                if (!required.SetEquals(entity.RequiredComponentTypes.Where(name => !Factory.IsIgnored(name))))
                    return Reject("RoomInstantiationComponentContractDrift", "Captured membership must match the final default/override images.", out issue);
                var networkDefaults = prototype?.Components.ToDictionary(pair => pair.Key,
                    pair => pair.Value.Component.NetSyncEnabled, StringComparer.Ordinal) ?? new Dictionary<string, bool>(StringComparer.Ordinal);
                bool SpendNetwork() { cancellationToken.ThrowIfCancellationRequested(); return preparationWork.Spend(); }
                if (!KsProcgenComponentNetworkContract.TryCapture(required, networkDefaults, overrides,
                        Factory, _serialization, SpendNetwork, out var network, constructorDefaults: constructors)) return SourceGraphBudget(out issue);
                if (!preparationWork.Spend(amount: network.Count)) return SourceGraphBudget(out issue);
                if (!entity.ComponentNetwork.SequenceEqual(network))
                    return Reject("RoomInstantiationNetworkContractDrift", "Captured network declarations must match final prototype/override inputs.", out issue);
                foreach (var flag in network)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // Essential components are added by AllocEntity before any public registry
                    // overrides. Changing their flag later cannot update the native network map.
                    // The native loader also removes entries based on the original prototype's
                    // flag, so neither direction can be emulated by changing the private registry.
                    if (KsProcgenComponentNetworkContract.UnsupportedChange(flag, Factory) is { } networkIssue)
                        return Reject(networkIssue,
                            "The public allocator cannot realize this network override without stale native membership.", out issue);
                    if (prototype?.Components.TryGetValue(flag.ComponentType, out var entry) == true)
                        entry.Component.NetSyncEnabled = flag.NetSyncEnabled;
                }
                // Keep this member's private decoded prototype registry for the first native
                // load. Room overrides with graph aliases still wait until all IDs exist.
                prepared.Add(new(entity, images, entity.RemovedComponentTypes.ToHashSet(StringComparer.Ordinal), prototype?.Components));
            }
            if (!_definitions.Matches(extraction.Definitions, out issue)) return false;
            cancellationToken.ThrowIfCancellationRequested();
            plan = new(this, extraction, room, origin, quarterTurns, prepared, (int) imageCharacters, preparationWork.Used - initialGraphWork);
            return true;
        }
        catch (OperationCanceledException)
        { return Reject("RoomInstantiationCancelled", "Room preparation was cancelled before loading.", out issue); }
        catch (Exception exception)
        {
            Log.Debug($"Captured room preparation failed: {exception}");
            return Reject("RoomInstantiationEngineFailure", "Captured component preparation failed before loading.", out issue);
        }
    }
}
