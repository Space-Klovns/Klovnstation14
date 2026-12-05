using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Voices;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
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
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private NpcLineOfSightSystem _npcLineOfSightSystem = default!;
    [Dependency] private NpcVoiceSystem _npcVoiceSystem = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;
    [Dependency] private EntityQuery<NpcFactionMemberComponent> _factionMemberQuery = default!;

    /// <summary>
    ///     Each NPC with the settings that saw the comrade drop starts hesitating. Deaths are rare, so this walks every fairness
    ///         NPC once.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnKsNpcFairnessDowned(ref KsNpcFairnessDownedEvent args)
    {
        var downedUid = args.DownedUid;
        var downedMapCoordinates = _transformSystem.GetMapCoordinates(downedUid);
        var downedEntity = (downedUid, _factionMemberQuery.CompOrNull(downedUid));

        var query = EntityQueryEnumerator<KsNpcFairnessComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var fairnessComponent, out var transformComponent))
        {
            if (uid == downedUid ||
                fairnessComponent.Mistakes is not { } settings ||
                settings.MaxHesitateTime <= TimeSpan.Zero ||
                transformComponent.MapID != downedMapCoordinates.MapId)
            {
                continue;
            }

            var mapCoordinates = _transformSystem.GetMapCoordinates((uid, transformComponent));
            if ((mapCoordinates.Position - downedMapCoordinates.Position).Length() > settings.HesitateRange ||
                !_mobStateSystem.IsAlive(uid) ||
                !_npcFactionSystem.IsEntityFriendly((uid, _factionMemberQuery.CompOrNull(uid)), downedEntity) ||
                settings.HesitateNeedsSight &&
                !_npcLineOfSightSystem.InLineOfSight(mapCoordinates, downedMapCoordinates, settings.HesitateRange))
            {
                continue;
            }

            StartHesitating((uid, fairnessComponent), settings);
        }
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
