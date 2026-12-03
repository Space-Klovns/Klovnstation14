using Content.Server._KS14.Audio.Jukebox;
using Content.Server.Audio.Jukebox;
using Content.Shared._KS14.CrewVehicle.Intercom;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared.Audio.Jukebox;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.CrewVehicle.Intercom;

/// <summary>
///     While a crew vehicle's intercom is on, the music its dash jukebox plays is also played from the hull, on the world
///         outside, as far as the intercom's music range: the same track, at the jukebox's volume and from the place it
///         has got to. It follows the jukebox as it is played, paused, stopped, changed, sought and turned up or down,
///         and stops with the intercom, the jukebox, the dash or the hull.
/// </summary>
/// <remarks>
///     <para>
///         Everything here is a reaction to a change: the intercom's switch, the messages the jukebox's window sends
///             (handled after <see cref="JukeboxSystem"/> has), and <see cref="KsJukeboxStreamChangedEvent"/> for what
///             the jukebox does by itself. Each makes <see cref="Refresh"/> bring the hull's copy into line with the
///             jukebox's stream, so a change missed is put right by the next.
///     </para>
///     <para>
///         The copy is an audio entity of its own, so the music inside is left as it was.
///     </para>
/// </remarks>
public sealed partial class KsCrewVehicleIntercomMusicSystem : EntitySystem
{
    /// <summary>
    ///     How far the copy may be from the jukebox's place in the track before it is moved. Both run on the server's
    ///         clock, so they stay together; this is only for a seek, in seconds.
    /// </summary>
    private const float PositionTolerance = 0.05f;

    private readonly List<EntityUid> _scratchHulls = new();

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedKsCrewVehicleInteriorSystem _interiorSystem = default!;
    [Dependency] private EntityQuery<AudioComponent> _audioQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehicleIntercomComponent> _intercomQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehicleIntercomMusicComponent> _musicQuery = default!;

    [SubscribeLocalEvent]
    private void OnIntercomToggled(Entity<KsCrewVehicleIntercomComponent> hull, ref KsCrewVehicleIntercomToggledEvent args)
    {
        Refresh(hull.Owner);
    }

    [SubscribeLocalEvent]
    private void OnIntercomShutdown(Entity<KsCrewVehicleIntercomComponent> hull, ref ComponentShutdown args)
    {
        StopCopy(hull.Owner);
    }

    // The jukebox's own handlers go first: they make or end the stream this follows.
    [SubscribeLocalEvent(after: [typeof(JukeboxSystem)])]
    private void OnPlaying(Entity<KsCrewVehicleIntercomPanelComponent> panel, ref JukeboxPlayingMessage args)
    {
        RefreshFor(panel.Owner);
    }

    [SubscribeLocalEvent(after: [typeof(JukeboxSystem)])]
    private void OnPause(Entity<KsCrewVehicleIntercomPanelComponent> panel, ref JukeboxPauseMessage args)
    {
        RefreshFor(panel.Owner);
    }

    [SubscribeLocalEvent(after: [typeof(JukeboxSystem)])]
    private void OnStop(Entity<KsCrewVehicleIntercomPanelComponent> panel, ref JukeboxStopMessage args)
    {
        RefreshFor(panel.Owner);
    }

    // The jukebox's by-value class messages: only the (uid, component, args) handler form takes them (RA0054).
    [SubscribeLocalEvent(after: [typeof(JukeboxSystem)])]
    private void OnSelected(EntityUid uid, KsCrewVehicleIntercomPanelComponent component, JukeboxSelectedMessage args)
    {
        RefreshFor(uid);
    }

    [SubscribeLocalEvent(after: [typeof(JukeboxSystem)])]
    private void OnSetTime(EntityUid uid, KsCrewVehicleIntercomPanelComponent component, JukeboxSetTimeMessage args)
    {
        RefreshFor(uid);
    }

    [SubscribeLocalEvent(after: [typeof(JukeboxSystem)])]
    private void OnSetVolume(EntityUid uid, KsCrewVehicleIntercomPanelComponent component, JukeboxSetVolumeMessage args)
    {
        RefreshFor(uid);
    }

    [SubscribeLocalEvent]
    private void OnStreamChanged(Entity<KsCrewVehicleIntercomPanelComponent> panel, ref KsJukeboxStreamChangedEvent args)
    {
        RefreshFor(panel.Owner);
    }

    [SubscribeLocalEvent]
    private void OnPanelShutdown(Entity<KsCrewVehicleIntercomPanelComponent> panel, ref ComponentShutdown args)
    {
        // The dash is going, with its jukebox: what its stream was is no longer a reason to play. Found by what it
        //      plays, as a dash on its way out may no longer say which interior it is in.
        _scratchHulls.Clear();
        var query = EntityQueryEnumerator<KsCrewVehicleIntercomMusicComponent>();
        while (query.MoveNext(out var hullUid, out var music))
        {
            // The jukebox's shutdown may have ended its stream already: a stream that is gone is as good a reason.
            if (music.Source is { } source && (!TryComp(source, out TransformComponent? sourceTransform) || sourceTransform.ParentUid == panel.Owner))
                _scratchHulls.Add(hullUid);
        }

        // After the walk: refreshing may remove the component it is walking.
        foreach (var hullUid in _scratchHulls)
        {
            Refresh(hullUid, excludedDash: panel.Owner);
        }

        _scratchHulls.Clear();
    }

    private void RefreshFor(EntityUid panelUid, EntityUid? excludedDash = null)
    {
        if (_interiorSystem.TryGetVehicle(panelUid, out var vehicle))
            Refresh(vehicle.Value.Owner, excludedDash);
    }

    /// <summary>
    ///     Brings what plays from the hull into line with the dash jukebox's stream: started, moved to its place in the
    ///         track and at its volume and state, or stopped when there is nothing for it to follow.
    /// </summary>
    private void Refresh(EntityUid hullUid, EntityUid? excludedDash = null)
    {
        if (!_intercomQuery.TryComp(hullUid, out var intercom) ||
            !intercom.Enabled ||
            !TryGetPlayingStream(hullUid, excludedDash, out var source, out var sourceAudio))
        {
            StopCopy(hullUid);
            return;
        }

        var music = EnsureComp<KsCrewVehicleIntercomMusicComponent>(hullUid);
        if (music.Source != source || !_audioQuery.TryComp(music.Stream, out var copyAudio) || copyAudio.LifeStage > ComponentLifeStage.Running)
        {
            music.Stream = _audioSystem.Stop(music.Stream);
            music.Source = source;

            var parameters = AudioParams.Default
                .WithMaxDistance(intercom.MusicRange)
                .WithVolume(sourceAudio.Params.Volume);
            if (_audioSystem.PlayPvs(new ResolvedPathSpecifier(sourceAudio.FileName), hullUid, parameters) is not { } started)
            {
                RemComp<KsCrewVehicleIntercomMusicComponent>(hullUid);
                return;
            }

            music.Stream = started.Entity;
            copyAudio = started.Component;
        }

        var copyUid = music.Stream!.Value;
        _audioSystem.SetVolume(copyUid, sourceAudio.Params.Volume, copyAudio);
        _audioSystem.SetState(copyUid, sourceAudio.State, component: copyAudio);

        var wanted = PositionOf(sourceAudio);
        if (MathF.Abs(PositionOf(copyAudio) - wanted) > PositionTolerance)
            _audioSystem.SetPlaybackPosition((copyUid, copyAudio), wanted);
    }

    /// <summary>
    ///     The stream of a jukebox on <paramref name="hullUid"/>'s interior that is playing or paused, if any.
    /// </summary>
    private bool TryGetPlayingStream(EntityUid hullUid, EntityUid? excludedDash, out EntityUid stream, out AudioComponent audio)
    {
        stream = default;
        audio = default!;

        var query = EntityQueryEnumerator<KsCrewVehicleIntercomPanelComponent, JukeboxComponent>();
        while (query.MoveNext(out var dashUid, out _, out var jukebox))
        {
            if (dashUid == excludedDash ||
                TerminatingOrDeleted(dashUid) ||
                jukebox.AudioStream is not { } streamUid ||
                !_audioQuery.TryComp(streamUid, out var streamAudio) ||
                streamAudio.LifeStage > ComponentLifeStage.Running ||
                EntityManager.IsQueuedForDeletion(streamUid) ||
                streamAudio.State == AudioState.Stopped ||
                !_interiorSystem.TryGetVehicle(dashUid, out var vehicle) ||
                vehicle.Value.Owner != hullUid)
            {
                continue;
            }

            stream = streamUid;
            audio = streamAudio;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     How far into the track an audio entity is, in seconds.
    /// </summary>
    private float PositionOf(AudioComponent audio)
        => (float)((audio.PauseTime ?? _gameTiming.CurTime) - audio.AudioStart).TotalSeconds;

    private void StopCopy(EntityUid hullUid)
    {
        if (!_musicQuery.TryComp(hullUid, out var music))
            return;

        music.Stream = _audioSystem.Stop(music.Stream);
        RemComp<KsCrewVehicleIntercomMusicComponent>(hullUid);
    }
}
