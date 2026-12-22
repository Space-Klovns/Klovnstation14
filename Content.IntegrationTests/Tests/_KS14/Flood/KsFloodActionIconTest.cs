#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Actions.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Flood;

public sealed class KsFloodActionIconTest : GameTest
{
    /// <summary>
    /// Two different Flood actions with one icon cannot be told apart without hovering over them.
    /// </summary>
    [Test]
    public async Task DifferentActionsHaveDifferentIcons()
    {
        await Server.WaitAssertion(() =>
        {
            var shared = SProtoMan.EnumeratePrototypes<EntityPrototype>()
                .Where(prototype => !prototype.Abstract && prototype.ID.StartsWith("KsFloodAction"))
                .Select(prototype => (prototype.Name, Icon: prototype.TryComp<ActionComponent>(out var component, SEntMan.ComponentFactory)
                    ? component.Icon switch
                    {
                        SpriteSpecifier.Rsi rsi => $"{rsi.RsiPath}:{rsi.RsiState}",
                        SpriteSpecifier.Texture texture => texture.TexturePath.ToString(),
                        _ => null,
                    }
                    : null))
                .GroupBy(action => action.Icon)
                .Where(group => group.Select(action => action.Name).Distinct().Count() > 1)
                .Select(group => $"{group.Key}: {string.Join(", ", group.Select(action => action.Name))}")
                .ToList();

            Assert.That(shared, Is.Empty);
        });
    }
}
