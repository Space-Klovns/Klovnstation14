#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Swarm;
using Content.Shared._KS14.Flood;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Impacts;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Fluids.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// What the Flood sound and look like when they act and are hit.
/// </summary>
[TestOf(typeof(KsFloodSounds))]
public sealed class KsFloodSensoryTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const string Builder = "KsTestFloodSensoryBuilder";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  parent: KsFloodConstructor
  id: {Builder}
  components:
  - type: KsFloodBuilder
    range: 2
    recovery: 0
";

    private static readonly EntProtoId Constructor = "KsFloodConstructor";
    private readonly EntProtoId _builderPrototype = Builder;
    private static readonly EntProtoId Wall = "KsFloodWall";
    private static readonly EntProtoId Infector = "KsFloodInfector";
    private static readonly ProtoId<SoundCollectionPrototype> HitSounds = "KsFloodHit";
    private static readonly ProtoId<SoundCollectionPrototype> BuildSounds = "KsFloodBuild";
    private static readonly ProtoId<SoundCollectionPrototype> GibSounds = "gib";
    private static readonly ProtoId<KsImpactMaterialPrototype> FloodFlesh = "KsFloodFlesh";

    private const string Ichor = "KsFloodIchor";

    /// <summary>
    /// Deletes every sound, so that what is heard afterwards is new.
    /// </summary>
    private void Silence()
    {
        var sounds = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out var uid, out _))
            sounds.Add(uid);

        foreach (var uid in sounds)
            SEntMan.DeleteEntity(uid);
    }

    /// <summary>
    /// The sounds playing from one collection.
    /// </summary>
    private List<AudioComponent> Heard(ProtoId<SoundCollectionPrototype> collection)
    {
        var files = SProtoMan.Index(collection).PickFiles.Select(file => file.ToString()).ToHashSet();
        var heard = new List<AudioComponent>();
        var query = SEntMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out _, out var audioComponent))
        {
            if (files.Contains(audioComponent.FileName))
                heard.Add(audioComponent);
        }

        return heard;
    }

    [Test]
    public async Task FloodSoundAndBleedWhenHit()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() => Assert.Multiple(() =>
        {
            var formUid = SSpawnAtPosition(Constructor, map.GridCoords);
            var impactSystem = SEntMan.System<KsImpactSurfaceSystem>();
            Assert.That(impactSystem.PickMaterial(formUid), Is.EqualTo(FloodFlesh), "A shot Flood form throws no spores.");
            Assert.That(
                SEntMan.GetComponent<BloodstreamComponent>(formUid).BloodReferenceSolution.Contents
                    .Select(content => content.Reagent.Prototype),
                Is.EquivalentTo(new[] { Ichor }),
                "A Flood form does not bleed ichor.");

            var weaponComponent = SEntMan.GetComponent<MeleeWeaponComponent>(formUid);
            var meleeSoundSystem = SEntMan.System<MeleeSoundSystem>();
            Silence();
            meleeSoundSystem.PlayHitSound(formUid, null, "Brute", null, weaponComponent);
            Assert.That(Heard(HitSounds), Is.Not.Empty, "A struck Flood form makes no wet sound.");

            var wallUid = SSpawnAtPosition(Wall, map.GridCoords);
            Assert.That(impactSystem.PickMaterial(wallUid), Is.EqualTo(FloodFlesh), "A shot Flood wall throws no spores.");

            Silence();
            SEntMan.DeleteEntity(wallUid);

            var damageableSystem = SEntMan.System<Content.Shared.Damage.Systems.DamageableSystem>();
            var secondWallUid = SSpawnAtPosition(Wall, map.GridCoords);
            var damage = new Content.Shared.Damage.DamageSpecifier();
            damage.DamageDict.Add("Blunt", 100000);
            damageableSystem.TryChangeDamage(secondWallUid, damage, ignoreResistances: true);
            Assert.That(Heard(GibSounds), Is.Not.Empty, "A destroyed Flood wall makes no sound.");
        }));
    }

    [Test]
    public async Task DeadSwarmMembersLeaveIchor()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<KsFloodSwarmSystem>().SpawnRemains(SSpawnAtPosition(Infector, map.GridCoords));
            var solutionSystem = SEntMan.System<SharedSolutionContainerSystem>();
            var reagents = new List<string>();
            var query = SEntMan.AllEntityQueryEnumerator<PuddleComponent>();
            while (query.MoveNext(out var uid, out var puddleComponent))
            {
                if (solutionSystem.TryGetSolution(uid, puddleComponent.SolutionName, out _, out var solution))
                    reagents.AddRange(solution.Contents.Select(content => (string)content.Reagent.Prototype));
            }

            Assert.That(reagents, Is.EquivalentTo(new[] { Ichor }), "A dead swarm member leaves something but ichor.");
        });
    }

    [Test]
    public async Task BiteKeepsItsPitchVariation()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var formUid = SSpawnAtPosition(Constructor, map.GridCoords);
            var targetUid = SSpawnAtPosition(null, map.GridCoords);
            var weaponComponent = SEntMan.GetComponent<MeleeWeaponComponent>(formUid);
            // A variation of its own, which the usual one for a hit must not replace.
            var bite = new SoundPathSpecifier("/Audio/_KS14/Flood/bite.ogg", AudioParams.Default.WithVariation(0.3f));
            Assert.That(MeleeSoundSystem.DamagePitchVariation, Is.Not.EqualTo(0.3f), "precondition: the two differ");
            weaponComponent.HitSound = bite;

            Silence();
            SEntMan.System<MeleeSoundSystem>().PlayHitSound(targetUid, null, "Brute", null, weaponComponent);
            var query = SEntMan.AllEntityQueryEnumerator<AudioComponent>();
            Assert.That(query.MoveNext(out _, out var audioComponent), Is.True, "The bite is silent.");
            Assert.That(audioComponent!.FileName, Is.EqualTo(bite.Path.ToString()));
            Assert.That(audioComponent.Params.Variation, Is.EqualTo(0.3f),
                "A bite's pitch varies no more than any other hit's.");
        });
    }

    [Test]
    public async Task BuildingIsHeard()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var builderUid = SSpawnAtPosition(_builderPrototype, map.GridCoords);
            Silence();
            var ev = new KsFloodBuildActionEvent
            {
                Performer = builderUid,
                Prototype = Wall.Id,
                Target = new EntityCoordinates(map.Grid, new Vector2(1.5f, 0.5f)),
            };
            SEntMan.EventBus.RaiseLocalEvent(builderUid, ev);

            Assert.That(ev.Handled, Is.True, "The wall was not built.");
            Assert.That(Heard(BuildSounds), Is.Not.Empty, "Building is silent.");
        });
    }
}
