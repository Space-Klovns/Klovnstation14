#nullable enable
using Content.Server._KS14.ArcFlash;
using Content.Shared._KS14.Atmos.ChemicalFire;
using Content.Shared._KS14.Construction;
using Content.Shared._KS14.Power;
using Content.Shared.Construction;
using Content.Shared.Power;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Power;

/// <summary>
///     Arc suppression: the raid's cables and machines throw no arc flash (no bolts, no fire) where the stock ones
///         do. Each subject is raised the event its arc flash listens to, on the live chain; the stock control is the
///         stock prototype put in the same place.
/// </summary>
public sealed partial class KsRaidPowerChainTest
{
    private static readonly EntProtoId StockHvCable = "CableHV";
    private static readonly EntProtoId StockMvCable = "CableMV";
    private static readonly EntProtoId StockSubstation = "SubstationBasic";
    private static readonly EntProtoId StockApc = "APCBasic";
    private static readonly EntProtoId ElectricalFire = "ChemicalFireElectrical";

    public enum ArcSubject
    {
        HvCableCut,
        MvCableCut,
        SubstationDeconstructed,
        SubstationUnanchored,
        ApcDeconstructed,
    }

    private bool HasElectricalFire(Chain chain, int x)
    {
        var fireSystem = SEntMan.System<SharedChemicalFireSystem>();
        if (!SProtoMan.Index(ElectricalFire).TryComp<ChemicalFireComponent>(out var prototypeComponent, SEntMan.ComponentFactory))
            return false;

        var connectionKey = prototypeComponent.ConnectionKey ?? ElectricalFire.Id;
        return fireSystem.TryGetChemicalFire((chain.Grid.Owner, null), new Vector2i(x, 0), connectionKey, out var fire)
            && !SEntMan.IsQueuedForDeletion(fire.Owner);
    }

    /// <summary>
    ///     Puts <paramref name="prototype"/> where <paramref name="replaced"/> stands, with the same rotation.
    /// </summary>
    private EntityUid Replace(EntityUid replaced, EntProtoId prototype)
    {
        var coordinates = SEntMan.GetComponent<TransformComponent>(replaced).Coordinates;
        var rotation = SEntMan.GetComponent<TransformComponent>(replaced).LocalRotation;
        SEntMan.DeleteEntity(replaced);
        var uid = SEntMan.SpawnAtPosition(prototype, coordinates);
        SEntMan.System<SharedTransformSystem>().SetLocalRotation(uid, rotation);
        return uid;
    }

    [Test]
    public async Task TheRaidThrowsNoArcFlashAndTheStockDoes([Values] ArcSubject subject, [Values] bool stock)
    {
        var chain = await BuildChain();
        var tileX = subject switch
        {
            ArcSubject.HvCableCut => 1,
            ArcSubject.MvCableCut => 3,
            ArcSubject.ApcDeconstructed => ApcX,
            _ => SubstationX,
        };

        EntityUid subjectUid = default;
        await Server.WaitPost(() =>
        {
            subjectUid = subject switch
            {
                ArcSubject.HvCableCut => CableAt(chain, tileX, HvCable),
                ArcSubject.MvCableCut => CableAt(chain, tileX, MvCable),
                ArcSubject.ApcDeconstructed => chain.ApcUid,
                _ => chain.SubstationUid,
            };

            if (stock)
            {
                subjectUid = Replace(subjectUid, subject switch
                {
                    ArcSubject.HvCableCut => StockHvCable,
                    ArcSubject.MvCableCut => StockMvCable,
                    ArcSubject.ApcDeconstructed => StockApc,
                    _ => StockSubstation,
                });
            }
        });

        await Pair.RunTicksSync(StartTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(HasElectricalFire(chain, tileX), Is.False, "precondition: no fire before the arc");
            switch (subject)
            {
                case ArcSubject.HvCableCut:
                    var hv = new AttemptCutCableEvent(CableType.HighVoltage, default, false);
                    SEntMan.EventBus.RaiseLocalEvent(subjectUid, ref hv);
                    break;
                case ArcSubject.MvCableCut:
                    var mv = new AttemptCutCableEvent(CableType.MediumVoltage, default, false);
                    SEntMan.EventBus.RaiseLocalEvent(subjectUid, ref mv);
                    break;
                case ArcSubject.SubstationDeconstructed:
                    SEntMan.EventBus.RaiseLocalEvent(subjectUid, new MachineDeconstructedEvent());
                    break;
                case ArcSubject.ApcDeconstructed:
                    SEntMan.EventBus.RaiseLocalEvent(subjectUid, new APCDeconstructedEvent());
                    break;
                case ArcSubject.SubstationUnanchored:
                    SEntMan.System<SharedTransformSystem>().Unanchor(subjectUid);
                    break;
            }

            Assert.That(HasElectricalFire(chain, tileX), Is.EqualTo(stock),
                stock ? "the stock one should throw an arc flash" : "the raid's should throw none");
        });
    }
}
