using System.Linq;
using Content.Client._KS14.AdminMusic.UI;
using Content.Shared._KS14.AdminMusic;
using Robust.Client;
using Robust.Client.Audio;
using Robust.Client.ResourceManagement;
using Robust.Shared.Audio.Sources;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Client._KS14.AdminMusic;

// Everything here should be relative to ServerTime

public sealed partial class KsAdminMusicManager : IPostInjectInit
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IClientNetManager _netManager = default!;
    [Dependency] private IAudioManager _audioManager = default!;
    [Dependency] private IResourceCache _resourceCache = default!;
    [Dependency] private IBaseClient _client = default!;
    [Dependency] private ILogManager _logManager = default!;

    private ISawmill _sawmill = default!;

    private readonly Dictionary<KsAdminMusicEntry, KsAdminMusicEntryData> _activeEntryData = [];

    /// <summary>
    ///     Set of entries that have been ended early. This is used to make sure that
    ///         new incoming entries (from server) that have already been closed, will be closed.
    /// </summary>
    private readonly HashSet<KsAdminMusicEntry> _endedEntries = [];

    private bool _muted;

    /// <summary>
    ///     The entries playing or about to. For tests.
    /// </summary>
    internal IReadOnlyDictionary<KsAdminMusicEntry, KsAdminMusicEntryData> ActiveEntryData => _activeEntryData;

    /// <summary>
    ///     How many stopped entries the server still lists. For tests.
    /// </summary>
    internal int EndedEntryCount => _endedEntries.Count;

    /// <summary>
    ///     Silences all admin music without stopping it, e.g. during a cinematic.
    /// </summary>
    public bool Muted
    {
        get => _muted;
        set
        {
            _muted = value;
            foreach (var data in _activeEntryData.Values)
            {
                ApplyVolume(data);
            }
        }
    }

    private void ApplyVolume(KsAdminMusicEntryData data)
    {
        // Gain, not Volume, which is decibels.
        if (data.AudioSource is { } audioSource)
            audioSource.Gain = _muted ? 0f : data.Gain;
    }

    private void OnPopupVolumeChanged(KsAdminMusicEntry entry, float gain)
    {
        if (!_activeEntryData.TryGetValue(entry, out var data))
            return;

        data.Gain = gain;
        ApplyVolume(data);
    }

    public void Initialise()
    {
        _client.RunLevelChanged += OnRunLevelChanged;
        _netManager.RegisterNetMessage<KsAdminMusicDataMessage>(OnDataUpdate);
    }

    public void Shutdown()
    {
        foreach (var (_, data) in _activeEntryData)
        {
            if (data.AudioSource is not { } audioSource)
                continue;

            audioSource.StopPlaying();
            audioSource.Dispose();
        }

        _activeEntryData.Clear();
        _activeEntryData.TrimExcess();

        _endedEntries.Clear();
        _endedEntries.TrimExcess();
    }

    void IPostInjectInit.PostInject()
    {
        // make sure this is the same as server pls
        _sawmill = _logManager.GetSawmill("ks.adminmusic");
    }

    private void AddAndPlayEntry(KsAdminMusicEntry entry)
    {
        var playbackPosition = (float)(_gameTiming.ServerTime /* this is sus */ - entry.StartTime).TotalSeconds;
        if (playbackPosition < 0f)
            playbackPosition = 0f;

        if (!_resourceCache.TryGetResource<AudioResource>(entry.SoundPath, out var audioResource))
        {
            _sawmill.Error($"Tried to load AudioResource from path {entry.SoundPath}, but failed.");
            return;
        }

        // apparently this entry is already playing, grim
        if (_activeEntryData.TryGetValue(entry, out var existingEntryData) &&
            existingEntryData.AudioSource is { } audioSource)
        {
            audioSource.Restart();
        }
        else
        {
            audioSource = _audioManager.CreateAudioSource(audioResource)!;
            audioSource.Global = true;
            audioSource.Gain = _muted ? 0f : entry.Volume; // before it plays, or it starts at full volume
            audioSource.StartPlaying();
        }

        audioSource.PlaybackPosition = playbackPosition;

        var entryData = new KsAdminMusicEntryData(audioSource, null, audioResource, entry.Volume);
        _activeEntryData[entry] = entryData;
        ApplyVolume(entryData);

        if (ContainerControl is { })
            AddToPopupContainer(entry);
    }

    private void RemoveEntry(KsAdminMusicEntry entry)
    {
        if (!_activeEntryData.TryGetValue(entry, out var entryData))
            return;

        entryData.Popup?.Orphan();
        _activeEntryData.Remove(entry);

        if (entryData.AudioSource is { } audioSource)
            audioSource.Dispose();

        entryData.AudioSource = null;
        entryData.Popup = null;
    }

    private void OnRunLevelChanged(object? sender, RunLevelChangedEventArgs args)
    {
        if (args.NewLevel is not (ClientRunLevel.Connected or ClientRunLevel.Initialize))
            return;

        var entries = _activeEntryData.Keys.ToList();
        foreach (var entry in entries)
            RemoveEntry(entry);

        // Initialize is where a disconnect ends: these sources belong to no entity that would be cleaned up with the game.
        if (args.NewLevel == ClientRunLevel.Initialize)
            return;

        // The server sends what is playing before the client counts as connected, when ServerTime isn't correct yet, so
        //      play it again from the right place.
        foreach (var entry in entries)
            AddAndPlayEntry(entry);
    }

    internal void OnDataUpdate(KsAdminMusicDataMessage message)
    {
        var updatedSet = message.Entries.ToHashSet();

        // An entry's start time is part of what identifies it, so moving a track's playback position is a removal of
        //      the old entry and an addition of the new one: the new one starts playing from its own start time.
        var activeEntries = _activeEntryData.Keys;
        var addedEntries = updatedSet.Except(activeEntries);
        var removedEntries = activeEntries.Except(updatedSet);

        foreach (var addedEntry in addedEntries)
        {
            if (_endedEntries.Contains(addedEntry))
                continue;

            AddAndPlayEntry(addedEntry);
        }

        foreach (var removedEntry in removedEntries)
        {
            RemoveEntry(removedEntry);
        }

        // A stopped entry is no longer active, so it is only forgotten once the server drops it.
        _endedEntries.IntersectWith(updatedSet);
    }

    public sealed class KsAdminMusicEntryData(IAudioSource? audioSource, KsAdminMusicPopup? popup, AudioResource audioResource, float gain)
    {
        /// <summary>
        ///     The listener's volume for this track, as linear gain: the admin's until they move the slider.
        /// </summary>
        public float Gain = gain;

        public IAudioSource? AudioSource = audioSource;

        public KsAdminMusicPopup? Popup = popup;

        public AudioResource AudioResource = audioResource;
    }
}
