using System.Globalization;
using System.Linq;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Administration;
using Content.Shared._KS14.Extraction;
using Content.Shared.Administration;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Admin;

/// <summary>
///     Shared plumbing for the extraction raid admin commands. Each acts on the round's extraction rule and refuses, in
///         the caller's own words, when there is none.
/// </summary>
public abstract partial class KsRaidAdminCommandBase : LocalizedEntityCommands
{
    [Dependency] protected KsRaidAdminSystem RaidAdminSystem = default!;
    [Dependency] protected KsExtractionRuleSystem RuleSystem = default!;
    [Dependency] protected IPrototypeManager ProtoMan = default!;

    protected abstract LocId DescriptionId { get; }
    protected abstract LocId HelpId { get; }

    // Looked up by name: the base's ids are built from the command's, whose underscores no locale id may have.
    public override string Description => Loc.GetString(DescriptionId);
    public override string Help => Loc.GetString(HelpId);

    protected bool TryGetRule(IConsoleShell shell, out Entity<KsExtractionRuleComponent> rule)
    {
        if (RuleSystem.TryGetActiveRule(out rule))
            return true;

        shell.WriteError(Loc.GetString("ks-raid-admin-no-rule"));
        return false;
    }

    protected bool TryGetRaid(IConsoleShell shell, out Entity<KsExtractionRuleComponent> rule, out Entity<KsRaidMapComponent> raidMap)
    {
        raidMap = default;
        if (!TryGetRule(shell, out rule))
            return false;

        if (RaidAdminSystem.TryGetRaid(out rule, out raidMap))
            return true;

        shell.WriteError(Loc.GetString("ks-raid-admin-no-raid"));
        return false;
    }

    protected void WriteUsage(IConsoleShell shell)
    {
        shell.WriteError(Loc.GetString("shell-wrong-arguments-number"));
        shell.WriteLine(Help);
    }
}

/// <summary>
///     <c>ks_raid_regenerate [theme] [seed]</c>: purges the raid now and opens a fresh one in its place.
/// </summary>
[AdminCommand(AdminFlags.Round)]
public sealed partial class KsRaidRegenerateCommand : KsRaidAdminCommandBase
{
    public override string Command => "ks_raid_regenerate";

    protected override LocId DescriptionId => "ks-raid-regenerate-command-desc";
    protected override LocId HelpId => "ks-raid-regenerate-command-help";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length > 2)
        {
            WriteUsage(shell);
            return;
        }

        ProtoId<KsRaidThemePrototype>? theme = null;
        if (args.Length >= 1 && args[0] != "-")
        {
            if (!ProtoMan.HasIndex<KsRaidThemePrototype>(args[0]))
            {
                shell.WriteError(Loc.GetString("ks-raid-regenerate-command-bad-theme", ("theme", args[0])));
                return;
            }

            theme = args[0];
        }

        int? seed = null;
        if (args.Length == 2)
        {
            if (!int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSeed))
            {
                shell.WriteError(Loc.GetString("ks-raid-regenerate-command-bad-seed", ("seed", args[1])));
                return;
            }

            seed = parsedSeed;
        }

        if (!TryGetRule(shell, out var rule))
            return;

        if (!RuleSystem.TryForceRegenerate(rule, theme, seed, out var usedSeed))
        {
            shell.WriteError(Loc.GetString("ks-raid-regenerate-command-refused"));
            return;
        }

        shell.WriteLine(Loc.GetString("ks-raid-regenerate-command-done", ("raid", rule.Comp.RaidIndex + 1), ("seed", usedSeed.ToString(CultureInfo.InvariantCulture))));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHintOptions(
                CompletionHelper.PrototypeIDs<KsRaidThemePrototype>(proto: ProtoMan),
                Loc.GetString("ks-raid-regenerate-command-completion-theme")),
            2 => CompletionResult.FromHint(Loc.GetString("ks-raid-regenerate-command-completion-seed")),
            _ => CompletionResult.Empty,
        };
    }
}

/// <summary>
///     <c>ks_raid_time &lt;seconds&gt;</c>: sets the time left in the open raid.
/// </summary>
[AdminCommand(AdminFlags.Round)]
public sealed partial class KsRaidTimeCommand : KsRaidAdminCommandBase
{
    /// <summary>
    ///     A month, far past any raid; keeps a typo from overflowing a <see cref="TimeSpan"/>.
    /// </summary>
    private const double MaxSeconds = 60d * 60d * 24d * 30d;

    public override string Command => "ks_raid_time";

    protected override LocId DescriptionId => "ks-raid-time-command-desc";
    protected override LocId HelpId => "ks-raid-time-command-help";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            WriteUsage(shell);
            return;
        }

        if (!double.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            || !double.IsFinite(seconds)
            || seconds < 0d
            || seconds > MaxSeconds)
        {
            shell.WriteError(Loc.GetString("ks-raid-time-command-bad-seconds", ("seconds", args[0])));
            return;
        }

        if (!TryGetRule(shell, out var rule))
            return;

        if (!RuleSystem.TrySetTimeRemaining(rule, TimeSpan.FromSeconds(seconds)))
        {
            shell.WriteError(Loc.GetString("ks-raid-time-command-not-active"));
            return;
        }

        shell.WriteLine(Loc.GetString("ks-raid-time-command-done", ("seconds", (int) Math.Round(seconds))));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHint(Loc.GetString("ks-raid-time-command-completion"))
            : CompletionResult.Empty;
    }
}

/// <summary>
///     <c>ks_raid_power &lt;on|off&gt;</c>: switches the raid facility's power from afar.
/// </summary>
[AdminCommand(AdminFlags.Round)]
public sealed partial class KsRaidPowerCommand : KsRaidAdminCommandBase
{
    [Dependency] private KsRaidPowerSystem _powerSystem = default!;

    public override string Command => "ks_raid_power";

    protected override LocId DescriptionId => "ks-raid-power-command-desc";
    protected override LocId HelpId => "ks-raid-power-command-help";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1 || args[0] is not ("on" or "off"))
        {
            WriteUsage(shell);
            return;
        }

        if (!TryGetRaid(shell, out _, out var raidMap))
            return;

        var on = args[0] == "on";
        if (!_powerSystem.TrySwitchPower(raidMap.Owner, on))
        {
            shell.WriteError(Loc.GetString("ks-raid-power-command-no-plant"));
            return;
        }

        shell.WriteLine(Loc.GetString("ks-raid-power-command-done", ("on", on)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(
                [new CompletionOption("on"), new CompletionOption("off")],
                Loc.GetString("ks-raid-power-command-completion"))
            : CompletionResult.Empty;
    }
}

/// <summary>
///     <c>ks_raid_response</c>: sends the site's response force into the open raid now, whatever its triggers and however
///         little time is left: the power cut and the rifts after the rule's delay, then the squads.
/// </summary>
[AdminCommand(AdminFlags.Round)]
public sealed partial class KsRaidResponseCommand : KsRaidAdminCommandBase
{
    [Dependency] private KsRaidResponseSystem _responseSystem = default!;

    public override string Command => "ks_raid_response";

    protected override LocId DescriptionId => "ks-raid-response-command-desc";
    protected override LocId HelpId => "ks-raid-response-command-help";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 0)
        {
            WriteUsage(shell);
            return;
        }

        if (!TryGetRaid(shell, out var rule, out var raidMap))
            return;

        if (rule.Comp.Phase != KsRaidPhase.Active)
        {
            shell.WriteError(Loc.GetString("ks-raid-response-command-not-active"));
            return;
        }

        if (!_responseSystem.TryFire(raidMap.Owner))
        {
            shell.WriteError(Loc.GetString("ks-raid-response-command-refused"));
            return;
        }

        shell.WriteLine(Loc.GetString("ks-raid-response-command-done"));
    }
}

/// <summary>
///     <c>ks_raid_override &lt;start|stop|status&gt;</c>: runs, stops or reports the Redacted's early purge at the core.
/// </summary>
[AdminCommand(AdminFlags.Round)]
public sealed partial class KsRaidOverrideCommand : KsRaidAdminCommandBase
{
    [Dependency] private KsRaidOverrideSystem _overrideSystem = default!;

    private static readonly string[] Actions = ["start", "stop", "status"];

    public override string Command => "ks_raid_override";

    protected override LocId DescriptionId => "ks-raid-override-command-desc";
    protected override LocId HelpId => "ks-raid-override-command-help";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1 || !Actions.Contains(args[0]))
        {
            WriteUsage(shell);
            return;
        }

        if (!TryGetRaid(shell, out _, out var raidMap))
            return;

        if (_overrideSystem.GetStatus(raidMap.Owner) is not { } status)
        {
            shell.WriteError(Loc.GetString("ks-raid-override-command-none"));
            return;
        }

        switch (args[0])
        {
            case "start":
                if (!_overrideSystem.TryForceRun(raidMap.Owner))
                    shell.WriteError(Loc.GetString("ks-raid-override-command-start-refused"));
                else
                    shell.WriteLine(Loc.GetString("ks-raid-override-command-start-done"));

                break;
            case "stop":
                if (!_overrideSystem.TryAbort(raidMap.Owner))
                    shell.WriteError(Loc.GetString("ks-raid-override-command-stop-refused"));
                else
                    shell.WriteLine(Loc.GetString("ks-raid-override-command-stop-done"));

                break;
            default:
                shell.WriteLine(Loc.GetString("ks-raid-override-command-status",
                    ("stage", status.Stage.ToString().ToLowerInvariant()),
                    ("windup", Seconds(status.WindUpLeft)),
                    ("crew", status.Crew),
                    ("console", status.HasConsole),
                    ("original", Seconds(status.OriginalRemaining)),
                    ("remaining", Seconds(status.Remaining))));
                break;
        }
    }

    private static int Seconds(TimeSpan? time)
    {
        return time is { } value ? (int) Math.Ceiling(Math.Max(value.TotalSeconds, 0d)) : -1;
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(Actions.Select(name => new CompletionOption(name)), Loc.GetString("ks-raid-override-command-completion"))
            : CompletionResult.Empty;
    }
}

/// <summary>
///     <c>ks_raid_state</c>: prints what the current raid is.
/// </summary>
[AdminCommand(AdminFlags.Debug)]
public sealed partial class KsRaidStateCommand : KsRaidAdminCommandBase
{
    public override string Command => "ks_raid_state";

    protected override LocId DescriptionId => "ks-raid-state-command-desc";
    protected override LocId HelpId => "ks-raid-state-command-help";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 0)
        {
            WriteUsage(shell);
            return;
        }

        if (!TryGetRule(shell, out var rule))
            return;

        var phase = rule.Comp.Phase;
        shell.WriteLine(Loc.GetString("ks-raid-state-command-phase",
            ("raid", rule.Comp is { Repeat: true, Raids.Count: > 0 } ? rule.Comp.RaidIndex % rule.Comp.Raids.Count + 1 : Math.Min(rule.Comp.RaidIndex + 1, rule.Comp.Raids.Count)),
            ("total", rule.Comp.Raids.Count),
            ("phase", phase.ToString().ToLowerInvariant())));

        var timeLeft = RuleSystem.GetTimeRemaining(rule.AsNullable()) ?? RuleSystem.GetTimeUntilNextRaid(rule.AsNullable());
        if (timeLeft is { } left)
            shell.WriteLine(Loc.GetString("ks-raid-state-command-time", ("seconds", (int) Math.Ceiling(Math.Max(left.TotalSeconds, 0d)))));

        if (!RaidAdminSystem.TryGetRaid(out _, out var raidMap))
        {
            shell.WriteLine(Loc.GetString("ks-raid-state-command-no-raid"));
            return;
        }

        shell.WriteLine(Loc.GetString("ks-raid-state-command-theme",
            ("theme", raidMap.Comp.Theme.Id),
            ("seed", raidMap.Comp.Seed.ToString(CultureInfo.InvariantCulture)),
            ("attempts", raidMap.Comp.Attempts)));

        var zoneCount = ProtoMan.Index(raidMap.Comp.Theme).Zones.Count;
        var rooms = RaidAdminSystem.CountRoomsPerZone(raidMap.Comp, zoneCount);
        for (var zone = 0; zone < rooms.Length; zone++)
        {
            shell.WriteLine(Loc.GetString("ks-raid-state-command-zone", ("zone", zone), ("rooms", rooms[zone])));
        }

        var npcs = RaidAdminSystem.CountNpcs(raidMap.Owner);
        shell.WriteLine(Loc.GetString("ks-raid-state-command-npcs", ("count", npcs.Values.Sum())));
        foreach (var (kind, count) in npcs.OrderBy(pair => pair.Key.Id, StringComparer.Ordinal))
        {
            shell.WriteLine(Loc.GetString("ks-raid-state-command-npc-kind", ("kind", kind.Id), ("count", count)));
        }

        var power = RaidAdminSystem.GetPower(raidMap.Owner);
        shell.WriteLine(Loc.GetString("ks-raid-state-command-power",
            ("power", power == null ? "none" : power.Value ? "on" : "off")));
    }
}

/// <summary>
///     <c>ks_raid_tp &lt;insertion|connector|plant|beacon&gt; [index]</c>: moves the caller's body to a place in the
///         open raid.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class KsRaidTeleportCommand : KsRaidAdminCommandBase
{
    [Dependency] private KsRaidTravelSystem _travelSystem = default!;

    private static readonly Dictionary<string, KsRaidTeleportTarget> Targets = new()
    {
        ["insertion"] = KsRaidTeleportTarget.Insertion,
        ["connector"] = KsRaidTeleportTarget.Connector,
        ["plant"] = KsRaidTeleportTarget.Plant,
        ["beacon"] = KsRaidTeleportTarget.Beacon,
    };

    public override string Command => "ks_raid_tp";

    protected override LocId DescriptionId => "ks-raid-tp-command-desc";
    protected override LocId HelpId => "ks-raid-tp-command-help";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is < 1 or > 2 || !Targets.TryGetValue(args[0], out var target))
        {
            WriteUsage(shell);
            return;
        }

        var index = 0;
        if (args.Length == 2 && !int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out index))
        {
            shell.WriteError(Loc.GetString("ks-raid-tp-command-bad-index", ("index", args[1])));
            return;
        }

        if (shell.Player?.AttachedEntity is not { } callerUid)
        {
            shell.WriteError(Loc.GetString("ks-raid-tp-command-no-body"));
            return;
        }

        if (!TryGetRaid(shell, out _, out var raidMap))
            return;

        if (!RaidAdminSystem.TryGetTeleportDestination(raidMap, target, index, callerUid, out var destination))
        {
            shell.WriteError(Loc.GetString("ks-raid-tp-command-no-destination", ("target", args[0]), ("index", index)));
            return;
        }

        if (!_travelSystem.TryTravel(callerUid, destination))
        {
            shell.WriteError(Loc.GetString("ks-raid-tp-command-stuck"));
            return;
        }

        shell.WriteLine(Loc.GetString("ks-raid-tp-command-done", ("target", args[0])));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHintOptions(
                Targets.Keys.Select(name => new CompletionOption(name)),
                Loc.GetString("ks-raid-tp-command-completion-target")),
            2 => CompletionResult.FromHint(Loc.GetString("ks-raid-tp-command-completion-index")),
            _ => CompletionResult.Empty,
        };
    }
}
