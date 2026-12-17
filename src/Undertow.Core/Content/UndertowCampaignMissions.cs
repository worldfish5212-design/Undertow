using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using NuclearOption.SavedMission;
using TMPro;
using Undertow.Helm;
using UnityEngine;
using UnityEngine.UI;

namespace Undertow.Content
{
    public static partial class UndertowCampaignMissions
    {
        public const string SilentHunt = "Undertow 01 - Silent Hunt";
        public const string Strike = "Undertow 02 - Undertow Strike";
        public const string Escalation = "Undertow 03 - Escalation: Undertow";
        public const string AbyssalLance = "Undertow 04 - Operation: Abyssal Lance";
        internal const string LanceName = "PALA-K99B-AbyssalLance";
        internal sealed class Entry
        {
            internal readonly string Title, Resource;
            internal string English, Chinese, Briefing;
            internal Entry(string title, string resource) { Title = title; Resource = resource; }

            // Keep both payloads immutable after registration. The picker and CLI use the same key.
            internal void Load()
            {
                JObject mission;
                using (var stream = typeof(Entry).Assembly.GetManifestResourceStream(Resource))
                {
                    if (stream == null) throw new FileNotFoundException(Resource);
                    using (var reader = new StreamReader(stream)) mission = JObject.Parse(reader.ReadToEnd());
                }
                English = Localize((JObject)mission.DeepClone(), false);
                Chinese = Localize(mission, true);
                Briefing = (string)mission["missionSettings"]["description"];
            }

            private static string Localize(JObject mission, bool chinese)
            {
                var fields = new List<JToken> { mission["missionSettings"]["description"] };
                fields.AddRange(mission["outcomes"].Where(o => (string)o["Type"] == "ShowMessage").Select(o => o["Message"]));
                foreach (var field in fields)
                {
                    var parts = ((string)field).Split(new[] { "\n\n" }, 2, StringSplitOptions.None);
                    field.Replace(new JValue(parts[chinese ? parts.Length - 1 : 0]));
                }
                return mission.ToString();
            }
        }

        internal static readonly Entry[] Registry = {
            new Entry(SilentHunt, "Undertow.Missions.01_silent_hunt.json"),
            new Entry(Strike, "Undertow.Missions.02_undertow_strike.json"),
            new Entry(Escalation, "Undertow.Missions.03_escalation_undertow.json"),
            new Entry(AbyssalLance, "Undertow.Missions.04_abyssal_lance.json")
        };

        internal static void Install(Harmony harmony)
        {
            foreach (var entry in Registry) entry.Load();
            InstallContactNames(harmony);
            var group = typeof(MissionGroup.ResourceGroup);
            var owner = typeof(UndertowCampaignMissions);
            harmony.Patch(AccessTools.Method(group, "GetMissions"), postfix: new HarmonyMethod(owner, "AddMissions"));
            harmony.Patch(AccessTools.Method(group, "TryGetJson"), prefix: new HarmonyMethod(owner, "ReadMission"));
            harmony.Patch(AccessTools.Method(typeof(Mission), "OnSceneLoaded"), prefix: new HarmonyMethod(owner, "PrepareText"));
            var select = AccessTools.Method(typeof(MissionPicker), "SelectMission");
            // Restore before Harbor's prefix and apply after its own cleanup, even on direct switches.
            harmony.Patch(select, prefix: new HarmonyMethod(owner, "Restore") { priority = Priority.First },
                postfix: new HarmonyMethod(owner, "Brief"));
            harmony.Patch(AccessTools.Method(typeof(Spawner), "SpawnSavedUnit"), prefix: new HarmonyMethod(owner, "WaitForUnit"));
            harmony.Patch(AccessTools.Method(typeof(Spawner), "AfterSpawn"), postfix: new HarmonyMethod(owner, "DeployRaid"));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(VehicleDepot), "OnStartClient"),
                postfix: new HarmonyMethod(owner, "LinkDepot"));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Building), "HQChanged"),
                postfix: new HarmonyMethod(owner, "TransferDepot"));
            var capture = typeof(Mission).Assembly.GetType("NuclearOption.SavedMission.Objectives.CaptureAirbaseObjective", true);
            harmony.Patch(AccessTools.DeclaredMethod(capture, "CheckComplete", new[] { typeof(SavedAirbase) }),
                postfix: new HarmonyMethod(owner, "CountTowerLoss"));
            // Hidden objectives still participate in MissionPosition's nearest-objective queries.
            var destroy = typeof(Mission).Assembly.GetType("NuclearOption.SavedMission.Objectives.DestroyUnitObjective", true);
            harmony.Patch(AccessTools.DeclaredMethod(destroy, "TryGetPosition"),
                prefix: new HarmonyMethod(owner, "AllowObjectivePosition"));
        }

        private static bool AllowObjectivePosition(SavedUnit __0, ref bool __result)
        {
            if (__0 == null || __0.UniqueName != LanceName || __0.type != "UT_K99B") return true;
            var m = MissionManager.CurrentMission;
            if (m == null || m.Name != AbyssalLance) return true;
            // Use sensor contacts only. A mission pin would follow the boat even after contact was lost.
            __result = false;
            return false;
        }

        internal static bool IsWar(Mission mission)
        {
            if (mission == null || !mission.LoadKey.HasValue) return false;
            var key = mission.LoadKey.Value;
            return key.Group == MissionGroup.BuiltIn && (key.Key == Escalation || key.Key == AbyssalLance);
        }

        // Stock capture compares CurrentHQ, and the stock tower callback only switches off lights.
        // Let the stock CompleteAll evaluator recheck both ownership and repairs on every pass.
        private static void CountTowerLoss(SavedAirbase __0, ref bool __result)
        {
            if (__result || __0 == null || !IsWar(MissionManager.CurrentMission)) return;
            var site = __0.Airbase;
            if (!site || site.AttachedAirbase || string.IsNullOrEmpty(__0.Tower)) return;
            var tower = Tower(site);
            __result = tower && tower.Networkdisabled;
        }

        internal static Building Tower(Airbase site)
        {
            return site.MapTower ? site.MapTower : site.buildings.FirstOrDefault(b => b && b.NetworkUniqueName == site.SavedAirbase.Tower);
        }

        // SpawnBuilding sets Networkairbase before spawning. VehicleDepot overrides
        // Building.OnStartClient and registers with HQ but skips the airbase list.
        private static void LinkDepot(VehicleDepot __instance)
        {
            if (__instance.Networkairbase && IsWar(MissionManager.CurrentMission))
                __instance.ClientAddBuildingToAirbase();
        }

        // CaptureFaction switches linked buildings' HQ. The deployment list is
        // populated only at startup and GetNearestDepot never rechecks ownership.
        private static void TransferDepot(Building __instance, FactionHQ __0, FactionHQ __1)
        {
            var depot = __instance as VehicleDepot;
            if (!depot || !depot.IsServer || !depot.Networkairbase || __0 == __1 ||
                !IsWar(MissionManager.CurrentMission) || !depot.Networkairbase.buildings.Contains(depot)) return;
            if (__0)
            {
                var list = (List<ValueTuple<VehicleDepot, float>>)AccessTools.Field(typeof(FactionHQ), "depotSorted").GetValue(__0);
                list.RemoveAll(entry => entry.Item1 == depot);
            }
            if (__1) __1.AddDepot(depot);
        }

        private static void DeployRaid(Spawner __instance, SavedUnit __0, Unit __1)
        {
            var saved = __0 as SavedShip;
            if (saved == null || !__instance.IsServer || !__1 || saved.faction != "Primeva") return;
            var m = MissionManager.CurrentMission;
            if (!IsWar(m) || m.LoadKey.Value.Key != AbyssalLance || !m.ships.Contains(saved)) return;
            if (saved.UniqueName == LanceName && saved.type == "UT_K99B")
            {
                var boss = __1.GetComponent<Boss.K99BBossController>();
                if (boss) boss.BeginRaid(saved);
            }
            else if (saved.type == "FleetCarrier1" || saved.type == "Destroyer1" ||
                     saved.type == "Frigate1" || saved.type == "UT_DynamoS")
            {
                __instance.StartCoroutine(ReportSurfaceContact(m, __1));
            }
        }

        private static System.Collections.IEnumerator ReportSurfaceContact(Mission mission, Unit ship)
        {
            // Registration on the stock grid is asynchronous. The native RPC discards an unknown ID.
            yield return new WaitForSeconds(2f);
            while (mission == MissionManager.CurrentMission && ship && !ship.disabled && ship.IsServer)
            {
                Unit registered;
                var defenders = FactionRegistry.HqFromName("Boscali");
                if (defenders && UnitRegistry.TryGetUnit(ship.persistentID, out registered) && registered == ship)
                {
                    defenders.RpcUpdateTrackingInfo(ship.persistentID);
                    yield break;
                }
                yield return null;
            }
        }

        internal static void AddMissions(MissionGroup.ResourceGroup __instance, ref IEnumerable<MissionKey> __result)
        {
            if (__instance != MissionGroup.BuiltIn) return;
            var list = __result.ToList();
            foreach (var entry in Registry)
                if (!list.Any(k => k.Name == entry.Title)) list.Add(new MissionKey(entry.Title, __instance));
            __result = list;
        }

        private static Entry Find(MissionKey key)
        {
            return key.Group == MissionGroup.BuiltIn ? Registry.FirstOrDefault(e => e.Title == key.Key) : null;
        }

        private static bool ReadMission(MissionGroup.ResourceGroup __instance, MissionKey __0, ref string __1, ref bool __result)
        {
            var entry = Find(__0);
            if (entry == null || __instance != __0.Group) return true;
            __1 = HelmSettings.Chinese() ? entry.Chinese : entry.English;
            __result = true;
            return false;
        }

        private sealed class Caption { internal Text Label; internal bool Enabled; }
        private static readonly ConditionalWeakTable<MissionPicker, Caption> Captions = new ConditionalWeakTable<MissionPicker, Caption>();
        private static Font font;
        private static TMP_FontAsset fallback;
        private static void PrepareText(Mission __instance)
        {
            if (!__instance.LoadKey.HasValue || Find(__instance.LoadKey.Value) == null || fallback) return;
            // Native HQ messages and map objective pins are TMP, unlike the picker's UI.Text.
            var paths = Font.GetPathsToOSFonts();
            foreach (var family in new[] { "msyh.ttc", "msyh.ttf", "msjh.ttc", "NotoSansCJK-Regular.ttc", "PingFang.ttc", "simsun.ttc" })
            {
                var path = paths.FirstOrDefault(p => string.Equals(Path.GetFileName(p), family, StringComparison.OrdinalIgnoreCase));
                if (path == null) continue;
                var candidate = TMP_FontAsset.CreateFontAsset(new Font(path));
                if (!candidate || !candidate.TryAddCharacters("静默猎手")) continue;
                fallback = candidate;
                TMP_Settings.fallbackFontAssets.Add(fallback);
                break;
            }
        }

        private static void Restore(MissionPicker __instance, TextMeshProUGUI ___missionDescription)
        {
            Caption previous;
            if (Captions.TryGetValue(__instance, out previous) && previous.Label && previous.Label.gameObject.activeSelf)
            {
                previous.Label.gameObject.SetActive(false);
                if (___missionDescription) ___missionDescription.enabled = previous.Enabled;
            }
        }

        private static void Brief(MissionPicker __instance, MissionKey __0, TextMeshProUGUI ___missionDescription,
            Image ___previewImage, MissionTagList ___missionTagList, Button ___confirmButton)
        {
            var entry = Find(__0);
            if (entry == null || !HelmSettings.Chinese() || !___missionDescription || !___previewImage || !___missionTagList || !___confirmButton) return;
            if (!font) font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Microsoft JhengHei", "Noto Sans CJK SC", "PingFang SC", "Arial Unicode MS" }, 26);
            if (!font) return;
            var caption = Captions.GetValue(__instance, picker => new Caption());
            if (!caption.Label)
            {
                var box = new GameObject("UndertowCampaignDescription", typeof(RectTransform), typeof(LayoutElement)).GetComponent<RectTransform>();
                box.GetComponent<LayoutElement>().ignoreLayout = true;
                box.SetParent(__instance.transform, false);
                box.pivot = Vector2.up;
                var label = caption.Label = box.gameObject.AddComponent<Text>();
                label.font = font;
                label.raycastTarget = false;
                label.alignment = TextAnchor.UpperLeft;
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 13;
                label.resizeTextMaxSize = 24;
                label.fontSize = 22;
                box.gameObject.AddComponent<HarborBriefingLayout>().Bind(___previewImage.rectTransform,
                    (RectTransform)___missionTagList.transform, (RectTransform)___confirmButton.transform);
            }
            caption.Label.color = ___missionDescription.color;
            caption.Label.text = entry.Briefing;
            caption.Enabled = ___missionDescription.enabled;
            ___missionDescription.enabled = false;
            caption.Label.gameObject.SetActive(true);
        }

        private static bool WaitForUnit(Spawner __instance, SavedUnit __0)
        {
            var m = MissionManager.CurrentMission;
            if (m == null || !m.LoadKey.HasValue || Find(m.LoadKey.Value) == null || !__instance.IsServer ||
                __0 == null || !CampaignSpawnQueue.Managed(__0.type)) return true;
            if (!((__0 is SavedShip && m.ships.Contains((SavedShip)__0)) ||
                  (__0 is SavedBuilding && m.buildings.Contains((SavedBuilding)__0)))) return true;
            if (__0.Unit) return false;
            var queue = __instance.GetComponent<CampaignSpawnQueue>();
            if (queue && queue.Contains(m, __0)) return false;
            if (CampaignSpawnQueue.Ready(__0)) return true;
            if (!queue) queue = __instance.gameObject.AddComponent<CampaignSpawnQueue>();
            queue.Enqueue(__instance, m, __0);
            return false;
        }
    }

    internal sealed class CampaignSpawnQueue : MonoBehaviour
    {
        private readonly List<SavedUnit> pending = new List<SavedUnit>();
        private Mission mission;
        private Spawner host;

        internal static bool Managed(string key)
        {
            switch (key)
            {
                case "UT_Murmur": case "UT_Scylla": case "UT_Warden": case "UT_Maelstrom": case "UT_K99B":
                case "UT_Fathom": case "UT_DynamoS": case GreycapeBase.Key: case ShoreFacility.ArrayKey: case ShoreFacility.VlfKey: return true;
                default: return false;
            }
        }

        internal static bool Ready(SavedUnit unit)
        {
            UnitDefinition def;
            if (Encyclopedia.Lookup == null || !Encyclopedia.Lookup.TryGetValue(unit.type, out def) || !def || !def.unitPrefab) return false;
            if (unit is SavedBuilding)
            {
                if (unit.type == GreycapeBase.Key)
                {
                    var dock = def.unitPrefab.GetComponent<GreycapeBase>();
                    return dock && dock.VisualRoot && dock.Berth(0) && dock.Berth(1) && dock.Berth(2);
                }
                var marker = def.unitPrefab.GetComponent<ShoreFacility>();
                return marker && marker.VisualRoot;
            }
            if (SurfaceClass.Find(unit.type) != null) return def.unitPrefab.GetComponent<SurfaceEscort>();
            return def.unitPrefab.GetComponent<Platform.SubmarinePlatform>();
        }

        internal bool Contains(Mission m, SavedUnit u) { return mission == m && pending.Contains(u); }
        internal void Enqueue(Spawner spawner, Mission m, SavedUnit u)
        {
            if (mission != m) pending.Clear();
            mission = m;
            host = spawner;
            pending.Add(u);
            enabled = true;
        }

        private void LateUpdate()
        {
            if (!host || !host.IsServer || mission != MissionManager.CurrentMission) pending.Clear();
            for (int i = pending.Count - 1; i >= 0; --i)
            {
                var unit = pending[i];
                if (!unit.Unit && !Ready(unit)) continue;
                pending.RemoveAt(i);
                if (!unit.Unit) host.SpawnSavedUnit(unit);
            }
            if (pending.Count == 0) enabled = false;
        }
    }
}
