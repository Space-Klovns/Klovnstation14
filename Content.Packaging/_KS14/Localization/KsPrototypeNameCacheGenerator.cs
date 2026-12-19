using System.Security.Cryptography;
using System.Text;
using Content.Shared._KS14.Localization;
using Robust.Packaging.AssetProcessing;

namespace Content.Packaging._KS14.Localization;

/// <summary>What <see cref="KsPrototypeNameCacheGenerator.Generate"/> did.</summary>
public enum KsPrototypeNameCacheOutcome
{
    /// <summary>The cache on disk already matched the inputs.</summary>
    UpToDate,

    /// <summary>A new cache was written.</summary>
    Generated,

    /// <summary>No cache could be made, and none is left on disk. The game compiles names itself instead.</summary>
    Failed,
}

public readonly record struct KsPrototypeNameCacheResult(KsPrototypeNameCacheOutcome Outcome, int WarningCount)
{
    /// <summary>
    ///     The process exit code. A failure to generate is not an error by default, because the cache is only an
    ///         optimisation and an unhandled crash here used to take the whole build down. <paramref name="strict"/> (CI)
    ///         makes both a failure and any content warning one.
    /// </summary>
    public int ExitCode(bool strict)
    {
        if (!strict)
            return 0;

        return Outcome == KsPrototypeNameCacheOutcome.Failed || WarningCount > 0 ? 1 : 0;
    }
}

/// <summary>
///     Development-time driver for the prototype-name cache: run after a client or server build (by
///         <c>MSBuild/KsLocalizationCache.targets</c>), it writes <c>Resources/Localization/_KS14/prototype-names.bin</c> so a
///         run from the build output has the cache without packaging. Packaging compiles its own copy
///         (<see cref="KsPrototypeNameCachePass"/>).
/// </summary>
/// <remarks>
///     <para>
///         <b>Skipping.</b> The inputs (every source file, plus this assembly and <c>Content.Shared</c>, which define the
///             compiler and the format) are fingerprinted with SHA-256 into <c>prototype-names.bin.hash</c>. A matching
///             fingerprint means nothing is recompiled.
///     </para>
///     <para>
///         <b>Concurrency.</b> The client and server builds run this at the same time. A lock file serialises them, so the
///             second finds the first's output up to date instead of racing it, and outputs are written to a temporary file
///             and moved into place so a reader never sees half a cache.
///     </para>
///     <para>
///         <b>Failure.</b> Nothing here throws. If compilation fails, the stale cache and its fingerprint are deleted
///             (a cache that disagrees with the content is worse than none) and the failure is reported as
///             <see cref="KsPrototypeNameCacheOutcome.Failed"/>.
///     </para>
/// </remarks>
public static class KsPrototypeNameCacheGenerator
{
    private const int MaxWarningsPrinted = 25;
    private static readonly TimeSpan LockTimeout = TimeSpan.FromMinutes(2);

    /// <param name="resourceDirectory">The <c>Resources</c> folder.</param>
    /// <param name="log">Where progress and warnings go (the build output).</param>
    /// <param name="force">Recompile even if the fingerprint matches, so every content problem is reported again (strict builds).</param>
    public static KsPrototypeNameCacheResult Generate(string resourceDirectory, TextWriter log, bool force = false)
    {
        var diagnostics = new KsLocalizationDiagnostics();
        var root = Path.GetFullPath(resourceDirectory);
        var output = Path.Combine(root, KsPrototypeNameCache.ResourcePath);
        var hashPath = output + ".hash";
        try
        {
            if (!Directory.Exists(root))
                throw new DirectoryNotFoundException($"Resource directory {root} does not exist.");

            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            using var buildLock = AcquireLock(output + ".lock");

            var sources = ReadSources(root, out var fingerprint);
            if (!force && File.Exists(output) && File.Exists(hashPath) && File.ReadAllText(hashPath) == fingerprint)
            {
                log.WriteLine("KsLocalizationCache: prototype-name cache is up to date.");
                return new KsPrototypeNameCacheResult(KsPrototypeNameCacheOutcome.UpToDate, 0);
            }

            var cache = KsPrototypeNameCacheCompiler.Compile(sources, diagnostics);
            WriteAtomic(output, cache);
            WriteAtomic(hashPath, Encoding.UTF8.GetBytes(fingerprint));

            log.WriteLine($"KsLocalizationCache: generated prototype-name cache ({cache.Length:N0} bytes).");
            PrintWarnings(diagnostics, log);
            return new KsPrototypeNameCacheResult(KsPrototypeNameCacheOutcome.Generated, diagnostics.Count);
        }
        catch (Exception exception)
        {
            log.WriteLine($"KsLocalizationCache: could not generate the prototype-name cache: {exception.Message}");
            log.WriteLine("KsLocalizationCache: the game compiles prototype names at startup instead; fix the cause to speed that up.");
            PrintWarnings(diagnostics, log);
            DeleteStale(output, hashPath, log);
            return new KsPrototypeNameCacheResult(KsPrototypeNameCacheOutcome.Failed, diagnostics.Count);
        }
    }

    /// <summary>Loads every source file under <paramref name="root"/>, and fingerprints them with the compiler.</summary>
    private static List<AssetFile> ReadSources(string root, out string fingerprint)
    {
        var sources = new List<AssetFile>();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        // A change to the compiler or the runtime format also changes the output.
        hash.AppendData(File.ReadAllBytes(typeof(KsPrototypeNameCacheGenerator).Assembly.Location));
        hash.AppendData(File.ReadAllBytes(typeof(KsPrototypeNameCache).Assembly.Location));

        foreach (var directory in KsPrototypeNameCacheSources.Directories)
        {
            var sourceDirectory = Path.Combine(root, directory);
            if (!Directory.Exists(sourceDirectory))
                continue;

            foreach (var path in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories)
                         .Order(StringComparer.Ordinal))
            {
                var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                if (!KsPrototypeNameCacheSources.IsSource(relative))
                    continue;

                var bytes = File.ReadAllBytes(path);
                hash.AppendData(Encoding.UTF8.GetBytes(relative + "\0"));
                hash.AppendData(bytes);
                sources.Add(new AssetFileMemory(relative, bytes));
            }
        }

        fingerprint = Convert.ToHexString(hash.GetHashAndReset());
        return sources;
    }

    /// <summary>
    ///     Waits for any other generator working on the same output, then holds the lock until disposed. The operating
    ///         system drops it if the holder dies, so a crashed build can't leave one behind.
    /// </summary>
    private static FileStream AcquireLock(string lockPath)
    {
        var deadline = DateTime.UtcNow + LockTimeout;
        while (true)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(100);
            }
        }
    }

    private static void WriteAtomic(string path, byte[] bytes)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static void DeleteStale(string output, string hashPath, TextWriter log)
    {
        foreach (var path in new[] { output, hashPath })
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception exception)
            {
                log.WriteLine($"KsLocalizationCache: could not remove the stale {Path.GetFileName(path)}: {exception.Message}");
            }
        }
    }

    private static void PrintWarnings(KsLocalizationDiagnostics diagnostics, TextWriter log)
    {
        // Plain text on purpose: the MSBuild "warning:" format would be an error under TreatWarningsAsErrors.
        var warnings = diagnostics.Warnings;
        foreach (var warning in warnings.Take(MaxWarningsPrinted))
        {
            log.WriteLine($"KsLocalizationCache: content problem: {warning}");
        }

        if (warnings.Count > MaxWarningsPrinted)
            log.WriteLine($"KsLocalizationCache: ...and {warnings.Count - MaxWarningsPrinted} more content problems.");
    }
}
