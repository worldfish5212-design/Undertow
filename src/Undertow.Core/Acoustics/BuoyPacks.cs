using System;

namespace Undertow.Acoustics
{
    /// <summary>One sonobuoy pack the native loadout sells for an aircraft's chutes (Core 0.0.30): its kinds and its price.</summary>
    public sealed class BuoyPack
    {
        public string Key;
        public string Name;
        public int Passive, Active, Bathy;

        internal string Description()
        {
            var contents = new System.Collections.Generic.List<string>();
            if (Passive > 0) contents.Add(Passive + " SB-P passive sonobuoys");
            if (Active > 0) contents.Add(Active + " SB-A active sonobuoys");
            if (Bathy > 0) contents.Add(Bathy + " SB-T bathythermographs");
            string role = Passive == 0 ? "Active search" : Active == 0 ? "Covert patrol" :
                Key == BuoyPacks.KeyPrefix + "Hunt25" ? "Hunter-killer patrol" : "Mixed ASW patrol";
            string text = role + " with " + string.Join(", ", contents.ToArray()) + ".";
            if (Bathy > 0) text += " Use SB-T to profile thermal layers.";
            text += " Select sensor depth on the map.";
            if (Passive > 0) text += " Triangulate contacts covertly from passive bearings.";
            if (Active > 0) text += " Active pings localize contacts but alert the target.";
            return text;
        }

        public int Count
        {
            get { return Passive + Active + Bathy; }
        }

        /// <summary>Paid up front with the loadout: exactly its buoys at the BuoyIssue unit prices, $ millions.</summary>
        public float Price
        {
            get { return BuoyIssue.PackPrice(Passive, Active, Bathy); }
        }
    }

    /// <summary>
    /// The sonobuoy packs of the ASW aircraft's native loadout (Core 0.0.30). Each is a WeaponMount offered in a
    /// "Sonobuoy chutes" hardpoint set appended to the aircraft (so older loadouts keep their set indices); the pilot
    /// picks the count and kinds, and pays, in the loadout menu before take-off. Pure: no engine calls.
    /// </summary>
    public static class BuoyPacks
    {
        public const string SetName = "Sonobuoy chutes";
        public const string KeyPrefix = "UT_SBPack_";
        /// <summary>Mass of one A-size buoy in its chute, kg.</summary>
        public const float BuoyMassKg = 14f;

        private static readonly BuoyPack[] all =
        {
            new BuoyPack { Key = KeyPrefix + "P8", Name = "SB-P ×8", Passive = 8 },
            new BuoyPack { Key = KeyPrefix + "A8", Name = "SB-A ×8", Active = 8 },
            new BuoyPack { Key = KeyPrefix + "Mix16", Name = "SB-Mix ×16", Passive = 10, Active = 4, Bathy = 2 },
            new BuoyPack { Key = KeyPrefix + "Mix32", Name = "SB-Mix ×32", Passive = 20, Active = 8, Bathy = 4 },
            new BuoyPack { Key = KeyPrefix + "Mix64", Name = "SB-Mix ×64", Passive = 40, Active = 16, Bathy = 8 },
            // Append so the older pack mounts keep their network indices.
            new BuoyPack { Key = KeyPrefix + "Mix25", Name = "SB-Mix ×25", Passive = 18, Active = 5, Bathy = 2 },
            new BuoyPack { Key = KeyPrefix + "P25", Name = "SB-P ×25", Passive = 23, Bathy = 2 },
            new BuoyPack { Key = KeyPrefix + "A25", Name = "SB-A ×25", Active = 23, Bathy = 2 },
            new BuoyPack { Key = KeyPrefix + "Hunt25", Name = "SB-Hunt ×25", Passive = 12, Active = 11, Bathy = 2 }
        };

        public static BuoyPack[] All
        {
            get { return (BuoyPack[])all.Clone(); }
        }

        // Dedicated floor mounts never appear in the generic chute list.
        public const string FloorP="UT_VL49_SB_P20", FloorA="UT_VL49_SB_A20";
        internal static readonly BuoyPack[] FloorPacks={
            new BuoyPack {Key=FloorP,Name="SB-P ×20",Passive=20},
            new BuoyPack {Key=FloorA,Name="SB-A ×20",Active=20}
        };
        internal static bool Floor(string key) {return key==FloorP || key==FloorA;}

        public static BuoyPack For(string mountKey)
        {
            if(Floor(mountKey)) return FloorPacks[mountKey==FloorP?0:1];
            if (mountKey == null || !mountKey.StartsWith(KeyPrefix, StringComparison.Ordinal)) return null;
            for (int i = 0; i < all.Length; i++)
                if (all[i].Key == mountKey) return all[i];
            return null;
        }

        public static bool IsPack(string mountKey)
        {
            return For(mountKey) != null;
        }

        /// <summary>The packs an aircraft class offers: every pack that fits its chutes (its class outfit); none for others.</summary>
        public static string[] Offered(string aircraftKey)
        {
            AswKitSpec spec = AswCatalogue.For(aircraftKey);
            if (spec == null || spec.Buoys <= 0) return new string[0];
            int n = 0;
            for (int i = 0; i < all.Length; i++) if (all[i].Count <= spec.Buoys) n++;
            string[] keys = new string[n];
            n = 0;
            for (int i = 0; i < all.Length; i++) if (all[i].Count <= spec.Buoys) keys[n++] = all[i].Key;
            return keys;
        }

        /// <summary>
        /// What the packs mounted on an aircraft add up to (null keys and other mounts are skipped), never more than
        /// <paramref name="capacity"/> in total (the kinds are cut back in the order bathy, active, passive).
        /// </summary>
        public static void Sum(string[] mountKeys, int capacity, out int passive, out int active, out int bathy)
        {
            passive = active = bathy = 0;
            if (mountKeys != null)
                for (int i = 0; i < mountKeys.Length; i++)
                {
                    BuoyPack p = For(mountKeys[i]);
                    if (p == null) continue;
                    passive += p.Passive;
                    active += p.Active;
                    bathy += p.Bathy;
                }
            int over = passive + active + bathy - Math.Max(0, capacity);
            if (over <= 0) return;
            int cut = Math.Min(bathy, over); bathy -= cut; over -= cut;
            cut = Math.Min(active, over); active -= cut; over -= cut;
            passive -= Math.Min(passive, over);
        }
    }
}
