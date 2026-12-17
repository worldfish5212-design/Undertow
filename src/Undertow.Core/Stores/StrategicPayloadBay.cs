using BepInEx.Configuration;
using Undertow.Helm;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>Dedicated slot inventory, launch orders and reloads.</summary>
    public sealed class StrategicPayloadBay
    {
        internal const int CurrentSchemaVersion = 22;
        private static ConfigEntry<int> schemaVersion;
        private static ConfigEntry<bool> optionalContent;
        private static ConfigEntry<int> wardenPods;
        private static ConfigEntry<bool> requireEscalation;
        private static readonly string[] artIds = { "st_poseidon", "st_slb36", "st_slb36_marker", "st_slb36_echo" };
        private static readonly GameObject[] models = new GameObject[artIds.Length];
        private static readonly float[] nextLookup = new float[artIds.Length];
        private readonly SubmarinePlatform boat;
        private readonly bool warden;
        private readonly int assigned;
        private readonly bool[] loaded;
        private readonly float[] reloadRemaining;
        public int Count { get { return loaded.Length; } }
        public string Model { get { return warden ? "SLB-36" : "Poseidon"; } }
        public string ArtId { get { return warden ? "st_slb36" : "st_poseidon"; } }
        public bool Enabled { get; private set; }
        public bool Unlocked
        {
            get
            {
                return Enabled && (requireEscalation != null && !requireEscalation.Value ||
                    (NetworkSceneSingleton<MissionManager>.i && MissionManager.AllowStrategic()));
            }
        }
        public int Reserve { get; private set; }
        public string StatusZh { get; private set; }
        public string StatusEn { get; private set; }
        internal int ConvertedPods { get { return warden ? (Count==4 ? assigned/2 : assigned) : 0; } }

        internal static bool NeedsSchemaMigration(int version) { return version < CurrentSchemaVersion; }

        internal static void Bind(ConfigFile config)
        {
            schemaVersion = config.Bind("Rules", "ConfigSchemaVersion", 0,
                "Internal config migration version for default rule updates.");
            optionalContent = config.Bind("Rules", "EnableStrategicPayloads", true,
                "Assign optional strategic payloads (Poseidon / SLB-36) to Maelstrom and Warden boats at spawn.");
            requireEscalation = config.Bind("Rules", "RequireStrategicEscalation", true,
                "Hold strategic payloads until the stock mission escalation allows strategic weapons.");
            wardenPods = config.Bind("Rules", "WardenStrategicPods", 2, new ConfigDescription(
                "Converted banks on newly spawned Warden boats. Each bank replaces six conventional spaces with two dedicated display cells on the refitted hull.",
                new AcceptableValueRange<int>(0, 2)));
            if (NeedsSchemaMigration(schemaVersion.Value))
            {
                optionalContent.Value = true;
                requireEscalation.Value = true;
                schemaVersion.Value = CurrentSchemaVersion;
                config.Save();
            }
        }

        internal static StrategicPayloadBay ForBoat(SubmarinePlatform platform)
        {
            string key = platform.Spec.Key;
            if (key != "UT_Warden" && key != "UT_Maelstrom") return null;
            return new StrategicPayloadBay(platform, key == "UT_Warden");
        }

        private StrategicPayloadBay(SubmarinePlatform platform, bool isWarden)
        {
            boat = platform;
            warden = isWarden;
            loaded = new bool[warden && platform.Fittings != null && platform.Fittings.SlotCount("Special") == 4 ? 4 : 2];
            reloadRemaining = new float[loaded.Length];
            Enabled = optionalContent != null && optionalContent.Value;
            assigned = Enabled ? (warden ? wardenPods.Value * (Count/2) : Count) : 0;
            for (int i = 0; i < assigned; i++) loaded[i] = true;
            Reserve = !warden && Enabled ? MaxMaelstromReserves : 0;
        }

        public const float HarborReloadLimitKnots = 3f;
        public const int MaxMaelstromReserves = 2;
        public int ConfiguredCapacity { get { return assigned + (!warden && Enabled ? MaxMaelstromReserves : 0); } }
        public int CurrentTotalCount { get { return LoadedCount + Reserve; } }
        public int MissingCount { get { return System.Math.Max(0, ConfiguredCapacity - CurrentTotalCount); } }
        public bool AnySlotReloading
        {
            get { foreach (float remaining in reloadRemaining) if (remaining > 0f) return true; return false; }
        }

        public static bool CanReloadAtHarborRules(bool enabled, bool unlocked, int missingCount, bool surfaced,
            float speedKnots, bool bayBusy, bool anyReloading)
        {
            return enabled && unlocked && missingCount > 0 && surfaced && speedKnots >= 0f &&
                speedKnots <= HarborReloadLimitKnots && !bayBusy && !anyReloading;
        }

        public bool CanReloadAtHarbor(bool surfaced, float speedKnots, out string zh, out string en)
        {
            bool unlocked = Unlocked;
            if (!Enabled) { zh = "未启用战略载荷"; en = "Strategic payloads disabled"; }
            else if (!unlocked) { zh = "战略核门槛未达成"; en = "Strategic escalation required"; }
            else if (MissingCount == 0) { zh = "库存已满"; en = "Already full"; }
            else if (!surfaced) { zh = "须上浮"; en = "Surface to reload"; }
            else if (!(speedKnots >= 0f && speedKnots <= HarborReloadLimitKnots))
            { zh = "航速须在 0–3 节"; en = "Speed must be 0–3 kt"; }
            else if (AnySlotReloading) { zh = "装填中"; en = "Reload in progress"; }
            else { zh = "可装填"; en = "Ready to reload"; }
            return CanReloadAtHarborRules(Enabled, unlocked, MissingCount, surfaced, speedKnots, false, AnySlotReloading);
        }

        public int ReloadAtHarbor(int count)
        {
            int want = System.Math.Max(0, System.Math.Min(count, MissingCount)), left = want;
            for (int i = 0; i < assigned && left > 0; i++)
            {
                if (loaded[i]) continue;
                loaded[i] = true;
                reloadRemaining[i] = 0f;
                left--;
            }
            if (!warden) Reserve += left;
            return want;
        }

        public void CaptureStrategicState(out int loadedMask, out int reserve)
        {
            loadedMask = 0;
            for (int i = 0; i < assigned; i++) if (loaded[i]) loadedMask |= 1 << i;
            reserve = Reserve;
        }

        public void RestoreStrategicState(int loadedMask, int reserve)
        {
            if (loadedMask < 0) return;
            Reserve = warden || !Enabled ? 0 : System.Math.Max(0, System.Math.Min(MaxMaelstromReserves, reserve));
            for (int i = 0; i < assigned; i++)
            {
                loaded[i] = (loadedMask & (1 << i)) != 0;
                reloadRemaining[i] = !warden && !loaded[i] && Reserve > 0 ? StrategicTrajectory.PoseidonReloadSeconds : 0f;
            }
        }

        public bool Configured(int slot) { return slot >= 0 && slot < assigned; }
        public bool Loaded(int slot) { return Configured(slot) && loaded[slot]; }

        /// <summary>The first configured slot holding a payload, or -1.</summary>
        public int FirstLoadedSlot()
        {
            for (int i = 0; i < loaded.Length; i++)
                if (Loaded(i)) return i;
            return -1;
        }

        public bool HasLoadedSlot { get { return FirstLoadedSlot() >= 0; } }

        public int LoadedCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < loaded.Length; i++)
                    if (Loaded(i)) n++;
                return n;
            }
        }

        /// <summary>Seconds until an onboard reserve is in <paramref name="slot"/>; 0 when none is moving.</summary>
        public float SlotReloadRemaining(int slot)
        {
            return slot >= 0 && slot < reloadRemaining.Length ? reloadRemaining[slot] : 0f;
        }

        internal static GameObject VisualPrefab(string artId)
        {
            int index = System.Array.IndexOf(artIds, artId);
            if (index < 0) return null;
            if (models[index] || Time.unscaledTime < nextLookup[index]) return models[index];
            nextLookup[index] = Time.unscaledTime + 1f;
            string path = "assets/blueprinter/mods/undertow/strategicvisuals/" + artId + "/" + artId + ".prefab";
            GameObject packPrefab = null;
            foreach (var bundle in AssetBundle.GetAllLoadedAssetBundles())
            {
                if (!bundle.Contains(path)) continue;
                packPrefab = bundle.LoadAsset<GameObject>(path);
                if (packPrefab) break;
            }
            // An older SLB-36 already has the stage nodes. Their presence alone
            // cannot identify the upgraded meshes, so always use the signed export.
            GameObject rebuilt = Content.StrategicRuntimeMeshBuilder.GetOrBuild(artId, packPrefab);
            models[index] = rebuilt ? rebuilt : packPrefab;
            return models[index];
        }

        public bool TryLaunch(int slot, GlobalPosition goal, Unit targetUnit, int trackId, string label, out string zh, out string en)
        {
            var aim = new MirvAimEntry { Point = goal, TargetUnit = targetUnit, TrackId = trackId, Label = label };
            return TryLaunch(slot, new MirvAimEntry[] { aim }, out zh, out en);
        }

        /// <summary>
        /// The launch at one to three aims (docs/SPEC.md 9.4): an SLB-36 sends its three warheads one to each (two to
        /// the first of two); a Poseidon takes the first. Every aim must be within range.
        /// </summary>
        public bool TryLaunch(int slot, MirvAimEntry[] aims, out string zh, out string en)
        {
            var helm = HelmStation.Instance;
            zh = "需要主机本机艇长席位"; en = "Host helm required";
            if (!boat || !boat.Ready || !boat.Ship || boat.Ship.disabled || !boat.Ship.IsServer ||
                !boat.ManualHelm || !helm || helm.Boat != boat || helm.Network.Remote) return false;
            zh = "任务未启用专用载荷扩展"; en = "Optional payloads disabled";
            if (!Enabled) return false;
            zh = "战略核门槛未达成"; en = "Strategic escalation required";
            if (!Unlocked) return false;
            zh = "此槽未配备专用载荷"; en = "This slot has no optional loadout";
            if (!Configured(slot)) return false;
            zh = "本次演练仍在进行"; en = "Presentation in progress";
            zh = reloadRemaining[slot] > 0f ? "槽位装填中" : "槽位已空";
            en = reloadRemaining[slot] > 0f ? "Slot reloading" : "Slot empty";
            if (!loaded[slot]) return false;
            if (warden && !StrategicTrajectory.CanLaunchSlb36(boat.Depth))
            {
                zh = "SLB-36 须在潜望镜/浅水深度 (≤ 35 m) 发射"; en = "SLB-36 requires periscope or shallow depth (<= 35 m)";
                return false;
            }
            if (!warden && !StrategicTrajectory.CanLaunchPoseidon(boat.Depth, boat.Spec.WorkingDepth))
            {
                zh = "超过当前艇型工作深度限制"; en = "Exceeds operational launch depth limit";
                return false;
            }
            // Poseidon leaves through a bow torpedo tube: steady depth first, before the slot is spent
            if (!warden && !TorpedoRun.BoatSteadyForTubes(boat))
            {
                zh = TorpedoRun.DepthMovingZh; en = TorpedoRun.DepthMovingEn;
                return false;
            }
            TrackStoreCard card = TrackStoreCard.For(Model);
            zh = "此型号尚未接入"; en = "This model is unavailable";
            if (card == null) return false;
            MirvAimEntry[] picked = MirvAimEntry.Compact(aims);
            zh = "未选择目标，载荷已保留"; en = "No target selected. Payload retained";
            if (picked == null) return false;
            if (!warden && picked.Length > 1) picked = new MirvAimEntry[] { picked[0] };
            GlobalPosition here = boat.Ship.transform.position.ToGlobalPosition();
            for (int i = 0; i < picked.Length; i++)
            {
                GlobalPosition goal = picked[i].Point;
                double distance = TrackStoreCard.Distance((double)goal.x - here.x, (double)goal.z - here.z);
                if (card.WithinDistance(distance)) continue;
                string which = picked.Length > 1 ? "M" + (i + 1) + " " : "";
                zh = which + TorpedoRun.RangeMessage(distance, card, true);
                en = which + TorpedoRun.RangeMessage(distance, card, false);
                return false;
            }
            string label = LaunchLabel(picked);
            int bowSlot = FindBowOpening(slot);
            string group = bowSlot >= 0 ? "Tube" : "Special";
            int openingSlot = bowSlot >= 0 ? bowSlot : slot;
            if (warden && boat.Elytra != null && !boat.Elytra.Open) boat.Elytra.Toggle();
            TorpedoRun run = TorpedoRun.BeginStrategic(boat, Model, openingSlot, group, picked, label);
            if (run == null)
            {
                zh = "发射未完成，载荷已保留"; en = "Launch failed; payload retained";
                return false;
            }
            loaded[slot] = false;
            if (!warden && Reserve > 0) reloadRemaining[slot] = StrategicTrajectory.PoseidonReloadSeconds;
            zh = StatusZh = Model + " 已发射 · " + (label ?? Model);
            en = StatusEn = Model + " launched · " + (label ?? Model);
            return true;
        }

        /// <summary>
        /// Core 0.0.34: strategic launch for native AI submarines (UT_Warden SLB-36 / UT_Maelstrom Poseidon) once the
        /// mission's stock strategic escalation threshold is reached. Strictly refuses private/player boats and
        /// disconnect-recovery escort boats.
        /// </summary>
        internal bool TryLaunchForAI(MirvAimEntry[] aims)
        {
            if (!boat || !boat.Ready || !boat.Ship || boat.Ship.disabled || !boat.Ship.IsServer || !boat.Ship.LocalSim || boat.ManualHelm)
                return false;
            if (FleetVessel.IsPrivate(boat.Ship.NetworkUniqueName) || DisconnectRecovery.IsAiEscortPatrol(boat)) return false;
            if (!Enabled) return false;
            if (!(NetworkSceneSingleton<MissionManager>.i && MissionManager.AllowStrategic())) return false;
            int slot = FirstLoadedSlot();
            if (slot < 0) return false;
            if (warden && !StrategicTrajectory.CanLaunchSlb36(boat.Depth)) return false;
            if (!warden && (!Undertow.AI.TacticalAiLogic.IsStrategicLaunchDepthReady(false, boat.Depth, boat.Spec.WorkingDepth, boat.Surfaced) ||
                !TorpedoRun.BoatSteadyForTubes(boat)))
                return false;
            TrackStoreCard card = TrackStoreCard.For(Model);
            if (card == null) return false;
            MirvAimEntry[] picked = MirvAimEntry.Compact(aims);
            if (picked == null || picked.Length == 0) return false;
            if (!warden && picked.Length > 1) picked = new MirvAimEntry[] { picked[0] };
            GlobalPosition here = boat.Ship.transform.position.ToGlobalPosition();
            for (int i = 0; i < picked.Length; i++)
            {
                GlobalPosition goal = picked[i].Point;
                double distance = TrackStoreCard.Distance((double)goal.x - here.x, (double)goal.z - here.z);
                if (warden ? !card.WithinDistance(distance) : !AI.TacticalAiLogic.PoseidonInRange(distance, card)) return false;
            }
            string label = LaunchLabel(picked);
            int bowSlot = FindBowOpening(slot);
            string group = bowSlot >= 0 ? "Tube" : "Special";
            int openingSlot = bowSlot >= 0 ? bowSlot : slot;
            if (warden && boat.Elytra != null && !boat.Elytra.Open) boat.Elytra.Toggle();
            TorpedoRun run = TorpedoRun.BeginStrategic(boat, Model, openingSlot, group, picked, label);
            if (run == null) return false;
            loaded[slot] = false;
            if (!warden && Reserve > 0) reloadRemaining[slot] = StrategicTrajectory.PoseidonReloadSeconds;
            StatusZh = Model + " AI 已发射 · " + (label ?? Model);
            StatusEn = Model + " AI launched · " + (label ?? Model);
            if (UndertowPlugin.Log != null)
                UndertowPlugin.Log.LogInfo("Undertow AI " + boat.Ship.name + " launched " + Model + " at " + (label ?? Model));
            return true;
        }

        /// <summary>What a launch is called: the aim's own label, or "×N" with each aim's.</summary>
        internal static string LaunchLabel(MirvAimEntry[] aims)
        {
            if (aims == null || aims.Length == 0) return null;
            if (aims.Length == 1) return Content.UndertowCampaignMissions.ContactLabel(aims[0].Label);
            var parts = new string[aims.Length];
            for (int i = 0; i < aims.Length; i++)
                parts[i] = "M" + (i + 1) + (string.IsNullOrEmpty(aims[i].Label) ? "" : " " + Content.UndertowCampaignMissions.ContactLabel(aims[i].Label));
            return "×" + aims.Length + " (" + string.Join(", ", parts) + ")";
        }

        private int FindBowOpening(int slot)
        {
            var fittings = boat.Fittings;
            if (warden || fittings == null) return -1;
            int tubeCount = fittings.SlotCount("Tube");
            if (fittings.SlotCount("Special") == 0)
                return tubeCount >= Count ? tubeCount - Count + slot : -1;
            for (int tube = 0; tube < tubeCount; tube++)
                if (fittings.SharesOpening("Special", slot, "Tube", tube)) return tube;
            return -1;
        }

        internal void Advance(float dt)
        {
            if (dt <= 0f) return;
            TickReloads(dt);
        }

        private void TickReloads(float dt)
        {
            for (int i = 0; i < reloadRemaining.Length; i++)
            {
                if (reloadRemaining[i] <= 0f) continue;
                reloadRemaining[i] = Mathf.Max(0f, reloadRemaining[i] - dt);
                if (reloadRemaining[i] > 0f) continue;
                if (Reserve > 0 && !loaded[i])
                {
                    Reserve--;
                    loaded[i] = true;
                    StatusZh = "槽位 " + (i + 1) + " 装填完毕 · 已补入一枚艇内备件";
                    StatusEn = "Slot " + (i + 1) + " reloaded · One reserve moved into the slot";
                    if (Reserve == 0)
                    {
                        // nothing left to move: empty slots must not keep counting down to a reload that never comes
                        for (int j = 0; j < reloadRemaining.Length; j++)
                            if (reloadRemaining[j] > 0f) reloadRemaining[j] = 0f;
                    }
                }
            }
        }
    }
}
