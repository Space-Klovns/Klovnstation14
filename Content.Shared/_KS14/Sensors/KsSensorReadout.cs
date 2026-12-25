using System.Globalization;
using Content.Shared.Localizations;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Sensors;

/// <summary>
///     The value of one intel readout, as the server sends it: the client formats it, so it is in the
///         player's language and not the server's.
/// </summary>
/// <param name="Text">The message to show, given <paramref name="Value"/> as <c>$value</c>. Null for a bare number.</param>
/// <param name="Value">
///     The number, already scaled and rounded as the readout shows it. Null when <paramref name="Text"/> says it all:
///         a banded readout must not carry the exact quantity to a client that may only know the band.
/// </param>
[Serializable, NetSerializable]
public readonly record struct KsIntelReadout(LocId? Text, float? Value = null)
{
    /// <summary>The readout in the current language.</summary>
    public string Format(ILocalizationManager localizationManager)
    {
        // A whole number reads "100", with no decimals.
        object? number = Value is { } value && value == MathF.Truncate(value) ? (int)value : Value;

        if (Text is not { } text)
            return Convert.ToString(number, CultureInfo.InvariantCulture) ?? string.Empty;

        return number == null
            ? localizationManager.GetString(text)
            : localizationManager.GetString(text, ("value", number));
    }
}

/// <summary>
///     What a sensor is called. One still called what its prototype is goes by the prototype, so that each client
///         names it in its own language.
/// </summary>
/// <param name="Prototype">Null for a sensor with a name of its own.</param>
/// <param name="Name">The sensor's own name, null when it has none.</param>
[Serializable, NetSerializable]
public readonly record struct KsSensorName(EntProtoId? Prototype, string? Name)
{
    /// <summary>The sensor's name in the current language.</summary>
    public string Format(IPrototypeManager prototypeManager, ContentLocalizationManager contentLocalizationManager)
    {
        if (Prototype is { } id && prototypeManager.TryIndex(id, out var prototype))
            return contentLocalizationManager.GetLocalizedPrototypeName(prototype);

        return Name ?? string.Empty;
    }
}
