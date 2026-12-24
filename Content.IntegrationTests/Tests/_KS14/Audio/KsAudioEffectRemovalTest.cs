using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Audio;
using NUnit.Framework;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Audio;

/// <summary>
///     Removing an audio effect clears the sound's auxiliary, without making another auxiliary to stand in for none.
/// </summary>
[TestFixture]
[TestOf(typeof(AudioEffectSystem))]
public sealed class KsAudioEffectRemovalTest : GameTest
{
    private static readonly ProtoId<AudioPresetPrototype> Preset = "KsTestAudioEffectRemoval";

    [TestPrototypes]
    private const string Prototypes = @"
- type: audioPreset
  id: KsTestAudioEffectRemoval
";

    [Test]
    public async Task RemovingClearsTheAuxiliary()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var audioEffectSystem = server.System<AudioEffectSystem>();
            var sound = server.System<SharedAudioSystem>().PlayPvs(
                new SoundPathSpecifier("/Audio/Effects/adminhelp.ogg"), testMap.GridCoords);
            Assert.That(sound, Is.Not.Null);
            var audioEntity = new Entity<AudioComponent>(sound!.Value.Entity, sound.Value.Component);

            Assert.That(audioEffectSystem.TryAddEffect(audioEntity, Preset), Is.True);
            Assert.That(audioEntity.Comp.Auxiliary, Is.Not.Null);
            var auxiliaryCount = server.EntMan.AllEntities<AudioAuxiliaryComponent>().Count();

            Assert.That(audioEffectSystem.TryRemoveEffect(audioEntity), Is.True);
            Assert.That(audioEntity.Comp.Auxiliary, Is.Null, "the sound still has an auxiliary");
            Assert.That(server.EntMan.AllEntities<AudioAuxiliaryComponent>().Count(), Is.EqualTo(auxiliaryCount),
                "removing an effect made another auxiliary");
        });
    }
}
