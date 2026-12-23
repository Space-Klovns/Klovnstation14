#nullable enable
using Content.IntegrationTests.Tests.Atmos;
using System.Linq;
using Content.Shared.Atmos;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     The archive of a tile's air is overwritten in place each cycle, except when it is an immutable mixture, which
///         a tile made from immutable air shares with it and which ignores being written to.
/// </summary>
[TestFixture]
public sealed class KsAtmosArchiveTest : AtmosTest
{
    protected override ResPath? TestMapPath => new("Maps/Test/Atmospherics/tile_atmosphere_test_x.yml");

    [Test]
    public async Task ImmutableArchiveIsReplaced()
    {
        await Server.WaitAssertion(() =>
        {
            SAtmos.RunProcessingFull(ProcessEnt, MapData.MapUid, SAtmos.AtmosTime);

#pragma warning disable RA0002 // Only a tile made from immutable air has such an archive, so put one there.
            var (indices, tile) = RelevantAtmos.Comp.Tiles.First(pair => pair.Value.Air is { Immutable: false });
            var stale = new GasMixture(tile.Air!.Volume);
            stale.MarkImmutable();
            tile.Air.AdjustMoles(Gas.Oxygen, 10f);
            tile.AirArchived = stale;
#pragma warning restore RA0002

            // Excites the tile, so that the next cycle archives it.
            SAtmos.GetTileMixture(ProcessEnt.Owner, MapData.MapUid, indices, excite: true);
            SAtmos.RunProcessingFull(ProcessEnt, MapData.MapUid, SAtmos.AtmosTime);

            Assert.That(tile.AirArchived, Is.Not.SameAs(stale));
            Assert.That(tile.AirArchived!.TotalMoles, Is.GreaterThan(0f));
        });
    }
}
