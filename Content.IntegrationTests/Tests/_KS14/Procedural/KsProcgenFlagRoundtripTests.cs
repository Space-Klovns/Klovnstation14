using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Procedural;
using Content.Shared.Atmos;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

[DataDefinition]
public sealed partial class KsProcgenFlagRoundtripProbe
{
    [DataField(customTypeSerializer: typeof(FlagSerializer<AtmosDirectionFlags>))]
    public int Mask;
}

public sealed class KsProcgenFlagRoundtripTests : KsProcgenGameTest
{
    private static IEnumerable<int> Masks() => Enumerable.Range(0, 16);

    [TestCaseSource(nameof(Masks))]
    public async Task EveryCardinalAtmosphereMaskRoundtripsIncludingNorthAndAllDirections(int mask)
    {
        await AssertOnServer(() =>
        {
            var serialization = Pair.Server.ResolveDependency<ISerializationManager>();
            var dependencies = Pair.Server.ResolveDependency<IDependencyCollection>();
            var serializer = new FlagSerializer<AtmosDirectionFlags>();
            var context = new PrototypeSaveTest.TestEntityUidContext(serialization);
            var image = new KsProcgenCapturedDataWriter(serialization, context, 1024, 64)
                .Write(typeof(KsProcgenFlagRoundtripProbe), new KsProcgenFlagRoundtripProbe { Mask = mask });
            var encoded = ((MappingDataNode) image)["mask"];
            Assert.That(encoded, Is.TypeOf<SequenceDataNode>());
            var restored = serializer.Read(serialization, (SequenceDataNode) encoded, dependencies, hookCtx: default);
            Assert.That(restored, Is.EqualTo(mask), message: "Serialized room boundaries must preserve every authored cardinal edge.");
        });
    }
}
