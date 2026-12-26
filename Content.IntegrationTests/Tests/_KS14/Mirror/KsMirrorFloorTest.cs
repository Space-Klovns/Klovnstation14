#nullable enable
using System.Numerics;
using Content.Client._KS14.Mirror;
using Content.Client.Clickable;
using Content.IntegrationTests.Fixtures;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Maths;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests._KS14.Mirror;

/// <summary>
///     A reflection has to meet the lowest pixel of its sprite. Checked against the image files themselves, for sprites
///         of several sizes, with empty rows below what they show, directions and animations.
/// </summary>
[TestFixture]
public sealed class KsMirrorFloorTest : GameTest
{
    private static readonly string[] Rsis =
    [
        "Mobs/Aliens/Asteroid/basilisk.rsi",
        "Mobs/Animals/gorilla.rsi",
        "Mobs/Aliens/Xenos/drone.rsi",
        "Mobs/Aliens/Carps/sharkminnow.rsi",
        "Mobs/Aliens/Lavaland/watcher.rsi",
        "Objects/Weapons/Guns/Turrets/sentry_turret.rsi",
        "Objects/Weapons/Melee/Throngler2.rsi",
        "Structures/Decoration/bonfire_stake.rsi",
        "Structures/Machines/anomaly_sync.rsi",
    ];

    [Test]
    public async Task FloorIsLowestPixelOfTheImageFile()
    {
        var client = Pair.Client;
        await client.WaitAssertion(() =>
        {
            var resourceCache = client.ResolveDependency<IResourceCache>();
            var clickMapManager = client.ResolveDependency<IClickMapManager>();
            var statesChecked = 0;
            var rowsBelow = 0;
            var animated = 0;
            var otherSizes = 0;

            foreach (var name in Rsis)
            {
                var path = new ResPath("/Textures") / name;
                var rsi = resourceCache.GetResource<RSIResource>(path).RSI;
                foreach (var state in rsi)
                {
                    if (state.StateId.Name is not { } stateName)
                        continue;

                    using var stream = resourceCache.ContentFileRead(path / $"{stateName}.png");
                    using var image = Image.Load<Rgba32>(stream);
                    var columns = image.Width / rsi.Size.X;
                    var directions = state.RsiDirections switch
                    {
                        RsiDirectionType.Dir1 => 1,
                        RsiDirectionType.Dir4 => 4,
                        _ => 8,
                    };

                    // Direction by direction, each with all of its frames, in rows of the image.
                    var index = 0;
                    for (var direction = 0; direction < directions; direction++)
                    {
                        var lowest = -1;
                        var frames = state.GetFrames((RsiDirection)direction).Length;
                        for (var frame = 0; frame < frames; frame++, index++)
                        {
                            var left = index % columns * rsi.Size.X;
                            var top = index / columns * rsi.Size.Y;
                            for (var y = 0; y < rsi.Size.Y; y++)
                            {
                                for (var x = 0; x < rsi.Size.X; x++)
                                {
                                    if (image[left + x, top + y].A >= 25)
                                        lowest = Math.Max(lowest, y);
                                }
                            }
                        }

                        var hull = clickMapManager.BuildOpaqueHull(rsi, state.StateId, (RsiDirection)direction);
                        Assert.That(hull, Is.Not.Null, $"{name} {stateName} has no known pixels");

                        var floor = KsMirrorMath.GetLowest(hull!, Matrix3x2.Identity);
                        var expected = lowest < 0
                            ? float.PositiveInfinity
                            : (rsi.Size.Y / 2f - (lowest + 1)) / EyeManager.PixelsPerMeter;
                        Assert.That(floor, Is.EqualTo(expected).Within(0.0001f), $"{name} {stateName} {(RsiDirection)direction}");

                        statesChecked++;
                        if (lowest >= 0 && lowest < rsi.Size.Y - 1)
                            rowsBelow++;
                        if (frames > 1)
                            animated++;
                        if (rsi.Size != new Vector2i(32, 32))
                            otherSizes++;
                    }
                }
            }

            TestContext.Out.WriteLine($"{statesChecked} checked, {rowsBelow} with empty rows below, {animated} animated, {otherSizes} not 32x32");
            Assert.That(rowsBelow, Is.Positive);
            Assert.That(animated, Is.Positive);
            Assert.That(otherSizes, Is.Positive);
        });
    }
}
