using System.Linq;
using Content.Shared._KS14.Minigames;
using Content.Shared.GameTicking;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Minigames;

/// <summary>
///     How soon a player may create another lobby of a type they created one of
///         (<see cref="KsMinigamePrototype.CreateCooldown"/>). Forgotten when the round restarts.
/// </summary>
public sealed partial class KsMinigameCreateCooldownSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;

    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(1);
    private TimeSpan _nextSweep;

    /// <summary>When each player may next create a lobby of each type. Ended ones stay until they are swept.</summary>
    private readonly Dictionary<(NetUserId User, ProtoId<KsMinigamePrototype> Type), TimeSpan> _allowedAt = new();

    /// <summary>How many creation cooldowns are still kept, running or not yet swept.</summary>
    public int KeptCount => _allowedAt.Count;

    /// <summary>Starts a player's cooldown for a type, if the type has one.</summary>
    public void Start(NetUserId user, KsMinigamePrototype prototype)
    {
        if (prototype.CreateCooldown > TimeSpan.Zero)
            _allowedAt[(user, prototype.ID)] = _gameTiming.CurTime + prototype.CreateCooldown;
    }

    /// <summary>When a player's running cooldown for a type ends; null if none runs.</summary>
    public TimeSpan? GetEnd(NetUserId user, ProtoId<KsMinigamePrototype> type)
    {
        return _allowedAt.TryGetValue((user, type), out var allowedAt) && allowedAt > _gameTiming.CurTime ? allowedAt : null;
    }

    /// <summary>Clears a player's cooldowns; returns how many were running.</summary>
    public int Reset(NetUserId user)
    {
        var now = _gameTiming.CurTime;
        var cleared = 0;
        foreach (var key in _allowedAt.Keys.Where(key => key.User == user).ToList())
        {
            if (_allowedAt[key] > now)
                cleared++;
            _allowedAt.Remove(key);
        }

        return cleared;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        if (now < _nextSweep)
            return;

        _nextSweep = now + SweepInterval;
        foreach (var (key, allowedAt) in _allowedAt)
        {
            if (allowedAt <= now)
                _allowedAt.Remove(key);
        }
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        _allowedAt.Clear();
    }
}
