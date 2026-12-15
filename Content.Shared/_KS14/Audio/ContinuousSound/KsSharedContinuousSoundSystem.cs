using Robust.Shared.Collections;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Audio.ContinuousSound;

/// <summary>
///     Turns <see cref="KsContinuousSoundPrototype"/>s on and off on entities. The server only records which are on
///         and since when; each client plays the start, loop and end clips from that.
/// </summary>
public abstract partial class KsSharedContinuousSoundSystem : EntitySystem
{
    [Dependency] protected IGameTiming GameTiming = default!;
    [Dependency] private EntityQuery<KsContinuousSoundComponent> _continuousSoundQuery = default!;

    /// <summary>
    ///     How long a stop stays in <see cref="KsContinuousSoundComponent.StoppedAt"/>. Longer than any end clip;
    ///         a record older than its end clip acts as no record at all.
    /// </summary>
    public static readonly TimeSpan StoppedRecordLifetime = TimeSpan.FromSeconds(60);

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsContinuousSoundComponent> entity, ref MapInitEvent args)
    {
        // Sounds listed in YAML read as zero (as every saved time does in a prototype): on from now.
        if (entity.Comp.ActiveSince.Count == 0)
            return;

        var keys = new ValueList<ProtoId<KsContinuousSoundPrototype>>(entity.Comp.ActiveSince.Keys);
        foreach (var key in keys)
            entity.Comp.ActiveSince[key] = GameTiming.CurTime;

        Dirty(entity);
        OnChanged(entity);
    }

    /// <summary>
    ///     Turns a sound on or off. Idempotent and cheap: turning on a sound that is already on changes nothing,
    ///         so callers can state the truth whenever they like (every tick, every state handler) without tracking
    ///         whether they already did. Works from predicted shared code and from server-only code.
    /// </summary>
    public void SetActive(EntityUid uid, ProtoId<KsContinuousSoundPrototype> sound, bool active)
    {
        if (active)
        {
            if (_continuousSoundQuery.TryComp(uid, out var existing) && existing.ActiveSince.ContainsKey(sound))
                return;

            if (!ProtoMan.HasIndex(sound))
            {
                Log.Error($"Tried to turn on unknown continuous sound {sound} on {ToPrettyString(uid)}");
                return;
            }

            var component = existing ?? EnsureComp<KsContinuousSoundComponent>(uid);
            var now = GameTiming.CurTime;
            PruneStopped(component, now);
            component.StoppedAt.Remove(sound);
            component.ActiveSince[sound] = now;
            Dirty(uid, component);
            OnChanged((uid, component));
        }
        else
        {
            if (!_continuousSoundQuery.TryComp(uid, out var component) || !component.ActiveSince.Remove(sound))
                return;

            var now = GameTiming.CurTime;
            PruneStopped(component, now);
            component.StoppedAt[sound] = now;
            Dirty(uid, component);
            OnChanged((uid, component));
        }
    }

    /// <summary>
    ///     Whether a sound is on.
    /// </summary>
    public bool IsActive(Entity<KsContinuousSoundComponent?> entity, ProtoId<KsContinuousSoundPrototype> sound)
    {
        return _continuousSoundQuery.Resolve(entity, ref entity.Comp, logMissing: false)
            && entity.Comp.ActiveSince.ContainsKey(sound);
    }

    /// <summary>
    ///     Turns every sound on this entity off, each playing its end clip.
    /// </summary>
    public void StopAll(Entity<KsContinuousSoundComponent?> entity)
    {
        if (!_continuousSoundQuery.Resolve(entity, ref entity.Comp, logMissing: false)
            || entity.Comp.ActiveSince.Count == 0)
            return;

        var now = GameTiming.CurTime;
        PruneStopped(entity.Comp, now);
        foreach (var sound in entity.Comp.ActiveSince.Keys)
            entity.Comp.StoppedAt[sound] = now;

        entity.Comp.ActiveSince.Clear();
        Dirty(entity);
        OnChanged((entity.Owner, entity.Comp));
    }

    /// <summary>
    ///     Called whenever <see cref="KsContinuousSoundComponent"/> changed here (not when a state is applied), so a
    ///         client can react to its own predicted changes.
    /// </summary>
    protected virtual void OnChanged(Entity<KsContinuousSoundComponent> entity)
    {
    }

    protected static bool PruneStopped(KsContinuousSoundComponent component, TimeSpan now)
    {
        if (component.StoppedAt.Count == 0)
            return false;

        var expired = new ValueList<ProtoId<KsContinuousSoundPrototype>>();
        foreach (var (sound, stoppedAt) in component.StoppedAt)
        {
            if (now - stoppedAt > StoppedRecordLifetime)
                expired.Add(sound);
        }

        if (expired.Count == 0)
            return false;

        foreach (var sound in expired)
            component.StoppedAt.Remove(sound);

        return true;
    }
}
