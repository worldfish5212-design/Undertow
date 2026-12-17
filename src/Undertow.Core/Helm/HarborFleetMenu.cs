using System;
using System.Globalization;
using System.Linq;
using NuclearOption.Networking;
using Undertow.Content;
using Undertow.Stores;
using UnityEngine;
using UnityEngine.UI;

namespace Undertow.Helm
{
    public sealed partial class HarborFleetMenu : MonoBehaviour
    {
        public static HarborFleetMenu Instance { get; private set; }
        public bool PanelOpen { get; private set; }
        private Player payer;
        private FleetRecord owned;
        private GreycapeBase[] ports = new GreycapeBase[0];
        private GreycapeBase selectedPort;
        private string status, readError;
        private Rect window;
        private Vector2 scroll, portScroll;
        private GameObject blocker;
        private GUIStyle heading;

        private static string T(string zh, string en) { return HelmSettings.Chinese() ? zh : en; }
        private static string Money(float millions) { return "$" + millions.ToString("0.###", CultureInfo.InvariantCulture) + "m"; }
        private void Awake() { Instance = this; }
        private void OnDestroy() { if (Instance == this) Instance = null; }

        private static bool Local(out Player player)
        {
            player = null;
            return (GameManager.gameState == GameState.SinglePlayer || GameManager.gameState==GameState.Multiplayer) && GameManager.GetLocalPlayer(out player) &&
                player && (player.IsServer || (HelmStation.Instance && HelmStation.Instance.Network.FleetSupported())) && player.HQ && !player.Aircraft && !player.AircraftSpawnPending && !player.PilotDismounted;
        }

        public bool Open()
        {
            Player local;
            if (!Local(out local)) return false;
            var helm = HelmStation.Instance;
            if (helm && helm.Active)
            {
                var harbor = HarborStation.Instance;
                if (!harbor || !harbor.PanelOpen || harbor.RefreshDraft() != HarborResult.Ready ||
                    !(harbor.CurrentFacility is GreycapeBase)) return false;
                selectedPort = (GreycapeBase)harbor.CurrentFacility;
                harbor.Close();
            }
            payer = local;
            PanelOpen = true;
            status = null;
            scroll = portScroll = Vector2.zero;
            Refresh();
            SetBlocker(true);
            return true;
        }

        public void Refresh()
        {
            ResetQuote();
            readError = null;
            owned = null;
            if (!payer) return;
            if (!payer.IsServer) RequestFleet(FleetAction.Status);
            else try { FleetRegistry.TryGet(FleetRegistry.OwnerKey(payer), out owned); }
            catch (Exception ex) { readError = T("无法读取船籍，请检查存档。", "Could not read the fleet register. Check the save.") + " " + ex.Message; }
            if (owned != null && owned.Hull == Boss.K99BManifest.Key) owned = null;
            ports = FindObjectsByType<GreycapeBase>(UnityEngine.FindObjectsSortMode.InstanceID).Where(p => p.Operational && p.Native.NetworkHQ == payer.HQ)
                .OrderBy(p => p.Native.NetworkUniqueName, StringComparer.Ordinal).ThenBy(p => p.GetInstanceID()).ToArray();
            if (!selectedPort || !ports.Contains(selectedPort))
                selectedPort = (owned == null ? null : ports.FirstOrDefault(p => p.Native.NetworkUniqueName == owned.Harbor)) ??
                    ports.FirstOrDefault();
        }

        public void Close()
        {
            PanelOpen = false;
            payer = null;
            owned = null;
            selectedPort = null;
            remoteTicket=0; remoteVessel=0; takingRemoteHelm=false;
            ResetQuote();
            SetBlocker(false);
        }

        // Consume raycasts before they reach the game's deployment buttons behind the IMGUI window.
        private void SetBlocker(bool active)
        {
            if (!blocker && active)
            {
                blocker = new GameObject("Undertow fleet modal input", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
                blocker.transform.SetParent(transform, false);
                var canvas = blocker.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = short.MaxValue;
                var cover = new GameObject("Input area", typeof(RectTransform), typeof(Image));
                var rect = (RectTransform)cover.transform;
                rect.SetParent(blocker.transform, false);
                rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                cover.GetComponent<Image>().color = Color.clear;
            }
            if (blocker) blocker.SetActive(active);
        }

        private void Update()
        {
            if (!PanelOpen) return;
            Player local;
            if (!Local(out local) || local != payer || Input.GetKeyDown(KeyCode.Escape)) Close();
            else if (!payer.IsServer) UpdateRemote();
        }

        private void OnGUI()
        {
            Player local;
            if (!Local(out local)) return;
            if (!PanelOpen)
            {
                if (HelmStation.Instance && (HelmStation.Instance.Active || HelmStation.Instance.PickerOpen)) return;
                Rect launcher = new Rect(8, Mathf.Max(4, Screen.height - 88), 148, 32);
                if (GUI.Button(launcher, "     " + T("潜艇船坞", "Submarine dock"))) Open();
                if (Display.ServiceArt.Harbor) GUI.DrawTexture(new Rect(launcher.x+6,launcher.y+5,22,22), Display.ServiceArt.Harbor);
                return;
            }
            float w = Mathf.Min(600, Screen.width - 12), h = Mathf.Min(490, Screen.height - 12);
            window = new Rect((Screen.width - w) * .5f, (Screen.height - h) * .5f, w, h);
            int depth = GUI.depth;
            GUI.depth = -1020;
            try { GUI.ModalWindow(GetInstanceID(), window, DrawWindow, GUIContent.none, GUIStyle.none); }
            finally { GUI.depth = depth; }
        }

        private void DrawWindow(int id)
        {
            // Ignore legacy saved and remote flagship records in every dock.
            if (owned != null && owned.Hull == Boss.K99BManifest.Key) owned = null;
            if (quote != null && quote.Hull == Boss.K99BManifest.Key) ResetQuote();
            var tint = GUI.color;
            GUI.color = new Color(.18f, .38f, .40f);
            GUI.DrawTexture(new Rect(0, 0, window.width, window.height), Texture2D.whiteTexture);
            GUI.color = new Color(.035f, .075f, .095f);
            GUI.DrawTexture(new Rect(1, 1, window.width - 2, window.height - 2), Texture2D.whiteTexture);
            GUI.color = tint;
            GUILayout.BeginArea(new Rect(12, 8, window.width - 24, window.height - 16));
            GUILayout.BeginHorizontal();
            if (Display.ServiceArt.Harbor) GUILayout.Label(Display.ServiceArt.Harbor, GUILayout.Width(32), GUILayout.Height(32));
            if (heading == null) heading = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
            GUILayout.Label(T("潜艇船坞", "Submarine dock"), heading);
            GUILayout.FlexibleSpace();
            GUI.enabled = !confirmingSale && remoteTicket == 0 && remoteVessel == 0;
            if (GUILayout.Button(T("刷新", "Refresh"), GUILayout.Width(62))) Refresh();
            GUI.enabled = true;
            if (GUILayout.Button(T("关闭", "Close"), GUILayout.Width(62))) { Close(); GUIUtility.ExitGUI(); }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("个人可用资金  ", "Personal balance  ") + Money(payer.Allocation));
            GUILayout.FlexibleSpace();
            GUILayout.Label(T("当前军衔 ", "Rank ") + payer.PlayerRank);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            GUILayout.BeginVertical(GUILayout.Width(Screen.height <= 400 ? 150 : 176));
            GUILayout.Label(T("友方基地", "Friendly base"));
            portScroll = GUILayout.BeginScrollView(portScroll);
            GUI.enabled = !confirmingSale;
            foreach (var site in ports)
            {
                if (!site || !site.Native) continue;
                string name = site.Native.NetworkUniqueName;
                if (GUILayout.Toggle(site == selectedPort, name, GUI.skin.button) && selectedPort != site)
                { selectedPort = site; ResetQuote(); scroll=Vector2.zero; status=null; }
            }
            GUI.enabled = true;
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            GUILayout.Space(8);
            GUILayout.BeginVertical();
            scroll = GUILayout.BeginScrollView(scroll);
            if (readError != null) GUILayout.Label(readError);
            else if (!selectedPort && owned == null) GUILayout.Label(T("当前任务没有可用的友方灰岬基地。", "This mission has no operational friendly Greycape base."));
            else if (!payer.IsServer && (remoteTicket!=0 || remoteVessel!=0)) GUILayout.Label(T("正在同步船籍…","Synchronizing with the shipyard…"));
            else DrawFleet();
            GUILayout.EndScrollView();
            if (quote != null) DrawBill();
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(status)) GUILayout.Label(status);
            GUILayout.EndArea();
        }
    }
}
