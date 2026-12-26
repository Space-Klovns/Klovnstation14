using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Content.Server._KS14.Voice;

/// <summary>
///     The microphone page's own files, from the resources embedded in this assembly. Called from status-host threads.
/// </summary>
public sealed partial class KsVoicePageServer : IPostInjectInit
{
    private const string ResourcePrefix = "KsVoice.";

    private const string PageResource = "index.html";

    /// <summary>
    ///     What <see cref="WithGameLanguage"/> replaces in <see cref="PageResource"/>.
    /// </summary>
    private const string PageLanguageMarkup = "<html lang=\"en\">";

    /// <summary>
    ///     Published path → (embedded resource name, content type).
    /// </summary>
    private static readonly Dictionary<string, (string Resource, string ContentType)> StaticFiles = new()
    {
        [KsVoiceLinkManager.PagePath] = (PageResource, "text/html; charset=utf-8"),
        [KsVoiceLinkManager.PagePath + "app.js"] = ("app.js", "text/javascript; charset=utf-8"),
        [KsVoiceLinkManager.PagePath + "i18n.js"] = ("i18n.js", "text/javascript; charset=utf-8"),
        [KsVoiceLinkManager.PagePath + "worklet.js"] = ("worklet.js", "text/javascript; charset=utf-8"),
        [KsVoiceLinkManager.PagePath + "style.css"] = ("style.css", "text/css; charset=utf-8"),
    };

    /// <summary>
    ///     Sent with every file of the page.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> SecurityHeaders = new Dictionary<string, string>
    {
        ["Content-Security-Policy"] =
            "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self' data:; " +
            "base-uri 'none'; form-action 'none'; frame-ancestors 'none'",
        ["Referrer-Policy"] = "no-referrer",
        ["Cache-Control"] = "no-store",
        ["X-Content-Type-Options"] = "nosniff",
        ["X-Frame-Options"] = "DENY",
        ["Permissions-Policy"] = "microphone=(self)",
    };

    [Dependency] private ILogManager _logManager = default!;
    [Dependency] private ILocalizationManager _localizationManager = default!;

    private ISawmill _sawmill = default!;

    private readonly Dictionary<string, byte[]> _staticFileCache = [];
    private readonly Lock _lock = new();

    void IPostInjectInit.PostInject()
    {
        _sawmill = _logManager.GetSawmill("ks.voice");
    }

    /// <summary>
    ///     A file of the page, exactly as served: <paramref name="path"/> is the request path, e.g.
    ///         <see cref="KsVoiceLinkManager.PagePath"/>.
    /// </summary>
    public bool TryGetStaticFile(string path, [NotNullWhen(true)] out byte[]? data, out string contentType)
    {
        data = null;
        contentType = "";

        if (!StaticFiles.TryGetValue(path, out var file) ||
            LoadStaticFile(file.Resource) is not { } loaded)
        {
            return false;
        }

        data = file.Resource == PageResource ? WithGameLanguage(loaded) : loaded;
        contentType = file.ContentType;
        return true;
    }

    /// <summary>
    ///     The page, with its <c>&lt;html lang&gt;</c> set to the language the game itself runs in, which the page then
    ///         shows itself in unless the player has picked another. Done per request rather than cached: the culture
    ///         is only loaded once content has initialised, and the status host may already be answering by then.
    /// </summary>
    private byte[] WithGameLanguage(byte[] page)
    {
        var culture = GameCultureName();
        var html = Encoding.UTF8.GetString(page);
        if (!html.Contains(PageLanguageMarkup, StringComparison.Ordinal))
        {
            _sawmill.Error($"The voice page has no '{PageLanguageMarkup}' to put the game's language in.");
            return page;
        }

        return Encoding.UTF8.GetBytes(html.Replace(PageLanguageMarkup, $"<html lang=\"{culture}\">", StringComparison.Ordinal));
    }

    /// <summary>
    ///     The culture the game's localization runs in (<c>ContentLocalizationManager</c> loads it), e.g. "en-US". Not
    ///         <c>loc.culture_name</c>: content loads a fixed culture and never reads that cvar.
    /// </summary>
    public string GameCultureName()
    {
        var name = _localizationManager.DefaultCulture?.Name;

        // Only a language tag's characters, since it goes into markup.
        return !string.IsNullOrEmpty(name) && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')
            ? name
            : "en";
    }

    private byte[]? LoadStaticFile(string resource)
    {
        lock (_lock)
        {
            if (_staticFileCache.TryGetValue(resource, out var cached))
                return cached;

            using var stream = typeof(KsVoicePageServer).Assembly.GetManifestResourceStream(ResourcePrefix + resource);
            if (stream == null)
            {
                _sawmill.Error($"Missing embedded voice page resource {resource}.");
                return null;
            }

            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return _staticFileCache[resource] = memory.ToArray();
        }
    }
}
