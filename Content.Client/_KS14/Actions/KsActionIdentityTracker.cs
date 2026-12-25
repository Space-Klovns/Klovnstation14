using System.Collections.Generic;
using System.Linq;

namespace Content.Client._KS14.Actions;

/// <summary>
///     Gives each action the player holds the identity it is saved under, and keeps it the same for as long as it is held.
/// </summary>
/// <remarks>
///     <see cref="KsSavedActionIdentity.Occurrence"/> tells identical actions apart. Counted anew each time, it would
///         change for one of two identical items when the other is dropped, and its action would take over the other's
///         place on the bar. So it is given once. One the saved layout has a place for goes first, then the lowest free:
///         else the item left of two, picked up again, would be the one whose action was taken off the bar.
/// </remarks>
public sealed class KsActionIdentityTracker
{
    private readonly Dictionary<EntityUid, TrackedAction> _tracked = new();

    /// <summary>
    ///     The identities of everything held, bar what can't be saved for having no prototype.
    /// </summary>
    public IEnumerable<KsSavedActionIdentity> Identities =>
        _tracked.Values.Select(tracked => tracked.Identity).OfType<KsSavedActionIdentity>();

    /// <summary>
    ///     The action's identity, or null if it isn't held or can't be saved.
    /// </summary>
    public KsSavedActionIdentity? GetIdentity(EntityUid actionUid)
    {
        return _tracked.GetValueOrDefault(actionUid).Identity;
    }

    public void Clear()
    {
        _tracked.Clear();
    }

    /// <summary>
    ///     Whether <see cref="Update"/> would change anything.
    /// </summary>
    public bool IsOutdated(List<KsHeldAction> held)
    {
        return held.Count != _tracked.Count ||
               held.Any(action => !_tracked.TryGetValue(action.Uid, out var tracked) || HasNewProvider(tracked, action));
    }

    /// <summary>
    ///     Takes in what is held now.
    /// </summary>
    /// <param name="held">In a stable order, which numbers identical actions gained at once.</param>
    /// <param name="saved">The saved layout's slots.</param>
    public KsActionSetChanges Update(List<KsHeldAction> held, IEnumerable<KsActionBarConfigurationEntry> saved)
    {
        var changes = new KsActionSetChanges(new List<EntityUid>(), new List<EntityUid>(), new List<EntityUid>());

        var heldUids = held.Select(action => action.Uid).ToHashSet();
        changes.Lost.AddRange(_tracked.Keys.Where(uid => !heldUids.Contains(uid)));
        foreach (var uid in changes.Lost)
        {
            _tracked.Remove(uid);
        }

        foreach (var action in held)
        {
            if (!_tracked.TryGetValue(action.Uid, out var tracked))
                changes.Gained.Add(action.Uid);
            else if (HasNewProvider(tracked, action))
                changes.Reidentified.Add(action.Uid);
            else
                continue;

            _tracked[action.Uid] = new TrackedAction(null, action.ProviderKnown);
        }

        Identify(held.Where(action => action.ActionPrototype != null && _tracked[action.Uid].Identity == null), saved.SelectMany(entry => entry.GetActions()).Select(KsActionBarIdentity.ToKey).ToHashSet());
        return changes;
    }

    /// <summary>
    ///     An action can arrive a moment before the item providing it does. That is the one thing that changes an identity.
    /// </summary>
    private static bool HasNewProvider(TrackedAction tracked, KsHeldAction action)
    {
        return tracked is { ProviderKnown: false, Identity: { } identity } &&
               action.ProviderKnown &&
               KsActionBarIdentity.NormalizeProvider(identity.ProviderPrototype) !=
               KsActionBarIdentity.NormalizeProvider(action.ProviderPrototype);
    }

    private void Identify(IEnumerable<KsHeldAction> actions, HashSet<KsActionBarKey> placed)
    {
        var taken = Identities.Select(KsActionBarIdentity.ToKey).ToHashSet();
        var groups = actions.GroupBy(action => new KsActionBarKey(
            action.ActionPrototype!,
            KsActionBarIdentity.NormalizeProvider(action.ProviderPrototype),
            Occurrence: 0));

        foreach (var identical in groups)
        {
            var occurrences = GetFreeOccurrences(identical.Key, identical.Count(), taken, placed);
            foreach (var (action, occurrence) in identical.Zip(occurrences))
            {
                var identity = new KsSavedActionIdentity
                {
                    ActionPrototype = identical.Key.ActionPrototype,
                    ProviderPrototype = identical.Key.ProviderPrototype,
                    Occurrence = occurrence,
                };
                _tracked[action.Uid] = new TrackedAction(identity, action.ProviderKnown);
            }
        }
    }

    /// <summary>
    ///     Which occurrences identical actions gained at once get. In order, so that gaining all of them numbers them the
    ///         same way whatever the layout places.
    /// </summary>
    private static List<int> GetFreeOccurrences(
        KsActionBarKey first,
        int count,
        HashSet<KsActionBarKey> taken,
        HashSet<KsActionBarKey> placed)
    {
        var chosen = placed
            .Where(key => key with { Occurrence = 0 } == first && !taken.Contains(key))
            .Select(key => key.Occurrence)
            .Order()
            .Take(count)
            .ToHashSet();
        for (var occurrence = 0; chosen.Count < count; occurrence++)
        {
            if (!taken.Contains(first with { Occurrence = occurrence }))
                chosen.Add(occurrence);
        }

        return chosen.Order().ToList();
    }

    private readonly record struct TrackedAction(KsSavedActionIdentity? Identity, bool ProviderKnown);
}

/// <summary>
///     An action the player holds now.
/// </summary>
/// <param name="ActionPrototype">Prototype of the action entity, or null if it can't be saved by one.</param>
/// <param name="ProviderPrototype">Prototype of the item granting it, or null if innate or not known yet.</param>
/// <param name="ProviderKnown">Whether what grants it is known on this client yet.</param>
public readonly record struct KsHeldAction(
    EntityUid Uid,
    string? ActionPrototype,
    string? ProviderPrototype,
    bool ProviderKnown);

/// <summary>
///     What <see cref="KsActionIdentityTracker.Update"/> found.
/// </summary>
/// <param name="Reidentified">Still held, but only now known for what they are.</param>
public readonly record struct KsActionSetChanges(
    List<EntityUid> Lost,
    List<EntityUid> Gained,
    List<EntityUid> Reidentified);
