using Undertow.Boss;
using Undertow.Platform;

namespace Undertow.Helm
{
    public static class HelmAccess
    {
        public static int RequiredRank(SubmarineSpec spec)
        {
            return spec.Key == K99BManifest.Key ? 5 : spec.Nuclear ? 4 : 3;
        }

        // Ownership and faction checks precede this decision. Null rank is for local editor fixtures only.
        internal static HelmReplyKind Decide(SubmarineSpec spec, int? rank, bool occupiedByOther)
        {
            if (occupiedByOther) return HelmReplyKind.Busy;
            return rank < RequiredRank(spec) ? HelmReplyKind.RankRequired : HelmReplyKind.Granted;
        }
    }
}
