#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.McqDialogue;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.McqDialogue;

/// <summary>
///     Every conversation there is, a private module's included when it is checked out.
/// </summary>
[TestFixture]
public sealed class KsConversationContentTest : GameTest
{
    [Test]
    public async Task EveryStepOffersAnAnswer()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var prototype in SProtoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (Pair.IsTestPrototype(prototype) ||
                        !prototype.TryGetComponent<KsConversationComponent>(out var conversationComponent, SEntMan.ComponentFactory))
                        continue;

                    for (var i = 0; i < conversationComponent.Steps.Count; i++)
                    {
                        Assert.That(conversationComponent.Steps[i].Options, Is.Not.Empty,
                            $"{prototype.ID}: step {i} has no options, so its dialogue can only be closed");
                    }
                }
            });
        });
    }
}
