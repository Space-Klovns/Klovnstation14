using System.Collections.Frozen;
using System.Threading;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Procedural;

/// <summary>Detached native transform permissions, not engine placement or interaction authority.</summary>
public sealed class KsProcgenFurnishingRotationContext
{
    private readonly FrozenDictionary<string, bool> _noLocalRotation;

    private KsProcgenFurnishingRotationContext(Dictionary<string, bool> facts)
    {
        _noLocalRotation = facts.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>The owned caller supplies privately reconstructed and independently audited blueprints.</summary>
    public static bool TryCapture(IReadOnlyDictionary<string, EntityPrototype> prototypes, IComponentFactory factory,
        out KsProcgenFurnishingRotationContext? context, out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        context = null; issue = null;
        if (cancellationToken.IsCancellationRequested)
        { issue = new("FurnishingCancelled", "Native rotation inspection was cancelled."); return false; }
        if (prototypes == null || factory == null)
        { issue = new("InvalidFurnishingRotationInput", "Native rotation inspection requires captured blueprints and a component factory."); return false; }
        var expectedCount = prototypes.Count;
        if (expectedCount is < 0 or > 4096)
        { issue = new("FurnishingRotationInputBudget", "Native rotation facts exceed the candidate allowance."); return false; }
        var facts = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var (id, prototype) in prototypes)
        {
            if (cancellationToken.IsCancellationRequested)
            { issue = new("FurnishingCancelled", "Native rotation inspection was cancelled."); return false; }
            if (facts.Count >= 4096)
            { issue = new("FurnishingRotationInputBudget", "Native rotation facts exceed the candidate allowance."); return false; }
            if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || prototype == null || prototype.ID != id || prototype.Abstract)
            { issue = new("InvalidFurnishingRotationPrototype", "Rotation facts need matching concrete prototype identities."); return false; }
            prototype.TryComp<TransformComponent>(out var transform, factory);
            if (!facts.TryAdd(id, transform?.NoLocalRotation ?? false))
            { issue = new("InvalidFurnishingRotationPrototype", "Native rotation candidates must have unique identities."); return false; }
        }
        if (cancellationToken.IsCancellationRequested)
        { issue = new("FurnishingCancelled", "Native rotation inspection was cancelled."); return false; }
        if (facts.Count != expectedCount)
        { issue = new("InvalidFurnishingRotationInput", "Native rotation candidate membership changed during capture."); return false; }
        var captured = new KsProcgenFurnishingRotationContext(facts);
        if (cancellationToken.IsCancellationRequested)
        { issue = new("FurnishingCancelled", "Native rotation inspection was cancelled."); return false; }
        context = captured;
        return true;
    }

    internal bool Covers(string prototypeId) => _noLocalRotation.ContainsKey(prototypeId);

    internal bool Allows(string prototypeId, int quarterTurns) => quarterTurns is >= 0 and <= 3 &&
        _noLocalRotation.TryGetValue(prototypeId, out var forbidden) && (!forbidden || quarterTurns == 0);
}
