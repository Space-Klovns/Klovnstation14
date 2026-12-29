#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Chemistry.Components;
using Content.Shared._KS14.Chemistry.ChemMaster;
using Content.Shared._KS14.Labels;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.FixedPoint;
using Content.Shared.Labels.Components;
using Content.Shared.Labels.EntitySystems;
using Content.Shared.Storage;
using Content.Shared.Tag;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Content.Shared.Chemistry.Reagent;
using NUnit.Framework.Interfaces;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
/// untrusted pill requests must be bounded and preserve normal production.
/// </summary>
public sealed class KsChemMasterTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    public override async Task DoTeardown()
    {
        // The pool's dirty-disposal warning can replace an assertion failure with a skipped result.
        var result = TestContext.CurrentContext.Result;
        var failure = result.Outcome.Status == TestStatus.Failed ? result.Message : null;
        await base.DoTeardown();
        if (failure != null)
            Assert.Fail(failure);
    }

    [TestPrototypes]
    private const string Prototypes = """
        - type: entity
          id: KsTestChemMasterHighDose
          parent: ChemMaster
          components:
          - type: ChemMaster
            pillDosageLimit: 4294967295
        """;

    private static readonly EntProtoId MachinePrototype = "ChemMaster";
    private static readonly EntProtoId CanisterPrototype = "PillCanister";
    private static readonly EntProtoId BeakerPrototype = "LargeBeaker";
    private static readonly EntProtoId BottlePrototype = "ChemistryEmptyBottle01";
    private static readonly EntProtoId JugPrototype = "Jug";
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";
    private static readonly ProtoId<ReagentPrototype> SugarReagent = "Sugar";
    private readonly EntProtoId _highDosePrototype = "KsTestChemMasterHighDose";

    private IEntityManager _entities = default!;
    private SharedSolutionContainerSystem _solutions = default!;
    private EntityUid _machineUid;
    private EntityUid _actorUid;
    private EntityUid _canisterUid;
    private StorageComponent _storageComponent = default!;
    private Solution _source = default!;
    private readonly List<EntityUid> _created = new();
    private HashSet<EntityUid> _audioBefore = default!;
    private Action? _onPillCreated;

    [TestCase(false)]
    [TestCase(true)]
    public async Task RejectsOverCapacity(bool external)
    {
        await WithMachine(external, () =>
        {
            Create(2, 11);
            AssertUnchanged();
        });
    }

    [TestCase(2u, 2147483648u)] // The original uint multiplication wrapped to zero.
    [TestCase(1u, uint.MaxValue)]
    [TestCase(20u, 214748365u)] // The original multiplication wrapped to a small positive volume.
    [TestCase(2u, 0u)]
    [TestCase(0u, 1u)]
    [TestCase(51u, 1u)] // Just over the machine's pill limit.
    public async Task RejectsInvalidRequest(uint dosage, uint number)
    {
        await WithMachine(false, () =>
        {
            Create(dosage, number);
            AssertUnchanged();
        });
    }

    [TestCase(21474837u, 1u)] // Fits uint, but cannot be represented by FixedPoint2.
    [TestCase(2147483648u, 2u)] // A bounded count must not allow the volume calculation to wrap.
    [TestCase(uint.MaxValue, 2u)]
    public async Task RejectsUnrepresentableVolume(uint dosage, uint number)
    {
        await WithMachine(false, () =>
        {
            Create(dosage, number);
            AssertUnchanged();
        }, highDose: true);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task NormalBatchPreservesDoseMixtureTypeAndLabel(bool external)
    {
        await WithMachine(external, () =>
        {
            const string label = "Лекарство 20u";
            _entities.EventBus.RaiseLocalEvent(_machineUid, new ChemMasterSetPillTypeMessage(4)
            {
                Actor = _actorUid,
                UiKey = ChemMasterUiKey.Key,
            });
            Create(20, 3, label);

            Assert.That(_storageComponent.Container.ContainedEntities.Count, Is.EqualTo(3));
            Assert.That(_source.Volume, Is.EqualTo((FixedPoint2) 40));
            Assert.That(_source.GetTotalPrototypeQuantity(WaterReagent), Is.EqualTo((FixedPoint2) 20));
            Assert.That(_source.GetTotalPrototypeQuantity(SugarReagent), Is.EqualTo((FixedPoint2) 20));
            Assert.That(Label(_canisterUid), Is.EqualTo(label));
            var sounds = NewInsertionSounds().ToList();
            Assert.That(sounds, Has.Count.EqualTo(1), "A batch goes in with one storage sound.");
            Assert.That(sounds[0].Params.Volume, Is.EqualTo(-2f));
            Assert.That(sounds[0].Params.MaxDistance, Is.EqualTo(7f));
            Assert.That(sounds[0].ExcludedEntity, Is.Null, "Nothing predicts the sound, so whoever makes the pills must be sent it too.");
            foreach (var pill in _storageComponent.Container.ContainedEntities)
            {
                Assert.That(_entities.GetComponent<PillComponent>(pill).PillType, Is.EqualTo(4));
                Assert.That(Label(pill), Is.EqualTo(label));
                Assert.That(_solutions.TryGetSolution(pill, SharedChemMaster.PillSolutionName, out _, out var solution), Is.True);
                Assert.That(solution!.MaxVolume, Is.EqualTo((FixedPoint2) 20));
                Assert.That(solution.Volume, Is.EqualTo((FixedPoint2) 20));
                Assert.That(solution.GetTotalPrototypeQuantity(WaterReagent), Is.EqualTo((FixedPoint2) 10));
                Assert.That(solution.GetTotalPrototypeQuantity(SugarReagent), Is.EqualTo((FixedPoint2) 10));
            }
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PartialCanisterAcceptsExactRemainderAndRejectsOverflow(bool external)
    {
        await WithMachine(external, () =>
        {
            Create(10, 3);
            Create(1, 8, "must not replace label");
            Assert.That(_storageComponent.Container.ContainedEntities.Count, Is.EqualTo(3));
            Assert.That(_source.Volume, Is.EqualTo((FixedPoint2) 70));
            Assert.That(Label(_canisterUid), Is.EqualTo("medicine"));

            Create(10, 7);
            Assert.That(_storageComponent.Container.ContainedEntities.Count, Is.EqualTo(10));
            Assert.That(_source.Volume, Is.EqualTo(FixedPoint2.Zero));
            Create(1, 1, "full");
            Assert.That(_created.Count, Is.EqualTo(10));
            Assert.That(Label(_canisterUid), Is.EqualTo("medicine"));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task InsufficientReagentsLeaveNoPillsOrChangedLabel(bool external)
    {
        await WithMachine(external, () =>
        {
            Create(20, 6);
            AssertUnchanged();
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task EmptySourceDoesNotSpawnPills(bool external)
    {
        await WithMachine(external, () =>
        {
            _source.RemoveAllSolution();
            Create(20, 10);
            AssertUnchanged(expectedVolume: 0);
        });
    }

    [Test]
    public async Task MissingExternalSourceDoesNotSpawnPills()
    {
        await WithMachine(true, () =>
        {
            var beakerUid = Server.System<ItemSlotsSystem>().GetItemOrNull(_machineUid, SharedChemMaster.InputSlotName);
            Assert.That(beakerUid, Is.Not.Null);
            _entities.DeleteEntity(beakerUid!.Value);
            Create(20, 10);
            AssertUnchanged();
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SourceChangeDuringPreparationRollsBackBatch(bool external)
    {
        await WithMachine(external, () =>
        {
            _onPillCreated = () => _source.RemoveAllSolution();
            Create(10, 3);
            Assert.That(_created.Count, Is.EqualTo(3));
            AssertUnchanged(requireNoSpawns: false, expectedVolume: 0);
        });
    }

    [Test]
    public async Task RejectsBadLabel()
    {
        await WithMachine(false, () =>
        {
            Create(10, 1, new string('x', (int) SharedChemMaster.LabelMaxLength + 1));
            AssertUnchanged(request: "a label that is too long");

            Create(10, 1, null!);
            AssertUnchanged(request: "no label");
        });
    }

    [Test]
    public async Task SilentStorageUserKeepsSilentInsertion()
    {
        await WithMachine(false, () =>
        {
            Server.System<TagSystem>().AddTag(_actorUid, _storageComponent.SilentStorageUserTag);
            Create(10, 3);
            Assert.That(_storageComponent.Container.ContainedEntities.Count, Is.EqualTo(3));
            Assert.That(NewInsertionSounds(), Is.Empty);
        });
    }

    [TestCase(0u, false)]
    [TestCase(19u, true)]
    public async Task AcceptsBoundaryPillTypesAndLabels(uint pillType, bool longestLabel)
    {
        await WithMachine(false, () =>
        {
            var label = longestLabel ? new string('x', (int) SharedChemMaster.LabelMaxLength) : "";
            _entities.EventBus.RaiseLocalEvent(_machineUid, new ChemMasterSetPillTypeMessage(pillType)
            {
                Actor = _actorUid,
                UiKey = ChemMasterUiKey.Key,
            });
            Create(1, 1, label);
            var pill = _storageComponent.Container.ContainedEntities.Single();
            Assert.That(_entities.GetComponent<PillComponent>(pill).PillType, Is.EqualTo(pillType));
            Assert.That(Label(pill) ?? "", Is.EqualTo(label));
            Assert.That(Label(_canisterUid) ?? "", Is.EqualTo(label));
            Assert.That(_source.Volume, Is.EqualTo((FixedPoint2) 99));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task BottleOutputStillWorks(bool external)
    {
        await WithMachine(external, () =>
        {
            _entities.DeleteEntity(_canisterUid);
            var bottle = _entities.SpawnEntity(BottlePrototype,
                _entities.GetComponent<TransformComponent>(_machineUid).Coordinates);
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(_machineUid,
                SharedChemMaster.OutputSlotName, bottle, user: null), Is.True);
            _entities.EventBus.RaiseLocalEvent(_machineUid, new ChemMasterOutputToBottleMessage(30, "bottle")
            {
                Actor = _actorUid,
                UiKey = ChemMasterUiKey.Key,
            });
            Assert.That(_solutions.TryGetSolution(bottle, SharedChemMaster.BottleSolutionName, out _, out var solution), Is.True);
            Assert.That(solution!.Volume, Is.EqualTo((FixedPoint2) 30));
            Assert.That(_source.Volume, Is.EqualTo((FixedPoint2) 70));
            Assert.That(Label(bottle), Is.EqualTo("bottle"));
            Assert.That(_created, Is.Empty);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FailedInsertionRollsBackWholeBatch(bool external)
    {
        await WithMachine(external, () =>
        {
            // First pill fits; the second is vetoed despite free grid area.
            _onPillCreated = () =>
            {
                if (_created.Count == 2)
                    _storageComponent.Blacklist = new EntityWhitelist { Components = ["Pill"] };
            };
            Create(10, 3);
            Assert.That(_created.Count, Is.EqualTo(2), "Stop on the first failed insertion.");
            AssertUnchanged(requireNoSpawns: false);
        });
    }

    [Test]
    public async Task MakesPillsUpToTheMachineLimit()
    {
        await WithMachine(false, () =>
        {
            var limit = _entities.GetComponent<ChemMasterComponent>(_machineUid).PillDosageLimit;
            Create(limit, 1);
            var pill = _storageComponent.Container.ContainedEntities.Single();
            Assert.That(_solutions.TryGetSolution(pill, SharedChemMaster.PillSolutionName, out _, out var solution), Is.True);
            Assert.That(solution!.Volume, Is.EqualTo((FixedPoint2) limit));
        });
    }

    [Test]
    public async Task MakesPillsFromAJug()
    {
        await WithMachine(true, () =>
        {
            Create(10, 1);
            Assert.That(_created, Has.Count.EqualTo(1), "A jug must work as the ChemMaster's input container.");
        }, inputPrototype: JugPrototype);
    }

    [Test]
    public async Task RelabelsTheInputContainer()
    {
        await WithMachine(false, () =>
        {
            var input = Server.System<ItemSlotsSystem>().GetItemOrNull(_machineUid, SharedChemMaster.InputSlotName)!.Value;
            var maxLength = _entities.GetComponent<KsSlotLabelerComponent>(_machineUid).MaxLength;

            Relabel("acid");
            Assert.That(Label(input), Is.EqualTo("acid"));
            Assert.That(Server.System<SharedUserInterfaceSystem>().TryGetUiState<ChemMasterBoundUserInterfaceState>(
                _machineUid, ChemMasterUiKey.Key, out var state), Is.True);
            Assert.That(state!.KsInputLabel, Is.EqualTo("acid"), "The window must be sent the container's new label.");

            Relabel(new string('x', maxLength + 1));
            Assert.That(Label(input), Is.EqualTo("acid"), "An over-long label must be refused.");

            Relabel("");
            Assert.That(Label(input), Is.Null, "An empty label removes it.");
        });
    }

    private void Relabel(string label)
    {
        _entities.EventBus.RaiseLocalEvent(_machineUid, new KsSlotLabelerSetLabelMessage(label)
        {
            Actor = _actorUid,
            UiKey = ChemMasterUiKey.Key,
        });
    }

    [Test]
    public async Task RemembersOutputFields()
    {
        await WithMachine(false, () =>
        {
            var chemMaster = _entities.GetComponent<ChemMasterComponent>(_machineUid);

            Remember(KsChemMasterRememberField.PillDosage, 15);
            Remember(KsChemMasterRememberField.PillNumber, 4);
            Remember(KsChemMasterRememberField.BottleDosage, 25);
            Remember(KsChemMasterRememberField.Label, 0, "custom");

            Assert.That(chemMaster.KsRemembered.PillDosage, Is.EqualTo(15u));
            Assert.That(chemMaster.KsRemembered.PillNumber, Is.EqualTo(4u));
            Assert.That(chemMaster.KsRemembered.BottleDosage, Is.EqualTo(25u));
            Assert.That(chemMaster.KsRemembered.Label, Is.EqualTo("custom"));

            Assert.That(Server.System<SharedUserInterfaceSystem>().TryGetUiState<ChemMasterBoundUserInterfaceState>(
                _machineUid, ChemMasterUiKey.Key, out var state), Is.True);
            Assert.That(state!.KsRemembered.PillDosage, Is.EqualTo(15u), "The window must be sent what the machine remembers.");
            Assert.That(state.KsRemembered.PillNumber, Is.EqualTo(4u));
            Assert.That(state.KsRemembered.BottleDosage, Is.EqualTo(25u));
            Assert.That(state.KsRemembered.Label, Is.EqualTo("custom"));

            // An over-long label is refused, and clearing the label returns it to the generated one.
            Remember(KsChemMasterRememberField.Label, 0, new string('x', (int) SharedChemMaster.LabelMaxLength + 1));
            Assert.That(chemMaster.KsRemembered.Label, Is.EqualTo("custom"));

            Remember(KsChemMasterRememberField.Label, 0, "");
            Assert.That(chemMaster.KsRemembered.Label, Is.Null);
        });
    }

    [Test]
    public async Task ClampsRememberedNumbers()
    {
        await WithMachine(false, () =>
        {
            var chemMaster = _entities.GetComponent<ChemMasterComponent>(_machineUid);
            Assert.That(_solutions.TryGetSolution(_machineUid, SharedChemMaster.BufferSolutionName, out _, out var buffer), Is.True);
            var outputMax = (uint) buffer!.MaxVolume.Int();

            Remember(KsChemMasterRememberField.PillDosage, uint.MaxValue);
            Assert.That(chemMaster.KsRemembered.PillDosage, Is.EqualTo(chemMaster.PillDosageLimit), "A dosage over the limit is clamped to it.");
            Remember(KsChemMasterRememberField.PillDosage, 0);
            Assert.That(chemMaster.KsRemembered.PillDosage, Is.EqualTo(1u), "A pill holds at least 1u.");

            Remember(KsChemMasterRememberField.PillNumber, uint.MaxValue);
            Assert.That(chemMaster.KsRemembered.PillNumber, Is.EqualTo(outputMax), "No batch has more pills than the buffer has units.");
            Remember(KsChemMasterRememberField.BottleDosage, uint.MaxValue);
            Assert.That(chemMaster.KsRemembered.BottleDosage, Is.EqualTo(outputMax), "No bottle takes more than the buffer holds.");
        });
    }

    [Test]
    public async Task ForgetsPillCountAndLabelWhenTheBufferEmpties()
    {
        await WithMachine(false, () =>
        {
            var chemMaster = _entities.GetComponent<ChemMasterComponent>(_machineUid);
            Remember(KsChemMasterRememberField.PillDosage, 10);
            Remember(KsChemMasterRememberField.PillNumber, 4);
            Remember(KsChemMasterRememberField.BottleDosage, 25);
            Remember(KsChemMasterRememberField.Label, 0, "custom");

            Assert.That(_solutions.TryGetSolution(_machineUid, SharedChemMaster.BufferSolutionName, out var buffer, out _), Is.True);
            _solutions.RemoveAllSolution(buffer!.Value);

            Assert.That(chemMaster.KsRemembered.PillNumber, Is.Null, "The pill count was for a batch that is gone.");
            Assert.That(chemMaster.KsRemembered.Label, Is.Null, "The label was for a batch that is gone.");
            Assert.That(chemMaster.KsRemembered.PillDosage, Is.EqualTo(10u), "The dosage is a preference, kept between batches.");
            Assert.That(chemMaster.KsRemembered.BottleDosage, Is.EqualTo(25u));
        });
    }

    [Test]
    public async Task ForgetsPillCountAndLabelWhenTheInputChanges()
    {
        await WithMachine(false, () =>
        {
            var chemMaster = _entities.GetComponent<ChemMasterComponent>(_machineUid);
            Remember(KsChemMasterRememberField.PillNumber, 4);
            Remember(KsChemMasterRememberField.Label, 0, "custom");

            var itemSlots = Server.System<ItemSlotsSystem>();
            Assert.That(itemSlots.TryEject(_machineUid, SharedChemMaster.InputSlotName, user: null, out _), Is.True);

            Assert.That(chemMaster.KsRemembered.PillNumber, Is.Null, "The pill count was for the container that left.");
            Assert.That(chemMaster.KsRemembered.Label, Is.Null, "The label was for the container that left.");
        });
    }

    [Test]
    public async Task SendsTheInputLabelUnescaped()
    {
        await WithMachine(false, () =>
        {
            const string label = @"[acid] \ base";
            var input = Server.System<ItemSlotsSystem>().GetItemOrNull(_machineUid, SharedChemMaster.InputSlotName)!.Value;

            Relabel(label);
            Assert.That(Label(input), Is.Not.EqualTo(label), "The label is stored escaped for markup.");
            Assert.That(Server.System<SharedUserInterfaceSystem>().TryGetUiState<ChemMasterBoundUserInterfaceState>(
                _machineUid, ChemMasterUiKey.Key, out var state), Is.True);
            Assert.That(state!.KsInputLabel, Is.EqualTo(label), "The window must be sent the text the player wrote.");
        });
    }

    private void Remember(KsChemMasterRememberField field, uint amount, string? label = null)
    {
        _entities.EventBus.RaiseLocalEvent(_machineUid, new KsChemMasterRememberMessage(field, amount, label)
        {
            Actor = _actorUid,
            UiKey = ChemMasterUiKey.Key,
        });
    }

    private void Create(uint dosage, uint number, string label = "medicine")
    {
        _entities.EventBus.RaiseLocalEvent(_machineUid, new ChemMasterCreatePillsMessage(dosage, number, label)
        {
            Actor = _actorUid,
            UiKey = ChemMasterUiKey.Key,
        });
    }

    private string? Label(EntityUid uid) => _entities.TryGetComponent<LabelComponent>(uid, out var label) ? label.CurrentLabel : null;

    private IEnumerable<AudioComponent> NewInsertionSounds()
    {
        var path = ((SoundPathSpecifier) _storageComponent.StorageInsertSound!).Path.ToString();
        return _entities.EntityQuery<AudioComponent>()
            .Where(audio => !_audioBefore.Contains(audio.Owner) && audio.FileName == path);
    }

    private void AssertUnchanged(bool requireNoSpawns = true, int expectedVolume = 100, string request = "a bad request")
    {
        Assert.That(_storageComponent.Container.ContainedEntities, Is.Empty, $"Something was made for {request}.");
        Assert.That(_source.Volume, Is.EqualTo((FixedPoint2) expectedVolume), $"The source was drained for {request}.");
        Assert.That(Label(_canisterUid), Is.EqualTo("original"), $"The canister was relabelled for {request}.");
        Assert.That(NewInsertionSounds(), Is.Empty, "Rejected batches must not play successful insertion sounds.");
        Assert.That(_created.Where(_entities.EntityExists), Is.Empty, "No loose pills may survive rejection.");
        if (requireNoSpawns)
            Assert.That(_created, Is.Empty, "Invalid requests must be rejected before spawning entities.");
    }

    private async Task WithMachine(bool external, Action assertions, bool highDose = false, EntProtoId? inputPrototype = null)
    {
        var map = await Pair.CreateTestMap();
        _entities = Server.ResolveDependency<IEntityManager>();
        _solutions = Server.System<SharedSolutionContainerSystem>();
        await Server.WaitAssertion(() =>
        {
            _machineUid = _entities.SpawnEntity(highDose ? _highDosePrototype : MachinePrototype, map.GridCoords);
            _actorUid = _entities.SpawnEntity(null, map.GridCoords);
            _canisterUid = _entities.SpawnEntity(CanisterPrototype, map.GridCoords);
            var beakerUid = _entities.SpawnEntity(inputPrototype ?? BeakerPrototype, map.GridCoords);
            var itemSlotsSystem = Server.System<ItemSlotsSystem>();
            Assert.That(itemSlotsSystem.TryInsert(_machineUid, SharedChemMaster.OutputSlotName, _canisterUid, user: null), Is.True);
            Assert.That(itemSlotsSystem.TryInsert(_machineUid, SharedChemMaster.InputSlotName, beakerUid, user: null), Is.True);
            _storageComponent = _entities.GetComponent<StorageComponent>(_canisterUid);
            Server.System<LabelSystem>().Label(_canisterUid, "original");
            _entities.EventBus.RaiseLocalEvent(_machineUid, new ChemMasterOutputDrawSourceMessage(
                external ? ChemMasterDrawSource.External : ChemMasterDrawSource.Internal)
            {
                Actor = _actorUid,
                UiKey = ChemMasterUiKey.Key,
            });
            Entity<SolutionComponent>? source;
            Solution? solution;
            Assert.That(external
                ? _solutions.TryGetFitsInDispenser(beakerUid, out source, out solution)
                : _solutions.TryGetSolution(_machineUid, SharedChemMaster.BufferSolutionName, out source, out solution), Is.True);
            _source = solution!;
            Assert.That(_solutions.TryAddReagent(source!.Value, WaterReagent, 50), Is.True);
            Assert.That(_solutions.TryAddReagent(source.Value, SugarReagent, 50), Is.True);
            _audioBefore = _entities.EntityQuery<AudioComponent>().Select(audio => audio.Owner).ToHashSet();

            void OnInitialized(Entity<MetaDataComponent> entity)
            {
                if (entity.Comp.EntityPrototype?.ID != "Pill")
                    return;
                _created.Add(entity.Owner);
                // A future regression must fail promptly instead of exhausting the test runner's memory.
                Assert.That(_created.Count, Is.LessThanOrEqualTo(20), "Unbounded pill creation detected.");
                _onPillCreated?.Invoke();
            }

            _entities.EntityInitialized += OnInitialized;
            try
            {
                assertions();
            }
            finally
            {
                _entities.EntityInitialized -= OnInitialized;
                foreach (var pill in _created.Where(_entities.EntityExists))
                    _entities.DeleteEntity(pill);
                _entities.DeleteEntity(_machineUid);
                _entities.DeleteEntity(_actorUid);
                if (_entities.EntityExists(_canisterUid))
                    _entities.DeleteEntity(_canisterUid);
                if (_entities.EntityExists(beakerUid))
                    _entities.DeleteEntity(beakerUid);
            }
        });
    }
}
