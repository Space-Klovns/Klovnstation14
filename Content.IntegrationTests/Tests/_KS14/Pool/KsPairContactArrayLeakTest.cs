using System.Buffers;
using System.Runtime.CompilerServices;
using Content.IntegrationTests.Pair;
using Robust.Shared.Physics.Dynamics.Contacts;

namespace Content.IntegrationTests.Tests._KS14.Pool;

/// <summary>
///     Physics returns its contact arrays to a static pool with the contacts still in them, and a contact holds its
///     connection's whole entity world; <see cref="TestPair.ReleaseIdleContactArrays"/> lets them go.
/// </summary>
[TestFixture]
[TestOf(typeof(TestPair))]
// Every pair that is cleaned up drops the idle arrays, which another test doing so meanwhile would do to the control.
[NonParallelizable]
public sealed class KsPairContactArrayLeakTest
{
    // Far more contacts than any test has, so that no running pair rents the arrays this puts in the pool.
    private const int ArrayLength = 1 << 18;

    [Test]
    public void ContactsInIdleArraysAreCollectedOnceReleased()
    {
        var (threadReference, sharedReference) = ReturnArraysWithContacts();

        CollectEverything();
        // The control: the pool does keep what an array was returned with.
        Assert.Multiple(() =>
        {
            Assert.That(threadReference.IsAlive, Is.True, "The thread's own idle array did not keep its contact.");
            Assert.That(sharedReference.IsAlive, Is.True, "The shared idle array did not keep its contact.");
        });

        TestPair.ReleaseIdleContactArrays();

        CollectEverything();
        Assert.Multiple(() =>
        {
            Assert.That(threadReference.IsAlive, Is.False,
                "A contact in a thread's own idle array was still alive after ReleaseIdleContactArrays.");
            Assert.That(sharedReference.IsAlive, Is.False,
                "A contact in a shared idle array was still alive after ReleaseIdleContactArrays.");
        });
    }

    /// <summary>
    ///     Returns two arrays of one size with a contact in each. A thread keeps the last one returned to itself, and the
    ///     one before that moves on to the arrays all threads share.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Thread, WeakReference Shared) ReturnArraysWithContacts()
    {
        var sharedArray = ArrayPool<Contact>.Shared.Rent(ArrayLength);
        var threadArray = ArrayPool<Contact>.Shared.Rent(ArrayLength);
        // Contact's constructor is internal to the engine, and only the reference matters here.
        sharedArray[0] = (Contact)RuntimeHelpers.GetUninitializedObject(typeof(Contact));
        threadArray[0] = (Contact)RuntimeHelpers.GetUninitializedObject(typeof(Contact));
        var references = (new WeakReference(threadArray[0]), new WeakReference(sharedArray[0]));

        ArrayPool<Contact>.Shared.Return(sharedArray);
        ArrayPool<Contact>.Shared.Return(threadArray);
        return references;
    }

    private static void CollectEverything()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
