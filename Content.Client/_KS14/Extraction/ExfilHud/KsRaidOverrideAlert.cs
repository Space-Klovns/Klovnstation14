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

    // Between which strengths of a flash the words turn dark. Wide enough to be seen to fade, over about a quarter of a
    //      second; no wider, as halfway there they are close to the colour behind them.
    private const float DarkeningStart = 0f;
    private const float DarkeningEnd = 0.7f;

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
        // Another raid's override was not stopped: what is out just folds away, with its words on it.
        if (mapUid != _mapUid)
        {
            IsOut = false;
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

    /// <summary>
    ///     How dark the words are to be at this strength of a flash, from 0, their own colour, to 1, black.
    /// </summary>
    public static float GetTextDarkness(float flashStrength)
    {
        var share = Math.Clamp((flashStrength - DarkeningStart) / (DarkeningEnd - DarkeningStart), 0f, 1f);
        return share * share * (3f - 2f * share);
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
