#nullable enable
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using Content.Server._KS14.Procedural;
using Content.Server._KS14.Procedural.Editor;
using Content.Shared._KS14.Procedural;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureTests
{
    [TestCase(KsProcgenMode.Prefabs, "success")] [TestCase(KsProcgenMode.Hybrid, "success")]
    [TestCase(KsProcgenMode.Prefabs, "cancel")] [TestCase(KsProcgenMode.Hybrid, "cancel")]
    [TestCase(KsProcgenMode.Prefabs, "later-failure")] [TestCase(KsProcgenMode.Hybrid, "later-failure")]
    public async Task SavedProjectGeneratesIndependentPausedAreasAndReleasesTheWholeBatch(KsProcgenMode mode, string scenario)
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"),
            (capture, project, bindings, root) =>
        {
            var spec = LayoutProjectSpec(project, root.Bytes);
            spec.Areas["Area"].Request.Mode = mode;
            // Keep the source fixture fully covered in both modes; residual acceptance is separate.
            spec.Layouts!.Families["Choice"].Options.RemoveAll(option => option.Id != "Four");
            spec.Areas["Generated"] = new() { Theme = "KsProcgenNoDoorThemeFixture", Request = new()
            {
                RequestId = "Generated", Seed = 17,
                Shape = new() { Cells = new() { new(0, 0), new(1, 0), new(2, 0) } },
            } };
            if (scenario == "later-failure") spec.Areas["Generated"].Request.Shape.PreservedCells.Add(new(0, 0));
            project = Project(spec);
            var captured = Capture(capture, project, bindings);
            var library = Pair.Server.System<KsProcgenProjectLibrarySystem>();
            var generator = Pair.Server.System<KsProcgenProjectGenerationSystem>();
            var before = SEntMan.GetEntities().ToHashSet();
            using var cancellation = new CancellationTokenSource();
            var callbacks = Pair.Server.System<KsProcgenRoomCopyTestSystem>();
            string? key = null; KsProcgenProjectGenerationResult? result = null;
            try
            {
                Assert.That(library.TrySaveWithRoomMaps(project, captured, out key, out var issue), Is.True, message: issue?.ToString());
                root.Available = false;
                var stale = generator.GenerateStored(key!, project.DocumentId, project.Revision + 1);
                Assert.That(stale.Status, Is.EqualTo(KsProcgenProjectGenerationStatus.InvalidInput));
                Assert.That(stale.Issue?.Code, Is.EqualTo("ProjectGenerationRevisionConflict"));
                Assert.That(stale.Stages, Is.Empty);
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
                if (scenario == "cancel") callbacks.StartupAction = _ => cancellation.Cancel();
                result = generator.GenerateStored(key!, project.DocumentId, project.Revision, cancellationToken: cancellation.Token);
                if (scenario != "success")
                {
                    Assert.That(result.Status, Is.EqualTo(scenario == "cancel"
                        ? KsProcgenProjectGenerationStatus.Cancelled : KsProcgenProjectGenerationStatus.GenerationFailed),
                        message: result.Issue?.ToString());
                    Assert.That(result.Stages, Is.Empty);
                    if (scenario == "later-failure") Assert.That(result.FailedArea, Is.EqualTo("Generated"));
                    Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
                    return;
                }
                Assert.That(result.Status, Is.EqualTo(KsProcgenProjectGenerationStatus.Initialized), message: result.Issue?.ToString());
                Assert.That(result.Stages.Select(entry => entry.AreaId), Is.EqualTo(new[] { "Area", "Generated" }));
                Assert.That(result.Stages.Select(entry => entry.Stage.MapId).Distinct().Count(), Is.EqualTo(2));
                foreach (var entry in result.Stages)
                {
                    Assert.That(entry.Stage.Active, Is.True);
                    Assert.That(entry.Stage.InitializationPhase, Is.EqualTo(KsProcgenStageInitializationPhase.Initialized));
                    Assert.That(Pair.Server.System<SharedMapSystem>().IsPaused(entry.Stage.MapId), Is.True);
                }
            }
            finally
            {
                callbacks.StartupAction = null;
                if (result != null) Assert.That(generator.Discard(result), Is.True);
                if (key != null) Pair.Server.ResolveDependency<IResourceManager>().UserData.Delete(new ResPath("/Procgen/Projects/" + key + ".json"));
            }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }

    [TestCase(false)] [TestCase(true)]
    public async Task SavedRoomArchiveLoadsWithoutItsMountedSourceAndRejectsChangedBytes(bool corrupt)
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"), (capture, project, bindings, root) =>
        {
            project = Project(LayoutProjectSpec(project, root.Bytes));
            var library = Pair.Server.System<KsProcgenProjectLibrarySystem>();
            var captured = Capture(capture, project, bindings);
            var before = SEntMan.GetEntities().ToHashSet();
            var files = Pair.Server.ResolveDependency<IResourceManager>().UserData;
            string? key = null;
            try
            {
                Assert.That(library.TrySaveWithRoomMaps(project, captured, out key, out var issue), Is.True, message: issue?.ToString());
                var path = new ResPath("/Procgen/Projects/" + key + ".json");
                var opened = root.Opened;
                root.Available = false;
                if (corrupt)
                {
                    JsonObject envelope;
                    using (var input = files.OpenRead(path)) envelope = JsonNode.Parse(input)!.AsObject();
                    envelope["RoomMaps"]!["Files"]![0]!["Bytes"] = Convert.ToBase64String(new byte[] { 1, 2, 3 });
                    using var output = files.Open(path, FileMode.Truncate, FileAccess.Write, FileShare.None);
                    using var writer = new StreamWriter(output);
                    writer.Write(envelope.ToJsonString());
                }
                Assert.That(library.TryLoad(key!, out var declaration, out var source, out issue), Is.False);
                Assert.That(issue?.Code, Is.EqualTo("ProjectRoomMapsRequired"));
                Assert.That(declaration, Is.Null); Assert.That(source, Is.Null);
                Assert.That(library.TryLoadWithSources(key!, out declaration, out source, out var native, out issue), Is.False);
                Assert.That(issue?.Code, Is.EqualTo("ProjectRoomMapsRequired"));
                Assert.That(native, Is.Null);
                Assert.That(library.TryLoadWithRoomMaps(key!, out declaration, out source, out native, out var restored, out issue),
                    Is.EqualTo(!corrupt), message: issue?.ToString());
                if (corrupt)
                {
                    Assert.That(declaration, Is.Null); Assert.That(source, Is.Null);
                    Assert.That(native, Is.Null); Assert.That(restored, Is.Null);
                    Assert.That(issue, Is.Not.Null);
                }
                else
                {
                    Assert.That(declaration!.DeclarationHash, Is.EqualTo(project.DeclarationHash));
                    Assert.That(restored!.Maps.Single().CopyBytes(), Is.EqualTo(captured.Maps.Single().CopyBytes()));
                    Assert.That(restored.Bindings, Is.EqualTo(captured.Bindings));
                    Assert.That(capture.TryExtractRoomEntities(declaration, restored, out var extraction, out issue),
                        Is.True, message: issue?.ToString());
                    Assert.That(extraction, Is.Not.Null);
                }
                Assert.That(root.Opened, Is.EqualTo(opened), message: "Restoration must consume the archive, not reopen its source map.");
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
            }
            finally
            {
                if (key != null) files.Delete(new ResPath("/Procgen/Projects/" + key + ".json"));
            }
        }));
    }
}
