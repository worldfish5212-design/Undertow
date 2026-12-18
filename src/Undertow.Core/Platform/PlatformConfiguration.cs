using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Undertow.Platform
{
    internal struct DiveRates
    {
        internal float Dive, CrashDive, EmergencyBlow;

        internal DiveRates(SubmarineSpec spec)
        {
            Dive = spec.DiveRate;
            CrashDive = spec.CrashDiveRate;
            EmergencyBlow = spec.EmergencyBlowRate;
        }

        internal JObject ToJson()
        {
            return new JObject {
                { "diveRateMps", Dive }, { "crashDiveRateMps", CrashDive }, { "emergencyBlowRateMps", EmergencyBlow }
            };
        }
    }

    /// <summary>Platform settings for simulation and display. A verified host snapshot takes precedence for the session.</summary>
    internal static class PlatformConfiguration
    {
        internal const int SchemaVersion = 1;
        internal const int MaxSnapshotBytes = 512;
        // The v1 wire order must not depend on when UnitFactory registers the boss.
        private static readonly List<SubmarineSpec> catalogue = new List<SubmarineSpec>(SubmarineSpecs.All);
        private static Dictionary<string, DiveRates> units = new Dictionary<string, DiveRates>();
        private static Dictionary<string, DiveRates> hostUnits;
        private static float localMultiplier = .35f, hostMultiplier;
        internal static byte[] LocalBytes { get; private set; }
        internal static byte[] LocalDigest { get; private set; }
        internal static string HostHash { get; private set; }
        // Local settings remain available for comparison and for returning to a standalone mission.
        internal static string EffectiveHash { get; private set; }
        internal static float BatteryEnduranceMultiplier { get { return hostUnits == null ? localMultiplier : hostMultiplier; } }

        static PlatformConfiguration()
        {
            if (SubmarineSpecs.Find(Boss.K99BManifest.Key) == null) catalogue.Add(Boss.K99BRegistration.Spec);
            PublishLocal();
        }

        internal static DiveRates RatesFor(SubmarineSpec spec)
        {
            DiveRates rates;
            return spec.Key != null && (hostUnits ?? units).TryGetValue(spec.Key, out rates) ? rates : new DiveRates(spec);
        }

        internal static void Load(string directory, Action<string> warn)
        {
            JObject defaults = new JObject();
            foreach (SubmarineSpec s in catalogue) defaults.Add(s.Key, new DiveRates(s).ToJson());
            JObject unitFile = new JObject { { "schemaVersion", SchemaVersion }, { "units", defaults } };
            JObject ruleFile = new JObject { { "schemaVersion", SchemaVersion }, { "batteryEnduranceMultiplier", .35f } };

            // Validate each file completely before publishing it. A bad file cannot disable its valid sibling.
            var parsed = new Dictionary<string, DiveRates>();
            try
            {
                JObject data = Read(Path.Combine(directory, "units.json"), unitFile);
                CheckKeys(data, "schemaVersion", "units");
                JObject rows = data["units"] as JObject;
                if (rows == null) throw new InvalidDataException("units must be an object keyed by the submarine's game ID");
                foreach (JProperty row in rows.Properties())
                {
                    SubmarineSpec spec = catalogue.Find(s => s.Key == row.Name);
                    JObject values = row.Value as JObject;
                    if (spec == null || values == null) throw new InvalidDataException("invalid submarine entry at " + row.Path);
                    CheckKeys(values, "diveRateMps", "crashDiveRateMps", "emergencyBlowRateMps");
                    DiveRates rates = new DiveRates(spec);
                    rates.Dive = Number(values, "diveRateMps", rates.Dive);
                    rates.CrashDive = Number(values, "crashDiveRateMps", rates.CrashDive);
                    rates.EmergencyBlow = Number(values, "emergencyBlowRateMps", rates.EmergencyBlow);
                    parsed.Add(spec.Key, rates);
                }
            }
            catch (Exception ex)
            {
                parsed.Clear();
                warn("Undertow units.json: " + ex.Message + ". Using built-in dive rates.");
            }
            float multiplier = .35f;
            try
            {
                JObject data = Read(Path.Combine(directory, "rules.json"), ruleFile);
                CheckKeys(data, "schemaVersion", "batteryEnduranceMultiplier");
                multiplier = Number(data, "batteryEnduranceMultiplier", multiplier);
            }
            catch (Exception ex)
            {
                warn("Undertow rules.json: " + ex.Message + ". Using built-in battery endurance.");
            }

            units = parsed;
            localMultiplier = multiplier;
            PublishLocal();
        }

        private static float Number(JObject obj, string key, float fallback)
        {
            JToken token = obj[key];
            if (token == null) return fallback;
            if (token.Type == JTokenType.Float || token.Type == JTokenType.Integer)
            {
                double n = (double)token;
                if (n >= 0.01 && n <= 100.0) return (float)n;
            }
            throw new InvalidDataException(token.Path + " must be a number from 0.01 to 100");
        }

        private static void CheckKeys(JObject obj, params string[] allowed)
        {
            foreach (JProperty p in obj.Properties())
                if (Array.IndexOf(allowed, p.Name) < 0) throw new InvalidDataException("unrecognised field " + p.Path);
        }

        private static JObject Read(string path, JObject defaults)
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                // Publish a complete template, keeping any file another process created in the meantime.
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, defaults.ToString(Formatting.Indented) + Environment.NewLine, new UTF8Encoding(false));
                    try { File.Move(temp, path); }
                    catch (IOException) { if (!File.Exists(path)) throw; }
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            JObject data = JObject.Parse(File.ReadAllText(path), new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            JToken version = data["schemaVersion"];
            if (version == null || version.Type != JTokenType.Integer || (double)version != SchemaVersion)
                throw new InvalidDataException("expected schemaVersion " + SchemaVersion);
            return data;
        }

        // Hash the effective values in catalogue order. File order, whitespace and omitted defaults do not matter.
        private static void PublishLocal()
        {
            using (var bytes = new MemoryStream())
            using (var writer = new BinaryWriter(bytes))
            {
                writer.Write(SchemaVersion);
                foreach (SubmarineSpec s in catalogue)
                {
                    DiveRates rates;
                    if (!units.TryGetValue(s.Key, out rates)) rates = new DiveRates(s);
                    writer.Write(s.Key);
                    writer.Write(rates.Dive);
                    writer.Write(rates.CrashDive);
                    writer.Write(rates.EmergencyBlow);
                }
                writer.Write(localMultiplier);
                writer.Flush();
                LocalBytes = bytes.ToArray();
            }
            using (var sha = SHA256.Create()) LocalDigest = sha.ComputeHash(LocalBytes);
            EffectiveHash = BitConverter.ToString(LocalDigest).Replace("-", "").ToLowerInvariant();
        }

        // Accept only the canonical v1 catalogue. Stage all rows before replacing a live session.
        internal static bool AcceptHost(byte[] bytes, byte[] digest)
        {
            if (bytes == null || bytes.Length < 4 || bytes.Length > MaxSnapshotBytes ||
                digest == null || digest.Length != 32) return false;
            byte[] actual;
            using (var sha = SHA256.Create()) actual = sha.ComputeHash(bytes);
            for (int i = 0; i < actual.Length; ++i) if (actual[i] != digest[i]) return false;
            var parsed = new Dictionary<string, DiveRates>();
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                try
                {
                    if (reader.ReadInt32() != SchemaVersion) return false;
                    foreach (SubmarineSpec spec in catalogue)
                    {
                        // The v1 game IDs are short ASCII strings with one-byte length prefixes.
                        byte[] name = Encoding.UTF8.GetBytes(spec.Key);
                        if (reader.ReadByte() != name.Length) return false;
                        foreach (byte value in name) if (reader.ReadByte() != value) return false;
                        DiveRates rates = new DiveRates { Dive = reader.ReadSingle(), CrashDive = reader.ReadSingle(), EmergencyBlow = reader.ReadSingle() };
                        if (!ValidRate(rates.Dive) || !ValidRate(rates.CrashDive) || !ValidRate(rates.EmergencyBlow)) return false;
                        parsed.Add(spec.Key, rates);
                    }
                    float multiplier = reader.ReadSingle();
                    if (!ValidRate(multiplier) || reader.BaseStream.Position != bytes.Length) return false;
                    hostMultiplier = multiplier;
                }
                catch (EndOfStreamException) { return false; }
            }
            hostUnits = parsed;
            HostHash = BitConverter.ToString(actual).Replace("-", "").ToLowerInvariant();
            return true;
        }

        private static bool ValidRate(float value) { return value >= 0.01f && value <= 100f; }

        internal static void ForgetHost()
        {
            hostUnits = null;
            HostHash = null;
        }
    }
}
