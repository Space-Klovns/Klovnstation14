using Content.Shared.Tools.Components;

namespace Content.Shared.Tools.Systems;

public abstract partial class SharedToolSystem
{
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
}
