using System.Buffers;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Robust.Shared.Map;
using Robust.Shared.Physics.Dynamics.Contacts;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Pool;

/// <summary>
///     The client's physics returns its contact arrays to the shared pool uncleared, and in a debug build a contact holds
///     the systems of the connection it was made in; <see cref="TestPair.ReleasePooledClientContacts"/> clears them.
/// </summary>
[TestFixture]
[TestOf(typeof(TestPair))]
public sealed class KsPairClientContactPoolLeakTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    private const string BodyPrototype = "KsTestPooledContactBody";

    /// <summary>
    ///     Enough bodies on one spot that their contacts don't fit the pool's smallest array.
    /// </summary>
    private const int BodyCount = 24;

    private const int MaxContacts = BodyCount * BodyCount;

    private const int MaxAttempts = 10;

    // Non-static: it only exists in this fixture's test prototypes (CONTRIBUTING §4).
    private readonly EntProtoId _bodyPrototype = BodyPrototype;

    // Sensors, so that they touch without pushing each other apart.
    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {BodyPrototype}
  components:
  - type: Physics
    bodyType: Dynamic
    sleepingAllowed: false
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.4
        hard: false
        layer:
        - Impassable
        mask:
        - Impassable
";

    [Test]
    public async Task PooledContactsAreClearedOnceReleased()
    {
        var testMap = await Pair.CreateTestMap();
        var clientEntityManager = Pair.Client.EntMan;

        await Pair.Client.WaitPost(() =>
        {
            // Away from the test map's grid.
            var coordinates = new MapCoordinates(100f, 100f, testMap.MapId);

            for (var i = 0; i < BodyCount; i++)
                clientEntityManager.Spawn(_bodyPrototype, coordinates);
        });

        // Tried a few times, as a garbage collection just before the count can empty the pool.
        var pooledContacts = 0;
        for (var attempt = 0; attempt < MaxAttempts && pooledContacts == 0; attempt++)
        {
            await Pair.RunTicksSync(5);
            pooledContacts = await CountPooledClientContacts();
        }

        // The control: if this starts failing, the engine clears the arrays it returns, and the workaround in
        //      TestPair.Klovn.ContactPoolLeak.cs can go.
        Assert.That(pooledContacts, Is.GreaterThan(0),
            "Physics left no contacts in the client's pooled arrays; the engine leak looks fixed.");

        await Pair.ReleasePooledClientContacts();

        Assert.That(await CountPooledClientContacts(), Is.Zero,
            "The client's pooled arrays still held contacts after ReleasePooledClientContacts.");
    }

    /// <summary>
    ///     How many contacts the arrays pooled for the client's thread hold, leaving them as they are.
    /// </summary>
    private async Task<int> CountPooledClientContacts()
    {
        var count = 0;
        await Pair.Client.WaitPost(() =>
        {
            for (var length = 1; length <= MaxContacts; length *= 2)
            {
                var contacts = ArrayPool<Contact>.Shared.Rent(length);
                count += contacts.Count(contact => contact != null);
                ArrayPool<Contact>.Shared.Return(contacts);
            }
        });
        return count;
    }
}
