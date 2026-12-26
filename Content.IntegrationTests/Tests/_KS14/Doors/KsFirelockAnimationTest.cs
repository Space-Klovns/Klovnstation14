#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Doors.Components;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Doors;

/// <summary>
///     Every firelock's moving sprite states finish within the time the door plays them for. A longer state is cut off
///         part way, holding a half-open shutter until the door arrives, so the tile looks open while it is closing.
/// </summary>
public sealed class KsFirelockAnimationTest : GameTest
{
    [Test]
    public async Task FirelockStatesFinishWithinTheirAnimation()
    {
        await Client.WaitAssertion(() =>
        {
            var factory = Client.EntMan.ComponentFactory;
            var tooLong = new List<string>();
            var checkedCount = 0;

            foreach (var prototype in Client.ProtoMan.EnumeratePrototypes<EntityPrototype>().ToArray())
            {
                if (prototype.Abstract ||
                    !prototype.TryGetComponent<FirelockComponent>(out var firelock, factory) ||
                    !prototype.TryGetComponent<DoorComponent>(out var door, factory))
                {
                    continue;
                }

                // The prototype's own sprite has no RSI loaded; a spawned one does.
                var uid = Client.EntMan.SpawnEntity(prototype.ID, MapCoordinates.Nullspace);
                if (!Client.EntMan.TryGetComponent<SpriteComponent>(uid, out var sprite) || sprite.BaseRSI == null)
                {
                    Client.EntMan.DeleteEntity(uid);
                    continue;
                }

                checkedCount++;

                var states = new (DoorVisualLayers Layer, string State, TimeSpan Played)[]
                {
                    (DoorVisualLayers.Base, door.OpeningSpriteState, door.OpeningAnimationTime),
                    (DoorVisualLayers.BaseUnlit, firelock.OpeningLightSpriteState, door.OpeningAnimationTime),
                    (DoorVisualLayers.Base, door.ClosingSpriteState, door.ClosingAnimationTime),
                    (DoorVisualLayers.BaseUnlit, firelock.ClosingLightSpriteState, door.ClosingAnimationTime),
                };

                foreach (var (layer, stateId, played) in states)
                {
                    // A layer may draw from an RSI of its own, as the lights do.
                    var spriteSystem = Client.EntMan.System<SpriteSystem>();
                    var index = spriteSystem.LayerMapGet((uid, sprite), layer);
                    var rsi = ((SpriteComponent.Layer)sprite[index]).ActualRsi;

                    Assert.That(rsi, Is.Not.Null, $"{prototype.ID} has no RSI on {layer}");
                    Assert.That(rsi!.TryGetState(stateId, out var state), Is.True, $"{prototype.ID} has no state {stateId}");

                    if (state!.AnimationLength > played.TotalSeconds + 0.01)
                        tooLong.Add($"{prototype.ID}: {stateId} lasts {state.AnimationLength} s, played for {played.TotalSeconds} s");
                }

                Client.EntMan.DeleteEntity(uid);
            }

            Assert.That(checkedCount, Is.GreaterThan(0), "no firelock prototype was looked at");
            Assert.That(tooLong, Is.Empty, string.Join('\n', tooLong));
        });
    }
}
