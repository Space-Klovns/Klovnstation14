using Robust.Shared.Serialization;

namespace Content.Shared.Eye
{
    [Flags]
    [FlagsFor(typeof(VisibilityMaskLayer))]
    public enum VisibilityFlags : int
    {
        None = 0,
        Normal = 1 << 0,
        Ghost = 1 << 1, // Observers and revenants.
        Subfloor = 1 << 2, // Pipes, disposal chutes, cables etc. while hidden under tiles. Can be revealed with a t-ray.
        Admin = 1 << 3, // Reserved for admins in stealth mode and admin tools.
        KsFlood = 1 << 4, // KS14: what only the Flood and ghosts may see, such as overseer views and order markers.
        KsVents = 1 << 5, // KS14: who is inside the pipes (KsVentHolderComponent). Only ghosts and the crawler are sent them.
        KsServerOnly = 1 << 6, // KS14: what only the server simulates (lag compensation ghosts). Never add it to a visibility mask: no client is to be sent these.
    }
}
