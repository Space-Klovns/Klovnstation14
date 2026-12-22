#nullable enable
using System.Reflection;
using Robust.Shared.Threading;

namespace Content.IntegrationTests.Pair;

// Works around an engine leak that keeps a pooled client's previous connection alive after a reconnect.
public sealed partial class TestPair
{
    /// <summary>
    ///     The fields on the client's <c>ParallelManager</c> that pool the wrappers it runs jobs in.
    /// </summary>
    /// <remarks>
    ///     A wrapper goes back to its pool still holding the job it last ran, and the job holds the system that made it
    ///     (the broadphase's contact job holds the <c>BroadPhaseSystem</c>, the audio job the <c>AudioSystem</c>). The
    ///     manager outlives every connection, so a wrapper last used before a disconnect keeps that connection's whole
    ///     entity world alive until a later job happens to reuse it. A small world after a big one never uses them all,
    ///     and which wrappers stay stale depends on what ran before: KsReconnectReleasesOldWorldTest failed or passed
    ///     with the order of the tests. Real clients leak the same way until enough jobs run; that needs an engine fix,
    ///     since content cannot reach the pools.
    /// </remarks>
    private static readonly string[] ClientParallelJobPoolFields = ["_jobPool", "_parallelPool"];

    /// <summary>
    ///     Gives the client's <c>ParallelManager</c> empty job pools, so that no job the pools kept from before can
    ///     hold an old connection's systems. The pools only save allocations; a job still running returns its wrapper
    ///     to the old pool, which is then simply dropped.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    ///     The engine no longer has the fields. Check whether it fixed the leak, and remove this workaround if so.
    /// </exception>
    public async Task ReleaseIdleClientParallelJobs()
    {
        // A client that has died has nothing left to release, and waiting on it would only throw over whatever killed it.
        if (!Client.IsAlive)
            return;

        await Client.WaitPost(() =>
        {
            var parallelManager = Client.ResolveDependency<IParallelManager>();
            var type = parallelManager.GetType();

            foreach (var fieldName in ClientParallelJobPoolFields)
            {
                var field = type.GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
                var pool = field?.GetValue(parallelManager);
                var poolType = pool?.GetType();

                if (field == null || poolType is not { IsGenericType: true }
                    || poolType.GetGenericTypeDefinition().FullName != "Microsoft.Extensions.ObjectPool.DefaultObjectPool`1")
                {
                    throw new InvalidOperationException(
                        $"{type.FullName}.{fieldName} is gone or no longer a DefaultObjectPool. If the engine stopped "
                        + $"keeping finished jobs in its pools, remove {nameof(ReleaseIdleClientParallelJobs)}; otherwise "
                        + "point it at the new fields.");
                }

                var itemType = poolType.GetGenericArguments()[0];
                var policyType = poolType.Assembly
                    .GetType("Microsoft.Extensions.ObjectPool.DefaultPooledObjectPolicy`1", throwOnError: true)!
                    .MakeGenericType(itemType);

                // The same size the engine makes them with.
                field.SetValue(parallelManager, Activator.CreateInstance(poolType, Activator.CreateInstance(policyType), 1024));
            }
        });
    }
}
