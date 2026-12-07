#nullable enable
using System;
using System.Linq;
using Content.Client._KS14.Procedural.Editor;
using Content.Server.Administration.Managers;
using Content.Server._KS14.Procedural;
using Content.Server._KS14.Procedural.Editor;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;
using Content.Shared.Atmos;
using Robust.Client.Console;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Server.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenThemeEditorTests
{
    [Test]
    public async Task SavedThemeJobCertifiesOrRetiresStandaloneAtmosphereFromMapperAndConsole()
    {
        string? key = null;
        Content.Server._KS14.Procedural.Editor.KsProcgenThemeEditorEui editor = null!;
        var console = Client.ResolveDependency<IClientConsoleHost>();
        var consoleVerified = false;
        void CaptureLine(object? _, AddStringArgs message) =>
            consoleVerified |= message.Text.ToString().Contains("Stable at rest", StringComparison.Ordinal);
        await Client.WaitPost(() => console.AddString += CaptureLine);
        try
        {
            await AssertOnServer(() =>
            {
                Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!);
                editor = new();
                Server.ResolveDependency<Content.Server.EUI.EuiManager>().OpenEui(editor, ServerSession!);
                var values = Values();
                values.WallPack = "KsProcgenOfficeWalls";
                values.Utilities = new() { CustomAtmosphere = true, StableGas = true, GasObservationTicks = 45 };
                editor.HandleMessage(new KsProcgenThemeEditorSave { ExpectedRevision = 0, Values = values });
                var state = (KsProcgenThemeEditorState) editor.GetNewState();
                Assert.That(state.Status, Is.EqualTo("ks-procgen-theme-saved"), state.Detail);
                key = state.Detail;
            });
            await Pair.RunTicksSync(10);
            KsProcgenThemeEditorWindow window = null!;
            await Client.WaitPost(() =>
            {
                window = Descendants(Client.ResolveDependency<IUserInterfaceManager>().RootControl)
                    .OfType<KsProcgenThemeEditorWindow>().Single();
                window.FindControl<CheckBox>("EncloseSceneShape").Pressed = true;
            });
            await Click(window, "GenerateScene");
            await Pair.RunTicksSync(80);
            await AssertOnServer(() =>
            {
                var state = (KsProcgenThemeEditorState) editor.GetNewState();
                Assert.That(state.Scene.HasScene, Is.True, state.Scene.Detail);
                Assert.That(state.Scene.Atmosphere?.ObservedTicks, Is.GreaterThanOrEqualTo(45));
                editor.Close();
                Server.ResolveDependency<IServerConsoleHost>().ExecuteCommand(ServerSession, $"ksprocgen_generate {key} 7 7 17 hull");
            });
            await Pair.RunTicksSync(80);
            await Client.WaitPost(() => Assert.That(consoleVerified, Is.True, "The console should receive native stability evidence."));
            await AssertOnServer(() =>
            {
                var owned = Server.System<KsProcgenStageOwnershipSystem>().Snapshot(KsProcgenStageKind.Owned).OfType<KsProcgenOwnedStage>().Single();
                Assert.That(owned.AtmosphereAtRestVerified, Is.True);
                Assert.That(Server.System<SharedMapSystem>().IsPaused(owned.MapId), Is.True);
            });
        }
        finally
        {
            await Client.WaitPost(() => console.AddString -= CaptureLine);
            await AssertOnServer(() =>
            {
                if (editor != null && !editor.IsShutDown)
                    editor.Close();
                Server.System<KsProcgenOwnedStageSystem>().DiscardAll();
                Delete(key);
            });
        }
    }

    [TestCase("stable")]
    [TestCase("drift")]
    [TestCase("cancel")]
    public async Task SavedThemeJobCertifiesOrRetiresStandaloneAtmosphere(string mode)
    {
        string? key = null;
        var owner = new object();
        KsProcgenSavedThemeJob? job = null;
        KsProcgenOwnedStage? candidate = null;
        EntityUid[] before = [];
        try
        {
            await AssertOnServer(() =>
            {
                before = SEntMan.GetEntities().ToArray();
                var values = Values();
                values.WallPack = "KsProcgenOfficeWalls";
                values.Utilities = new() { CustomAtmosphere = true, StableGas = true, GasObservationTicks = 45 };
                Assert.That(Server.System<KsProcgenThemeLibrarySystem>().TrySave(Guid.NewGuid(), 1, values,
                    out key, out var issue), Is.True, issue?.Code);
                Assert.That(KsProcgenThemeSceneShape.TryBuild(new() { Width = 7, Height = 7, EncloseShape = true },
                    out var shape, out issue), Is.True, issue?.Code);
                var jobs = Server.System<KsProcgenSavedThemeJobSystem>();
                Assert.That(jobs.TryStart(owner, owner, key!, new() { RequestId = "StandaloneAir", Seed = 17,
                    ConnectivityPolicy = KsProcgenConnectivityPolicy.PerIsland, Shape = shape! }, () => { },
                    out job, out issue), Is.True, issue?.Code);
            });
            await Pair.RunTicksSync(12);
            await AssertOnServer(() =>
            {
                Assert.That(job!.Phase, Is.EqualTo(KsProcgenThemeJobPhase.ObservingAtmosphere), job.Result?.Generation.Issue?.Code);
                candidate = job.AtmosphereTrial!.Stage;
                Assert.That(candidate.AtmosphereAtRestVerified, Is.False);
                Assert.That(candidate.InitialAtmosphere, Is.Not.Null);
                Assert.That(Server.System<SharedMapSystem>().IsPaused(candidate.MapId), Is.False);
                Assert.That(Server.System<KsProcgenSceneManagementSystem>().Snapshot().Any(scene => scene.RootUid == candidate.MapUid), Is.False);
                if (mode == "cancel")
                    Assert.That(Server.System<KsProcgenSavedThemeJobSystem>().Cancel(owner, job), Is.True);
                if (mode == "drift")
                {
                    var mixture = Server.System<AtmosphereSystem>().GetTileMixture(candidate.GridUid, null, new(1, 1), excite: true)!;
                    Assert.That(mixture.Pressure, Is.GreaterThan(50f));
                    mixture.AdjustMoles(Gas.Nitrogen, 250f);
                }
            });
            await Pair.RunTicksSync(mode == "stable" ? 70 : 25);
            await AssertOnServer(() =>
            {
                Assert.That(Server.System<KsProcgenSavedThemeJobSystem>().Take(owner, job!, out var result), Is.True);
                if (mode == "stable")
                {
                    Assert.That(result!.Initialized, Is.True, result.Generation.Issue?.Code);
                    Assert.That(result.Generation.Stage, Is.SameAs(candidate));
                    Assert.That(candidate!.AtmosphereAtRestVerified, Is.True);
                    Assert.That(result.Atmosphere!.ObservedTicks, Is.GreaterThanOrEqualTo(45));
                    Assert.That(result.Atmosphere.Cycles, Is.GreaterThan(1));
                    Assert.That(Server.System<SharedMapSystem>().IsPaused(candidate.MapId), Is.True);
                    Assert.That(Server.System<KsProcgenOwnedStageSystem>().Verify(candidate), Is.True);
                }
                else
                {
                    Assert.That(result!.Generation.Stage, Is.Null, result.CleanupIssue?.Code);
                    Assert.That(result.Generation.Issue?.Code, Is.EqualTo(mode == "drift" ? "HostedGasStableMixtureDrift" : "SavedThemeJobCancelled"));
                    Assert.That(candidate!.AtmosphereAtRestVerified, Is.False);
                    Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
                }
            });
        }
        finally
        {
            await AssertOnServer(() =>
            {
                if (job != null)
                    Server.System<KsProcgenSavedThemeJobSystem>().Abandon(owner, job);
                if (candidate is { Active: true })
                    Assert.That(Server.System<KsProcgenOwnedStageSystem>().Discard(candidate), Is.True);
                Delete(key);
            });
        }
    }
}
