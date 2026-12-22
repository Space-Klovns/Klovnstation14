using Content.Shared.Tools.Components;

namespace Content.Shared.Tools.Systems;

public abstract partial class SharedToolSystem
{
    /// <summary>
    ///     KS14: how long a use has to take for <see cref="ToolComponent.KsOperatingSound"/> to play.
    /// </summary>
    public static readonly TimeSpan KsOperatingSoundMinimumDelay = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     KS14: plays the tool's <see cref="ToolComponent.UseSound"/> on <paramref name="soundSourceUid"/> as a
    ///         <see cref="UseTool"/> do-after starts, for a tool with <see cref="ToolComponent.KsSoundOnStart"/>.
    /// </summary>
    /// <remarks>
    ///     Construction, the main user of these tools, only runs on the server, so the server plays it to everyone in
    ///         range, the user included: a predicted sound from the server would leave the user out.
    /// </remarks>
    private void KsPlayStartSound(ToolComponent toolComponent, EntityUid soundSourceUid)
    {
        if (!toolComponent.KsSoundOnStart ||
            toolComponent.UseSound is not { } useSound ||
            !_net.IsServer)
            return;

        _audioSystem.PlayPvs(useSound, soundSourceUid);
    }

    /// <summary>
    ///     KS14: plays the tool's <see cref="ToolComponent.KsOperatingSound"/> on <paramref name="soundSourceUid"/> as a
    ///         use of at least <see cref="KsOperatingSoundMinimumDelay"/> starts. Played by the server, as
    ///         <see cref="KsPlayStartSound"/> is.
    /// </summary>
    private void KsPlayOperatingSound(ToolComponent toolComponent, EntityUid soundSourceUid, TimeSpan delay)
    {
        if (toolComponent.KsOperatingSound is not { } operatingSound ||
            delay < KsOperatingSoundMinimumDelay ||
            !_net.IsServer)
            return;

        _audioSystem.PlayPvs(operatingSound, soundSourceUid);
    }
}
