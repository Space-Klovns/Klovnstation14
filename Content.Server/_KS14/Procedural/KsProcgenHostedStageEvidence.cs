using System.Collections.Frozen;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Content.Server._KS14.Procedural;

/// <summary>The exact inputs to one observation of a temporary hosted draft.</summary>
internal sealed record KsProcgenHostedStageIdentity(KsProcgenHostFrame Frame, string HostKey,
    ulong PaintHash, ulong RequestHash, ulong DraftHash, string Configuration, string ThemeId, ulong ThemeHash,
    string HostImageHash, string HostStateHash, FrozenDictionary<int, EntityUid> HostMembers, string PrototypeHash, EntityUid? Actor, EntityUid? PowerSource = null, bool GasOnly = false)
{
    internal string Fingerprint()
    {
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write((byte) 3);
        writer.Write(Frame.Grid.Id);
        writer.Write(Frame.Map?.Id ?? 0);
        writer.Write((int) Frame.MapId);
        writer.Write(Frame.Parent.Id);
        writer.Write(Frame.Position.X);
        writer.Write(Frame.Position.Y);
        writer.Write(Frame.Rotation.Theta);
        writer.Write(Frame.LightingEnabled);
        writer.Write(HostKey);
        writer.Write(PaintHash);
        writer.Write(RequestHash);
        writer.Write(DraftHash);
        writer.Write(Configuration);
        writer.Write(ThemeId);
        writer.Write(ThemeHash);
        writer.Write(HostImageHash);
        writer.Write(HostStateHash);
        writer.Write(HostMembers.Count);
        foreach (var (row, member) in HostMembers.OrderBy(entry => entry.Key))
        {
            writer.Write(row);
            writer.Write(member.Id);
        }
        writer.Write(PrototypeHash);
        writer.Write(Actor?.Id ?? 0);
        writer.Write(PowerSource?.Id ?? 0);
        if (GasOnly)
            writer.Write("gas-only");
        writer.Flush();
        return Convert.ToHexString(SHA256.HashData(data.GetBuffer().AsSpan(0, (int) data.Length)));
    }
}

internal sealed record KsProcgenHostedStageObservations(KsProcgenHostedStageIdentity Identity,
    KsProcgenHostedAccessObservation Access, KsProcgenHostedAtmosphereObservation Atmosphere,
    KsProcgenHostedElectricalObservation? Electrical, KsProcgenHostedLightingObservation? Lighting,
    KsProcgenRoomFixtureReport? ActorAccess);
