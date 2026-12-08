#nullable enable
using System.Collections;
using System.Reflection;
using Robust.Client.ResourceManagement;

namespace Content.IntegrationTests.Pair;

// Works around an engine leak that otherwise grows a pooled client by a whole station's sprites every round.
public sealed partial class TestPair
{
    /// <summary>
    ///     The field on the client's <c>ResourceCache</c> that holds every <c>SpriteComponent</c> the client has ever
    ///     created.
    /// </summary>
    /// <remarks>
    ///     <c>SpriteComponent.AfterDeserialization</c> runs for every sprite the client makes, from a prototype copy as
    ///     much as from YAML, and adds the sprite to this list. Only <c>GameController</c> drains it, once, at startup
    ///     (<c>ResourceCache.AfterDeserialization</c>), so every sprite after that stays referenced for the life of the
    ///     client, and with it its layers, its entity's transform and that transform's children. A pooled client lives
    ///     through every test that borrows it: the rounds shard grew by about 250 MB a round, past what a 16 GB runner
    ///     holds, and swapped until the job was killed. Real clients leak the same way across a session; that needs an
    ///     engine fix, since content cannot reach the list.
    /// </remarks>
    private const string ClientSpritesToDeserializeField = "_toDeserialize";

    /// <summary>
    ///     Drops the client <c>ResourceCache</c>'s references to every sprite it has collected since startup. Nothing
    ///     reads the list after startup, so this only lets deleted sprites be collected.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    ///     The engine no longer has the field. Check whether it fixed the leak, and remove this workaround if so.
    /// </exception>
    public async Task ReleaseLeakedClientSprites()
    {
        // A client that has died has nothing left to release, and waiting on it would only throw over whatever killed it.
        if (!Client.IsAlive)
            return;

        await Client.WaitPost(() =>
        {
            var resourceCache = Client.ResolveDependency<IResourceCache>();
            var field = resourceCache.GetType().GetField(ClientSpritesToDeserializeField, BindingFlags.Instance | BindingFlags.NonPublic);

            if (field?.GetValue(resourceCache) is not IList sprites)
            {
                throw new InvalidOperationException(
                    $"{resourceCache.GetType().FullName}.{ClientSpritesToDeserializeField} is gone. If the engine stopped "
                    + $"collecting every SpriteComponent there, remove {nameof(ReleaseLeakedClientSprites)}; otherwise "
                    + "point it at the new field.");
            }

            sprites.Clear();
        });
    }
}
