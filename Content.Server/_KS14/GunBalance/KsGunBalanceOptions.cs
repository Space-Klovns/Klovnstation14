using System.Globalization;
using System.Linq;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.GunBalance;

/// <summary>
///     The arguments of a <c>ks_gunbalance</c> command: ids, and <c>key=value</c> options. A value that does not parse is
///         recorded in <see cref="Errors"/>, in the caller's language, and read as absent, so the command can report every
///         mistake at once and refuse to run on any.
/// </summary>
public sealed class KsGunBalanceOptions
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _positional = new();
    private readonly ILocalizationManager _localizationManager;
    private readonly IPrototypeManager _prototypeManager;

    public List<string> Errors { get; } = new();

    public KsGunBalanceOptions(IEnumerable<string> args, ILocalizationManager localizationManager, IPrototypeManager prototypeManager)
    {
        _localizationManager = localizationManager;
        _prototypeManager = prototypeManager;

        foreach (var arg in args)
        {
            var split = arg.IndexOf('=');
            if (split > 0)
                _values[arg[..split]] = arg[(split + 1)..];
            else
                _positional.Add(arg);
        }
    }

    public string? Text(string name)
    {
        return _values.GetValueOrDefault(name);
    }

    public float? Float(string name)
    {
        if (!_values.TryGetValue(name, out var text))
            return null;

        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value))
            return value;

        AddBadValue(name, text);
        return null;
    }

    public bool? Bool(string name)
    {
        if (!_values.TryGetValue(name, out var text))
            return null;

        if (bool.TryParse(text, out var value))
            return value;

        AddBadValue(name, text);
        return null;
    }

    /// <summary>
    ///     The ids given as arguments (comma-separated, any number of arguments), cut to those containing <c>filter=</c>
    ///         if that is set. Ids no prototype has are errors. Empty if none were given.
    /// </summary>
    public List<EntProtoId> GivenIds()
    {
        var ids = new List<EntProtoId>();
        foreach (var id in _positional.SelectMany(part => part.Split(',', StringSplitOptions.RemoveEmptyEntries)))
        {
            if (id == "all")
                continue;

            if (!_prototypeManager.HasIndex<EntityPrototype>(id))
                Errors.Add(_localizationManager.GetString("cmd-ks-gunbalance-unknown-prototype", ("id", id)));
            else
                ids.Add(id);
        }

        return Filter(ids);
    }

    public bool HasGivenIds => _positional.Any(part => part != "all");

    /// <summary>
    ///     Keeps the ids that contain <c>filter=</c>, if it is set.
    /// </summary>
    public List<EntProtoId> Filter(IEnumerable<EntProtoId> ids)
    {
        var filter = Text("filter");
        return ids.Where(id => filter == null || id.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    ///     The calculation's settings, and the armour loadouts: the defaults, with <c>armor=name:Clothing+Clothing,...</c> adding
    ///         a loadout or replacing the default of the same name.
    /// </summary>
    public KsGunBalanceSettings ReadSettings(out List<KsArmorLoadout> armors)
    {
        var settings = new KsGunBalanceSettings();
        settings = settings with
        {
            TargetWidth = Float("width") ?? settings.TargetWidth,
            SemiAutoCap = Float("semicap") ?? settings.SemiAutoCap,
            ReloadSeconds = Float("reload") ?? settings.ReloadSeconds,
            Wielded = Bool("wielded") ?? settings.Wielded,
            ToCritical = !(Bool("dead") ?? false),
        };

        if (_values.TryGetValue("ranges", out var rangesText))
        {
            var ranges = new List<float>();
            foreach (var part in rangesText.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var range) && float.IsFinite(range) && range > 0f)
                    ranges.Add(range);
                else
                    AddBadValue("ranges", part);
            }

            if (ranges.Count > 0)
                settings = settings with { Ranges = ranges };
        }

        armors = KsGunBalanceSystem.DefaultArmors.ToList();
        if (_values.TryGetValue("armor", out var armorText))
        {
            foreach (var definition in armorText.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = definition.IndexOf(':');
                var name = colon < 0 ? definition : definition[..colon];
                var clothing = new List<EntProtoId>();
                if (colon >= 0)
                {
                    foreach (var id in definition[(colon + 1)..].Split('+', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (_prototypeManager.HasIndex<EntityPrototype>(id))
                            clothing.Add(id);
                        else
                            Errors.Add(_localizationManager.GetString("cmd-ks-gunbalance-unknown-prototype", ("id", id)));
                    }
                }

                armors.RemoveAll(loadout => loadout.Name == name);
                armors.Add(new KsArmorLoadout(name, clothing));
            }
        }

        return settings;
    }

    /// <summary>
    ///     What a price is worked out from: the defaults of <see cref="KsGunPriceSettings"/>, with <c>anchor=Id:price</c>,
    ///         <c>exp=</c>, <c>exp2=</c>, <c>knee=Id|none</c> and <c>endurance=</c> changing them. <c>anchor</c> anchors a gun price
    ///         for <c>price</c> and a magazine price for <c>mags</c>, whichever the command is.
    /// </summary>
    public KsGunPriceSettings ReadPriceSettings(bool forMagazines)
    {
        var price = new KsGunPriceSettings();
        if (_values.TryGetValue("anchor", out var anchorText))
        {
            var colon = anchorText.IndexOf(':');
            if (colon > 0 && int.TryParse(anchorText[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var anchorPrice) && anchorPrice > 0)
            {
                var anchorId = new EntProtoId(anchorText[..colon]);
                price = forMagazines
                    ? price with { AnchorMagazine = anchorId, AnchorMagazinePrice = anchorPrice }
                    : price with { AnchorGun = anchorId, AnchorGunPrice = anchorPrice };
            }
            else
            {
                AddBadValue("anchor", anchorText);
            }
        }

        var kneeText = Text("knee");
        return price with
        {
            Exponent = Float("exp") ?? price.Exponent,
            UpperExponent = Float("exp2") ?? price.UpperExponent,
            KneeGun = kneeText == null ? price.KneeGun : kneeText == "none" ? (EntProtoId?) null : new EntProtoId(kneeText),
            Weights = price.Weights with { EnduranceExponent = Float("endurance") ?? price.Weights.EnduranceExponent },
        };
    }

    private void AddBadValue(string option, string value)
    {
        Errors.Add(_localizationManager.GetString("cmd-ks-gunbalance-bad-number", ("option", option), ("value", value)));
    }
}
