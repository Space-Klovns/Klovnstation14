using System.Collections.Frozen;
using System.IO;
using System.Text;

namespace Content.Shared._KS14.Localization;

/// <summary>
///     The packaged prototype-name cache: every spawnable entity's name and description, per culture, precomputed
///         so a running game doesn't scan Fluent files or walk prototype inheritance to show one.
/// </summary>
/// <remarks>
///     <para>
///         Written by <c>KsPrototypeNameCacheCompiler</c> (<c>Content.Packaging</c>), read here. The file is a build
///             artifact, ignored by Git, regenerated after every build and rebuilt from the package's own inputs when packaging.
///             Anything unreadable is treated as absent and the runtime compiles the same tables itself, more slowly.
///     </para>
///     <para>
///         Layout, little-endian, strings length-prefixed UTF-8 as <see cref="BinaryWriter"/> writes them:
///             <c>int Magic, int Version, int cultureCount</c>, then per culture (sorted by name)
///             <c>string culture, int entryCount</c>, then per entry (sorted by id) <c>string id, string name, string description</c>.
///             Change the layout and bump <see cref="Version"/>.
///     </para>
/// </remarks>
public static class KsPrototypeNameCache
{
    /// <summary>Where the cache sits in the resource tree, and so in a package.</summary>
    public const string ResourcePath = "Localization/_KS14/prototype-names.bin";

    /// <summary><c>KSLN</c>.</summary>
    public const int Magic = 0x4B534C4E;

    public const int Version = 2;

    // Sanity bounds for a corrupt or hostile file: far above anything real, far below an allocation that hurts.
    private const int MaxCultures = 1024;
    private const int MaxEntriesPerCulture = 1 << 22;

    /// <summary>
    ///     Reads a whole cache.
    /// </summary>
    /// <exception cref="InvalidDataException">The stream isn't a cache of this version, is truncated, or is internally inconsistent.</exception>
    public static Dictionary<string, KsPrototypeLocalizationTable> Read(Stream stream)
    {
        try
        {
            return ReadCultures(stream);
        }
        // IOException, not EndOfStreamException (what BinaryReader throws on a truncated file): the sandbox refuses the latter type.
        catch (IOException exception)
        {
            throw new InvalidDataException("The packaged prototype-name cache is truncated.", exception);
        }
        catch (ArgumentException exception)
        {
            // A duplicate key or an out-of-range capacity: the counts or ids can't be trusted.
            throw new InvalidDataException("The packaged prototype-name cache is inconsistent.", exception);
        }
    }

    private static Dictionary<string, KsPrototypeLocalizationTable> ReadCultures(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (reader.ReadInt32() != Magic || reader.ReadInt32() != Version)
            throw new InvalidDataException("Unsupported packaged prototype-name cache.");

        var cultureCount = ReadCount(reader, MaxCultures);
        var cultures = new Dictionary<string, KsPrototypeLocalizationTable>(cultureCount, StringComparer.Ordinal);
        for (var cultureIndex = 0; cultureIndex < cultureCount; cultureIndex++)
        {
            var culture = reader.ReadString();
            var entryCount = ReadCount(reader, MaxEntriesPerCulture);
            var names = new Dictionary<string, string>(entryCount, StringComparer.Ordinal);
            var descriptions = new Dictionary<string, string>(entryCount, StringComparer.Ordinal);
            for (var entryIndex = 0; entryIndex < entryCount; entryIndex++)
            {
                var id = reader.ReadString();
                names.Add(id, reader.ReadString());
                descriptions.Add(id, reader.ReadString());
            }

            cultures.Add(culture, new KsPrototypeLocalizationTable(
                names.ToFrozenDictionary(StringComparer.Ordinal),
                descriptions.ToFrozenDictionary(StringComparer.Ordinal)));
        }

        return cultures;
    }

    private static int ReadCount(BinaryReader reader, int maximum)
    {
        var count = reader.ReadInt32();
        if (count < 0 || count > maximum)
            throw new InvalidDataException($"The packaged prototype-name cache has an implausible count ({count}).");

        return count;
    }
}

/// <summary>One culture's names and descriptions, by prototype id. Abstract prototypes have no entry.</summary>
public sealed class KsPrototypeLocalizationTable(
    FrozenDictionary<string, string> names, FrozenDictionary<string, string> descriptions)
{
    public FrozenDictionary<string, string> Names { get; } = names;
    public FrozenDictionary<string, string> Descriptions { get; } = descriptions;
}
