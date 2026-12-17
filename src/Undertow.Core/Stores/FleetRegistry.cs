using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NuclearOption.Networking;

namespace Undertow.Stores
{
    public sealed class FleetRecord
    {
        public string Owner, Faction, Hull, Vessel, Harbor, LastMission;
        public int StrategicLoadedMask = -1, StrategicReserve = -1;
        public int Slot;
        public float HullPrice;
        public float Battery = 1f, AipMinutes = -1f;
        public Dictionary<string, int> Stores = new Dictionary<string, int>(StringComparer.Ordinal);
        public long Revision;

        public FleetRecord Copy()
        {
            var copy = (FleetRecord)MemberwiseClone();
            copy.Stores = new Dictionary<string, int>(Stores, StringComparer.Ordinal);
            return copy;
        }
    }

    // Mission-scoped by default. Persistent fleets use the separate opt-in profile ledger.
    public static class FleetRegistry
    {
        public static bool CrossSessionFleet { get; internal set; }
        internal sealed class Session
        {
            private readonly Dictionary<string,FleetRecord> records = new Dictionary<string,FleetRecord>();
            internal readonly Dictionary<string,float> Donations = new Dictionary<string,float>();
            private object mission;
            private int scene;

            internal FleetRecord Get(string owner)
            {
                FleetRecord record;
                return records.TryGetValue(owner,out record) ? record.Copy() : null;
            }

            internal bool Registered(FleetRecord expected)
            {
                FleetRecord current;
                return expected!=null && records.TryGetValue(expected.Owner,out current) && Same(current,expected);
            }
            internal FleetRecord ForVessel(string vessel,string hull,string faction)
            {
                foreach (var r in records.Values)
                    if (Active(r)!=null && r.Vessel==vessel && r.Hull==hull && (faction==null || r.Faction==faction)) return r.Copy();
                return null;
            }
            internal void Committed(string owner,FleetRecord record)
            {
                if (record==null) records.Remove(owner);
                else records[owner]=record.Copy();
            }

            internal FleetRecord RestoreVessel(string vessel,string hull,string faction,string ledgerPath)
            {
                var cached=ForVessel(vessel,hull,faction);
                if (cached!=null || ledgerPath==null) return cached;
                // Saved names carry a vessel GUID. The owner key lives in the profile ledger.
                foreach (var owner in ((JObject)Read(ledgerPath)["owners"]).Properties())
                {
                    var row=owner.Value as JObject;
                    if (row==null || (string)row["Vessel"]!=vessel) continue;
                    var record=Validate(row.ToObject<FleetRecord>(),owner.Name);
                    if (Active(record)==null || record.Hull!=hull || (faction!=null && record.Faction!=faction)) continue;
                    Committed(owner.Name,record);
                    return record;
                }
                return null;
            }

            internal int CountNuclear(string faction)
            {
                int count=0;
                foreach (var record in records.Values)
                    if (record.Faction==faction && Nuclear(record.Hull)) count++;
                return count;
            }

            internal bool Replace(string owner,FleetRecord expected,FleetRecord replacement)
            {
                FleetRecord current;
                records.TryGetValue(owner,out current);
                current=Active(current);
                if (!Same(current,expected)) return false;
                if (current==null && replacement!=null && Nuclear(replacement.Hull) && CountNuclear(replacement.Faction)>=NuclearLimit) return false;
                if (replacement==null) records.Remove(owner);
                else
                {
                    var copy=replacement.Copy();
                    copy.Revision=current==null ? 1 : checked(current.Revision+1);
                    records[owner]=Validate(copy,owner);
                    replacement.Revision=copy.Revision;
                }
                return true;
            }

            internal void Enter(object current,int handle)
            {
                if (ReferenceEquals(current,mission) && scene==handle) return;
                scene=handle;
                mission=current;
                records.Clear();
                Donations.Clear();
            }
        }
        private static readonly Session liveSession = new Session();
        // Offline checks exercise the public API without Unity scene calls or a real profile.
        [ThreadStatic] internal static Session OfflineSession;
        [ThreadStatic] internal static string OfflinePath;
        private static Session session { get { return OfflineSession ?? liveSession; } }
        internal static void CheckSession()
        {
            if (OfflineSession != null) return;
            session.Enter(MissionManager.CurrentMission,UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle);
        }
        internal static bool Registered(FleetRecord expected)
        {
            CheckSession();
            return session.Registered(expected);
        }
        internal static FleetRecord ForSavedVessel(string vessel,string hull,string faction)
        {
            CheckSession();
            return session.RestoreVessel(vessel,hull,faction,CrossSessionFleet ? RegistryPath : null);
        }

        internal static float Donated(Player player)
        {
            CheckSession();
            float value;
            return session.Donations.TryGetValue(player.HQ.faction.factionTag+"/"+OwnerKey(player),out value) ? value : 0f;
        }
        internal static void CreditDonation(Player player,float amount)
        {
            float before=Donated(player);
            session.Donations[player.HQ.faction.factionTag+"/"+OwnerKey(player)]=before+amount;
        }

        private static int nuclearLimit = 2;
        public static int NuclearLimit
        {
            get { return nuclearLimit; }
            internal set { nuclearLimit = Math.Max(0, value); }
        }
        public static string RegistryPath
        {
            get { return OfflineSession != null ? OfflinePath : Path.Combine(Paths.ConfigPath, "Undertow", "fleet.json"); }
        }

        public static string OwnerKey(Player player)
        {
            if (!player) return null;
            if (player.SteamID != 0) return player.SteamID.ToString(CultureInfo.InvariantCulture);
            return GameManager.gameState == GameState.SinglePlayer ? "offline-local" : null;
        }

        private static JObject Read(string path)
        {
            JObject root;
            try { root = JObject.Parse(File.ReadAllText(path, Encoding.UTF8)); }
            catch (FileNotFoundException) { return Empty(); }
            catch (DirectoryNotFoundException) { return Empty(); }
            catch (JsonException ex) { throw new InvalidDataException("Unreadable fleet ledger", ex); }
            if (root["version"] == null || root["version"].Type != JTokenType.Integer ||
                (int)root["version"] != 1 || !(root["owners"] is JObject))
                throw new InvalidDataException("Unsupported fleet ledger");
            return root;
        }

        private static JObject Empty()
        {
            return new JObject(new JProperty("version", 1), new JProperty("owners", new JObject()));
        }

        private static FleetRecord Find(JObject owners, string owner)
        {
            var token = owners[owner];
            if (token == null) return null;
            return Validate(token.ToObject<FleetRecord>(),owner);
        }

        internal static FleetRecord Validate(FleetRecord record,string owner)
        {
            if (record == null || record.Owner != owner || string.IsNullOrEmpty(record.Faction) ||
                string.IsNullOrEmpty(record.Hull) || string.IsNullOrEmpty(record.Vessel) ||
                (record.StrategicLoadedMask == -1) != (record.StrategicReserve == -1) ||
                record.StrategicLoadedMask < -1 || record.StrategicLoadedMask > 15 ||
                record.StrategicReserve < -1 || record.StrategicReserve > StrategicPayloadBay.MaxMaelstromReserves ||
                record.Revision <= 0 || record.Stores == null || !(record.HullPrice > 0f) || float.IsInfinity(record.HullPrice))
                throw new InvalidDataException("Invalid owned submarine entry");
            foreach (var count in record.Stores)
                if (string.IsNullOrEmpty(count.Key) || count.Value < 0 || count.Value > ushort.MaxValue)
                    throw new InvalidDataException("Invalid owned submarine inventory");
            if (float.IsNaN(record.Battery) || record.Battery < 0f || record.Battery > 1f ||
                float.IsNaN(record.AipMinutes) || float.IsInfinity(record.AipMinutes) || record.AipMinutes < -1f)
                throw new InvalidDataException("Invalid submarine endurance");
            return record;
        }

        // A missing owner is a normal result. An unreadable ledger must never look like an available slot.
        public static bool TryGet(string owner, out FleetRecord record)
        {
            record = null;
            if (string.IsNullOrEmpty(owner)) return false;
            CheckSession();
            record = Active(CrossSessionFleet ? Find((JObject)Read(RegistryPath)["owners"],owner) : session.Get(owner));
            if (CrossSessionFleet) session.Committed(owner,record);
            return record != null;
        }

        // Retire pre-v050 boss ownership lazily. Only a successful change rewrites the ledger.
        private static FleetRecord Active(FleetRecord record)
        {
            return record != null && record.Hull == Boss.K99BManifest.Key ? null : record;
        }

        private static bool Same(FleetRecord current, FleetRecord expected)
        {
            current = Active(current);
            if (expected == null || current == null) return expected == null && current == null;
            return current.Owner == expected.Owner && current.Vessel == expected.Vessel && current.Revision == expected.Revision;
        }

        private static bool Nuclear(string hull) { return hull == "UT_Warden" || hull == "UT_Maelstrom"; }

        public static int CountNuclear(string faction)
        {
            CheckSession();
            return CrossSessionFleet ? CountNuclear((JObject)Read(RegistryPath)["owners"],faction) : session.CountNuclear(faction);
        }

        private static int CountNuclear(JObject owners, string faction)
        {
            int count = 0;
            foreach (var property in owners.Properties())
            {
                var record = Find(owners, property.Name);
                if (record.Faction == faction && Nuclear(record.Hull)) count++;
            }
            return count;
        }

        private static bool Change(JObject root,string owner,FleetRecord expected,FleetRecord replacement,out long revision)
        {
            revision=0;
            var owners = (JObject)root["owners"];
            var current = Active(Find(owners, owner));
            if (!Same(current, expected)) return false;
            if (current == null && replacement != null && Nuclear(replacement.Hull) &&
                CountNuclear(owners, replacement.Faction) >= NuclearLimit) return false;
            revision = current == null ? 1 : checked(current.Revision + 1);
            if (replacement == null) owners.Remove(owner);
            else
            {
                var copy = replacement.Copy();
                copy.Revision = revision;
                owners[owner] = JObject.FromObject(copy);
                Find(owners, owner);
            }
            return true;
        }

        public static bool TryChange(string owner, FleetRecord expected, FleetRecord replacement)
        {
            if (string.IsNullOrEmpty(owner) || (replacement != null && (replacement.Owner != owner || Active(replacement) == null))) return false;
            CheckSession();
            if (!CrossSessionFleet) return session.Replace(owner,expected,replacement);
            string path = RegistryPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var root = Read(path);
                long revision;
                if (!Change(root,owner,expected,replacement,out revision)) return false;
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, root.ToString(Formatting.Indented), new UTF8Encoding(false));
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
                if (replacement != null) replacement.Revision = revision;
                session.Committed(owner,replacement);
                return true;
            }
        }
    }
}
