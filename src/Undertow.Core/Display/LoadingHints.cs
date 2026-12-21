using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Undertow.Helm;
using UnityEngine;
using Label = UnityEngine.UI.Text;

namespace Undertow.Display
{
    /// <summary>Extra entries in the stock loading screen's own shuffled and paged list.</summary>
    public static class LoadingHints
    {
        // The stock CSV reader assigns strictly positive IDs. The list index is separate from its ID.
        private const int FirstId = -198417000;
        internal static readonly string[,] Tips = {
            { "在任务编辑器的建筑目录中选择灰岬潜艇基地。放置时，将三个泊位朝向开阔水面。",
              "Select Greycape Submarine Base in the mission editor's building list. Face its three berths toward open water." },
            { "购买潜艇时，先在「潜艇船坞」选择本方灰岬基地，再选择艇型查看报价。",
              "To buy a submarine, open Submarine dock, select a friendly Greycape base, then select a hull to see its quote." },
            { "在艇长台按 K 可以打开或收起艇上库存。这是默认按键。",
              "At the helm, press K to open or close the boat's inventory. K is the default binding." },
            { "在任务编辑器打开「水下环境」和「地图分区」。选择「新增分区」，点击矩形的两个对角，然后保存任务。",
              "In the mission editor, open Water settings, then Map regions. Choose Add region, click two opposite corners and save the mission." }
        };
        private static readonly FieldInfo Rows = AccessTools.Field(typeof(HintsTipsDisplay), "listHints");
        private static readonly Type Entry = typeof(HintsTipsDisplay).GetNestedType("HintTip", BindingFlags.NonPublic);
        private static readonly FieldInfo Id = Entry == null ? null : Entry.GetField("id");
        private static readonly FieldInfo Title = Entry == null ? null : Entry.GetField("type");
        private static readonly FieldInfo Body = Entry == null ? null : Entry.GetField("text");
        private static bool installed;

        internal static void Install(Harmony harmony)
        {
            if (installed) return;
            if (Rows == null || Id == null || Title == null || Body == null)
                throw new MissingMemberException("Cannot locate the native loading-hint entry.");
            harmony.Patch(AccessTools.Method(typeof(HintsTipsDisplay), "ReadHints"),
                postfix: new HarmonyMethod(typeof(LoadingHints), "AfterRead"));
            harmony.Patch(AccessTools.Method(typeof(HintsTipsDisplay), "DisplayHint"),
                prefix: new HarmonyMethod(typeof(LoadingHints), "BeforeDisplay"));
            installed = true;
            foreach (var display in Resources.FindObjectsOfTypeAll<HintsTipsDisplay>())
                if (display.gameObject.scene.IsValid()) Register(display);
        }

        private static void AfterRead(HintsTipsDisplay __instance) { Register(__instance); }
        private static IList List(HintsTipsDisplay display) { return display ? Rows.GetValue(display) as IList : null; }

        public static int CountRegistered(HintsTipsDisplay display)
        {
            var rows = List(display);
            int count = 0;
            if (rows != null) foreach (object row in rows) if (OurIndex(row) >= 0) count++;
            return count;
        }

        private static int OurIndex(object row)
        {
            int id = (int)Id.GetValue(row);
            return id >= FirstId && id < FirstId + Tips.GetLength(0) ? id - FirstId : -1;
        }

        public static void Register(HintsTipsDisplay display)
        {
            var rows = List(display);
            if (rows == null || rows.Count == 0) return; // The native CSV has not been read on this instance yet.
            var present = new bool[Tips.GetLength(0)];
            foreach (object row in rows) {
                int index = OurIndex(row);
                if (index >= 0) present[index] = true;
            }
            bool chinese = HelmSettings.Chinese();
            for (int i = 0; i < present.Length; i++) {
                if (present[i]) continue;
                object entry = Activator.CreateInstance(Entry);
                Id.SetValue(entry, FirstId + i);
                SetLanguage(entry, i, chinese);
                rows.Add(entry);
            }
        }

        private static void SetLanguage(object entry, int index, bool chinese)
        {
            Title.SetValue(entry, chinese ? "暗流" : "UNDERTOW");
            Body.SetValue(entry, Tips[index, chinese ? 0 : 1]);
        }

        private static void BeforeDisplay(HintsTipsDisplay __instance, int index)
        {
            var rows = List(__instance);
            if (rows == null || index < 0 || index >= rows.Count) return;
            object entry = rows[index];
            int tip = OurIndex(entry);
            RestoreFonts(__instance);
            if (tip < 0) return;
            bool chinese = HelmSettings.Chinese();
            SetLanguage(entry, tip, chinese);
            rows[index] = entry; // HintTip is a value type.
            if (chinese) ShowChineseFonts(__instance, Tips[tip, 0]);
        }

        private sealed class NativeFonts { internal Font Title, Body; }
        private static readonly ConditionalWeakTable<HintsTipsDisplay, NativeFonts> Changed =
            new ConditionalWeakTable<HintsTipsDisplay, NativeFonts>();
        private static Font fallback;

        private static void RestoreFonts(HintsTipsDisplay display)
        {
            NativeFonts original;
            if (!Changed.TryGetValue(display, out original)) return;
            if (display.hintType && display.hintType.font == fallback) display.hintType.font = original.Title;
            if (display.hintText && display.hintText.font == fallback) display.hintText.font = original.Body;
            Changed.Remove(display);
        }

        private static bool MissingGlyphs(Label label, string text)
        {
            if (!label || !label.font) return false;
            if (label.font.dynamic) label.font.RequestCharactersInTexture(text, label.fontSize, label.fontStyle);
            foreach (char c in text) if (c > 127 && !label.font.HasCharacter(c)) return true;
            return false;
        }

        private static void ShowChineseFonts(HintsTipsDisplay display, string text)
        {
            bool title = MissingGlyphs(display.hintType, "暗流");
            bool body = MissingGlyphs(display.hintText, text);
            if (!title && !body) return;
            if (!fallback) fallback = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei", "Microsoft JhengHei", "Noto Sans CJK SC", "PingFang SC", "Arial Unicode MS" }, 36);
            if (!fallback || !display.hintType || !display.hintText) return;
            Changed.Add(display, new NativeFonts { Title = display.hintType.font, Body = display.hintText.font });
            if (title) display.hintType.font = fallback;
            if (body) display.hintText.font = fallback;
        }
    }
}
