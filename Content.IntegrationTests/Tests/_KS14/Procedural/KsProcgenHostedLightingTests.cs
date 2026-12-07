#nullable enable
using System.Linq;
using System.Numerics;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed class KsProcgenHostedLightingTests : KsProcgenGameTest
{
    public override PoolSettings PoolSettings => new() { ServerLightTree = true };

    [Test]
    public async Task HostedLightingMeasuresNativeEmittersAndRespectsSourceMapSettings()
    {
        await AssertOnServer(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var areas = Server.System<KsProcgenAreaSnapshotSystem>();
            var hosts = Server.System<KsProcgenHostSnapshotSystem>();
            var stages = Server.System<KsProcgenOwnedStageSystem>();
            var transforms = Server.System<SharedTransformSystem>();
            var map = maps.CreateMap(out var mapId, runMapInit: false);
            maps.SetPaused(mapId, true);
            try
            {
                var grid = maps.CreateGridEntity(mapId);
                grid.Comp.CanSplit = false;
                var tiles = Server.ResolveDependency<ITileDefinitionManager>();
                var floor = new Tile(tiles["FloorSteel"].TileId);
                maps.SetTile(grid.Owner, grid.Comp, new Vector2i(-2, 0), floor);
                maps.SetTile(grid.Owner, grid.Comp, new Vector2i(-1, 0), floor);
                for (var x = 0; x < 9; x++)
                for (var y = 0; y < 4; y++)
                {
                    var point = new EntityCoordinates(grid.Owner, new Vector2(x + 0.5f, y + 0.5f));
                    var marker = SEntMan.SpawnEntity("KsProcgenAreaCell", point);
                    transforms.SetCoordinates(marker, point);
                    SEntMan.GetComponent<KsProcgenAreaCellComponent>(marker).Profile = "KsProcgenMixedOfficeArea";
                }

                var port = SEntMan.SpawnEntity("KsProcgenEntrance", new EntityCoordinates(grid.Owner, new Vector2(-0.5f, 0.5f)));
                Assert.That(areas.BindMarkerToGrid(grid.Owner, port, new(-1, 0)), Is.Null);
                SEntMan.GetComponent<KsProcgenEntranceComponent>(port).InwardNormal = new(1, 0);
                const string hostKey = "HostedLighting";
                const int seed = 23;
                var paint = areas.Snapshot(grid.Owner, hostKey);
                Assert.That(paint.Status, Is.EqualTo(KsProcgenStatus.Success), paint.Issue?.Code);
                var blob = paint.Blobs.Single();
                var request = blob.CreateRequest(seed);
                var originalMembers = SEntMan.GetEntities().ToHashSet();

                Assert.That(hosts.TryCapture(grid.Owner, request, out var host, out var issue), Is.True, issue?.Code);
                Assert.That(hosts.TryCaptureGridImage(host!, out var image, out issue), Is.True, issue?.Code);
                Assert.That(stages.TryBuildHostedDraft(blob, seed, host!, out var draft, out issue), Is.True, issue?.Code);
                Assert.That(stages.TryRoundTripHostedGrid(request, host!, image!, hostKey, paint.SnapshotHash,
                    out issue, out var measured, draft), Is.True, issue?.ToString());
                var lighting = measured!.Lighting!;
                Assert.That(lighting.ActiveLights, Is.Positive);
                Assert.That(lighting.LitCells, Is.Positive);
                Assert.That(lighting.LitCells, Is.LessThanOrEqualTo(lighting.Cells));
                Assert.That(lighting.UnpoweredLights, Is.Positive);
                Assert.That(lighting.IssueCode, Is.AnyOf(null, "HostedLightingCoverageShortfall"));
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(originalMembers));

                Assert.That(KsProcgenSourceWorkLedger.TryCreate(new(), 1024, out var work), Is.True);
                var kind = KsProcgenSourceWorkKind.HostedLightSamplingWork;
                Assert.That(work!.Spend(kind, work.Limit(kind)), Is.True);
                Assert.That(stages.TryRoundTripHostedGrid(request, host!, image!, hostKey, paint.SnapshotHash,
                    out issue, out var limited, draft, nativeWork: work), Is.True, issue?.ToString());
                Assert.That(limited!.Lighting!.IssueCode, Is.EqualTo("HostedLightSampleBudget"));
                Assert.That(limited.Lighting.Cells, Is.Zero);

                SEntMan.GetComponent<MapComponent>(map).LightingEnabled = false;
                Assert.That(stages.TryRoundTripHostedGrid(request, host!, image!, hostKey, paint.SnapshotHash,
                    out issue, out var stale, draft), Is.False);
                Assert.That(stale, Is.Null);
                Assert.That(issue!.Code, Is.EqualTo("HostImageFrameDrift"));

                Assert.That(hosts.TryCapture(grid.Owner, request, out var darkHost, out issue), Is.True, issue?.Code);
                Assert.That(hosts.TryCaptureGridImage(darkHost!, out var darkImage, out issue), Is.True, issue?.Code);
                Assert.That(stages.TryBuildHostedDraft(blob, seed, darkHost!, out var darkDraft, out issue), Is.True, issue?.Code);
                Assert.That(stages.TryRoundTripHostedGrid(request, darkHost!, darkImage!, hostKey, paint.SnapshotHash,
                    out issue, out var disabled, darkDraft), Is.True, issue?.ToString());
                Assert.That(disabled!.Lighting!.IssueCode, Is.EqualTo("HostedMapLightingDisabled"));
                Assert.That(disabled.Lighting.Cells, Is.Zero);
                Assert.That(disabled.Identity.Fingerprint(), Is.Not.EqualTo(measured.Identity.Fingerprint()));
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(originalMembers));
            }
            finally
            {
                SEntMan.DeleteEntity(map);
            }
        });
    }
}
