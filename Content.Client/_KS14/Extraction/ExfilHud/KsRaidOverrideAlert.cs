using Content.Shared._KS14.Extraction.Response;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     What the exfil panel's alert says of the raid's damping override, whether it is out, and how it flashes: when it
///         appears, and each time what it says changes. An override that is stopped is said to be for a few seconds before the
///         alert goes; one that ran to its pulse was not stopped, and the alert just goes. Time is the UI's own clock. No
///         controls here, so the rules can be tested without a screen.
/// </summary>
public sealed class KsRaidOverrideAlert
{
    /// <summary>
    ///     How long the alert stays to say the override was stopped: its flash, and time to read it after.
    /// </summary>
    public static readonly TimeSpan WithdrawnTime = TimeSpan.FromSeconds(5);

    private EntityUid? _mapUid;
    private TimeSpan _changedAt;

    /// <summary>
    ///     What it says; still so while it folds away.
    /// </summary>
    public KsRaidOverrideAlertKind Kind { get; private set; }

    /// <summary>
    ///     Whether it is to be seen, or to fold away.
    /// </summary>
    public bool IsOut { get; private set; }

    /// <param name="isPurging">
    ///     Whether the pulse has come, which ends the override too.
    /// </param>
    public void Update(TimeSpan now, EntityUid mapUid, KsRaidResonatorControlStage stage, bool isPurging)
    {
        if (mapUid != _mapUid)
        {
            Clear();
            _mapUid = mapUid;
        }

        if (stage != KsRaidResonatorControlStage.Idle)
        {
            var kind = stage == KsRaidResonatorControlStage.Running
                ? KsRaidOverrideAlertKind.Active
                : KsRaidOverrideAlertKind.Requested;
            if (!IsOut || Kind != kind)
                Show(now, kind);

            return;
        }

        if (!IsOut)
            return;

        if (isPurging)
            IsOut = false;
        else if (Kind != KsRaidOverrideAlertKind.Withdrawn)
            Show(now, KsRaidOverrideAlertKind.Withdrawn);
        else if (now >= _changedAt + WithdrawnTime)
            IsOut = false;
    }

    public void Clear()
    {
        _mapUid = null;
        Kind = KsRaidOverrideAlertKind.None;
        IsOut = false;
    }

    /// <summary>
    ///     How strongly it flashes now, from 0 to 1.
    /// </summary>
    public float GetFlashStrength(TimeSpan now)
    {
        return IsOut ? KsRaidExfilRowFlashes.GetStrength(now - _changedAt) : 0f;
    }

    private void Show(TimeSpan now, KsRaidOverrideAlertKind kind)
    {
        Kind = kind;
        IsOut = true;
        _changedAt = now;
    }
}

public enum KsRaidOverrideAlertKind : byte
{
    None,
    Requested,
    Active,
    Withdrawn,
}
