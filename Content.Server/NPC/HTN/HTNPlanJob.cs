using System.Threading;
using System.Threading.Tasks;
using Robust.Shared.CPUJob.JobQueues;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Prototypes;

namespace Content.Server.NPC.HTN;

/// <summary>
/// A time-sliced job that will retrieve an HTN plan eventually.
/// </summary>
public sealed class HTNPlanJob : Job<HTNPlan>
{
    private readonly HTNTask _rootTask;
    private NPCBlackboard _blackboard;

    private IPrototypeManager _protoManager;

    /// <summary>
    /// Branch traversal of an existing plan (if applicable).
    /// </summary>
    private List<int>? _branchTraversal;

    public HTNPlanJob(
        double maxTime,
        IPrototypeManager protoManager,
        HTNTask rootTask,
        NPCBlackboard blackboard,
        List<int>? branchTraversal,
        CancellationToken cancellationToken = default) : base(maxTime, cancellationToken)
    {
        _protoManager = protoManager;
        _rootTask = rootTask;
        _blackboard = blackboard;
        _branchTraversal = branchTraversal;
    }

    protected override async Task<HTNPlan?> Process()
    {
        /*
         * Really the best reference for what a HTN looks like is http://www.gameaipro.com/GameAIPro/GameAIPro_Chapter12_Exploring_HTN_Planners_through_Example.pdf
         * It's kinda like a behaviour tree but also can consider multiple actions in sequence.
         *
         * Methods have been renamed to branches
         */

        var decompHistory = new Stack<DecompositionState>();

        // branch traversal record. Whenever we find a new compound task this updates.
        var btrIndex = 0;

        // For some tasks we may do something expensive or want to re-use the planning result.
        // e.g. pathfind to a target before deciding to attack it.
        // Given all of the primitive tasks are singletons we need to store the data somewhere
        // hence we'll store it here.
        var appliedStates = new List<Dictionary<string, object>?>();

        var tasksToProcess = new TaskNode(_rootTask, null) /* KS14: Stack -> linked list, so remembering what is left copies nothing */;
        var finalPlan = new List<HTNPrimitiveTask>();

        // How many primitive tasks we've added since last record.
        var primitiveCount = 0;

        int tasksProcessed = 0;

        while (tasksToProcess != null) // KS14: linked list
        {
            // KS14 start: linked list
            var currentTask = tasksToProcess.Task;
            tasksToProcess = tasksToProcess.Next;
            // KS14 end

            if (tasksProcessed++ > _rootTask.MaximumTasks)
                throw new Exception("HTN Planner exceeded maximum tasks");

            switch (currentTask)
            {
                case HTNCompoundTask compound:
                    await SuspendIfOutOfTime();

                    // KS14 start: what comes after this compound, for a rollback to it to put back
                    var remainingTasks = tasksToProcess;
                    // KS14 end

                    if (TryFindSatisfiedMethod(compound, ref /* KS14: linked list */ tasksToProcess, _blackboard, ref btrIndex))
                    {
                        // Need to copy worldstate to roll it back
                        // KS14: removed, a nested compound has tasks after it, and clearing lost them: the plan came out cut short, and valid
                        // Don't need to copy taskstoprocess as we can just clear it and set it to the compound task we roll back to.
                        // Don't need to copy finalplan as we can just count how many primitives we've added since last record

                        decompHistory.Push(new DecompositionState()
                        {
                            Blackboard = _blackboard.ShallowClone(),
                            CompoundTask = compound,
                            BranchTraversal = btrIndex,
                            PrimitiveCount = primitiveCount,
                            RemainingTasks = remainingTasks, // KS14: see above
                        });

                        // TODO: Early out if existing plan is better and save lots of time.
                        // my brain is not working rn AAA

                        primitiveCount = 0;
                        // Reset method traversal
                        btrIndex = 0;
                    }
                    // KS14 start: optional compounds are skipped instead of failing their branch
                    else if (compound.Optional)
                    {
                        btrIndex = 0;
                    }
                    // KS14 end
                    else
                    {
                        RestoreTolastDecomposedTask(decompHistory, ref /* KS14: linked list */ tasksToProcess, appliedStates, finalPlan, ref primitiveCount, ref _blackboard, ref btrIndex);
                    }
                    break;
                case HTNPrimitiveTask primitive:
                    // KS14 start: a task that answered at once no longer gives up the job's turn, only running out of time does
                    await SuspendIfOutOfTime();

                    var conditionTask = PrimitiveConditionMet(primitive, _blackboard, appliedStates);
                    var conditionMet = conditionTask.IsCompleted
                        ? await conditionTask // done already, so this carries straight on
                        : await WaitAsyncTask(conditionTask);

                    if (conditionMet)
                    // KS14 end
                    {
                        primitiveCount++;
                        finalPlan.Add(primitive);
                    }
                    // KS14 start: optional primitives are skipped instead of failing their branch
                    else if (primitive.Optional)
                    {
                        // PrimitiveConditionMet leaves the blackboard read-only when it fails; a rollback would
                        //      have replaced it with a writable clone, but a skip keeps using this one.
                        _blackboard.ReadOnly = false;
                    }
                    // KS14 end
                    else
                    {
                        RestoreTolastDecomposedTask(decompHistory, ref /* KS14: linked list */ tasksToProcess, appliedStates, finalPlan, ref primitiveCount, ref _blackboard, ref btrIndex);
                    }

                    break;
            }
        }

        if (finalPlan.Count == 0)
        {
            return null;
        }

        // KS14 start: without LINQ. A stack lists top first, and the record is outermost first.
        var branchTraversalRecord = new List<int>(decompHistory.Count);
        foreach (var decomposition in decompHistory)
        {
            branchTraversalRecord.Add(decomposition.BranchTraversal);
        }

        branchTraversalRecord.Reverse();
        // KS14 end

        return new HTNPlan(finalPlan, branchTraversalRecord, appliedStates);
    }

    private async Task<bool> PrimitiveConditionMet(HTNPrimitiveTask primitive, NPCBlackboard blackboard, List<Dictionary<string, object>?> appliedStates)
    {
        blackboard.ReadOnly = true;

        foreach (var con in primitive.Preconditions)
        {
            if (con.IsMet(blackboard))
                continue;

            return false;
        }

        var (valid, effects) = await primitive.Operator.Plan(blackboard, Cancellation);

        if (!valid)
            return false;

        blackboard.ReadOnly = false;

        if (effects != null)
        {
            foreach (var (key, value) in effects)
            {
                blackboard.SetValue(key, value);
            }
        }

        appliedStates.Add(effects);

        return true;
    }

    /// <summary>
    /// Goes through each compound task branch and tries to find an appropriate one.
    /// </summary>
    private bool TryFindSatisfiedMethod(HTNCompoundTask compoundId, ref TaskNode? tasksToProcess /* KS14: Stack -> linked list */, NPCBlackboard blackboard, ref int mtrIndex)
    {
        var compound = _protoManager.Index<HTNCompoundPrototype>(compoundId.Task);

        for (; mtrIndex < compound.Branches.Count; mtrIndex++)
        {
            var branch = compound.Branches[mtrIndex];
            var isValid = true;

            foreach (var con in branch.Preconditions)
            {
                if (con.IsMet(blackboard))
                    continue;

                isValid = false;
                break;
            }

            if (!isValid)
                continue;

            // KS14 start: without LINQ, onto the linked list
            for (var i = branch.Tasks.Count - 1; i >= 0; i--)
            {
                tasksToProcess = new TaskNode(branch.Tasks[i], tasksToProcess);
            }
            // KS14 end

            return true;
        }

        return false;
    }

    /// <summary>
    /// Restores the planner state.
    /// </summary>
    private void RestoreTolastDecomposedTask(
        Stack<DecompositionState> decompHistory,
        ref TaskNode? tasksToProcess, // KS14: Stack -> linked list
        List<Dictionary<string, object>?> appliedStates,
        List<HTNPrimitiveTask> finalPlan,
        ref int primitiveCount,
        ref NPCBlackboard blackboard,
        ref int mtrIndex)
    {
        tasksToProcess = null; // KS14: linked list

        // No plan found so this will just break normally.
        if (!decompHistory.TryPop(out var lastDecomp))
            return;

        // Increment MTR so next time we try the next method on the compound task.
        mtrIndex = lastDecomp.BranchTraversal + 1;

        var count = finalPlan.Count;
        var reduction = count - primitiveCount;

        // Final plan only has primitive tasks added to it so we can just remove the count we've tracked since the last decomp.
        finalPlan.RemoveRange(reduction, primitiveCount);
        appliedStates.RemoveRange(reduction, primitiveCount);

        primitiveCount = lastDecomp.PrimitiveCount;
        blackboard = lastDecomp.Blackboard;

        // KS14: everything that came after the compound still has to run, after the compound itself
        tasksToProcess = new TaskNode(lastDecomp.CompoundTask, lastDecomp.RemainingTasks);
    }

    // KS14 start
    /// <summary>
    /// The tasks still to process, next first. Never changed once made, so its head is a snapshot of all of them.
    /// </summary>
    private sealed class TaskNode(HTNTask task, TaskNode? next)
    {
        public readonly HTNTask Task = task;
        public readonly TaskNode? Next = next;
    }
    // KS14 end

    /// <summary>
    /// Stores the state of an HTN Plan while planning it. This is so we can rollback if a particular branch is unsuitable.
    /// </summary>
    private sealed class DecompositionState
    {
        /// <summary>
        /// Blackboard as at decomposition.
        /// </summary>
        public NPCBlackboard Blackboard = default!;

        /// <summary>
        /// How many primitive tasks we've added since last decompositionstate.
        /// </summary>
        public int PrimitiveCount;

        /// <summary>
        /// The task that owns this decomposition.
        /// </summary>
        public HTNCompoundTask CompoundTask = default!;

        // KS14 start
        /// <summary>
        /// What was left to process after the compound task, next first.
        /// </summary>
        public TaskNode? RemainingTasks;
        // KS14 end

        // This may not be necessary for planning but may be useful for debugging so I didn't remove it.
        /// <summary>
        /// Which branch (AKA method) we took of the compound task. Whenever we rollback the decomposition state
        /// this gets incremented by 1 so we check the next method.
        /// </summary>
        public int BranchTraversal;
    }
}
