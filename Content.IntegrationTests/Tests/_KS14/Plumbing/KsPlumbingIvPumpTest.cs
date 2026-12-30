#nullable enable
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.Plumbing.IvPump;
using Content.Shared._KS14.Plumbing.IvPump;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.DragDrop;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     A plumbing IV pump, dragged onto a patient, moves reagents between them and its buffer, whichever way it is set.
/// </summary>
[TestOf(typeof(KsPlumbingIvPumpSystem))]
public sealed class KsPlumbingIvPumpTest : InteractionTest
{
    private static readonly EntProtoId Pump = "KsPlumbingIvPump";
    private static readonly EntProtoId Patient = "MobHuman";
    private static readonly ProtoId<ReagentPrototype> Water = "Water";

    [Test]
    public async Task InjectsDrawsAndLetsGoOfAPatientWhoIsGone()
    {
        var pump = ToServer(await SpawnTarget(Pump));
        var pumpComponent = SEntMan.GetComponent<KsPlumbingIvPumpComponent>(pump);
        var solutionSystem = SEntMan.System<SharedSolutionContainerSystem>();
        Assert.That(pumpComponent.Mode, Is.EqualTo(KsPlumbingIvPumpMode.Injecting), "precondition: it starts out injecting");

        var bloodless = EntityUid.Invalid;
        await Server.WaitPost(() => bloodless = SEntMan.SpawnEntity(Pump, SEntMan.GetCoordinates(PlayerCoords).Offset(new Vector2(0f, 0.8f))));
        await RunTicks(5);
        await Attach(pump, bloodless);
        Assert.That(pumpComponent.PatientUid, Is.Null, "a pump should only be hooked up to something with blood");
        await Server.WaitPost(() => SEntMan.DeleteEntity(bloodless));

        var patient = await SpawnPatient();
        await Server.WaitAssertion(() =>
        {
            Assert.That(solutionSystem.TryGetSolution(pump, pumpComponent.BufferSolutionName, out var bufferEntity, out _));
            Assert.That(solutionSystem.TryAddReagent(bufferEntity!.Value, Water, FixedPoint2.New(10)));
        });

        await Attach(pump, patient);
        Assert.That(pumpComponent.PatientUid, Is.EqualTo(patient), "dragging the pump onto a patient should hook them up");

        await WaitUntil(() => BufferVolume(pump) == 0, "injecting should empty the buffer");
        await Server.WaitAssertion(() =>
            Assert.That(BloodSolution(patient).GetTotalPrototypeQuantity(Water), Is.GreaterThan(FixedPoint2.Zero), "what left the buffer should be in the patient"));

        // Using the pump switches it over.
        var before = await BloodVolume(patient);
        await Activate();
        await WaitUntil(() => BufferVolume(pump) >= 10, "drawing should fill the buffer");
        Assert.That(await BloodVolume(patient), Is.LessThan(before - 5), "what the buffer holds should have left the patient");

        await Server.WaitPost(() => SEntMan.DeleteEntity(patient));
        await RunTicks(5);

        var second = await SpawnPatient();
        await Attach(pump, second);
        Assert.That(pumpComponent.PatientUid, Is.EqualTo(second), "a pump whose patient is gone should take another");

        var drawn = BufferVolume(pump);
        await WaitUntil(() => BufferVolume(pump) > drawn, "it should draw from the second patient too");
    }

    /// <summary>
    ///     The client's request, as dropping the dragged pump on them sends it.
    /// </summary>
    private async Task Attach(EntityUid pump, EntityUid patient)
    {
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new DragDropRequestEvent(SEntMan.GetNetEntity(pump), SEntMan.GetNetEntity(patient))));
        await RunTicks(10);
    }

    private async Task<EntityUid> SpawnPatient()
    {
        var patient = EntityUid.Invalid;
        await Server.WaitPost(() => patient = SEntMan.SpawnEntity(Patient, SEntMan.GetCoordinates(PlayerCoords).Offset(new Vector2(0f, 0.8f))));
        await RunTicks(5);
        return patient;
    }

    private async Task WaitUntil(Func<bool> condition, string message)
    {
        for (var waited = 0; waited < 60 && !condition(); waited++)
            await RunSeconds(0.5f);

        Assert.That(condition(), message);
    }

    private float BufferVolume(EntityUid pump)
    {
        var name = SEntMan.GetComponent<KsPlumbingIvPumpComponent>(pump).BufferSolutionName;
        return SEntMan.System<SharedSolutionContainerSystem>().TryGetSolution(pump, name, out _, out var solution) ? (float)solution.Volume : 0f;
    }

    private Content.Shared.Chemistry.Components.Solution BloodSolution(EntityUid patient)
    {
        return SEntMan.GetComponent<BloodstreamComponent>(patient).BloodSolution!.Value.Comp.Solution;
    }

    private async Task<float> BloodVolume(EntityUid patient)
    {
        var volume = 0f;
        await Server.WaitPost(() => volume = (float)BloodSolution(patient).Volume);
        return volume;
    }
}
