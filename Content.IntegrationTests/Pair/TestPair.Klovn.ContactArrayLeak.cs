#nullable enable
using System.Buffers;
using System.Collections;
using System.Reflection;
using Robust.Shared.Physics.Dynamics.Contacts;

namespace Content.IntegrationTests.Pair;

// Works around an engine leak that can keep a pooled client's previous connection alive after a reconnect.
public sealed partial class TestPair
{
    /// <summary>
    ///     The field on the shared array pool that holds every thread's own idle arrays, one per size.
    /// </summary>
    private const string ArrayPoolThreadArraysField = "_allTlsBuckets";

    /// <summary>
    ///     The field on the shared array pool that holds the idle arrays that didn't fit a thread's own.
    /// </summary>
    private const string ArrayPoolSharedArraysField = "_buckets";

    /// <summary>
    ///     Makes the shared pool of physics contact arrays forget the arrays it holds, so that none of them can keep an
    ///     old connection's systems alive.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <c>SharedPhysicsSystem.CollideContacts</c> and the client's <c>PhysicsSystem.UpdateIsTouching</c> rent a
    ///         <c>Contact[]</c> and return it without clearing it, and each contact holds the <c>DebugPhysicsSystem</c>
    ///         of its connection, and through it that connection's whole entity world. The pool is static. An array is
    ///         only overwritten when that size is rented again, and only as far as there are contacts, so whether the
    ///         old world stays depends on how many contacts there were before and after the reconnect:
    ///         KsReconnectReleasesOldWorldTest failed now and then. Real clients can leak the same way, until the
    ///         runtime trims the pool; that needs an engine fix (<c>Return(contacts, clearArray: true)</c>).
    ///     </para>
    ///     <para>
    ///         The arrays are dropped, not cleared: other pairs share the pool, and may be renting one right now.
    ///     </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    ///     The runtime's shared array pool no longer has the fields. Point this at the new ones, or remove it if the
    ///     engine clears its contact arrays by now.
    /// </exception>
    public static void ReleaseIdleContactArrays()
    {
        var pool = ArrayPool<Contact>.Shared;
        var poolType = pool.GetType();

        if (GetFieldValue(ArrayPoolThreadArraysField) is not IEnumerable threadArrays
            || GetFieldValue(ArrayPoolSharedArraysField) is not Array sharedArrays)
        {
            throw new InvalidOperationException(
                $"{poolType.FullName}.{ArrayPoolThreadArraysField} or {ArrayPoolSharedArraysField} is gone. If the engine "
                + $"clears the contact arrays it returns, remove {nameof(ReleaseIdleContactArrays)}; otherwise point it at "
                + "the new fields.");
        }

        foreach (var entry in threadArrays)
        {
            // A KeyValuePair of a thread's array slots and nothing; the slots' type is internal to the runtime.
            if (entry.GetType().GetProperty("Key")?.GetValue(entry) is not Array threadSlots)
                throw new InvalidOperationException($"{poolType.FullName}.{ArrayPoolThreadArraysField} no longer holds arrays.");

            Array.Clear(threadSlots);
        }

        Array.Clear(sharedArrays);
        return;

        object? GetFieldValue(string name)
        {
            return poolType.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(pool);
        }
    }
}
