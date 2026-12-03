#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server._KS14.CrewVehicle.Intercom;
using Content.Shared._KS14.CrewVehicle.Intercom;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared.Audio.Jukebox;
using NUnit.Framework;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     The dash jukebox's music is also played from the humvee's hull while the intercom is on, following the jukebox. The
///         tracks are the catalog's, and the range comes from the hull's own intercom.
/// </summary>
/// <remarks>
///     The jukebox is driven with the messages its window sends, as <c>SharedUserInterfaceSystem</c> raises them.
/// </remarks>
[TestOf(typeof(KsCrewVehicleIntercomMusicSystem))]
public sealed class KsCrewVehicleIntercomMusicTest : KsCrewVehicleDriveTestBase
{
    private static readonly EntProtoId Humvee = "KsCrewVehicleHumvee";

    private EntityUid DashOf(HullScene scene)
    {
        var interiorMap = SComp<KsCrewVehicleInteriorComponent>(scene.Hull).InteriorMap;
        return SEntMan.AllEntities<KsCrewVehicleIntercomPanelComponent>()
            .Single(panel => SComp<TransformComponent>(panel).MapUid == interiorMap).Owner;
    }

    /// <summary>
    ///     Two tracks of the catalog with different files, ordered.
    /// </summary>
    private (ProtoId<JukeboxPrototype> First, ProtoId<JukeboxPrototype> Second) Tracks()
    {
        var tracks = Server.ProtoMan.EnumeratePrototypes<JukeboxPrototype>()
            .GroupBy(track => track.Path.Path)
            .Select(group => group.First())
            .OrderBy(track => track.ID)
            .Take(2)
            .ToList();
        Assert.That(tracks, Has.Count.EqualTo(2), "precondition: the catalog has two tracks");
        return (tracks[0].ID, tracks[1].ID);
    }

    private string PathOf(ProtoId<JukeboxPrototype> track) => Server.ProtoMan.Index(track).Path.Path.ToString();

    private void Send(EntityUid dash, BoundUserInterfaceMessage message)
    {
        SEntMan.EventBus.RaiseLocalEvent(dash, (object)message, true);
    }

    private void SetIntercom(HullScene scene, bool enabled)
    {
        SEntMan.System<KsCrewVehicleIntercomSystem>().SetEnabled(SEntity<KsCrewVehicleIntercomComponent>(scene.Hull), enabled);
    }

    /// <summary>
    ///     What plays from the hull: the audio entities attached to it.
    /// </summary>
    private List<Entity<AudioComponent>> PlayingFrom(HullScene scene)
    {
        return SEntMan.AllEntities<AudioComponent>()
            .Where(audio => SComp<TransformComponent>(audio).ParentUid == scene.Hull && !SEntMan.IsQueuedForDeletion(audio))
            .ToList();
    }

    private Entity<AudioComponent> JukeboxStream(EntityUid dash)
    {
        var stream = SComp<JukeboxComponent>(dash).AudioStream;
        Assert.That(stream, Is.Not.Null, "precondition: the jukebox has a stream");
        return (stream!.Value, SEntMan.GetComponent<AudioComponent>(stream.Value));
    }

    private float PositionOf(Entity<AudioComponent> audio)
        => (float)((audio.Comp.PauseTime ?? STiming.CurTime) - audio.Comp.AudioStart).TotalSeconds;

    /// <summary>
    ///     A parked humvee with the first track playing in its dash, and the intercom as asked.
    /// </summary>
    private async Task<(HullScene Scene, EntityUid Dash)> PlayingAsync(bool intercomOn)
    {
        var scene = await SpawnHullAsync(Vector2.Zero, Humvee);
        var (first, _) = Tracks();
        var dash = default(EntityUid);
        await Server.WaitPost(() =>
        {
            dash = DashOf(scene);
            SetIntercom(scene, intercomOn);
            Send(dash, new JukeboxSelectedMessage(first));
            Send(dash, new JukeboxPlayingMessage());
        });
        await RunTicks(3);
        return (scene, dash);
    }

    [Test]
    public async Task TheHullPlaysTheTrackOnlyWhileTheIntercomIsOn()
    {
        var (scene, dash) = await PlayingAsync(intercomOn: false);
        var (first, _) = Tracks();

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<Content.Shared.Audio.Jukebox.SharedJukeboxSystem>().IsPlaying((dash, null)), Is.True,
                "precondition: the jukebox plays inside");
            Assert.That(PlayingFrom(scene), Is.Empty, "off: nothing plays outside");

            SetIntercom(scene, true);
            var played = PlayingFrom(scene);
            Assert.That(played, Has.Count.EqualTo(1), "on: the hull plays it");
            Assert.That(played[0].Comp.FileName, Is.EqualTo(PathOf(first)), "the same track");
            Assert.That(played[0].Comp.Params.MaxDistance, Is.EqualTo(SComp<KsCrewVehicleIntercomComponent>(scene.Hull).MusicRange),
                "as far as the intercom's music range");
            Assert.That(PositionOf(played[0]), Is.EqualTo(PositionOf(JukeboxStream(dash))).Within(0.1f), "from where the jukebox has got to");

            SetIntercom(scene, false);
            Assert.That(PlayingFrom(scene), Is.Empty, "off again: it stops");
            Assert.That(JukeboxStream(dash).Comp.State, Is.EqualTo(AudioState.Playing), "and the music inside plays on");
        });
    }

    [Test]
    public async Task SwitchingOnWhileAlreadyPlayingJoinsMidTrack()
    {
        var (scene, dash) = await PlayingAsync(intercomOn: false);
        await RunTicks(TickRate * 2);

        await Server.WaitAssertion(() =>
        {
            SetIntercom(scene, true);
            var played = PlayingFrom(scene).Single();
            Assert.That(PositionOf(JukeboxStream(dash)), Is.GreaterThan(1.5f), "precondition: the track is well in");
            Assert.That(PositionOf(played), Is.EqualTo(PositionOf(JukeboxStream(dash))).Within(0.1f), "not from the start");
        });
    }

    [Test]
    public async Task TheHullFollowsPauseSeekVolumeAndStop()
    {
        var (scene, dash) = await PlayingAsync(intercomOn: true);

        await Server.WaitAssertion(() => Assert.That(PlayingFrom(scene), Has.Count.EqualTo(1), "precondition: it plays outside"));

        await Server.WaitPost(() => Send(dash, new JukeboxPauseMessage()));
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(JukeboxStream(dash).Comp.State, Is.EqualTo(AudioState.Paused), "precondition: paused inside");
            Assert.That(PlayingFrom(scene).Single().Comp.State, Is.EqualTo(AudioState.Paused), "paused outside");
        });

        await Server.WaitPost(() => Send(dash, new JukeboxSetTimeMessage(40f)));
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(PositionOf(JukeboxStream(dash)), Is.GreaterThan(30f), "precondition: sought inside");
            Assert.That(PositionOf(PlayingFrom(scene).Single()), Is.EqualTo(PositionOf(JukeboxStream(dash))).Within(0.1f), "and outside");
        });

        await Server.WaitPost(() => Send(dash, new JukeboxPlayingMessage()));
        await RunTicks(2);
        await Server.WaitAssertion(() =>
            Assert.That(PlayingFrom(scene).Single().Comp.State, Is.EqualTo(AudioState.Playing), "playing again outside"));

        var volumeBefore = 0f;
        await Server.WaitPost(() =>
        {
            volumeBefore = JukeboxStream(dash).Comp.Params.Volume;
            Send(dash, new JukeboxSetVolumeMessage(40f));
        });
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(JukeboxStream(dash).Comp.Params.Volume, Is.Not.EqualTo(volumeBefore), "precondition: the volume changed inside");
            Assert.That(PlayingFrom(scene).Single().Comp.Params.Volume, Is.EqualTo(JukeboxStream(dash).Comp.Params.Volume), "and outside");
        });

        await Server.WaitPost(() => Send(dash, new JukeboxStopMessage()));
        await RunTicks(2);
        await Server.WaitAssertion(() => Assert.That(PlayingFrom(scene), Is.Empty, "stopped outside with the jukebox"));
    }

    [Test]
    public async Task ChangingTheSongChangesWhatPlaysOutside()
    {
        var (scene, dash) = await PlayingAsync(intercomOn: true);
        var (_, second) = Tracks();

        await Server.WaitPost(() => Send(dash, new JukeboxSelectedMessage(second)));
        await RunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var played = PlayingFrom(scene);
            Assert.That(played, Has.Count.EqualTo(1), "one track outside, not two");
            Assert.That(played[0].Comp.FileName, Is.EqualTo(PathOf(second)), "the new one");
        });
    }

    /// <summary>
    ///     A track that runs out, and autoplay starting the next, are the jukebox's own doing, with no message from
    ///         anyone.
    /// </summary>
    [Test]
    public async Task TheHullFollowsWhatTheJukeboxDoesBySelf()
    {
        var (scene, dash) = await PlayingAsync(intercomOn: true);
        var (first, second) = Tracks();

        // The track runs out.
        await Server.WaitPost(() => SEntMan.QueueDeleteEntity(JukeboxStream(dash).Owner));
        await RunTicks(3);
        await Server.WaitAssertion(() => Assert.That(PlayingFrom(scene), Is.Empty, "it ends outside when it ends inside"));

        // Autoplay: the next of the queue, once one runs out.
        await Server.WaitPost(() =>
        {
            Send(dash, new JukeboxSetAutoplayMessage(true));
            Send(dash, new JukeboxSetQueueMessage(new List<ProtoId<JukeboxPrototype>> { first, second }));
            Send(dash, new JukeboxSelectedMessage(first));
            Send(dash, new JukeboxPlayingMessage());
        });
        await RunTicks(3);
        await Server.WaitAssertion(() => Assert.That(PlayingFrom(scene).Single().Comp.FileName, Is.EqualTo(PathOf(first)), "precondition: the first plays"));

        await Server.WaitPost(() => SEntMan.QueueDeleteEntity(JukeboxStream(dash).Owner));
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var played = PlayingFrom(scene);
            Assert.That(played, Has.Count.EqualTo(1), "autoplay's next track plays outside as well");
            Assert.That(played[0].Comp.FileName, Is.EqualTo(PathOf(second)), "the next of the queue");
        });
    }

    [Test]
    public async Task DeletingTheDashStopsIt()
    {
        var (scene, dash) = await PlayingAsync(intercomOn: true);
        await Server.WaitAssertion(() => Assert.That(PlayingFrom(scene), Has.Count.EqualTo(1), "precondition: it plays outside"));

        await Server.WaitPost(() => SEntMan.DeleteEntity(dash));
        await RunTicks(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(PlayingFrom(scene), Is.Empty, "no music from a dash that is gone");
            Assert.That(SEntMan.HasComponent<KsCrewVehicleIntercomMusicComponent>(scene.Hull), Is.False, "and nothing is left on the hull");
        });
    }

    /// <summary>
    ///     The copy is played attached to the hull, which is what takes it along to another map and deletes it with the
    ///         hull; one played at the hull's place would stay behind.
    /// </summary>
    [Test]
    public async Task MovingTheHullToAnotherMapTakesWhatItPlaysAlong()
    {
        var (scene, _) = await PlayingAsync(intercomOn: true);
        var otherMapId = (await Pair.CreateTestMap()).MapId;
        EntityUid played = default;
        await Server.WaitPost(() =>
        {
            played = SComp<KsCrewVehicleIntercomMusicComponent>(scene.Hull).Stream!.Value;
            SEntMan.System<SharedTransformSystem>().SetMapCoordinates(scene.Hull, new MapCoordinates(Vector2.Zero, otherMapId));
        });
        await RunTicks(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(played), Is.True, "it plays on");
            Assert.That(SComp<TransformComponent>(played).MapID, Is.EqualTo(otherMapId), "on the map the hull went to");
        });
    }

    [Test]
    public async Task DeletingTheHullDeletesWhatItPlays()
    {
        var (scene, _) = await PlayingAsync(intercomOn: true);
        EntityUid played = default;
        await Server.WaitPost(() => played = SComp<KsCrewVehicleIntercomMusicComponent>(scene.Hull).Stream!.Value);

        await Server.WaitPost(() => SEntMan.DeleteEntity(scene.Hull));
        await RunTicks(3);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(played), Is.False, "the music goes with the hull"));
    }

    /// <summary>
    ///     The intercom taken off a hull that stays: nothing is left to switch the music off, so it stops then.
    /// </summary>
    [Test]
    public async Task RemovingTheIntercomStopsIt()
    {
        var (scene, _) = await PlayingAsync(intercomOn: true);
        EntityUid played = default;
        await Server.WaitPost(() => played = SComp<KsCrewVehicleIntercomMusicComponent>(scene.Hull).Stream!.Value);

        await Server.WaitPost(() => SEntMan.RemoveComponent<KsCrewVehicleIntercomComponent>(scene.Hull));
        await RunTicks(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(played), Is.False, "no music from a hull without an intercom");
            Assert.That(SEntMan.HasComponent<KsCrewVehicleIntercomMusicComponent>(scene.Hull), Is.False, "and nothing is left on the hull");
        });
    }
}
