using Content.Server.GameTicking;

namespace Content.Server._KS14.FieldCommander;

public sealed partial class KsFieldCommanderRuleSystem
{
    /// <summary>
    ///     How close to its bombardment an uplink taken out still counts as having lasted: its own timer deletes it at
    ///         about that moment, and that is the commander's victory, not the defenders'.
    /// </summary>
    private static readonly TimeSpan UplinkLastedTolerance = TimeSpan.FromSeconds(1);

    #region Ending

    // What losing the uplink leads to, and whether the round may end over it. The steps in between are .Mobik, .Aftermath
    //      and .Endless.

    /// <summary>
    ///     Has the scenario count the commander's side as still holding an objective, so that the round does not end for
    ///         want of one, until <see cref="ReleaseRound"/> or until the uplink lands to be that objective. False if no
    ///         scenario is running to count it.
    /// </summary>
    private bool HoldRoundOpen(KsFieldCommanderRuleComponent component)
    {
        return _scenarioSystem.SetObjectivePending(component.Faction, pending: true);
    }

    /// <summary>
    ///     Stops holding the round open, and ends it now if only one side still holds an objective.
    /// </summary>
    private void ReleaseRound(KsFieldCommanderRuleComponent component)
    {
        _scenarioSystem.SetObjectivePending(component.Faction, pending: false);
        _scenarioSystem.CheckObjectiveRoundEnd();
    }

    private void OnUplinkLost(Entity<KsFieldCommanderRuleComponent> rule)
    {
        var curTime = GetCommanderTime(rule.Comp);
        if (rule.Comp.UplinkBombardmentTime is { } bombardmentTime &&
            curTime >= bombardmentTime - UplinkLastedTolerance)
            return;

        rule.Comp.UplinkDestroyedTime = curTime;
        RewardUplink(rule);
    }

    /// <summary>
    ///     Holds the round open for what follows the uplink's loss, if anything does: the failed commander first, if
    ///         there is one, and the vote after his death.
    /// </summary>
    private void LeadOnFromUplink(Entity<KsFieldCommanderRuleComponent> rule)
    {
        // An admin sent him early, and he is still about: his death leads on from here, as it would have.
        if (IsMobikEnding(rule.Comp))
        {
            HoldRoundOpen(rule.Comp);
            return;
        }

        if (!TryBeginMobik(rule))
            TryStartEndlessVote(rule);
    }

    /// <summary>
    ///     A commander ended after its uplink was lost, in what it held the round open for since (the failed commander, the
    ///         vote, endless mode), would leave it open with nothing left to end it: the round ends over the uplink, as it
    ///         would have without any of them.
    /// </summary>
    private void ReleaseRoundOnEnded(KsFieldCommanderRuleComponent component)
    {
        component.EndlessVoteRunning = false;

        // Rules are ended with the round too, which has then ended already.
        if (component.UplinkDestroyedTime == null || GameTicker.RunLevel != GameRunLevel.InRound)
            return;

        ReleaseRound(component);
    }

    #endregion
}
