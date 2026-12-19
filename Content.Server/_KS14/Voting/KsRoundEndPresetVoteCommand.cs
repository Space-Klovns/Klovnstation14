using System.Collections.Generic;
using System.Linq;
using Content.Server.Administration;
using Content.Server.GameTicking.Presets;
using Content.Server.Voting.Managers;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Voting;

/// <summary>
///     Sets the presets offered by the next automatic round-end gamemode vote, in order. With no arguments it clears
///         any override so the next vote uses the default presets.
/// </summary>
[AdminCommand(AdminFlags.Round)]
public sealed partial class KsRoundEndPresetVoteCommand : LocalizedEntityCommands
{
    [Dependency] private IVoteManager _voteManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;

    public override string Command => "ks_roundendvote";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length == 0)
        {
            _voteManager.KsClearNextRoundEndPresets();
            shell.WriteLine(Loc.GetString("cmd-ks_roundendvote-cleared"));
            return;
        }

        var presets = new List<ProtoId<GamePresetPrototype>>(args.Length);
        foreach (var arg in args)
        {
            if (!_prototypeManager.TryIndex<GamePresetPrototype>(arg, out var preset))
            {
                shell.WriteError(Loc.GetString("cmd-ks_roundendvote-unknown", ("preset", arg)));
                return;
            }

            var id = new ProtoId<GamePresetPrototype>(preset.ID);
            if (!presets.Contains(id))
                presets.Add(id);
        }

        _voteManager.KsSetNextRoundEndPresets(presets);
        shell.WriteLine(Loc.GetString("cmd-ks_roundendvote-set",
            ("presets", string.Join(", ", presets.Select(preset => preset.Id)))));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length == 0)
            return CompletionResult.Empty;

        var options = _prototypeManager.EnumeratePrototypes<GamePresetPrototype>()
            .Select(preset => new CompletionOption(preset.ID, Loc.GetString(preset.ModeTitle)));
        return CompletionResult.FromHintOptions(options, Loc.GetString("cmd-ks_roundendvote-hint"));
    }
}
