using System.Runtime.ExceptionServices;
using Content.Shared._KS14.Localization;
using Robust.Packaging.AssetProcessing;

namespace Content.Packaging._KS14.Localization;

/// <summary>
///     Packaging's half of the prototype-name cache: watches the package inputs go by, and when they have all arrived
///         emits a cache compiled from exactly them, so a package never carries a cache that disagrees with its own content.
/// </summary>
/// <remarks>
///     Any cache already among the inputs (a development build's) is dropped. Problems in the content are logged and
///         don't stop packaging, since the linter and prototype manager own rejecting them; a compile that fails outright is
///         kept and rethrown by <see cref="ThrowIfCompilationFailed"/>, because <see cref="AssetPass.RunJob"/> doesn't
///         propagate exceptions and a package without its cache would otherwise go out unnoticed.
/// </remarks>
public sealed class KsPrototypeNameCachePass : AssetPass
{
    private readonly List<AssetFile> _sources = [];
    private Exception? _compilationError;

    protected override AssetFileAcceptResult AcceptFile(AssetFile file)
    {
        // Replace a development-build artifact with the version compiled from this package.
        if (file.Path == KsPrototypeNameCache.ResourcePath
            || file.Path.StartsWith(KsPrototypeNameCache.ResourcePath + ".", StringComparison.Ordinal))
            return AssetFileAcceptResult.Consumed;

        if (KsPrototypeNameCacheSources.IsSource(file.Path))
        {
            lock (_sources)
                _sources.Add(file);
        }

        return AssetFileAcceptResult.Pass;
    }

    protected override void AcceptFinished()
    {
        RunJob(() =>
        {
            try
            {
                var diagnostics = new KsLocalizationDiagnostics();
                var cache = KsPrototypeNameCacheCompiler.Compile(_sources, diagnostics);
                foreach (var warning in diagnostics.Warnings)
                {
                    Logger?.Warning($"Prototype-name cache: {warning}");
                }

                SendFileFromMemory(KsPrototypeNameCache.ResourcePath, cache);
                Logger?.Info($"Compiled prototype-name cache ({cache.Length:N0} bytes).");
            }
            catch (Exception exception)
            {
                _compilationError = exception;
                Logger?.Error($"Prototype-name cache compilation failed: {exception.Message}");
            }
        });
    }

    /// <summary>Rethrows what stopped the cache being compiled, if anything. Call after <see cref="AssetPass.FinishedTask"/>.</summary>
    public void ThrowIfCompilationFailed()
    {
        if (_compilationError != null)
            ExceptionDispatchInfo.Capture(_compilationError).Throw();
    }
}
