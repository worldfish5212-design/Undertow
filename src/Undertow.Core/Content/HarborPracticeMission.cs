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
    /// <summary>Supplies an original offline mission through the game's normal mission list and JSON loader.</summary>
    public static class HarborPracticeMission
    {
        public const string Title = "Undertow - Harbor Practice";
        internal static string englishMission,chineseMission;
        private static Font chineseFont;
        private static string chineseBriefing;
        private sealed class PickerDescription { internal Text Label; internal bool NativeEnabled; }
        private static readonly ConditionalWeakTable<MissionPicker,PickerDescription> Descriptions=new ConditionalWeakTable<MissionPicker,PickerDescription>();

        internal static void LoadText()
        {
            using(var stream=typeof(HarborPracticeMission).Assembly.GetManifestResourceStream("Undertow.HarborPractice.json"))
            {
                if(stream==null) throw new FileNotFoundException("Embedded Undertow.HarborPractice.json");
                using(var reader=new StreamReader(stream))
                {
                    var source=JObject.Parse(reader.ReadToEnd());
                    var settings=source["missionSettings"];
                    var description=((string)settings["description"]).Split(new[]{"\n\n"},2,StringSplitOptions.None);
                    settings["description"]=description[0];
                    englishMission=source.ToString();
                    chineseBriefing=description.Length==2 ? description[1] : description[0];
                    settings["description"]=chineseBriefing;
                    chineseMission=source.ToString();
                }
            }
        }
        internal static void Install(Harmony harmony)
        {
            LoadText();
            var group=typeof(MissionGroup.ResourceGroup);
            harmony.Patch(AccessTools.Method(group,"GetMissions"),postfix:new HarmonyMethod(typeof(HarborPracticeMission),"AddMission"));
            harmony.Patch(AccessTools.Method(group,"TryGetJson"),prefix:new HarmonyMethod(typeof(HarborPracticeMission),"ReadMission"));
            harmony.Patch(AccessTools.Method(typeof(MissionPicker),"SelectMission"),prefix:new HarmonyMethod(typeof(HarborPracticeMission),"SelectFont"));
            harmony.Patch(AccessTools.Method(typeof(Spawner),"SpawnSavedUnit"),prefix:new HarmonyMethod(typeof(HarborPracticeMission),"WaitForShip"));
        }

        // The game's command-line host can enter its scene before Blueprinter finishes caching its first bundle.
        private static bool WaitForShip(Spawner __instance,SavedUnit __0)
        {
            var ship=__0 as SavedShip;
            if(ship==null) return true;
            var mission=MissionManager.CurrentMission;
            if(mission==null || mission.Name!=Title || !mission.LoadKey.HasValue || mission.LoadKey.Value.Group!=MissionGroup.BuiltIn ||
                mission.ships==null || !mission.ships.Contains(ship) || !__instance.IsServer) return true;
            if(ship.Unit) return false;
            var pending=__instance.GetComponent<HarborSpawnQueue>();
            if(pending && pending.Contains(ship)) return false;
            if(HarborSpawnQueue.Ready(ship)) return true;
            if(!pending) pending=__instance.gameObject.AddComponent<HarborSpawnQueue>();
            pending.WaitFor(__instance,mission,ship);
            return false;
        }

        private static void AddMission(MissionGroup.ResourceGroup __instance,ref IEnumerable<MissionKey> __result)
        {
            if(__instance==MissionGroup.BuiltIn && !__result.Any(x=>x.Name==Title))
                __result=__result.Concat(new[]{new MissionKey(Title,__instance)});
        }

        private static bool ReadMission(MissionGroup.ResourceGroup __instance,MissionKey __0,ref string __1,ref bool __result)
        {
            if(__instance!=MissionGroup.BuiltIn || __0.Group!=__instance || !string.Equals(__0.Key,Title,StringComparison.Ordinal)) return true;
            __1=HelmSettings.Chinese() ? chineseMission : englishMission;
            __result=true;
            return false;
        }

        private static void SelectFont(MissionPicker __instance,MissionKey __0,TextMeshProUGUI ___missionDescription,
            Image ___previewImage,MissionTagList ___missionTagList,Button ___confirmButton)
        {
            if(!___missionDescription) return;
            PickerDescription last;
            if(Descriptions.TryGetValue(__instance,out last))
            {
                if(last.Label && last.Label.gameObject.activeSelf)
                {
                    last.Label.gameObject.SetActive(false);
                    ___missionDescription.enabled=last.NativeEnabled;
                }
            }
            if(__0.Group!=MissionGroup.BuiltIn || __0.Key!=Title || !HelmSettings.Chinese() || !___previewImage ||
                !___missionTagList || !___confirmButton) return;
            if(!chineseFont)
            {
                chineseFont=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","Microsoft JhengHei","Noto Sans CJK SC","PingFang SC","Arial Unicode MS"},26);
            }
            if(!chineseFont) return;
            if(last==null || !last.Label)
            {
                var box=new GameObject("UndertowPracticeDescription",typeof(RectTransform),typeof(LayoutElement)).GetComponent<RectTransform>();
                box.GetComponent<LayoutElement>().ignoreLayout=true;
                box.SetParent(__instance.transform,false);
                box.pivot=new Vector2(0,1);
                var label=box.gameObject.AddComponent<Text>();
                label.font=chineseFont;label.raycastTarget=false;label.color=___missionDescription.color;
                label.alignment=TextAnchor.UpperLeft;label.resizeTextForBestFit=true;
                label.resizeTextMinSize=13;label.resizeTextMaxSize=24;label.fontSize=22;
                label.text=chineseBriefing;
                box.gameObject.AddComponent<HarborBriefingLayout>().Bind(___previewImage.rectTransform,
                    (RectTransform)___missionTagList.transform,(RectTransform)___confirmButton.transform);
                last=new PickerDescription{Label=label};
                Descriptions.Remove(__instance);Descriptions.Add(__instance,last);
            }
            last.NativeEnabled=___missionDescription.enabled;
            ___missionDescription.enabled=false;
            last.Label.gameObject.SetActive(true);
        }
    }

    internal sealed class HarborSpawnQueue : MonoBehaviour
    {
        private readonly List<SavedShip> ships=new List<SavedShip>();
        private Mission mission;
        private Spawner spawner;

        internal bool Contains(SavedShip ship){return mission==MissionManager.CurrentMission && ships.Contains(ship);}
        internal static bool Ready(SavedShip ship)
        {
            UnitDefinition definition;
            return Encyclopedia.Lookup!=null && Encyclopedia.Lookup.TryGetValue(ship.type,out definition) && definition &&
                definition.unitPrefab && definition.unitPrefab.GetComponent<Platform.SubmarinePlatform>();
        }
        internal void WaitFor(Spawner host,Mission active,SavedShip ship)
        {
            if(mission!=active)ships.Clear();
            mission=active;spawner=host;ships.Add(ship);enabled=true;
        }
        private void LateUpdate()
        {
            if(!spawner || !spawner.IsServer || MissionManager.CurrentMission!=mission)ships.Clear();
            for(int i=ships.Count-1;i>=0;i--)
            {
                var ship=ships[i];
                if(!ship.Unit && !Ready(ship))continue;
                ships.RemoveAt(i);
                if(!ship.Unit)spawner.SpawnSavedUnit(ship);
            }
            if(ships.Count==0)enabled=false;
        }
    }

    internal sealed class HarborBriefingLayout : MonoBehaviour
    {
        private RectTransform picture,tags,play,box,frame;
        private readonly Vector3[] corners=new Vector3[4];
        internal void Bind(RectTransform image,RectTransform tagList,RectTransform playButton)
        {
            picture=image;tags=tagList;play=playButton;box=(RectTransform)transform;frame=(RectTransform)box.parent;
            Fit();
        }
        private void LateUpdate(){Fit();}
        private void Fit()
        {
            if(!picture || !tags || !play || !frame)return;
            picture.GetWorldCorners(corners);
            float left=frame.InverseTransformPoint(corners[0]).x,right=frame.InverseTransformPoint(corners[2]).x;
            tags.GetWorldCorners(corners);float top=frame.InverseTransformPoint(corners[0]).y-7f;
            play.GetWorldCorners(corners);float bottom=frame.InverseTransformPoint(corners[2]).y+8f;
            var size=new Vector2(Mathf.Max(1,right-left),Mathf.Max(1,top-bottom));
            box.localPosition=new Vector3(left,top,0);
            if(Mathf.Abs(box.rect.width-size.x)>.1f)box.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,size.x);
            if(Mathf.Abs(box.rect.height-size.y)>.1f)box.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,size.y);
        }
    }
}
