using System;
using System.Collections.Generic;
using System.Threading;
using Content.Server._KS14.Procedural;
using NUnit.Framework;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;

namespace Content.Tests.Shared._KS14.Procedural;

[TestFixture]
public sealed class KsProcgenNativeGridImageTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void ReadbackRequiresExactMembershipAndPreservesTileState(bool foreignMember)
    {
        var grid = new MappingDataNode
        {
            { "uid", "1" },
            { "components", new SequenceDataNode(new MappingDataNode
                {
                    { "type", "MapGrid" },
                    { "chunkSize", "1" },
                    { "chunks", new MappingDataNode
                        {
                            { "-2,3", new MappingDataNode
                                {
                                    { "ind", "-2,3" }, { "size", "1" }, { "version", "7" },
                                    { "tiles", Convert.ToBase64String(new byte[] { 7, 0, 0, 0, 2, 1, 5 }) },
                                }
                            },
                        }
                    },
                })
            },
        };
        var document = new MappingDataNode
        {
            { "meta", new MappingDataNode { { "format", "7" }, { "category", "Grid" }, { "entityCount", "2" } } },
            { "grids", new SequenceDataNode("1") },
            { "tilemap", new MappingDataNode { { "7", "FloorSteel" } } },
            { "entities", new SequenceDataNode(new MappingDataNode
                {
                    { "proto", "" },
                    { "entities", new SequenceDataNode(grid, new MappingDataNode { { "uid", foreignMember ? "3" : "2" } }) },
                })
            },
        };
        var limits = new KsProcgenPrototypeManifestLimits();
        Assert.That(KsProcgenPrototypeManifestSystem.TryCanonicalBody(document, limits, out var body, out var code,
            out _, out _), Is.True, code);
        Assert.That(KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(body, limits, out var node, out code),
            Is.True, code);
        var success = KsProcgenRoomMapCaptureSystem.TryDecodeNativeGrid((MappingDataNode) node, 1,
            new HashSet<int> { 1, 2 }, out var captured, out var issue, CancellationToken.None);

        if (foreignMember)
        {
            Assert.That(success, Is.False);
            Assert.That(issue?.Code, Is.EqualTo("HostImageSerializedMembershipMismatch"));
            return;
        }

        Assert.That(success, Is.True, issue?.Code);
        Assert.That(captured.Tiles, Is.EqualTo(new[] { new KsProcgenCapturedMapTile(new Vector2i(-2, 3), "FloorSteel", 2, 1, 5) }));
    }
}
