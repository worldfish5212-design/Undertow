namespace Undertow
{
    internal static class AircraftStorePrices
    {
        internal const float Light=1.0f, Guided=1.4f, DepthCharge=.15f;
        internal const float HeavyDepthCharge=0.35f, SeismicDepthCharge=1.10f, ClusterDepthCharge=0.75f, NuclearDepthBomb=6.50f;
        internal static float MountCost(string model,int count)
        {
            switch (model)
            {
                case "LT-324": return count*Light;
                case "LT-324G": return count*Guided;
                case "DCB-200": return count*DepthCharge;
                case "DCB-500": return count*HeavyDepthCharge;
                case "DCB-1500": return count*SeismicDepthCharge;
                case "DCB-C6": return count*ClusterDepthCharge;
                case "DCB-N15": return count*NuclearDepthBomb;
                default: throw new System.ArgumentException("Unknown aircraft store "+model);
            }
        }
    }
}
