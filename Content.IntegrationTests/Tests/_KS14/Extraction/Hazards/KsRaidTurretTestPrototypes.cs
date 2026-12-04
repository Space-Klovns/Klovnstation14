using NUnit.Framework;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     The raid turret tests' own data: three factions (the garrison and the intruders are each other's enemies, and
///         the rogue faction everyone's), a turret that locks on at once, a console with a short wait, and a mob for
///         each side. Nothing here is the live turret's tuning.
/// </summary>
public static class KsRaidTurretTestPrototypes
{
    [TestPrototypes]
    public const string Prototypes = @"
- type: npcFaction
  id: KsRaidTurretTestGarrison
  hostile:
  - KsRaidTurretTestIntruder
  - KsRaidTurretTestRogue

- type: npcFaction
  id: KsRaidTurretTestIntruder
  hostile:
  - KsRaidTurretTestGarrison
  - KsRaidTurretTestRogue

- type: npcFaction
  id: KsRaidTurretTestRogue
  hostile:
  - KsRaidTurretTestGarrison
  - KsRaidTurretTestIntruder

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsRaidTurretTestGarrisonMob
  components:
  - type: Injurable
    damageContainer: Biological
  - type: NpcFactionMember
    factions:
    - KsRaidTurretTestGarrison

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsRaidTurretTestIntruderMob
  components:
  - type: Injurable
    damageContainer: Biological
  - type: NpcFactionMember
    factions:
    - KsRaidTurretTestIntruder

- type: entity
  parent: KsWeaponTurretSyndicateLaserTracking
  id: KsRaidTurretTestTurret
  components:
  - type: NpcFactionMember
    factions:
    - KsRaidTurretTestGarrison
  - type: KsFactionCollisionShooter
  - type: KsTargetLockOn
    lockOnTime: 0.1
  - type: PointLight
    radius: 1.5
    energy: 1.2
    color: '#ffb030'
  - type: KsRaidTurret
    armedFactions: [ KsRaidTurretTestGarrison ]
    rogueFactions: [ KsRaidTurretTestRogue ]
    armedColor: '#ffb030'
    rogueColor: '#ff2a2a'

- type: entity
  id: KsRaidTurretTestConsole
  components:
  - type: Transform
    anchored: true
  - type: Clickable
  - type: InteractionOutline
  - type: Appearance
  - type: ApcPowerReceiver
    powerLoad: 200
  - type: KsRaidTurretConsole
    toggleDelay: 0.5
    rogueDelay: 1
";
}
