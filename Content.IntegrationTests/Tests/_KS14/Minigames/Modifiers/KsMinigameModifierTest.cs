#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Minigames;
using Content.Server._KS14.Minigames.Modifiers;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared._KS14.PopupLocalization;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.ViewVariables;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Modifiers;

/// <summary>
///     The modifier framework: selecting, clamping and conflicting picks, resolving a Random modifier, and applying the
///         components with their values set before startup. Uses the test minigame type; nothing here needs a body or an
///         arena.
/// </summary>
public sealed class KsMinigameModifierTest : KsMinigameTestBase
{
    [TestPrototypes]
    private const string ModifierPrototypes = @"
- type: ksMinigameModifier
  id: KsTestModSlider
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsTestMinigame ]
  order: 0
  slider:
    min: 0.25
    max: 4
    step: 0.25
    default: 2
    format: ks-minigame-modifier-format-count
  playerComponents:
  - type: KsTestScaledModifier

- type: ksMinigameModifier
  id: KsTestModConflictA
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsTestMinigame ]
  order: 1
  conflicts: [ KsTestModConflictB ]

- type: ksMinigameModifier
  id: KsTestModConflictB
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsTestMinigame ]
  order: 2

- type: ksMinigameModifier
  id: KsTestModRandom
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsTestMinigame ]
  order: 3
  picksRandom: true
  randomExempt: true
  slider:
    min: 1
    max: 6
    step: 1
    default: 2
    format: ks-minigame-modifier-format-count

- type: ksMinigameModifier
  id: KsTestModExempt
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsTestMinigame ]
  order: 4
  randomExempt: true

- type: ksMinigameModifier
  id: KsTestModPlain
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsTestMinigame ]
  order: 5
";

    private readonly ProtoId<KsMinigameModifierPrototype> Slider = "KsTestModSlider";
    private readonly ProtoId<KsMinigameModifierPrototype> ConflictA = "KsTestModConflictA";
    private readonly ProtoId<KsMinigameModifierPrototype> ConflictB = "KsTestModConflictB";
    private readonly ProtoId<KsMinigameModifierPrototype> Random = "KsTestModRandom";
    private readonly ProtoId<KsMinigameModifierPrototype> Exempt = "KsTestModExempt";
    private readonly ProtoId<KsMinigameModifierPrototype> Plain = "KsTestModPlain";

    private KsMinigameModifierSystem Modifiers => SEntMan.System<KsMinigameModifierSystem>();

    private async Task<Entity<KsMinigameLobbyComponent>> CreateLobbyOnServer(ICommonSession host)
    {
        Entity<KsMinigameLobbyComponent> lobby = default;
        await Server.WaitPost(() => lobby = CreateLobby(host));
        return lobby;
    }

    [Test]
    public async Task HostSelectsAndClampsValue()
    {
        var host = (await GhostSessions(1))[0];
        var lobby = await CreateLobbyOnServer(host);

        await Server.WaitPost(() =>
        {
            var modifiers = lobby.Comp.Modifiers;
            Assert.That(Lobbies.SetModifier(host, Slider, true, float.NaN), Is.Null);
            Assert.That(modifiers[Slider], Is.EqualTo(2f), "NaN should become the default");

            Assert.That(Lobbies.SetModifier(host, Slider, true, float.PositiveInfinity), Is.Null);
            Assert.That(modifiers[Slider], Is.EqualTo(2f), "infinity should become the default");

            Assert.That(Lobbies.SetModifier(host, Slider, true, 40f), Is.Null);
            Assert.That(modifiers[Slider], Is.EqualTo(4f), "a huge value should clamp to the max");

            Assert.That(Lobbies.SetModifier(host, Slider, true, 2.1f), Is.Null);
            Assert.That(modifiers[Slider], Is.EqualTo(2f), "a value between steps should snap down");
        });
    }

    [Test]
    public async Task NonHostRefused()
    {
        var sessions = await GhostSessions(2);
        var lobby = await CreateLobbyOnServer(sessions[0]);
        await Server.WaitPost(() => Assert.That(Lobbies.Join(sessions[1], lobby.Comp.Id), Is.Null));

        await Server.WaitPost(() =>
        {
            AssertRefused(Lobbies.SetModifier(sessions[1], Slider, true, 2f), KsMinigameRefusals.NotHost);
        });
    }

    [Test]
    public async Task ConflictRefusedBothWays()
    {
        var host = (await GhostSessions(1))[0];
        var lobby = await CreateLobbyOnServer(host);

        await Server.WaitPost(() =>
        {
            Assert.That(Lobbies.SetModifier(host, ConflictB, true, 1f), Is.Null);
            AssertRefused(Lobbies.SetModifier(host, ConflictA, true, 1f), KsMinigameRefusals.ModifierConflict(ProtoName(ConflictB)));

            Lobbies.SetModifier(host, ConflictB, false, 1f);
            Assert.That(Lobbies.SetModifier(host, ConflictA, true, 1f), Is.Null);
            AssertRefused(Lobbies.SetModifier(host, ConflictB, true, 1f), KsMinigameRefusals.ModifierConflict(ProtoName(ConflictA)));
        });
    }

    [Test]
    public async Task RandomBlocksNonExempt()
    {
        var host = (await GhostSessions(1))[0];
        var lobby = await CreateLobbyOnServer(host);

        await Server.WaitPost(() =>
        {
            Assert.That(Lobbies.SetModifier(host, Random, true, 1f), Is.Null);
            AssertRefused(Lobbies.SetModifier(host, Plain, true, 1f), KsMinigameRefusals.ModifierConflict(ProtoName(Random)));
            Assert.That(Lobbies.SetModifier(host, Exempt, true, 1f), Is.Null, "a random-exempt modifier stays selectable");
        });
    }

    [Test]
    public async Task RandomResolvesToCount()
    {
        var host = (await GhostSessions(1))[0];
        var lobby = await CreateLobbyOnServer(host);

        await Server.WaitPost(() =>
        {
            Assert.That(Lobbies.SetModifier(host, Random, true, 2f), Is.Null);
            Lobbies.BeginGame(lobby);
        });

        await Server.WaitPost(() =>
        {
            var modifiers = lobby.Comp.Modifiers;
            Assert.That(modifiers.Count, Is.EqualTo(2), "two others should have been picked");
            Assert.That(modifiers.ContainsKey(Random), Is.False, "the Random modifier removes itself");
            foreach (var (id, value) in modifiers)
            {
                var prototype = SProtoMan.Index(id);
                Assert.That(prototype.PicksRandom, Is.False, "a random should never pick another random");
                Assert.That(value, Is.EqualTo(prototype.Slider?.Default ?? 1f), "picked modifiers sit at their defaults");
            }
        });
    }

    [Test]
    public async Task NotGatheringRefused()
    {
        var host = (await GhostSessions(1))[0];
        var lobby = await CreateLobbyOnServer(host);

        await Server.WaitPost(() => Lobbies.BeginGame(lobby));
        await Server.WaitPost(() =>
        {
            AssertRefused(Lobbies.SetModifier(host, Slider, true, 2f), KsMinigameRefusals.NotGathering);
        });
    }

    [Test]
    public async Task ScaledValueSetBeforeStartup()
    {
        var host = (await GhostSessions(1))[0];
        var lobby = await CreateLobbyOnServer(host);

        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            Assert.That(Lobbies.SetModifier(host, Slider, true, 2.5f), Is.Null);
            body = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            Modifiers.ApplyToPlayer(lobby, body);
        });

        await Server.WaitPost(() =>
        {
            var component = SEntMan.GetComponent<KsTestScaledModifierComponent>(body);
            Assert.That(component.SeenAtStartup, Is.EqualTo(2.5f), "the scaled value must be set before ComponentStartup");
        });
    }

    [Test]
    public void NoComponentInTwoModifiers()
    {
        var owners = new Dictionary<string, string>();
        foreach (var modifier in SProtoMan.EnumeratePrototypes<KsMinigameModifierPrototype>())
        {
            // Test-only modifiers (KsTest*) reuse the live components on purpose; they are not content.
            if (modifier.ID.StartsWith("KsTest"))
                continue;

            foreach (var registry in new[] { modifier.PlayerComponents, modifier.ArenaComponents })
            {
                foreach (var name in registry.Keys)
                {
                    Assert.That(owners.TryGetValue(name, out var existing), Is.False,
                        $"{name} appears in both {existing} and {modifier.ID}");
                    owners[name] = modifier.ID;
                }
            }

            if (modifier.Slider is { } slider)
            {
                Assert.That(slider.Min, Is.LessThan(slider.Max), $"{modifier.ID} has Min >= Max");
                Assert.That(slider.Step, Is.GreaterThan(0f), $"{modifier.ID} has Step <= 0");
                Assert.That(slider.Default, Is.InRange(slider.Min, slider.Max), $"{modifier.ID} has Default outside [Min, Max]");
            }
        }
    }

    private LocId ProtoName(ProtoId<KsMinigameModifierPrototype> id)
        => SProtoMan.Index(id).Name;
}

/// <summary>Records the value its modifier applied, as seen in <c>ComponentStartup</c>.</summary>
[RegisterComponent]
public sealed partial class KsTestScaledModifierComponent : Component, IKsMinigameModifierScaled
{
    [DataField]
    public float Value = 1f;

    [ViewVariables]
    public float SeenAtStartup = float.NaN;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}

public sealed partial class KsTestScaledModifierSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsTestScaledModifierComponent> ent, ref ComponentStartup args)
        => ent.Comp.SeenAtStartup = ent.Comp.Value;
}
