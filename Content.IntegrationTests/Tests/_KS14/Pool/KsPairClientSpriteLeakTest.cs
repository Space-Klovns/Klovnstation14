using System.Runtime.CompilerServices;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Pool;

/// <summary>
///     The client's resource cache keeps every sprite the client has ever made, so a pooled client grew by a whole
///     station's sprites each round; <see cref="TestPair.ReleaseLeakedClientSprites"/> lets them go.
/// </summary>
[TestFixture]
[TestOf(typeof(TestPair))]
public sealed class KsPairClientSpriteLeakTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    private const string SpritePrototype = "KsTestLeakedSprite";

    // Non-static: it only exists in this fixture's test prototypes (CONTRIBUTING §4).
    private readonly EntProtoId _spritePrototype = SpritePrototype;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {SpritePrototype}
  components:
  - type: Sprite
";

    [Test]
    public async Task DeletedClientSpriteIsCollectedOnceReleased()
    {
        var spriteReference = await SpawnAndDeleteClientSprite();

        CollectEverything();
        // The control: if this starts failing, the engine stopped keeping every sprite, and the workaround in
        //      TestPair.Klovn.SpriteLeak.cs can go.
        Assert.That(spriteReference.IsAlive, Is.True,
            "A deleted client sprite was collected without the workaround; the engine leak looks fixed.");

        await Pair.ReleaseLeakedClientSprites();

        CollectEverything();
        Assert.That(spriteReference.IsAlive, Is.False,
            "A deleted client sprite was still alive after ReleaseLeakedClientSprites.");
    }

    /// <summary>
    ///     Spawns a client-side sprite entity in nullspace and deletes it, returning only a weak reference to its
    ///     sprite, so that nothing on the test thread keeps it alive.
    /// </summary>
    private async Task<WeakReference> SpawnAndDeleteClientSprite()
    {
        WeakReference spriteReference = null;
        await Pair.Client.WaitPost(() => spriteReference = SpawnAndDeleteOnClient());
        await Pair.RunTicksSync(1);
        return spriteReference;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference SpawnAndDeleteOnClient()
    {
        var clientEntityManager = Pair.Client.EntMan;
        var spriteUid = clientEntityManager.Spawn(_spritePrototype, MapCoordinates.Nullspace);
        var spriteReference = new WeakReference(clientEntityManager.GetComponent<SpriteComponent>(spriteUid));
        clientEntityManager.DeleteEntity(spriteUid);
        return spriteReference;
    }

    private static void CollectEverything()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
