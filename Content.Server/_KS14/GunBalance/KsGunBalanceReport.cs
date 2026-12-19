using System.Globalization;
using System.Linq;
using System.Text;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.GunBalance;

/// <summary>
///     The tables <c>ks_gunbalance</c> prints, built from the numbers of <see cref="KsGunBalanceSystem"/>. Each method returns
///         the text; the ones that can be refused (a bad anchor) say why in <paramref name="error"/>. Everything the reader sees
///         is looked up in their language.
/// </summary>
public sealed class KsGunBalanceReport(
    KsGunBalanceSystem gunBalanceSystem,
    IPrototypeManager prototypeManager,
    IComponentFactory componentFactory,
    ILocalizationManager localizationManager)
{
    /// <summary>
    ///     What each gun fires, as it comes loaded.
    /// </summary>
    public string Guns(IEnumerable<EntProtoId> gunIds, KsGunBalanceSettings settings)
    {
        var rows = new List<string[]>();
        foreach (var gunId in gunIds)
        {
            var profile = gunBalanceSystem.GetProfile(gunId, settings);
            if (profile.Unsupported is { } reason)
            {
                rows.Add([ gunId.Id, "-", "-", "-", "-", "-", "-", "-", "-", GetReason(reason) ]);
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
                profile.Falloff is { } falloff ? $"{falloff.Full:0}..{falloff.Min:0} x{falloff.Multiplier:0.00}" : "-",
                string.Join(",", profile.Damage.PercentilePenetration?.Select(pair => $"{pair.Key}:{pair.Value:0.##}") ?? []),
                "",
            ]);
        }

        var output = new StringBuilder();
        WriteTable(output, Headers("gun", "rate", "mag", "ammo", "magazine", "dmg", "spread", "falloff", "ap", "note"), rows);
        return output.ToString();
    }

    /// <summary>
    ///     Seconds to bring a target down, per gun, armour and range.
    /// </summary>
    public string Ttk(IEnumerable<EntProtoId> gunIds, KsGunBalanceSettings settings, IReadOnlyList<KsArmorLoadout> armors)
    {
        var output = new StringBuilder();
        output.AppendLine(localizationManager.GetString("cmd-ks-gunbalance-ttk-header",
            ("health", Format(gunBalanceSystem.GetHealth(settings), format: "0")),
            ("state", settings.ToCritical ? "critical" : "dead"),
            ("width", Format(settings.TargetWidth, format: "0.0#")),
            ("wielded", settings.Wielded ? "yes" : "no")));

        var header = Headers("gun", "armor", "dmg-hit").Concat(settings.Ranges.Select(range => Format(range, format: "0.#") + "t")).ToList();
        var rows = new List<string[]>();
        var skipped = new List<string>();
        foreach (var gunId in gunIds)
        {
            if (!TryGetProfile(gunId, settings, skipped, out var profile))
                continue;

            foreach (var armor in armors)
            {
                var row = new List<string> { gunId.Id, armor.Name, Format(gunBalanceSystem.GetDamagePerHit(profile.Damage, armor, falloffMultiplier: 1f) * profile.Pellets) };
                row.AddRange(settings.Ranges.Select(range => Format(gunBalanceSystem.GetTtk(profile, armor, range, settings).Seconds, format: "0.00")));
                rows.Add(row.ToArray());
            }
        }

        WriteTable(output, header, rows);
        WriteSkipped(output, skipped);
        return output.ToString();
    }

    /// <summary>
    ///     The damage a trigger pull of each round does through each armour.
    /// </summary>
    public string Ammo(IEnumerable<EntProtoId> ammoIds, IReadOnlyList<KsArmorLoadout> armors)
    {
        var output = new StringBuilder();
        output.AppendLine(localizationManager.GetString("cmd-ks-gunbalance-ammo-header"));

        var rows = new List<string[]>();
        foreach (var id in ammoIds)
        {
            if (!gunBalanceSystem.TryGetAmmo(id, out var ammo))
                continue;

            var row = new List<string> { id.Id, ammo.Pellets.ToString(CultureInfo.InvariantCulture), Format((float) ammo.Damage.GetTotal() * ammo.Pellets) };
            row.AddRange(armors.Select(armor => Format(gunBalanceSystem.GetDamagePerHit(ammo.Damage, armor, falloffMultiplier: 1f) * ammo.Pellets)));
            rows.Add(row.ToArray());
        }

        WriteTable(output, Headers("round", "pellets", "raw").Concat(armors.Select(armor => armor.Name)).ToList(), rows);
        return output.ToString();
    }

    /// <summary>
    ///     Magazines and boxes: the damage each carries, and a price in proportion to it through the anchor magazine.
    /// </summary>
    public bool TryMagazines(
        IEnumerable<EntProtoId> magazineIds,
        KsGunBalanceSettings settings,
        IReadOnlyList<KsArmorLoadout> armors,
        KsGunPriceSettings price,
        out string text,
        out string? error)
    {
        text = "";
        error = null;
        var anchorPower = GetMagazinePower(price.AnchorMagazine, armors, price.Weights, settings);
        if (anchorPower <= 0f)
        {
            error = localizationManager.GetString("cmd-ks-gunbalance-bad-anchor", ("id", price.AnchorMagazine.Id));
            return false;
        }

        var rows = new List<string[]>();
        foreach (var id in magazineIds)
        {
            var power = GetMagazinePower(id, armors, price.Weights, settings);
            rows.Add([ id.Id, Format(power, format: "0"), power > 0f ? KsGunBalanceSystem.GetPrice(power, anchorPower, price.AnchorMagazinePrice, exponent: 1f).ToString(CultureInfo.InvariantCulture) : "-" ]);
        }

        var output = new StringBuilder();
        output.AppendLine(localizationManager.GetString("cmd-ks-gunbalance-mags-header", ("anchor", price.AnchorMagazine.Id), ("price", price.AnchorMagazinePrice)));
        WriteTable(output, Headers("magazine", "carried", "price"), rows);
        text = output.ToString();
        return true;
    }

    /// <summary>
    ///     A scrip price per gun, cheapest first.
    /// </summary>
    public bool TryPrices(
        IEnumerable<EntProtoId> gunIds,
        KsGunBalanceSettings settings,
        IReadOnlyList<KsArmorLoadout> armors,
        KsGunPriceSettings price,
        out string text,
        out string? error)
    {
        text = "";
        error = null;
        if (!TryGetScore(price.AnchorGun, settings, armors, price.Weights, out var anchorScore))
        {
            error = localizationManager.GetString("cmd-ks-gunbalance-bad-anchor", ("id", price.AnchorGun.Id));
            return false;
        }

        float? kneeScore = null;
        if (price.KneeGun is { } kneeGun)
        {
            if (!TryGetScore(kneeGun, settings, armors, price.Weights, out var knee) || knee <= anchorScore)
            {
                error = localizationManager.GetString("cmd-ks-gunbalance-bad-knee", ("knee", kneeGun.Id), ("anchor", price.AnchorGun.Id));
                return false;
            }

            kneeScore = knee;
        }

        var skipped = new List<string>();
        var rows = new List<(float Score, string[] Row)>();
        foreach (var gunId in gunIds)
        {
            if (!TryGetProfile(gunId, settings, skipped, out var profile))
                continue;

            var score = gunBalanceSystem.GetPowerScore(profile, armors, price.Weights, settings);
            if (score.Combined <= 0f)
            {
                skipped.Add($"{gunId.Id}: {localizationManager.GetString("cmd-ks-gunbalance-never-kills")}");
                continue;
            }

            var gunPrice = KsGunBalanceSystem.GetPrice(score.Combined, anchorScore, price.AnchorGunPrice, price.Exponent, kneeScore, price.UpperExponent);
            rows.Add((score.Combined,
            [
                gunId.Id,
                Format(score.Rate, format: "0.000"),
                Format(score.MagazineKills),
                Format(score.Combined / anchorScore, format: "0.00"),
                gunPrice.ToString(CultureInfo.InvariantCulture),
            ]));
        }

        var output = new StringBuilder();
        output.AppendLine(localizationManager.GetString("cmd-ks-gunbalance-price-header",
            ("anchor", price.AnchorGun.Id),
            ("price", price.AnchorGunPrice),
            ("exponent", Format(price.Exponent, format: "0.##")),
            ("knee", price.KneeGun?.Id ?? "-"),
            ("upper", Format(price.UpperExponent, format: "0.##"))));
        WriteTable(output, Headers("gun", "kills-s", "kills-mag", "vs-anchor", "price"), rows.OrderBy(entry => entry.Score).Select(entry => entry.Row).ToList());
        WriteSkipped(output, skipped);
        text = output.ToString();
        return true;
    }

    private bool TryGetScore(
        EntProtoId gunId,
        KsGunBalanceSettings settings,
        IReadOnlyList<KsArmorLoadout> armors,
        KsGunScenarioWeights weights,
        out float score)
    {
        var profile = gunBalanceSystem.GetProfile(gunId, settings);
        score = profile.Unsupported == null ? gunBalanceSystem.GetPowerScore(profile, armors, weights, settings).Combined : 0f;
        return score > 0f;
    }

    /// <summary>
    ///     The damage a magazine carries: its rounds, times what one round is worth against the armours in the weights.
    /// </summary>
    private float GetMagazinePower(EntProtoId magazineId, IReadOnlyList<KsArmorLoadout> armors, KsGunScenarioWeights weights, KsGunBalanceSettings settings)
    {
        if (!prototypeManager.TryIndex(magazineId, out var prototype) ||
            !prototype.TryComp<BallisticAmmoProviderComponent>(out var provider, componentFactory) ||
            provider.Proto is not { } cartridgeId ||
            !gunBalanceSystem.TryGetAmmo(cartridgeId, out var ammo))
            return 0f;

        // A magazine bought is bought full.
        return provider.Capacity * gunBalanceSystem.GetRoundPower(ammo, armors, weights, settings);
    }

    /// <summary>
    ///     The profile of a gun that can be modelled; otherwise false, with a note of why added to <paramref name="skipped"/>.
    /// </summary>
    private bool TryGetProfile(EntProtoId gunId, KsGunBalanceSettings settings, List<string> skipped, out KsGunProfile profile)
    {
        profile = gunBalanceSystem.GetProfile(gunId, settings);
        if (profile.Unsupported is not { } reason)
            return true;

        skipped.Add($"{gunId.Id}: {GetReason(reason)}");
        return false;
    }

    private string GetReason(KsGunUnsupported reason)
    {
        return localizationManager.GetString(reason switch
        {
            KsGunUnsupported.NotAGun => "cmd-ks-gunbalance-unsupported-not-a-gun",
            KsGunUnsupported.NoAmmo => "cmd-ks-gunbalance-unsupported-no-ammo",
            _ => "cmd-ks-gunbalance-unsupported-not-a-projectile",
        });
    }

    private void WriteSkipped(StringBuilder output, List<string> skipped)
    {
        if (skipped.Count > 0)
            output.AppendLine(localizationManager.GetString("cmd-ks-gunbalance-skipped", ("list", string.Join("; ", skipped))));
    }

    private List<string> Headers(params string[] names)
    {
        return names.Select(name => localizationManager.GetString("cmd-ks-gunbalance-col-" + name)).ToList();
    }

    private static string Format(float value, string format = "0.0")
    {
        return float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "-";
    }

    private static void WriteTable(StringBuilder output, IReadOnlyList<string> header, List<string[]> rows)
    {
        var widths = header.Select((cell, index) => Math.Max(cell.Length, rows.Count == 0 ? 0 : rows.Max(row => row[index].Length))).ToList();
        WriteRow(output, header, widths);
        foreach (var row in rows)
            WriteRow(output, row, widths);
    }

    private static void WriteRow(StringBuilder output, IReadOnlyList<string> cells, IReadOnlyList<int> widths)
    {
        for (var i = 0; i < cells.Count; i++)
            output.Append(i == 0 ? cells[i].PadRight(widths[i]) : cells[i].PadLeft(widths[i])).Append(i + 1 < cells.Count ? "  " : "");

        output.AppendLine();
    }
}
