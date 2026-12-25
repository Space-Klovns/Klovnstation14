using Content.Shared._KS14.Tools;
using Content.Shared.DoAfter;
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
    ///         <see cref="KsPlayStartSound"/> is. A looping one stops when the do-after does.
    /// </summary>
    private void KsPlayOperatingSound(ToolComponent toolComponent, EntityUid soundSourceUid, TimeSpan delay, DoAfterId doAfterId)
    {
        if (toolComponent.KsOperatingSound is not { } operatingSound ||
            delay < KsOperatingSoundMinimumDelay ||
            !_net.IsServer)
            return;

        // A user whose do-afters are all instant is already done: there is nothing to loop through.
        var looping = operatingSound.Params.Loop;
        if (looping && !_doAfterSystem.IsRunning(doAfterId))
            return;

        if (_audioSystem.PlayPvs(operatingSound, soundSourceUid) is { } stream && looping)
            EnsureComp<KsToolOperatingSoundComponent>(stream.Entity).DoAfterId = doAfterId;
    }

    /// <summary>
    ///     KS14: stops each looping operating sound whose do-after is over. Checked every tick rather than on the
    ///         do-after's event, which is never raised when the tool or the user is deleted.
    /// </summary>
    private void KsUpdateOperatingSounds()
    {
        var query = EntityQueryEnumerator<KsToolOperatingSoundComponent>();
        while (query.MoveNext(out var uid, out var operatingSoundComponent))
        {
            if (!_doAfterSystem.IsRunning(operatingSoundComponent.DoAfterId))
                _audioSystem.Stop(uid);
        }
    }
}
