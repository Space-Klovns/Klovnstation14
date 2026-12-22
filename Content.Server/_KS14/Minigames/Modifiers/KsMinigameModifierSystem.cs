using System.Linq;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Serialization.Manager;

namespace Content.Server._KS14.Minigames.Modifiers;

/// <summary>
///     A lobby's selected modifiers: listing what a type offers, validating and snapping the host's picks, resolving a
///         Random modifier into concrete ones at start, and applying the components onto each body and the arena.
/// </summary>
public sealed partial class KsMinigameModifierSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ISerializationManager _serialization = default!;
    [Dependency] private KsMinigameOptionsSystem _options = default!;
    [Dependency] private KsModifierArenaTilesSystem _arenaTiles = default!;

    public IEnumerable<KsMinigameModifierPrototype> GetOffered(ProtoId<KsMinigamePrototype> type)
        => KsMinigameModifierRules.GetOffered(ProtoMan, type);

    public bool IsSelected(Entity<KsMinigameLobbyComponent> lobby, ProtoId<KsMinigameModifierPrototype> id)
        => lobby.Comp.Modifiers.ContainsKey(id);

    /// <summary>Selects, updates or clears a modifier. Every number the client sent goes through <see cref="KsMinigameModifierRules.Snap"/>.</summary>
    public KsPopupMessage? SetModifier(
        Entity<KsMinigameLobbyComponent> lobby,
        ProtoId<KsMinigameModifierPrototype> id,
        bool selected,
        float value)
    {
        if (!ProtoMan.TryIndex(id, out var modifier) || !KsMinigameModifierRules.IsOffered(modifier, lobby.Comp.Minigame))
            return KsMinigameRefusals.UnknownModifier;

        // Unselecting is always allowed.
        if (!selected)
        {
            lobby.Comp.Modifiers.Remove(id);
            Revalidate(lobby);
            return null;
        }

        var snapped = KsMinigameModifierRules.Snap(modifier.Slider, value);
        if (lobby.Comp.Modifiers.ContainsKey(id))
        {
            lobby.Comp.Modifiers[id] = snapped;
            return null;
        }

        if (KsMinigameModifierRules.FindConflict(modifier, lobby.Comp.Modifiers, ProtoMan) is { } conflict)
            return KsMinigameRefusals.ModifierConflict(ProtoMan.Index(conflict).Name);

        lobby.Comp.Modifiers[id] = snapped;
        Revalidate(lobby);
        return null;
    }

    /// <summary>
    ///     Replaces every selected Random modifier with (int)value others picked uniformly from what is left, at their
    ///         default values, respecting conflicts. Call once, right after the options' own randoms are resolved.
    /// </summary>
    public void ResolveRandom(Entity<KsMinigameLobbyComponent> lobby)
    {
        var randoms = lobby.Comp.Modifiers
            .Where(pair => ProtoMan.TryIndex(pair.Key, out var modifier) && modifier.PicksRandom)
            .ToList();

        // Every Random goes before any is resolved: a second one still selected would conflict with every candidate.
        foreach (var (randomId, _) in randoms)
            lobby.Comp.Modifiers.Remove(randomId);

        foreach (var (_, countValue) in randoms)
        {
            var count = (int) countValue;
            for (var i = 0; i < count; i++)
            {
                var candidates = GetOffered(lobby.Comp.Minigame)
                    .Where(modifier => !modifier.PicksRandom
                        && !modifier.RandomExempt
                        && !lobby.Comp.Modifiers.ContainsKey(modifier.ID)
                        && KsMinigameModifierRules.FindConflict(modifier, lobby.Comp.Modifiers, ProtoMan) == null)
                    .ToList();

                if (candidates.Count == 0)
                    break;

                var picked = _random.Pick(candidates);
                lobby.Comp.Modifiers[picked.ID] = picked.Slider?.Default ?? 1f;
            }
        }
    }

    /// <summary>Copies every selected modifier's body components onto a player's clone.</summary>
    public void ApplyToPlayer(Entity<KsMinigameLobbyComponent> lobby, EntityUid body)
    {
        foreach (var (id, value) in lobby.Comp.Modifiers)
        {
            if (ProtoMan.TryIndex(id, out var modifier))
                AddScaled(body, modifier.PlayerComponents, value);
        }
    }

    /// <summary>Copies every selected modifier's arena components onto the arena map entity.</summary>
    public void ApplyToArena(Entity<KsMinigameLobbyComponent> lobby, EntityUid arena)
    {
        // Mapped out before any modifier spawns something that could cut a room off.
        _arenaTiles.GetReachableTiles(arena);

        foreach (var (id, value) in lobby.Comp.Modifiers)
        {
            if (ProtoMan.TryIndex(id, out var modifier))
                AddScaled(arena, modifier.ArenaComponents, value);
        }
    }

    /// <summary>
    ///     Stops every selected modifier that acts on its own (<see cref="IKsMinigameModifierHazard"/>): removes those
    ///         components from the arena and the given bodies. Called when the match ends, before its end delay.
    /// </summary>
    public void StopHazards(Entity<KsMinigameLobbyComponent> lobby, EntityUid? arena, IEnumerable<EntityUid> bodies)
    {
        var bodyList = bodies.ToList();
        foreach (var (id, _) in lobby.Comp.Modifiers)
        {
            if (!ProtoMan.TryIndex(id, out var modifier))
                continue;

            if (arena is { } arenaUid)
                RemoveHazards(arenaUid, modifier.ArenaComponents);

            foreach (var body in bodyList)
                RemoveHazards(body, modifier.PlayerComponents);
        }
    }

    private void RemoveHazards(EntityUid target, ComponentRegistry registry)
    {
        if (TerminatingOrDeleted(target))
            return;

        foreach (var (_, entry) in registry)
        {
            if (entry.Component is IKsMinigameModifierHazard)
                RemComp(target, entry.Component.GetType());
        }
    }

    /// <summary>
    ///     Mirrors <c>EntityManager.AddComponents</c>, but writes a scaled value onto the component before it is added,
    ///         so its <c>ComponentStartup</c> and <c>MapInitEvent</c> handlers already see it.
    /// </summary>
    private void AddScaled(EntityUid target, ComponentRegistry registry, float value)
    {
        foreach (var (name, entry) in registry)
        {
            var registration = Factory.GetRegistration(name);
            var component = Factory.GetComponent(registration);
            _serialization.CopyTo(entry.Component, ref component, notNullableOverride: true);
            if (component is IKsMinigameModifierScaled scaled)
                scaled.ModifierValue = value;

            AddComp(target, component, overwrite: true);
        }
    }

    private void Revalidate(Entity<KsMinigameLobbyComponent> lobby)
        => _options.Revalidate(lobby);
}
