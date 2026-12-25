using Content.Server.Database;
using Microsoft.EntityFrameworkCore;
using Robust.Shared.Asynchronous;
using Robust.Shared.Network;
using Robust.Shared.Player;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Content.Server._KS14.Antag;

/// <summary>
/// Manages saving and retrieving the last time that a player rolled any antag, as their overall playtime at that point.
/// Antag selection weighs players by it (see AntagSelectionSystem.Klovn.Pity.cs).
/// For every query, an internal cache is used rather than querying the DB.
/// </summary>
/*
    mostly ported from https://github.com/Goob-Station/Goob-Station/blob/f6453f5ce37af138d28b8077ef33b0282d2bc52d/Content.Server/_Goobstation/Antag/LastRolledAntagManager.cs
    with permission from the singular codeowner at the point of that commit

    this uses a model of operations stolen from PlaytimeTrackingManager:
        - for every player joined, their last-rolled-antag time is read from the db and stored in an internal cache

        - when something calls the public method to access their last-rolled time, the internal cache is referenced
        - when the player leaves:
        - - if their last-rolled time was modified since their join,
        - - - it is saved in the DB
        - - if it wasn't, then nothing happens
        - - the player's data is then removed from the internal cache
        - everything is stored to the DB when the manager shuts down
*/
public sealed partial class LastRolledAntagManager : IPostInjectInit
{
    [Dependency] private IServerDbManager _dbManager = default!;
    [Dependency] private ITaskManager _taskManager = default!;
    [Dependency] private UserDbDataManager _userDbDataManager = default!;

    private readonly List<Task> _pendingSaveTasks = new();

    /// <summary>Cache of players and the last time they rolled antag. This is assumed to not have any invalid NetUserIds.</summary>
    private readonly Dictionary<NetUserId, TimeSpan> _lastRolledData = new();

    private ISawmill _sawmill = default!;

    public void Initialize()
    {
        _sawmill = Logger.GetSawmill("last_rolled_antag");
    }

    /// <summary>
    /// Saves last rolled values to the database before allowing the server to shutdown.
    /// </summary>
    public void Shutdown()
    {
        Save();
        _taskManager.BlockWaitOnTask(Task.WhenAll(_pendingSaveTasks));
    }

    void IPostInjectInit.PostInject()
    {
        _userDbDataManager.AddOnLoadPlayer(LoadData);
        _userDbDataManager.AddOnPlayerDisconnect(ClientDisconnected);
    }

    public async Task LoadData(ICommonSession session, CancellationToken token)
    {
        var userId = session.UserId;
        if (userId.UserId == default)
            return;

        var lastRolledTimespan = await _dbManager.GetLastTimeAntagRolled(userId);

        // They left during the read, so nothing would take the entry out again.
        token.ThrowIfCancellationRequested();

        _sawmill.Debug($"Successfully retrieved LastRolledAntag for {userId}; value: {lastRolledTimespan}");

        _lastRolledData[userId] = lastRolledTimespan;
    }

    public void ClientDisconnected(ICommonSession session)
    {
        var userId = session.UserId;
        if (userId.UserId == default)
            return;

        SaveSession(userId);

        _lastRolledData.Remove(userId);
    }

    /// <inheritdoc cref="SaveSessionAsync(NetUserId, TimeSpan)"/>
    /// <param name="savedLastRolledTime">If null, defaults to the last-rolled time in the internal cache.</param>
    public void SaveSession(NetUserId userId, TimeSpan? savedLastRolledTime = null)
    {
        if (savedLastRolledTime == null)
        {
            if (!_lastRolledData.TryGetValue(userId, out var cached))
                return; // Do not save if we don't have data
            savedLastRolledTime = cached;
        }
        TrackPending(SaveSessionAsync(userId, savedLastRolledTime.Value));
    }


    /// <summary>
    /// Save all modified time trackers for all players to the database.
    /// Saves the last-rolled time of each player as the last-rolled time in the internal cache.
    /// </summary>
    public void Save()
    {
        TrackPending(SaveAllAsync());
    }

    /// <summary>
    /// Tries to save a player's last rolled antag time to the internal cache.
    /// Fails if the given <paramref name="userId"/> is invalid.
    /// </summary>
    /// <returns>True if the last-rolled time was successfully set.</returns>
    public bool TrySetLastRolled(NetUserId userId, TimeSpan value)
    {
        if (userId.UserId == default)
            return false;

        _lastRolledData[userId] = value;
        return true;
    }

    /// <summary>
    /// Tries to get a player's last rolled antag time from the internal cache.
    /// </summary>
    /// <returns>True if the last-rolled time was successfully retrieved.</returns>
    public bool TryGetLastRolled(NetUserId userId, [NotNullWhen(true)] out TimeSpan? lastRolledTime)
    {
        if (userId.UserId == default ||
            !_lastRolledData.TryGetValue(userId, out var retrievedLastRolledTime))
        {
            lastRolledTime = null;
            return false;
        }

        lastRolledTime = retrievedLastRolledTime;
        return true;
    }

    #region Internal/Async tasks

    /// <summary>
    /// Saves the last-rolled-antag time for the player, to the database.
    /// This does not update the internal cache (<see cref="_lastRolledData"/>),
    /// but may query it.
    /// </summary>
    private async Task SaveSessionAsync(NetUserId userId, TimeSpan savedLastRolledTime)
    {
        try
        {
            var success = await _dbManager.SetLastRolledAntag(userId, savedLastRolledTime);

            if (success)
            {
                _sawmill.Debug($"Successfully saved LastRolledAntag for {userId} to {savedLastRolledTime}.");
            }
            else
            {
                // Use Warning instead of Error.
                // Integration tests delete players rapidly, causing "Player not found".
                // An [ERRO] log causes the test suite to fail.
                _sawmill.Warning($"Failed to save LastRolledAntag for {userId}. Player might have been deleted (normal during tests).");
            }
        }
        catch (DbUpdateException)
        {
            _sawmill.Warning($"Failed to save LastRolledAntag for {userId} due to a DB update exception.");
        }
        catch (Exception exception)
        {
            // Whoever waits on this is shutting the server down, and must get on with it.
            _sawmill.Error($"Failed to save LastRolledAntag for {userId}: {exception}");
        }
    }

    /// <summary>
    /// Saves the last-rolled-antag time for every player, to the database.
    /// Uses the internally cached last-rolled time to save.
    /// </summary>
    private async Task SaveAllAsync()
    {
        var saveTasks = new List<Task>(_lastRolledData.Count);
        foreach (var (userId, lastRolledTime) in _lastRolledData)
            saveTasks.Add(SaveSessionAsync(userId, lastRolledTime));

        await Task.WhenAll(saveTasks);
    }

    /// <summary>
    /// Track a database save task to make sure we block server shutdown incase both are happening simultaneously.
    /// </summary>
    private async void TrackPending(Task task)
    {
        _pendingSaveTasks.Add(task);

        try
        {
            await task;
        }
        finally
        {
            _pendingSaveTasks.Remove(task);
        }
    }

    #endregion
}
