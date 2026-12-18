using System.Linq;
using System.Globalization;
using System.Text;
using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._KS14.GunBalance;

/// <summary>
///     <c>ks_gunbalance</c>: tables of how guns and rounds do against armour at range, and the scrip prices they work out to. Run
///         it from the server console of a headless server (<c>dotnet run --project Content.Server</c>, then type it), or as an
///         admin. See <see cref="KsGunBalanceSystem"/> for what the numbers are and are not.
/// </summary>
[AdminCommand(AdminFlags.Debug)]
public sealed partial class KsGunBalanceCommand : LocalizedEntityCommands
{
    [Dependency] private KsGunBalanceSystem _gunBalanceSystem = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IResourceManager _resourceManager = default!;

    public override string Command => "ks_gunbalance";

    // Looked up by name: the base's ids are built from the command's, whose underscores no locale id may have.
    public override string Description => Loc.GetString("cmd-ks-gunbalance-desc");
    public override string Help => Loc.GetString("cmd-ks-gunbalance-help");

    private static readonly EntProtoId DefaultMagazineAnchor = "MagazinePistol";
    private static readonly EntProtoId DefaultKneeGun = "WeaponSubMachineGunC20r";
    private static readonly EntProtoId DefaultGunAnchor = "WeaponPistolMk58";

    private static readonly string[] SubCommands = [ "guns", "ttk", "ammo", "mags", "price" ];

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length == 0 || Array.IndexOf(SubCommands, args[0]) < 0)
        {
            shell.WriteLine(Help);
            return;
        }

        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var positional = new List<string>();
        foreach (var arg in args.Skip(1))
        {
            var split = arg.IndexOf('=');
            if (split > 0)
                options[arg[..split]] = arg[(split + 1)..];
            else
                positional.Add(arg);
        }

        try
        {
            if (!TryReadSettings(shell, options, out var settings, out var armors))
                return;

            var output = new StringBuilder();
            switch (args[0])
            {
                case "guns":
                    WriteGuns(output, positional, options, settings);
                    break;
                case "ttk":
                    WriteTtk(output, positional, options, settings, armors);
                    break;
                case "ammo":
                    WriteAmmo(output, positional, settings, armors);
                    break;
                case "mags":
                    if (!WriteMags(shell, output, positional, options, settings, armors))
                        return;
                    break;
                case "price":
                    if (!WritePrices(shell, output, positional, options, settings, armors))
                        return;
                    break;
            }

            shell.WriteLine(output.ToString().TrimEnd());
            if (options.TryGetValue("save", out var fileName))
            {
                // A bare file name only: a rooted name or a ".." would leave the folder.
                if (fileName.Length == 0 || fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(".."))
                {
                    shell.WriteError(Loc.GetString("cmd-ks-gunbalance-bad-file", ("file", fileName)));
                    return;
                }

                var path = new ResPath("/ks_gunbalance") / fileName;
                _resourceManager.UserData.CreateDir(path.Directory);
                _resourceManager.UserData.WriteAllText(path, output.ToString());
                shell.WriteLine(Loc.GetString("cmd-ks-gunbalance-saved", ("path", path.ToString())));
            }
        }
        finally
        {
            _gunBalanceSystem.Cleanup();
        }
    }

    private bool TryReadSettings(
        IConsoleShell shell,
        Dictionary<string, string> options,
        out KsGunBalanceSettings settings,
        out List<KsArmorLoadout> armors)
    {
        settings = new KsGunBalanceSettings();
        armors = KsGunBalanceSystem.DefaultArmors.ToList();

        if (options.TryGetValue("width", out var widthText) && TryParseFloat(shell, "width", widthText, out var width))
            settings = settings with { TargetWidth = width };

        if (options.TryGetValue("semicap", out var capText) && TryParseFloat(shell, "semicap", capText, out var cap))
            settings = settings with { SemiAutoCap = cap };

        if (options.TryGetValue("reload", out var reloadText) && TryParseFloat(shell, "reload", reloadText, out var reload))
            settings = settings with { ReloadSeconds = reload };

        if (options.TryGetValue("wielded", out var wieldedText))
            settings = settings with { Wielded = !bool.TryParse(wieldedText, out var wielded) || wielded };

        if (options.TryGetValue("dead", out var deadText))
            settings = settings with { ToCritical = !bool.TryParse(deadText, out var dead) || !dead };

        if (options.TryGetValue("ranges", out var rangesText))
        {
            var ranges = new List<float>();
            foreach (var part in rangesText.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!TryParseFloat(shell, "ranges", part, out var range) || range <= 0f)
                {
                    shell.WriteError(Loc.GetString("cmd-ks-gunbalance-bad-number", ("option", "ranges"), ("value", part)));
                    return false;
                }

                ranges.Add(range);
            }

            settings = settings with { Ranges = ranges };
        }

        // armor=name:Clothing+Clothing,name2:Clothing: adds loadouts, or replaces a default of the same name.
        if (options.TryGetValue("armor", out var armorText))
        {
            foreach (var definition in armorText.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = definition.IndexOf(':');
                var name = colon < 0 ? definition : definition[..colon];
                var clothing = colon < 0
                    ? []
                    : definition[(colon + 1)..].Split('+', StringSplitOptions.RemoveEmptyEntries).Select(id => new EntProtoId(id)).ToList();

                foreach (var id in clothing)
                {
                    if (!_prototypeManager.HasIndex(id))
                    {
                        shell.WriteError(Loc.GetString("cmd-ks-gunbalance-unknown-prototype", ("id", id.Id)));
                        return false;
                    }
                }

                armors.RemoveAll(loadout => loadout.Name == name);
                armors.Add(new KsArmorLoadout(name, clothing));
            }
        }

        return true;
    }

    private bool TryParseFloat(IConsoleShell shell, string option, string text, out float value)
    {
        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value))
            return true;

        shell.WriteError(Loc.GetString("cmd-ks-gunbalance-bad-number", ("option", option), ("value", text)));
        return false;
    }

    /// <summary>
    ///     The guns a command is about: the ids given, a <c>~text</c> filter on the id, or by default every gun.
    /// </summary>
    private List<EntProtoId> GetGuns(List<string> positional, Dictionary<string, string> options)
    {
        var all = _gunBalanceSystem.GetGunPrototypes().Select(prototype => new EntProtoId(prototype.ID)).ToList();
        if (options.TryGetValue("filter", out var filter))
            all = all.Where(id => id.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

        if (positional.Count == 0 || positional[0] == "all")
            return all;

        return positional.SelectMany(part => part.Split(',', StringSplitOptions.RemoveEmptyEntries))
            .Select(id => new EntProtoId(id))
            .ToList();
    }

    private static string Format(float value, string format = "0.0")
    {
        return float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "-";
    }

    private static void WriteRow(StringBuilder output, IReadOnlyList<string> cells, IReadOnlyList<int> widths)
    {
        for (var i = 0; i < cells.Count; i++)
            output.Append(i == 0 ? cells[i].PadRight(widths[i]) : cells[i].PadLeft(widths[i])).Append(i + 1 < cells.Count ? "  " : "");

        output.AppendLine();
    }

    private static void WriteTable(StringBuilder output, IReadOnlyList<string> header, List<string[]> rows)
    {
        var widths = header.Select((cell, index) => Math.Max(cell.Length, rows.Count == 0 ? 0 : rows.Max(row => row[index].Length))).ToList();
        WriteRow(output, header, widths);
        foreach (var row in rows)
            WriteRow(output, row, widths);
    }

    private void WriteGuns(StringBuilder output, List<string> positional, Dictionary<string, string> options, KsGunBalanceSettings settings)
    {
        var rows = new List<string[]>();
        foreach (var gunId in GetGuns(positional, options))
        {
            var profile = _gunBalanceSystem.GetProfile(gunId, settings);
            if (profile.Unsupported != null)
            {
                rows.Add([ gunId.Id, "-", "-", "-", "-", "-", "-", "-", "-", profile.Unsupported ]);
                continue;
            }

            rows.Add(
            [
                gunId.Id,
                Format(profile.FireRate) + (profile.FullAuto ? " auto" : " semi"),
                profile.Capacity.ToString(CultureInfo.InvariantCulture),
                profile.AmmoId?.Id ?? "-",
                profile.MagazineId?.Id ?? "-",
                (profile.Pellets > 1 ? profile.Pellets + "x" : "") + Format((float) profile.Damage.GetTotal()),
                Format((float) profile.MinAngle.Degrees) + "-" + Format((float) profile.MaxAngle.Degrees),
                profile.Falloff is { } falloff ? $"{falloff.Full:0}..{falloff.Min:0} x{falloff.Multiplier:0.00}" : "none",
                string.Join(",", profile.Damage.PercentilePenetration?.Select(pair => $"{pair.Key}:{pair.Value:0.##}") ?? []),
                "",
            ]);
        }

        WriteTable(output, [ "gun", "rate", "mag", "ammo", "magazine", "dmg/proj", "spread deg", "falloff", "AP%", "note" ], rows);
    }

    private void WriteTtk(
        StringBuilder output,
        List<string> positional,
        Dictionary<string, string> options,
        KsGunBalanceSettings settings,
        List<KsArmorLoadout> armors)
    {
        output.AppendLine(Loc.GetString("cmd-ks-gunbalance-ttk-header",
            ("health", Format(_gunBalanceSystem.GetHealth(settings), "0")),
            ("state", settings.ToCritical ? "critical" : "dead"),
            ("width", Format(settings.TargetWidth, "0.0#")),
            ("wielded", settings.Wielded ? "wielded" : "unwielded")));
        var header = new List<string> { "gun", "armor", "dmg/hit" };
        header.AddRange(settings.Ranges.Select(range => Format(range, "0.#") + "t"));

        var skipped = new List<string>();
        var rows = new List<string[]>();
        foreach (var gunId in GetGuns(positional, options))
        {
            var profile = _gunBalanceSystem.GetProfile(gunId, settings);
            if (profile.Unsupported != null)
            {
                skipped.Add($"{gunId.Id}: {profile.Unsupported}");
                continue;
            }

            foreach (var armor in armors)
            {
                var row = new List<string> { gunId.Id, armor.Name, Format(_gunBalanceSystem.GetDamagePerHit(profile.Damage, armor, 1f) * profile.Pellets) };
                row.AddRange(settings.Ranges.Select(range => Format(_gunBalanceSystem.GetTtk(profile, armor, range, settings).Seconds, "0.00")));
                rows.Add(row.ToArray());
            }
        }

        WriteTable(output, header, rows);
        WriteSkipped(output, skipped);
    }

    private void WriteSkipped(StringBuilder output, List<string> skipped)
    {
        if (skipped.Count > 0)
            output.AppendLine(Loc.GetString("cmd-ks-gunbalance-skipped", ("list", string.Join("; ", skipped))));
    }

    private void WriteAmmo(StringBuilder output, List<string> positional, KsGunBalanceSettings settings, List<KsArmorLoadout> armors)
    {
        var header = new List<string> { "round", "pellets", "raw" };
        header.AddRange(armors.Select(armor => armor.Name));

        var ids = positional.Count > 0
            ? positional.SelectMany(part => part.Split(',', StringSplitOptions.RemoveEmptyEntries)).Select(id => new EntProtoId(id)).ToList()
            : _prototypeManager.EnumeratePrototypes<EntityPrototype>()
                .Where(prototype => !prototype.Abstract && prototype.TryComp<CartridgeAmmoComponent>(out _, EntityManager.ComponentFactory))
                .OrderBy(prototype => prototype.ID, StringComparer.Ordinal)
                .Select(prototype => new EntProtoId(prototype.ID))
                .ToList();

        var rows = new List<string[]>();
        foreach (var id in ids)
        {
            if (!_gunBalanceSystem.TryGetAmmo(id, out var ammo))
                continue;

            var row = new List<string> { id.Id, ammo.Pellets.ToString(CultureInfo.InvariantCulture), Format((float) ammo.Damage.GetTotal() * ammo.Pellets) };
            row.AddRange(armors.Select(armor => Format(_gunBalanceSystem.GetDamagePerHit(ammo.Damage, armor, 1f) * ammo.Pellets)));
            rows.Add(row.ToArray());
        }

        output.AppendLine(Loc.GetString("cmd-ks-gunbalance-ammo-header"));
        WriteTable(output, header, rows);
    }

    /// <summary>
    ///     Magazines and boxes: the rounds each holds, and a price for them in proportion to the damage they carry, through the
    ///         anchor magazine (<c>anchor=Id:price</c>).
    /// </summary>
    private bool WriteMags(
        IConsoleShell shell,
        StringBuilder output,
        List<string> positional,
        Dictionary<string, string> options,
        KsGunBalanceSettings settings,
        List<KsArmorLoadout> armors)
    {
        if (!TryReadAnchor(shell, options, DefaultMagazineAnchor, 120, out var anchorId, out var anchorPrice))
            return false;

        var weights = new KsGunScenarioWeights();
        var anchorPower = GetMagazinePower(anchorId, armors, weights, settings);
        if (anchorPower <= 0f)
        {
            shell.WriteError(Loc.GetString("cmd-ks-gunbalance-bad-anchor", ("id", anchorId.Id)));
            return false;
        }

        var rows = new List<string[]>();
        foreach (var id in positional.SelectMany(part => part.Split(',', StringSplitOptions.RemoveEmptyEntries)).Select(id => new EntProtoId(id)))
        {
            var power = GetMagazinePower(id, armors, weights, settings);
            rows.Add([ id.Id, Format(power, "0"), power > 0f ? KsGunBalanceSystem.GetPrice(power, anchorPower, anchorPrice, 1f).ToString(CultureInfo.InvariantCulture) : "-" ]);
        }

        output.AppendLine(Loc.GetString("cmd-ks-gunbalance-mags-header", ("anchor", anchorId.Id), ("price", anchorPrice)));
        WriteTable(output, [ "magazine", "damage carried", "price" ], rows);
        return true;
    }

    /// <summary>
    ///     The damage a magazine carries: its rounds, times what one round does to the armours in the weights.
    /// </summary>
    private float GetMagazinePower(EntProtoId magazineId, List<KsArmorLoadout> armors, KsGunScenarioWeights weights, KsGunBalanceSettings settings)
    {
        if (!_prototypeManager.TryIndex(magazineId, out var prototype) ||
            !prototype.TryComp<BallisticAmmoProviderComponent>(out var provider, EntityManager.ComponentFactory) ||
            provider.Proto is not { } cartridgeId ||
            !_gunBalanceSystem.TryGetAmmo(cartridgeId, out var ammo))
            return 0f;

        // A magazine bought is bought full.
        return provider.Capacity * _gunBalanceSystem.GetRoundPower(ammo, armors, weights, settings);
    }

    private bool WritePrices(
        IConsoleShell shell,
        StringBuilder output,
        List<string> positional,
        Dictionary<string, string> options,
        KsGunBalanceSettings settings,
        List<KsArmorLoadout> armors)
    {
        if (!TryReadAnchor(shell, options, DefaultGunAnchor, 700, out var anchorId, out var anchorPrice))
            return false;

        var exponent = 2f;
        if (options.TryGetValue("exp", out var expText) && !TryParseFloat(shell, "exp", expText, out exponent))
            return false;

        // The knee: from this gun's score up, the exponent is exp2.
        var upperExponent = 2.2f;
        if (options.TryGetValue("exp2", out var upperText) && !TryParseFloat(shell, "exp2", upperText, out upperExponent))
            return false;

        var kneeId = DefaultKneeGun;
        var useKnee = true;
        if (options.TryGetValue("knee", out var kneeText))
        {
            useKnee = kneeText != "none";
            kneeId = kneeText;
        }

        var weights = new KsGunScenarioWeights();
        if (options.TryGetValue("endurance", out var enduranceText))
        {
            if (!TryParseFloat(shell, "endurance", enduranceText, out var endurance))
                return false;

            weights = weights with { EnduranceExponent = endurance };
        }

        var anchorProfile = _gunBalanceSystem.GetProfile(anchorId, settings);
        var anchorScore = anchorProfile.Unsupported == null ? _gunBalanceSystem.GetPowerScore(anchorProfile, armors, weights, settings).Combined : 0f;
        if (anchorScore <= 0f)
        {
            shell.WriteError(Loc.GetString("cmd-ks-gunbalance-bad-anchor", ("id", anchorId.Id)));
            return false;
        }

        var skipped = new List<string>();
        float? kneeScore = null;
        if (useKnee)
        {
            var kneeProfile = _gunBalanceSystem.GetProfile(kneeId, settings);
            if (kneeProfile.Unsupported != null)
            {
                shell.WriteError(Loc.GetString("cmd-ks-gunbalance-bad-anchor", ("id", kneeId.Id)));
                return false;
            }

            kneeScore = _gunBalanceSystem.GetPowerScore(kneeProfile, armors, weights, settings).Combined;
            if (kneeScore <= anchorScore)
            {
                shell.WriteError(Loc.GetString("cmd-ks-gunbalance-bad-knee", ("knee", kneeId.Id), ("anchor", anchorId.Id)));
                return false;
            }
        }

        var rows = new List<(float Score, string[] Row)>();
        foreach (var gunId in GetGuns(positional, options))
        {
            var profile = _gunBalanceSystem.GetProfile(gunId, settings);
            if (profile.Unsupported != null)
            {
                skipped.Add($"{gunId.Id}: {profile.Unsupported}");
                continue;
            }

            var score = _gunBalanceSystem.GetPowerScore(profile, armors, weights, settings);
            if (score.Combined <= 0f)
            {
                skipped.Add($"{gunId.Id}: never brings the target down");
                continue;
            }

            var price = KsGunBalanceSystem.GetPrice(score.Combined, anchorScore, anchorPrice, exponent, kneeScore: kneeScore, upperExponent: upperExponent);
            rows.Add((score.Combined,
            [
                gunId.Id,
                Format(score.Rate, "0.000"),
                Format(score.MagazineKills, "0.0"),
                Format(score.Combined / anchorScore, "0.00"),
                price.ToString(CultureInfo.InvariantCulture),
            ]));
        }

        output.AppendLine(Loc.GetString("cmd-ks-gunbalance-price-header",
            ("anchor", anchorId.Id),
            ("price", anchorPrice),
            ("exponent", Format(exponent, "0.##")),
            ("knee", useKnee ? kneeId.Id : "-"),
            ("upper", Format(upperExponent, "0.##"))));
        WriteTable(output, [ "gun", "kills/s", "kills/mag", "vs anchor", "price" ], rows.OrderBy(entry => entry.Score).Select(entry => entry.Row).ToList());
        WriteSkipped(output, skipped);
        return true;
    }

    private bool TryReadAnchor(IConsoleShell shell, Dictionary<string, string> options, EntProtoId defaultId, int defaultPrice, out EntProtoId anchorId, out int anchorPrice)
    {
        anchorId = defaultId;
        anchorPrice = defaultPrice;
        if (!options.TryGetValue("anchor", out var anchorText))
            return true;

        var colon = anchorText.IndexOf(':');
        if (colon <= 0 || !int.TryParse(anchorText[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out anchorPrice))
        {
            shell.WriteError(Loc.GetString("cmd-ks-gunbalance-bad-number", ("option", "anchor"), ("value", anchorText)));
            return false;
        }

        anchorId = anchorText[..colon];
        return true;
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length == 1)
            return CompletionResult.FromHintOptions(SubCommands, Loc.GetString("cmd-ks-gunbalance-hint-subcommand"));

        return CompletionResult.FromHint(Loc.GetString("cmd-ks-gunbalance-hint-options"));
    }
}
