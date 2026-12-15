using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server._KS14.SupplyPod;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.SalvageTablet;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.SalvageTablet;

public sealed partial class KsSalvageTabletSystem
{
    /// <summary>
    ///     Takes a task on: from now it counts progress, and its time runs. An account tracks only so many at once,
    ///         and a tracked task stays tracked until it is finished, failed or dropped.
    /// </summary>
    public bool TryTrackTask(Entity<KsSalvageTabletComponent> tabletEntity, ProtoId<KsSalvageTaskPrototype> taskId)
    {
        if (!TryGetAccount(tabletEntity, out var accountEntity) ||
            !TryGetTask(accountEntity, taskId, out var task) ||
            task.Tracked ||
            !ProtoMan.TryIndex(taskId, out var taskPrototype))
            return false;

        var tracked = 0;
        foreach (var activeTask in accountEntity.Comp.Tasks)
        {
            if (activeTask.Tracked)
                tracked++;
        }

        if (tracked >= tabletEntity.Comp.MaxTrackedTasks)
            return false;

        task.Tracked = true;
        task.EndTime = _gameTiming.CurTime + taskPrototype.Duration;
        UpdateUis(accountEntity);
        return true;
    }

    /// <summary>
    ///     Throws a task away, tracked or not, if the account's drop cooldown is over. Another task takes its place if
    ///         the account's rank is offered one it isn't already doing; otherwise the slot stays empty until the cooldown
    ///         is over.
    /// </summary>
    /// <param name="userUid">Who is told why a drop was refused, if anyone.</param>
    public bool TryDropTask(Entity<KsSalvageTabletComponent> tabletEntity, ProtoId<KsSalvageTaskPrototype> taskId, EntityUid? userUid = null)
    {
        if (!TryGetAccount(tabletEntity, out var accountEntity) || !TryGetTask(accountEntity, taskId, out var task))
            return false;

        if (_gameTiming.CurTime < accountEntity.Comp.NextDropTime)
        {
            if (userUid != null)
                _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-task-drop-refused"), tabletEntity.Owner, userUid.Value);
            return false;
        }

        // The old task stays in the list while the new one is picked, so the drop never deals the same task back.
        var index = accountEntity.Comp.Tasks.IndexOf(task);
        if (PickTask(accountEntity) is { } replacement)
            accountEntity.Comp.Tasks[index] = replacement;
        else
            accountEntity.Comp.Tasks.RemoveAt(index);

        accountEntity.Comp.NextDropTime = _gameTiming.CurTime + tabletEntity.Comp.DropCooldown;
        UpdateUis(accountEntity);
        return true;
    }

    private static bool TryGetTask(Entity<KsMinerAccountComponent> accountEntity, ProtoId<KsSalvageTaskPrototype> taskId, [NotNullWhen(true)] out KsSalvageActiveTask? task)
    {
        foreach (var activeTask in accountEntity.Comp.Tasks)
        {
            if (activeTask.Task != taskId)
                continue;

            task = activeTask;
            return true;
        }

        task = null;
        return false;
    }

    /// <summary>
    ///     Whether a tracked task of the account wants it: what <see cref="Advance{T}"/> would move forward, without moving it.
    /// </summary>
    public bool Wants<T>(Entity<KsMinerAccountComponent> accountEntity, Predicate<T> matches) where T : KsSalvageTaskObjective
    {
        foreach (var task in accountEntity.Comp.Tasks)
        {
            if (IsWanted(task, matches, out _, out _))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The one test of whether a task takes something: it is tracked, and its objective is a <typeparamref name="T"/>
    ///         that <paramref name="matches"/>. <see cref="Wants{T}"/> and <see cref="Advance{T}"/> both go through it, so
    ///         they cannot disagree.
    /// </summary>
    private bool IsWanted<T>(
        KsSalvageActiveTask task,
        Predicate<T> matches,
        [NotNullWhen(true)] out KsSalvageTaskPrototype? taskPrototype,
        [NotNullWhen(true)] out T? objective) where T : KsSalvageTaskObjective
    {
        taskPrototype = null;
        objective = null;
        if (!task.Tracked ||
            !ProtoMan.TryIndex(task.Task, out var indexedPrototype) ||
            indexedPrototype.Objective is not T indexedObjective ||
            !matches(indexedObjective))
            return false;

        taskPrototype = indexedPrototype;
        objective = indexedObjective;
        return true;
    }

    /// <summary>
    ///     Whether the account has a tablet clipped into the bag's slot, or carried by <paramref name="bagHolderUid"/>
    ///         however deep (see <see cref="TryGetHolder"/>).
    /// </summary>
    public bool CountsFor(Entity<KsMinerAccountComponent> accountEntity, Entity<KsSalvageTabletOreBagComponent> bagEntity, EntityUid? bagHolderUid)
    {
        foreach (var tabletUid in accountEntity.Comp.Tablets)
        {
            if (_containerSystem.TryGetContainingContainer(tabletUid, out var container) &&
                container.Owner == bagEntity.Owner &&
                container.ID == bagEntity.Comp.Slot)
                return true;

            if (bagHolderUid is { } holderUid && TryGetHolder(tabletUid, out var tabletHolderUid) && tabletHolderUid == holderUid)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Counts something done toward the account's tasks. Every tracked task whose objective matches moves forward,
    ///         and a finished one pays out and is replaced.
    /// </summary>
    /// <returns>Whether any task wanted it.</returns>
    public bool Advance<T>(Entity<KsMinerAccountComponent?> accountEntity, Predicate<T> matches, int amount = 1) where T : KsSalvageTaskObjective
    {
        if (amount <= 0 || !_accountQuery.Resolve(accountEntity.Owner, ref accountEntity.Comp, logMissing: false))
            return false;

        var advanced = false;
        var tasks = accountEntity.Comp.Tasks;
        for (var index = tasks.Count - 1; index >= 0; index--)
        {
            var task = tasks[index];
            if (!IsWanted(task, matches, out var taskPrototype, out _))
                continue;

            advanced = true;
            task.Progress = Math.Min(task.Progress + amount, task.Amount);
            if (task.Progress < task.Amount)
                continue;

            tasks.RemoveAt(index);
            Complete((accountEntity.Owner, accountEntity.Comp), task, taskPrototype);
        }

        if (!advanced)
            return false;

        FillTasks((accountEntity.Owner, accountEntity.Comp));
        UpdateUis((accountEntity.Owner, accountEntity.Comp));
        return true;
    }

    private void Complete(Entity<KsMinerAccountComponent> accountEntity, KsSalvageActiveTask task, KsSalvageTaskPrototype taskPrototype)
    {
        var rankBefore = GetRank(accountEntity);
        var points = taskPrototype.PointsPerUnit * task.Amount;
        accountEntity.Comp.Points += points;
        accountEntity.Comp.Reputation += taskPrototype.Reputation;

        // Paid either way. The news goes to whoever holds a tablet logged in with the account, each of them once,
        //      with their own tablet's sound. Nobody holding one hears nothing.
        var rankedUp = GetRank(accountEntity) > rankBefore;
        var told = new HashSet<EntityUid>();
        foreach (var tabletUid in accountEntity.Comp.Tablets)
        {
            if (!_tabletQuery.TryComp(tabletUid, out var tabletComponent) ||
                !TryGetHolder(tabletUid, out var holderUid) ||
                !told.Add(holderUid))
                continue;

            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-task-complete", ("points", points), ("reputation", taskPrototype.Reputation)),
                holderUid,
                holderUid,
                type: PopupType.Medium);
            _audioSystem.PlayGlobal(tabletComponent.CompleteSound, holderUid);

            if (rankedUp)
                _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-rank-up"), holderUid, holderUid, type: PopupType.Large);
        }
    }

    /// <summary>
    ///     Tracked tasks ran out of time, and are gone from the account already: every tablet logged in with it sounds
    ///         where it is. A salvager away from their tablet hears nothing.
    /// </summary>
    private void Fail(Entity<KsMinerAccountComponent> accountEntity)
    {
        foreach (var tabletUid in accountEntity.Comp.Tablets)
        {
            if (_tabletQuery.TryComp(tabletUid, out var tabletComponent))
                _audioSystem.PlayPvs(tabletComponent.FailSound, tabletUid);
        }
    }

    private void FillTasks(Entity<KsMinerAccountComponent> accountEntity)
    {
        while (accountEntity.Comp.Tasks.Count < accountEntity.Comp.TaskSlots)
        {
            var task = PickTask(accountEntity);
            if (task == null)
                return;

            accountEntity.Comp.Tasks.Add(task);
        }
    }

    /// <summary>
    ///     Picks a task the account's rank is offered and that it isn't already doing, by weight.
    /// </summary>
    private KsSalvageActiveTask? PickTask(Entity<KsMinerAccountComponent> accountEntity)
    {
        var rank = GetRank(accountEntity);
        var totalWeight = 0f;
        foreach (var taskPrototype in ProtoMan.EnumeratePrototypes<KsSalvageTaskPrototype>())
        {
            if (IsOffered(accountEntity, taskPrototype, rank))
                totalWeight += taskPrototype.Weight;
        }

        if (totalWeight <= 0f)
            return null;

        var roll = _random.NextFloat(totalWeight);
        KsSalvageTaskPrototype? picked = null;
        foreach (var taskPrototype in ProtoMan.EnumeratePrototypes<KsSalvageTaskPrototype>())
        {
            if (!IsOffered(accountEntity, taskPrototype, rank))
                continue;

            picked = taskPrototype;
            roll -= taskPrototype.Weight;
            if (roll < 0f)
                break;
        }

        if (picked == null)
            return null;

        return new KsSalvageActiveTask
        {
            Task = picked.ID,
            Amount = _random.Next(picked.MinAmount, Math.Max(picked.MinAmount, picked.MaxAmount) + 1),
        };
    }

    private static bool IsOffered(Entity<KsMinerAccountComponent> accountEntity, KsSalvageTaskPrototype taskPrototype, int rank)
    {
        if (taskPrototype.MinRank > rank || taskPrototype.Weight <= 0f)
            return false;

        foreach (var activeTask in accountEntity.Comp.Tasks)
        {
            if (activeTask.Task == taskPrototype.ID)
                return false;
        }

        return true;
    }
}
