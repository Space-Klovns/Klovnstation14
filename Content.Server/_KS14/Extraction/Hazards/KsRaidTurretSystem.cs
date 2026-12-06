using Content.Server._KS14.NPC;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared._KS14.NPC.Systems;
using Content.Shared.NPC.Systems;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     What a raid turret's mode means to its AI: armed shoots its armed factions' enemies, rogue is at war with
///         everyone, off does not work at all (even when something wakes it, such as an EMP ending).
/// </summary>
public sealed partial class KsRaidTurretSystem : SharedKsRaidTurretSystem
{
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private SharedNpcSensorSystem _npcSensorSystem = default!;

    protected override void OnTurretModeChanged(Entity<KsRaidTurretComponent> turret, KsRaidTurretMode mode)
    {
        if (mode == KsRaidTurretMode.Off)
        {
            _npcSystem.SleepNPC(turret.Owner);
            return;
        }

        _npcFactionSystem.ClearFactions(turret.Owner, dirty: false);
        _npcFactionSystem.AddFactions(
            turret.Owner,
            mode == KsRaidTurretMode.Rogue ? turret.Comp.RogueFactions : turret.Comp.ArmedFactions);
        _npcSystem.WakeNPC(turret.Owner);
    }

    protected override void OnRogueOverrideBegin(Entity<KsRaidTurretConsoleComponent> console)
    {
        _npcSensorSystem.DoDisturbance(
            Transform(console).Coordinates,
            console.Comp.RogueDisturbanceRange,
            source: console.Owner);
    }

    [SubscribeLocalEvent]
    private void OnAttemptNpcWork(Entity<KsRaidTurretComponent> entity, ref AttemptNpcWorkEvent args)
    {
        if (entity.Comp.Mode == KsRaidTurretMode.Off)
            args.Cancelled = true;
    }

    [SubscribeLocalEvent]
    private void OnTurretShutdown(Entity<KsRaidTurretComponent> entity, ref ComponentShutdown args)
    {
        if (entity.Comp.Console is { } consoleUid)
            Unlink(consoleUid, entity);
    }

    [SubscribeLocalEvent]
    private void OnConsoleShutdown(Entity<KsRaidTurretConsoleComponent> entity, ref ComponentShutdown args)
    {
        ReleaseTurrets(entity);
    }
}
