#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Exploits;
using Content.Shared._KS14.Perks;
using Content.Shared._KS14.Vendors;
using Content.Shared._RMC14.Vendors;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Vendors;

/// <summary>
///     The one rule both vendor windows show: why an entry can't be taken, and what a section still asks, for a player
///         who has never vended and for one who has.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedCMAutomatedVendorSystem))]
public sealed class KsVendorBlockReasonTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // Exist only in the test prototypes below.
    private readonly EntProtoId _vendor = "KsTestVendorBlockReason";
    private readonly ProtoId<KsPerkPrototype> _perk = "KsTestVendorBlockReasonPerk";

    // Section indexes in the vendor below.
    private const int PlainSection = 0;
    private const int ChoicesSection = 1;
    private const int TakeOneSection = 2;
    private const int TakeAllSection = 3;

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksPerk
  id: KsTestVendorBlockReasonPerk
  name: ks-perk-tank-name
  description: ks-perk-tank-desc
  icon: { sprite: _KS14/Interface/Perks/perks.rsi, state: tank }

- type: entity
  id: KsTestVendorBlockReasonItem

- type: entity
  id: KsTestVendorBlockReasonOtherItem

- type: entity
  id: KsTestVendorBlockReason
  components:
  - type: UserInterface
    interfaces:
      enum.CMAutomatedVendorUI.Key:
        type: CMAutomatedVendorBui
  - type: CMAutomatedVendor
    sections:
    - name: Plain
      entries:
      - id: KsTestVendorBlockReasonItem
        amount: 1
      - id: KsTestVendorBlockReasonItem
        amount: 0
      - id: KsTestVendorBlockReasonItem
        points: 5
      - id: KsTestVendorBlockReasonItem
        ksRequiredPerk: KsTestVendorBlockReasonPerk
    - name: Choices
      choices: { KsTestVendorBlockReasonChoice: 1 }
      entries:
      - id: KsTestVendorBlockReasonItem
    - name: Take one
      takeOne: KsTestVendorBlockReasonTakeOne
      entries:
      - id: KsTestVendorBlockReasonItem
    - name: Take all
      takeAll: KsTestVendorBlockReasonTakeAll
      entries:
      - id: KsTestVendorBlockReasonItem
      - id: KsTestVendorBlockReasonOtherItem
";

    [Test]
    public async Task ReasonsFollowTheVendorUser()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid vendorUid = default;
        await Server.WaitPost(() => vendorUid = SSpawnAtPosition(_vendor, testMap.GridCoords));
        await Pair.RunTicksSync(3);
        var userUid = await KsExploitUiHelper.OpenUiAsync(this, vendorUid, CMAutomatedVendorUI.Key, testMap.GridCoords);

        var vendorSystem = SEntMan.System<SharedCMAutomatedVendorSystem>();
        var vendor = SEntMan.GetComponent<CMAutomatedVendorComponent>(vendorUid);
        var plain = vendor.Sections[PlainSection];
        var choices = vendor.Sections[ChoicesSection];
        var takeOne = vendor.Sections[TakeOneSection];
        var takeAll = vendor.Sections[TakeAllSection];

        KsVendorEntryBlockReason Reason(CMVendorSection section, int entryIndex)
        {
            return vendorSystem.KsGetEntryBlockReason(vendor, section, section.Entries[entryIndex], userUid);
        }

        KsVendorSectionStatus Status(CMVendorSection section, out int choicesLeft)
        {
            return vendorSystem.KsGetSectionStatus(section, SEntMan.GetComponentOrNull<CMVendorUserComponent>(userUid), out choicesLeft);
        }

        // Never vended: no vendor user component yet.
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<CMVendorUserComponent>(userUid), Is.False, "precondition: never vended");
            Assert.Multiple(() =>
            {
                Assert.That(Reason(plain, 0), Is.EqualTo(KsVendorEntryBlockReason.None), "an entry in stock is blocked");
                Assert.That(Reason(plain, 1), Is.EqualTo(KsVendorEntryBlockReason.OutOfStock));
                Assert.That(Reason(plain, 2), Is.EqualTo(KsVendorEntryBlockReason.CannotAfford), "a player with no points can buy");
                Assert.That(Reason(plain, 3), Is.EqualTo(KsVendorEntryBlockReason.MissingPerk));
                Assert.That(Reason(choices, 0), Is.EqualTo(KsVendorEntryBlockReason.None), "a choice not yet made is blocked");
                Assert.That(Reason(takeOne, 0), Is.EqualTo(KsVendorEntryBlockReason.None));
                Assert.That(Reason(takeAll, 0), Is.EqualTo(KsVendorEntryBlockReason.None));

                Assert.That(Status(plain, out _), Is.EqualTo(KsVendorSectionStatus.None));
                Assert.That(Status(choices, out var choicesLeft), Is.EqualTo(KsVendorSectionStatus.Choose));
                Assert.That(choicesLeft, Is.EqualTo(choices.Choices!.Value.Amount), "a player who never chose has every choice left");
                Assert.That(Status(takeOne, out _), Is.EqualTo(KsVendorSectionStatus.TakeOne));
                Assert.That(Status(takeAll, out _), Is.EqualTo(KsVendorSectionStatus.TakeAll));
            });

            // Enough points and the perk; the rest is vended down the real path below.
            var vendorUser = SEntMan.EnsureComponent<CMVendorUserComponent>(userUid);
            vendorSystem.SetPoints((userUid, vendorUser), plain.Entries[2].Points!.Value);
            Assert.That(SEntMan.System<KsSharedPerkSystem>().TryAddPerk(userUid, _perk), "precondition: the perk is given");
        });

        // The only choice, the take-one, and half the take-all.
        await Vend(vendorUid, ChoicesSection, 0);
        await Vend(vendorUid, TakeOneSection, 0);
        await Vend(vendorUid, TakeAllSection, 0);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Reason(plain, 2), Is.EqualTo(KsVendorEntryBlockReason.None), "a player with the points can't buy");
                Assert.That(Reason(plain, 3), Is.EqualTo(KsVendorEntryBlockReason.None), "a player with the perk can't take it");
                Assert.That(Reason(choices, 0), Is.EqualTo(KsVendorEntryBlockReason.ChoicesUsedUp));
                Assert.That(Reason(takeOne, 0), Is.EqualTo(KsVendorEntryBlockReason.Taken));
                Assert.That(Reason(takeAll, 0), Is.EqualTo(KsVendorEntryBlockReason.Taken));
                Assert.That(Reason(takeAll, 1), Is.EqualTo(KsVendorEntryBlockReason.None), "the take-all entry not yet had is blocked");

                Assert.That(Status(choices, out _), Is.EqualTo(KsVendorSectionStatus.None), "no choices left, yet still asked to choose");
                Assert.That(Status(takeOne, out _), Is.EqualTo(KsVendorSectionStatus.None));
                Assert.That(Status(takeAll, out _), Is.EqualTo(KsVendorSectionStatus.TakeAll), "half a take-all is not all of it");
            });
        });

        await Vend(vendorUid, TakeAllSection, 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Status(takeAll, out _), Is.EqualTo(KsVendorSectionStatus.None), "a take-all fully taken still asks");
        });
    }

    private async Task Vend(EntityUid vendorUid, int section, int entry)
    {
        await KsExploitUiHelper.SendAsync(this, vendorUid, CMAutomatedVendorUI.Key, new CMVendorVendBuiMsg(section, entry, new List<int>()));
    }
}
