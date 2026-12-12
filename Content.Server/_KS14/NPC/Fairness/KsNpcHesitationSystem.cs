using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Voices;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     A raid NPC that sees a comrade drop freezes for a moment: an NPC with <see cref="KsNpcMistakesSettings.MaxHesitateTime"/>,
///         when a friendly NPC with <see cref="KsNpcFairnessComponent"/> goes down within
///         <see cref="KsNpcMistakesSettings.HesitateRange"/> of it (and in its sight, with
///         <see cref="KsNpcMistakesSettings.HesitateNeedsSight"/>), holds fire for a time drawn between
///         <see cref="KsNpcMistakesSettings.MinHesitateTime"/> and the max, and says its voice set's <c>Shaken</c> callout if
///         it has one. It keeps aiming, and does whatever its HTN plans: only the shot waits
///         (<c>NPCCombatSystem.Klovn.Hesitate.cs</c>). Set on the fall (<see cref="KsNpcFairnessDownedEvent"/>), nothing polls.
/// </summary>
public sealed partial class KsNpcHesitationSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _robustRandom = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private NpcLineOfSightSystem _npcLineOfSightSystem = default!;
    [Dependency] private NpcVoiceSystem _npcVoiceSystem = default!;
    [Dependency] private KsNpcCompanySystem _ksNpcCompanySystem = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;

    private readonly List<Entity<KsNpcFairnessComponent, TransformComponent>> _witnesses = new();

    /// <summary>
    ///     Each friendly NPC with the settings within <see cref="KsNpcMistakesSettings.HesitateRange"/> that saw the comrade
    ///         drop starts hesitating.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnKsNpcFairnessDowned(ref KsNpcFairnessDownedEvent args)
    {
        var downedMapCoordinates = _transformSystem.GetMapCoordinates(args.DownedUid);
        _ksNpcCompanySystem.GetFriendlyWitnesses(args.DownedUid, GetHesitateRange, _witnesses);
        foreach (var (uid, fairnessComponent, transformComponent) in _witnesses)
        {
            var settings = fairnessComponent.Mistakes!;
            if (settings.HesitateNeedsSight &&
                !_npcLineOfSightSystem.InLineOfSight(_transformSystem.GetMapCoordinates((uid, transformComponent)),
                    downedMapCoordinates,
                    settings.HesitateRange))
            {
                continue;
            }

            StartHesitating((uid, fairnessComponent), settings);
        }

        _witnesses.Clear();
    }

    /// <summary>
    ///     How near a comrade must drop for this NPC to hesitate; null for one that never does.
    /// </summary>
    private static float? GetHesitateRange(KsNpcFairnessComponent fairnessComponent)
    {
        return fairnessComponent.Mistakes is { } settings && settings.MaxHesitateTime > TimeSpan.Zero
            ? settings.HesitateRange
            : null;
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is holding fire, shaken. False for an NPC without the settings. Pure.
    /// </summary>
    public bool IsHesitating(EntityUid uid)
    {
        return _fairnessQuery.TryComp(uid, out var fairnessComponent) &&
               _gameTiming.CurTime < fairnessComponent.HesitateUntil;
    }

    /// <summary>
    ///     Holds fire for a newly drawn time, or for what is left of the current hesitation if that is longer; the callout only
    ///         when it was not already hesitating.
    /// </summary>
    private void StartHesitating(Entity<KsNpcFairnessComponent> entity, KsNpcMistakesSettings settings)
    {
        var now = _gameTiming.CurTime;
        var hesitateTime = settings.MaxHesitateTime > settings.MinHesitateTime
            ? _robustRandom.Next(settings.MinHesitateTime, settings.MaxHesitateTime)
            : settings.MaxHesitateTime;

        var wasHesitating = now < entity.Comp.HesitateUntil;
        if (now + hesitateTime > entity.Comp.HesitateUntil)
            entity.Comp.HesitateUntil = now + hesitateTime;

        if (!wasHesitating)
            _npcVoiceSystem.TrySpeakCallout(entity.Owner, NpcCallout.Shaken, settings.ShakenLineCooldown);
    }
}
