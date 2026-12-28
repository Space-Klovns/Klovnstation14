#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Klovnmed.OrganAttachmentOperation;
using Content.Shared.Body;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Body;

/// <summary>
///     A severed limb is drawn along with what is still on it, as a hand on an arm. Their sprites are made to line up,
///         so they must be offset alike, on either side of the body.
/// </summary>
[TestOf(typeof(InitialBodyComponent))]
public sealed class KsSeveredLimbSpriteTest : GameTest
{
    [Test]
    public async Task WhatIsOnALimbLinesUpWithIt()
    {
        var pairs = new HashSet<(EntProtoId Limb, EntProtoId Attached)>();

        await Client.WaitAssertion(() =>
        {
            var prototypeManager = Client.ProtoMan;
            var factory = Client.EntMan.ComponentFactory;
            foreach (var bodyPrototype in prototypeManager.EnumeratePrototypes<EntityPrototype>())
            {
                if (bodyPrototype.TryGetComponent<InitialBodyComponent>(out var bodyComponent, factory))
                    Gather(bodyComponent.Organs, pairs, prototypeManager, factory);
            }

            Assert.That(pairs, Is.Not.Empty, "precondition: some body has a limb with something on it");

            Assert.Multiple(() =>
            {
                foreach (var (limb, attached) in pairs)
                {
                    Assert.That(DrawnOffset(attached), Is.EqualTo(DrawnOffset(limb)),
                        $"{attached} should be drawn at the same offset as {limb}, which it is on");
                }
            });
        });
    }

    /// <summary>
    ///     Every limb, with each organ that goes onto it rather than inside it.
    /// </summary>
    private static void Gather(
        List<InitialBodyPart> parts,
        HashSet<(EntProtoId Limb, EntProtoId Attached)> pairs,
        IPrototypeManager prototypeManager,
        IComponentFactory factory)
    {
        foreach (var part in parts)
        {
            if (part.Children is not { } children)
                continue;

            Gather(children, pairs, prototypeManager, factory);

            if (!prototypeManager.Index(part.Entity).TryGetComponent<OrganAttachmentOperationComponent>(out var attachmentComponent, factory))
                continue;

            foreach (var child in children)
            {
                if (attachmentComponent.BaseOrganCategories.Contains(child.Category) &&
                    prototypeManager.Index(child.Entity).TryGetComponent<OrganComponent>(out _, factory))
                    pairs.Add((part.Entity, child.Entity));
            }
        }
    }

    private Vector2 DrawnOffset(EntProtoId organ)
    {
        var uid = Client.EntMan.SpawnEntity(organ, MapCoordinates.Nullspace);
        var spriteComponent = Client.EntMan.GetComponent<SpriteComponent>(uid);
        var offset = spriteComponent.Offset + ((SpriteComponent.Layer)spriteComponent[0]).Offset;
        Client.EntMan.DeleteEntity(uid);
        return offset;
    }
}
