#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Elevation;
using Content.Shared.Climbing.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Elevation;

/// <summary>
///     Tables and walls are elevation surfaces through the partials in <c>_KS14/Elevation/Partials/surfaces.yml</c>, and
///         keep what upstream gave them: a partial that stopped applying, or replaced the prototype, looks the same
///         otherwise.
/// </summary>
public sealed class KsElevationSurfacePartialTest : GameTest
{
    private static readonly EntProtoId Table = "Table";
    private static readonly EntProtoId Wall = "WallSolid";
    private static readonly EntProtoId DiagonalWall = "WallSolidDiagonal";

    [Test]
    public async Task TablesAndWallsAreSurfacesAndKeepTheirUpstreamData()
    {
        var factory = Server.ResolveDependency<IComponentFactory>();
        await Server.WaitAssertion(() =>
        {
            var table = Server.ProtoMan.Index(Table);
            Assert.That(table.TryComp(out KsElevationSurfaceComponent? tableSurface, factory), Is.True, "a table is a surface");
            Assert.That(tableSurface!.Kind, Is.EqualTo(KsElevationSurfaceKind.Platform), "one walked onto from as high");
            Assert.That(table.TryComp(out ClimbableComponent? _, factory), Is.True, "and still climbable");

            foreach (var id in new[] { Wall, DiagonalWall })
            {
                var wall = Server.ProtoMan.Index(id);
                Assert.That(wall.TryComp(out KsElevationSurfaceComponent? wallSurface, factory), Is.True, $"{id} is a surface");
                Assert.That(wallSurface!.Kind, Is.EqualTo(KsElevationSurfaceKind.Solid), $"{id} is a solid one");
                Assert.That(wall.TryComp(out OccluderComponent? _, factory), Is.True, $"{id} still occludes");
            }
        });
    }
}
