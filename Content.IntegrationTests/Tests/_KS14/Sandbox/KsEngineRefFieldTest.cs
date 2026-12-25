using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Content.Client.IoC;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.Tests._KS14.Sandbox;

/// <summary>
///     Content must not touch a <c>ref</c> field of an engine type, such as <c>Control.ControlRenderArguments.Total</c>:
///         a client's sandbox can reject the access ("ILVerify: Field is not visible"), which neither a build nor
///         <c>SandboxTest</c> reports.
/// </summary>
[TestFixture]
public sealed class KsEngineRefFieldTest
{
    [Test]
    public void NoEngineRefFieldAccess()
    {
        var offending = new List<string>();
        foreach (var assembly in new[] { typeof(Client.Entry.EntryPoint).Assembly, typeof(Shared.IoC.SharedContentIoC).Assembly })
        {
            using var stream = File.OpenRead(assembly.Location);
            using var peReader = new PEReader(stream);
            var reader = peReader.GetMetadataReader();

            foreach (var handle in reader.MemberReferences)
            {
                var member = reader.GetMemberReference(handle);
                if (member.GetKind() != MemberReferenceKind.Field)
                    continue;

                // A field signature is its header, then the type, after any custom modifiers.
                var signature = reader.GetBlobReader(member.Signature);
                signature.ReadSignatureHeader();
                var code = signature.ReadSignatureTypeCode();
                while (code is SignatureTypeCode.RequiredModifier or SignatureTypeCode.OptionalModifier)
                {
                    signature.ReadTypeHandle();
                    code = signature.ReadSignatureTypeCode();
                }

                if (code == SignatureTypeCode.ByReference)
                    offending.Add($"{assembly.GetName().Name}: {reader.GetString(member.Name)}");
            }
        }

        Assert.That(offending, Is.Empty, "Content reads or writes engine ref fields, which a client's sandbox can reject.");
    }
}
