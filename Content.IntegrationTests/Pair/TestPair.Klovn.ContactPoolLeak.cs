#nullable enable
using System.Buffers;
using Robust.Shared.Physics.Dynamics.Contacts;

namespace Content.IntegrationTests.Pair;

// Works around an engine leak that keeps a pooled client's previous connection alive after a reconnect.
public sealed partial class TestPair
{
    /// <summary>
    ///     The longest contact array looked for, far above what a test client simulates at once.
    /// </summary>
    private const int MaxPooledContacts = 1 << 16;

    /// <summary>
    ///     Clears the contact arrays the client's physics left in the shared array pool, so that none of them can hold
    ///     an old connection's systems.
    /// </summary>
    /// <remarks>
    ///     <c>SharedPhysicsSystem.CollideContacts</c> and the client's <c>PhysicsSystem.UpdateIsTouching</c> rent a
    ///     <c>Contact[]</c> from <c>ArrayPool.Shared</c> and return it uncleared. The pool keeps one array of each size
    ///     for the client's thread, which outlives every connection, and in a build with <c>DEBUG</c> each contact
    ///     points at its connection's <c>DebugPhysicsSystem</c>, and so at every other system. A later connection only
    ///     lets go of the old contacts it happens to overwrite: with fewer contacts than before, or enough fewer to
    ///     rent another size, the rest stay. How many there are depends on where the round put things, so
    ///     KsReconnectReleasesOldWorldTest failed only now and then. Release builds have no such field, and physics
    ///     blanks a contact's bodies and fixtures when it is destroyed, so a player's client only keeps empty contacts.
    /// </remarks>
    public async Task ReleasePooledClientContacts()
    {
        // A client that has died has nothing left to release, and waiting on it would only throw over whatever killed it.
        if (!Client.IsAlive)
            return;

        // On the client's own thread, whose arrays these are: renting a size hands back the array that thread returned last.
        await Client.WaitPost(() =>
        {
            for (var length = 1; length <= MaxPooledContacts; length *= 2)
            {
                var contacts = ArrayPool<Contact>.Shared.Rent(length);
                ArrayPool<Contact>.Shared.Return(contacts, clearArray: true);
            }
        });
    }
}
