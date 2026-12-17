using HarmonyLib;
using TMPro;
using Undertow.Acoustics;
using Undertow.Helm;
using Undertow.Content;
using UnityEngine;

namespace Undertow.Display
{
    /// <summary>
    /// The sonobuoy purchase note of the native aircraft loadout menu (Pass 3A-1). The floating IMGUI price box that used
    /// to be painted over the menu overlapped the game's own loadout dropdowns and is gone: the note is appended to the
    /// stock info text instead when a sonobuoy pack, the UT_BuoyRack or an ASW airframe is inspected. Buoys are picked
    /// and paid up front in the "Sonobuoy chutes" loadout slot and restocked on re-arm; a drop in the air costs nothing.
    /// </summary>
    public sealed class BuoyServiceMenu : MonoBehaviour
    {
        /// <summary>How many times the purchase note was appended to the native info text.</summary>
        public int PriceDraws { get; private set; }

        /// <summary>The old floating price box: never painted any more (it overlapped the native loadout dropdowns).</summary>
        public bool PricesVisible
        {
            get { return false; }
        }

        public static void Install()
        {
            var patcher = new Harmony(UndertowPlugin.Id + ".buoy-prices");
            patcher.Patch(AccessTools.Method(typeof(AircraftSelectionMenu), "Initialize"), postfix: new HarmonyMethod(typeof(BuoyServiceMenu), "Attach"));
            patcher.Patch(AccessTools.Method(typeof(AircraftSelectionMenu), "DisplayInfo", new[] { typeof(WeaponInfo) }),
                postfix: new HarmonyMethod(typeof(BuoyServiceMenu), "ShowPrices"));
        }

        private static void Attach(AircraftSelectionMenu __instance)
        {
            if (!__instance.GetComponent<BuoyServiceMenu>()) __instance.gameObject.AddComponent<BuoyServiceMenu>();
        }

        internal static string Prices()
        {
            return "SB-P " + BuoyIssue.PriceText(BuoyType.Passive) + "   SB-A " + BuoyIssue.PriceText(BuoyType.Active) +
                   "   SB-T " + BuoyIssue.PriceText(BuoyType.Bathy);
        }

        private static void ShowPrices(AircraftSelectionMenu __instance, WeaponInfo __0, TMP_Text ___info)
        {
            if (!___info) return;
            bool zh = HelmSettings.Chinese();
            string head = null;
            if (__0)
            {
                WeaponMount mount = null;
                if (Encyclopedia.WeaponLookup != null)
                    foreach (var pair in Encyclopedia.WeaponLookup)
                        if (pair.Value && pair.Value.info == __0) { mount = pair.Value; break; }
                if (!mount) return;
                BuoyPack pack = BuoyPacks.For(mount.jsonKey);
                if (pack != null)
                    head = pack.Name + "  " + BuoyIssue.FormatPrice(pack.Price) + "  (" + pack.Passive + "P/" + pack.Active + "A/" + pack.Bathy + "T)";
                else if (mount.jsonKey == AswCatalogue.BuoyRack20)
                    head = zh ? "浮标挂架：挂架硬件费另计。" : "Buoy rack: rack hardware priced separately.";
                else return;
            }
            else
            {
                AircraftDefinition selected = __instance.GetSelectedType();
                if (!selected || selected.jsonKey!=VentralBuoyBay.AircraftKey && AswCatalogue.For(selected.jsonKey) == null) return;
            }
            string note = zh ? "浮标在「" + BuoyPacks.SetName + "」挂载槽选购并预先付款，返场补给时补充；空中投放不再逐枚收费。" :
                               "Sonobuoys are picked and paid up front in the \"" + BuoyPacks.SetName +
                               "\" loadout slot and restocked on rearm; no per-drop fee in the air.";
            // The stock method replaces the text on every inspection, including a change back to another mount.
            var aircraft=__instance.GetSelectedType();
            if(aircraft && aircraft.jsonKey==VentralBuoyBay.AircraftKey)
                note=zh?"机腹发射舱装载 20 枚同型浮标。地图选择深度，武器轮选择浮标，空格投放。":
                    "Ventral bay · 20 buoys. Choose depth on the map, select SB-P or SB-A on the wheel and press Space.";
            ___info.text += "\n" + (head != null ? head + "\n" : "") + Prices() + "\n" + note;
            var panel = __instance.GetComponent<BuoyServiceMenu>();
            if (panel) panel.PriceDraws++;
        }
    }
}
