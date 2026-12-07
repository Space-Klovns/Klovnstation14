#nullable enable
using System;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Procedural.Editor;
using Content.Server.Administration.Managers;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using HostedEditor = Content.Server._KS14.Procedural.Editor.KsProcgenHostedEditorEui;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenThemeEditorTests
{
    [Test]
    public async Task HostedEditorStagesPaintedAreaThroughConnectedWindow()
    {
        HostedEditor editor = null!;
        EntityUid map = default;
        try
        {
            await AssertOnServer(() =>
            {
                Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!);
                var maps = Server.System<SharedMapSystem>();
                var transforms = Server.System<SharedTransformSystem>();
                var areas = Server.System<KsProcgenAreaSnapshotSystem>();
                map = maps.CreateMap(out var mapId, runMapInit: false);
                maps.SetPaused(mapId, true);
                var grid = maps.CreateGridEntity(mapId);
                grid.Comp.CanSplit = false;
                var tiles = Server.ResolveDependency<ITileDefinitionManager>();
                var floor = new Tile(tiles["FloorSteel"].TileId);
                maps.SetTile(grid.Owner, grid.Comp, new Vector2i(-2, 0), floor);
                maps.SetTile(grid.Owner, grid.Comp, new Vector2i(-1, 0), floor);
                for (var x = 0; x < 9; x++)
                for (var y = 0; y < 4; y++)
                {
                    var coordinates = new EntityCoordinates(grid.Owner, new Vector2(x + 0.5f, y + 0.5f));
                    var marker = SEntMan.SpawnEntity("KsProcgenAreaCell", coordinates);
                    transforms.SetCoordinates(marker, coordinates);
                    SEntMan.GetComponent<KsProcgenAreaCellComponent>(marker).Profile = "KsProcgenMixedOfficeArea";
                }

                var port = SEntMan.SpawnEntity("KsProcgenEntrance", new EntityCoordinates(grid.Owner, new Vector2(-0.5f, 0.5f)));
                Assert.That(areas.BindMarkerToGrid(grid.Owner, port, new(-1, 0)), Is.Null);
                SEntMan.GetComponent<KsProcgenEntranceComponent>(port).InwardNormal = new(1, 0);
                editor = new HostedEditor(grid.Owner, "HostedWindow");
                Server.ResolveDependency<Content.Server.EUI.EuiManager>().OpenEui(editor, ServerSession!);

                var state = (KsProcgenHostedEditorState) editor.GetNewState();
                var area = state.Areas.Single();
                Assert.That((area.Cells, area.Entrances), Is.EqualTo((36, 1)));
                editor.HandleMessage(new KsProcgenHostedEditorRequest
                {
                    ViewId = state.ViewId,
                    OperationId = Guid.NewGuid(),
                    ExpectedRevision = state.Revision + 1,
                    Action = KsProcgenHostedEditorAction.Stage,
                    BlobId = area.Id,
                });
                var stale = (KsProcgenHostedEditorState) editor.GetNewState();
                Assert.That(stale.Issue, Is.EqualTo("HostedEditorRevisionConflict"));
                Assert.That(stale.Revision, Is.EqualTo(state.Revision));
            });

            await Pair.RunTicksSync(10);
            KsProcgenHostedEditorPanel panel = null!;
            await Client.WaitPost(() =>
            {
                panel = Descendants(Client.ResolveDependency<IUserInterfaceManager>().RootControl)
                    .OfType<KsProcgenHostedEditorWindow>().Single().Panel;
                Assert.That(panel.FindControl<OptionButton>("AreaChoice").ItemCount, Is.EqualTo(1));
                panel.FindControl<LineEdit>("SeedInput").Text = "23";
            });
            await Click(panel, "StageButton");
            await Pair.RunTicksSync(20);

            string fingerprint = null!;
            await AssertOnServer(() =>
            {
                var state = (KsProcgenHostedEditorState) editor.GetNewState();
                Assert.That(state.Phase, Is.EqualTo(KsProcgenHostedEditorPhase.Staged), state.Issue);
                Assert.That(state.Attempts.Last().Issue, Is.Null);
                Assert.That(state.Report!.Rooms, Is.GreaterThan(0));
                fingerprint = state.Report.Fingerprint;
            });
            await Client.WaitPost(() =>
            {
                var input = panel.FindControl<LineEdit>("Fingerprint");
                Assert.That(input.Visible, Is.True);
                Assert.That(input.Text, Is.EqualTo(fingerprint));
            });
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                if (editor is { IsShutDown: false })
                    editor.Close();
                if (map.IsValid())
                    SEntMan.DeleteEntity(map);
            });
            await Pair.RunTicksSync(5);
        }
    }
}
