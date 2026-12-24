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
                var rsi = Client.EntMan.TryGetComponent<SpriteComponent>(uid, out var sprite) ? sprite.BaseRSI : null;
                Client.EntMan.DeleteEntity(uid);

                if (rsi == null)
                    continue;

                checkedCount++;

                var states = new (string State, TimeSpan Played)[]
                {
                    (door.OpeningSpriteState, door.OpeningAnimationTime),
                    (firelock.OpeningLightSpriteState, door.OpeningAnimationTime),
                    (door.ClosingSpriteState, door.ClosingAnimationTime),
                    (firelock.ClosingLightSpriteState, door.ClosingAnimationTime),
                };

                foreach (var (stateId, played) in states)
                {
                    Assert.That(rsi.TryGetState(stateId, out var state), Is.True, $"{prototype.ID} has no state {stateId}");

                    if (state!.AnimationLength > played.TotalSeconds + 0.01)
                        tooLong.Add($"{prototype.ID}: {stateId} lasts {state.AnimationLength} s, played for {played.TotalSeconds} s");
                }
            }

            Assert.That(checkedCount, Is.GreaterThan(0), "no firelock prototype was looked at");
            Assert.That(tooLong, Is.Empty, string.Join('\n', tooLong));
        });
    }
}
