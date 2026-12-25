using System.Diagnostics.CodeAnalysis;
using System.IO;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Actions;

/// <summary>
///     Keeps the action bar layout in a file under the player's own data directory.
/// </summary>
public sealed class KsActionBarLayoutStore(IWritableDirProvider userData, ISawmill sawmill)
{
    /// <summary>
    ///     Where the layout is kept, under the player's own data directory.
    /// </summary>
    public static readonly ResPath LayoutPath = new("/ks14_action_layout.json");

    /// <summary>
    ///     Largest layout file that is read back, and the point past which one is no longer written.
    /// </summary>
    /// <remarks>
    ///     A bar holding every action a player can realistically have serialises to a few tens of
    ///         kilobytes, so this is orders of magnitude of headroom.
    ///     It exists because <see cref="IWritableDirProvider"/> reads a file by appending it to a
    ///         <see cref="System.Text.StringBuilder"/> in one go: a file that is somehow enormous -
    ///         a runaway write, a hand-edited file, a corrupt one - takes the client down with an
    ///         <see cref="OutOfMemoryException"/> before a single byte of it has been parsed, and it does
    ///         so on every connect, because nothing ever removes the file that caused it.
    /// </remarks>
    private const long MaximumLayoutSize = 4L * 1024L * 1024L;

    /// <summary>
    ///     Identity count past which the bar as it is now, without what is remembered of actions that aren't held, is
    ///         reported as a likely runaway.
    /// </summary>
    /// <remarks>
    ///     A bar is bounded by the actions the player actually holds, so a count in the hundreds already
    ///         means something is producing identities that no action on the bar accounts for. Reported
    ///         well below <see cref="MaximumLayoutSize"/> so the growth is visible while it is
    ///         still growing, rather than only once it is too big to write.
    /// </remarks>
    private const int SuspiciousIdentityCount = 512;

    /// <summary>
    ///     The layout as it was last written out, so an unchanged layout is not written again.
    /// </summary>
    private string? _writtenJson;

    /// <summary>
    ///     Saved identity count the last runaway report was made at, so the report is made once per
    ///         doubling rather than once per write.
    /// </summary>
    private int _reportedIdentityCount;

    /// <summary>
    ///     Writes the layout out, unless it is what was written last.
    /// </summary>
    /// <param name="configuration">What to write, actions that aren't held included.</param>
    /// <param name="live">The part of it that is on the bar now, for the runaway report.</param>
    /// <param name="slotCount">How many slots the bar has, for the reports.</param>
    public void Save(KsActionBarConfiguration configuration, KsActionBarConfiguration live, int slotCount)
    {
        ReportRunaway(live, slotCount);

        // Serialized before the file is opened: OpenWriteText truncates, so anything thrown between
        // opening and writing would leave an empty layout behind - which is then discarded on the next
        // connect, silently costing the player their bar.
        var json = KsActionBarConfigurationJson.Serialize(configuration);
        if (json == _writtenJson)
            return;

        // The other half of the size limit, so a runaway layout is caught where it is produced rather
        // than on the next connect, and says how big it got and which side of it grew.
        if (json.Length > MaximumLayoutSize)
        {
            sawmill.Error(
                $"The action bar layout serialised to {json.Length} characters, past the " +
                $"{MaximumLayoutSize} byte limit, so it has not been written. It holds " +
                $"{configuration.Entries.Count} entries and {configuration.KnownActions.Count} known " +
                $"actions, those not held now included, against {slotCount} bar slots. Please report this error with a screenshot of the message.");
            return;
        }

        using (var writer = userData.OpenWriteText(LayoutPath))
        {
            writer.Write(json);
        }

        _writtenJson = json;
    }

    /// <summary>
    ///     Reads the saved layout back, if there is one this build can use.
    /// </summary>
    public bool TryLoad([NotNullWhen(true)] out KsActionBarConfiguration? configuration)
    {
        configuration = null;
        var read = TryReadJson(out var json);
        _writtenJson = json;
        if (!read || json == null)
            return false;

        if (!KsActionBarConfigurationJson.TryDeserialize(json, out var loaded))
        {
            sawmill.Warning("The saved action bar layout could not be read, and has been ignored.");
            return false;
        }

        if (loaded.Version != KsActionBarConfiguration.CurrentVersion)
        {
            sawmill.Info(
                $"Ignoring a saved action bar layout written by version {loaded.Version}; " +
                $"this build writes version {KsActionBarConfiguration.CurrentVersion} and has no migration for it.");
            return false;
        }

        configuration = loaded;
        return true;
    }

    /// <summary>
    ///     Reports a bar holding far more identities than the player has actions, once per doubling.
    /// </summary>
    /// <remarks>
    ///     Both counts are reported because they are bounded by different things: <c>KnownActions</c> is
    ///         one identity per live action, while <c>Entries</c> is one per occupied bar slot, so which of
    ///         them ran away says which side of the feature produced it.
    /// </remarks>
    private void ReportRunaway(KsActionBarConfiguration live, int slotCount)
    {
        var savedCount = live.Entries.Count + live.KnownActions.Count;
        if (savedCount < SuspiciousIdentityCount || savedCount < _reportedIdentityCount * 2)
            return;

        _reportedIdentityCount = savedCount;
        sawmill.Warning(
            $"The action bar layout holds {live.Entries.Count} entries and " +
            $"{live.KnownActions.Count} known actions across {slotCount} bar slots, far more than a " +
            "bar can account for. Please report it.");
    }

    /// <summary>
    ///     Reads the file, refusing one larger than <see cref="MaximumLayoutSize"/>.
    /// </summary>
    /// <remarks>
    ///     A file that fails this check is deleted rather than left alone: it cannot be parsed, so keeping
    ///         it costs the player their layout on every connect for as long as it sits there.
    /// </remarks>
    private bool TryReadJson([NotNullWhen(true)] out string? json)
    {
        json = null;
        if (!userData.Exists(LayoutPath))
            return false;

        long size;
        using (var stream = userData.OpenRead(LayoutPath))
        {
            size = stream.Length;
            if (size <= MaximumLayoutSize)
            {
                using var reader = new StreamReader(stream, EncodingHelpers.UTF8);
                json = reader.ReadToEnd();
                return true;
            }
        }

        sawmill.Error(
            $"The saved action bar layout is {size} bytes, past the {MaximumLayoutSize} byte " +
            "limit, so it has been discarded rather than read. This should not be possible - please report it.");
        userData.Delete(LayoutPath);
        _writtenJson = null;
        return false;
    }
}
