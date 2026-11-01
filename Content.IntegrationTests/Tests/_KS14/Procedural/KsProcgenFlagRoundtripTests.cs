using System.Collections.Generic;
using System.Linq;
using Content.Shared.Atmos;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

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
            var encoded = serializer.Write(serialization, mask, dependencies, alwaysWrite: true);
            Assert.That(encoded, Is.TypeOf<SequenceDataNode>());
            var restored = serializer.Read(serialization, (SequenceDataNode) encoded, dependencies, hookCtx: default);
            Assert.That(restored, Is.EqualTo(mask), message: "Serialized room boundaries must preserve every authored cardinal edge.");
        });
    }
}
