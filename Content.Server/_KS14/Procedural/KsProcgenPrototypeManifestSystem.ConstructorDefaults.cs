using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenCapturedConstructorDefaults(KsProcgenMapComponentOverride Image);

public sealed partial class KsProcgenPrototypeManifestSystem
{
    /// <summary>Capture one detached public factory component, never a live entity or CLR-zero substitute.</summary>
    internal bool TryCaptureConstructorDefaults(string name, KsProcgenPrototypeManifestLimits limits,
        Func<bool> spend, Action<int> traversalWork, out KsProcgenCapturedConstructorDefaults? captured,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default) =>
        ObserveCapture<KsProcgenCapturedConstructorDefaults>(() =>
        {
            var success = TryCaptureConstructorDefaultsCore(name, limits, spend, traversalWork, out var result, out var failure, cancellationToken: cancellationToken);
            return (success, result, failure);
        }, out captured, out issue);

    private bool TryCaptureConstructorDefaultsCore(string name, KsProcgenPrototypeManifestLimits limits,
        Func<bool> spend, Action<int> traversalWork, out KsProcgenCapturedConstructorDefaults? captured,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        captured = null; issue = null;
        if (!Factory.TryGetRegistration(name, out var registration))
        { issue = new("UnsupportedConstructorComponent", "Constructor defaults require a registered component."); return false; }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            void Spend()
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!spend()) throw new KsProcgenCapturedPrototypeException("RoomEntityExtractionGraphBudget");
            }
            Spend();
            var component = Factory.GetComponent(registration);
            // This is an unfinished baseline: required prototype/resource values may legitimately
            // be supplied by an authored override. Discover dependencies and validate semantics
            // on the final merged image, not values that will be replaced before native loading.
            var context = new PrototypeContext(_serializationManager, captureTraversalWork: traversalWork,
                cancellationToken: cancellationToken);
            if (WriteCapturedData(registration.Type, component, context, limits) is not MappingDataNode image || image.Has("type"))
                throw new KsProcgenCapturedPrototypeException("UnsupportedConstructorComponentShape");
            if (context.NativeInputPreflightGaps.Any())
                throw new KsProcgenCapturedPrototypeException("UnsupportedConstructorInputPreflight");
            // The network flag is part of this detached constructor image, not a newly observed
            // fallback during preparation. Keep the native registry's component identity separate.
            image["netsync"] = new ValueDataNode(component.NetSyncEnabled ? "true" : "false");
            image.Add("type", new ValueDataNode(name));
            if (!TryCanonicalBody(image, limits, out var canonical, out var code, out var nodes, out _, cancellationToken: cancellationToken))
                throw new KsProcgenCapturedPrototypeException(code!);
            traversalWork(nodes);
            captured = new(new(name, canonical!));
            return true;
        }
        catch (OperationCanceledException)
        { issue = new("ConstructorDefaultsCancelled", "Detached constructor capture was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Detached constructor defaults could not be captured through supported public codecs."); return false; }
        catch (Exception exception)
        {
            Log.Debug($"Cannot capture constructor defaults for {name}: {exception}");
            issue = new("UnsupportedConstructorDefaults", "Detached constructor defaults could not be captured."); return false;
        }
    }
}
