using System;
using System.Globalization;
using NuclearOption.Networking;

namespace Undertow.Acoustics
{
    // Core 0.0.30: the buoys are bought up front with the aircraft's native loadout (the SB packs of BuoyPacks, priced
    // at these unit prices) and with a re-arm at a base. A drop in the air takes one out of the chute and costs nothing.
    public static class BuoyIssue
    {
        /// <summary>No buoy is billed when it is dropped any more: they are paid at loadout purchase / re-arm.</summary>
        public const bool BilledOnDrop = false;

        public static float Price(BuoyType type)
        {
            switch (type)
            {
                case BuoyType.Passive: return 0.05f;
                case BuoyType.Active: return 0.12f;
                case BuoyType.Bathy: return 0.02f;
                default: throw new ArgumentOutOfRangeException("type");
            }
        }

        /// <summary>The up-front price of a pack of so many passive, active and bathythermograph buoys, $ millions.</summary>
        public static float PackPrice(int passive, int active, int bathy)
        {
            // summed in whole dollars so that a pack's price is exactly its buoys' prices
            double dollars = Math.Max(0, passive) * Dollars(BuoyType.Passive) + Math.Max(0, active) * Dollars(BuoyType.Active) +
                             Math.Max(0, bathy) * Dollars(BuoyType.Bathy);
            return (float)(dollars / 1000000d);
        }

        /// <summary>What a re-arm costs to put back so many buoys (generic slots at the passive price), $ millions.</summary>
        public static float RefillPrice(int passive, int active, int bathy, int generic)
        {
            return PackPrice(passive + Math.Max(0, generic), active, bathy);
        }

        private static double Dollars(BuoyType type)
        {
            return Math.Round((double)Price(type) * 1000000d, MidpointRounding.AwayFromZero);
        }

        public static string PriceText(BuoyType type)
        {
            return FormatPrice(Price(type));
        }

        internal static string FormatPrice(float millions)
        {
            return "$" + millions.ToString("0.00", CultureInfo.InvariantCulture) + "m";
        }

        internal static bool Current(AirKit kit, Aircraft aircraft)
        {
            AcousticDriver driver = AcousticDriver.Instance;
            return aircraft && !aircraft.disabled && aircraft.IsServer && driver && driver.KitOf(aircraft) == kit &&
                   (kit.Spec.MountKey == null || AcousticDriver.MountSet(aircraft, kit.Spec.MountKey) != null);
        }

        internal static bool CanIssue(AirKit kit, out Player payer, out string reason, Player authorizedPilot = null)
        {
            payer = null;
            reason = null;
            if (!(kit.Owner is Aircraft)) return true; // Standalone model; no game wallet.
            Aircraft aircraft = (Aircraft)kit.Owner;
            if (!Current(kit, aircraft))
            {
                reason = "BUOY SERVICE UNAVAILABLE";
                return false;
            }
            Player owner = aircraft.Player;
            if (!owner && !aircraft.NetworkplayerRef.Valid()) return true; // No pilot account for an AI aircraft.
            Player local;
            if (!owner || owner.Aircraft != aircraft || !owner.HQ || owner.HQ != aircraft.NetworkHQ ||
                (authorizedPilot ? owner != authorizedPilot : !GameManager.GetLocalPlayer(out local) || owner != local))
            {
                reason = "BUOY SERVICE UNAVAILABLE";
                return false;
            }
            // Already paid with the loadout: no funds check in the air, nobody is charged here (payer stays null).
            return true;
        }

        internal static bool CanAffordRefill(float balance, float price)
        {
            return !float.IsInfinity(balance) && balance >= price && price >= 0f;
        }

        /// <summary>
        /// A re-arm at a base puts the dropped buoys back: the aircraft's pilot pays for them now, as for any other
        /// store. False (nothing charged) when he cannot pay; true when there is nobody to pay (AI, standalone).
        /// </summary>
        internal static bool ChargeRefill(AirKit kit, Aircraft aircraft, out float charged)
        {
            charged = 0f;
            if (!aircraft) return true;
            Player owner = aircraft.Player;
            if (!aircraft.IsServer) return false;
            if (!owner) return !aircraft.NetworkplayerRef.Valid();
            int p, a, t, g;
            kit.Missing(out p, out a, out t, out g);
            float price = RefillPrice(p, a, t, g);
            if (price <= 0f) return true;
            float balance = owner.Allocation;
            if (!CanAffordRefill(balance, price)) return false;
            owner.AddAllocation(-price);
            charged = price;
            return true;
        }
    }
}
