using System;
using NuclearOption.SavedMission;
using Undertow.Display;
using Undertow.Helm;
using UnityEngine;
using UnityEngine.UI;
using Label = UnityEngine.UI.Text;

namespace Undertow.Ocean
{
    /// <summary>Editor-only native UI buttons use the same event system as the game's editor.</summary>
    public sealed partial class MissionWaterEditor : MonoBehaviour
    {
        private static readonly int[] Layers = { -1, 0, 40, 80, 120, 160 };
        private static readonly Color Background = new Color(.08f,.12f,.15f,.98f);
        private static readonly Color Normal = new Color(.15f,.22f,.26f,1f);
        private static readonly Color Selected = new Color(.12f,.43f,.47f,1f);
        private GameObject canvas, panel;
        private Button launcher, close;
        private readonly Button[] sea = new Button[8], layers = new Button[6];
        private static Font uiFont;
        private Label title, seaLabel, layerLabel, message;
        private RawImage icon;
        private Mission current;
        private bool open, refresh=true, lastLanguage;
        private int lastSea=-9, lastLayer=-9, lastWeather=-9;
        private string lastError;

        private static string T(string zh, string en) { return HelmSettings.Chinese() ? zh : en; }

        private static RectTransform Node(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0,1);
            rt.anchoredPosition = new Vector2(x,-y);
            rt.sizeDelta = new Vector2(w,h);
            return rt;
        }

        private static Label Text(RectTransform rt, int size, TextAnchor alignment)
        {
            if(!uiFont) uiFont=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","Noto Sans CJK SC","PingFang SC","Arial Unicode MS","Arial"},18);
            var t=rt.gameObject.AddComponent<Label>();
            t.font=uiFont;
            t.fontSize=size;
            t.color=Color.white;
            t.alignment=alignment;
            t.horizontalOverflow=HorizontalWrapMode.Wrap;
            t.raycastTarget=false;
            return t;
        }

        private static Button MakeButton(Transform parent, string key, float x, float y, float w,float h,
            UnityEngine.Events.UnityAction action)
        {
            var rt=Node(parent,key,x,y,w,h);
            var bg=rt.gameObject.AddComponent<Image>();
            bg.color=Normal;
            var b=rt.gameObject.AddComponent<Button>();
            b.targetGraphic=bg;
            b.onClick.AddListener(action);
            Text(Node(rt,"Text",2,0,w-4,h),16,TextAnchor.MiddleCenter);
            return b;
        }

        private static void Caption(Button b,string value)
        {
            var t=b.GetComponentInChildren<Label>(true);
            if(t.text!=value) t.text=value;
        }

        private void Build()
        {
            canvas=new GameObject("UndertowMissionWaterCanvas",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
            DontDestroyOnLoad(canvas);
            var c=canvas.GetComponent<Canvas>();
            c.renderMode=RenderMode.ScreenSpaceOverlay;
            c.sortingOrder=20000;
            var scale=canvas.GetComponent<CanvasScaler>();
            scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scale.referenceResolution=new Vector2(1280,720);
            scale.matchWidthOrHeight=.5f;
            var root=Node(canvas.transform,"Tools",0,0,354,272);
            root.anchorMin=root.anchorMax=root.pivot=new Vector2(1,0);
            root.anchoredPosition=new Vector2(-16,40);
            launcher=MakeButton(root,"Open",192,234,162,38,delegate { open=!open; if(!open){regionMode=false;ResetRegionEdit();} Draw(); });
            var image=Node(launcher.transform,"WaterIcon",5,3,32,32);
            icon=image.gameObject.AddComponent<RawImage>(); icon.raycastTarget=false;
            var pt=Node(root,"Panel",0,0,354,229);
            panel=pt.gameObject; panel.AddComponent<Image>().color=Background;
            title=Text(Node(pt,"Title",14,6,280,35),22,TextAnchor.MiddleLeft);
            close=MakeButton(pt,"Close",299,8,45,29,delegate {open=false; Draw();});
            seaLabel=Text(Node(pt,"SeaLabel",14,46,327,25),16,TextAnchor.MiddleLeft);
            for(int i=0;i<sea.Length;i++){
                int value=i-1;
                sea[i]=MakeButton(pt,"Sea_"+value,12+(i==0?0:77+(i-1)*36),75,i==0?72:32,31,
                    delegate {ChangeSea(value);});
            }
            layerLabel=Text(Node(pt,"LayerLabel",14,118,327,25),16,TextAnchor.MiddleLeft);
            for(int i=0;i<layers.Length;i++){
                int value=Layers[i];
                layers[i]=MakeButton(pt,"Layer_"+value,12+i*55,147,51,32,delegate {ChangeLayer(value);});
            }
            message=Text(Node(pt,"Status",13,185,208,40),13,TextAnchor.MiddleLeft);
            regionsButton=MakeButton(pt,"Regions",229,189,113,31,delegate { regionMode=true; regionDirty=true; Draw(); });
            BuildRegions(root);
        }

        private void OnDestroy()
        {
            if(canvas) Destroy(canvas);
        }

        private void ChangeSea(int value)
        {
            int unused,layer; MissionWater.GetSelection(current,out unused,out layer);
            MissionWater.SetSelection(current,value,layer);Draw();
        }

        private void ChangeLayer(int value)
        {
            int selected,unused; MissionWater.GetSelection(current,out selected,out unused);
            MissionWater.SetSelection(current,selected,value);Draw();
        }

        private void Update()
        {
            var m=GameManager.gameState==GameState.Editor ? MissionManager.CurrentMission : null;
            if(m==null || m==Mission.NullMission) {
                current=null;open=false;regionMode=false;
                if(canvas && canvas.activeSelf) canvas.SetActive(false);
                return;
            }
            if(!canvas) Build();
            if(!canvas.activeSelf) canvas.SetActive(true);
            if(!ReferenceEquals(current,m)){current=m;open=false;regionMode=false;selectedRegion=-1;ResetRegionEdit();refresh=true;}
            Draw();
        }

        private void Draw()
        {
            if(!canvas || current==null) return;
            bool chinese=HelmSettings.Chinese();
            if(lastLanguage!=chinese) {lastLanguage=chinese;refresh=true;}
            if(refresh){
                Caption(launcher,T("水下环境","Water settings"));
                icon.texture=ServiceArt.Water;icon.enabled=icon.texture;
                var label=launcher.transform.Find("Text") as RectTransform;
                label.anchoredPosition=new Vector2(icon.enabled?33:2,0);
                label.sizeDelta=new Vector2(icon.enabled?126:158,38);
            }
            bool globals = open && !regionMode;
            if(panel.activeSelf!=globals) { panel.SetActive(globals);refresh=true; }
            if(regionPanel.activeSelf!=(open && regionMode)) { regionPanel.SetActive(open && regionMode);regionDirty=true; }
            if(open && regionMode){DrawRegions();refresh=false;return;}
            if(!open){refresh=false;return;}
            int selected,layer;MissionWater.GetSelection(current,out selected,out layer);
            int actual=MissionWater.SeaFor(current,3,false);
            string readError=MissionWater.ReadError(current);
            string error=readError??MissionWater.SaveError(current);
            if(!refresh && lastSea==selected && lastLayer==layer && lastWeather==actual && lastError==error) return;
            refresh=false;lastSea=selected;lastLayer=layer;lastWeather=actual;lastError=error;
            title.text=T("任务水下环境","Mission water");
            Caption(close,"×");
            Caption(regionsButton,T("地图分区","Map regions"));
            seaLabel.text=T("海况","Sea state")+(selected==MissionWater.Weather?"  ·  "+actual:"");
            layerLabel.text=T("跃层深度（米）","Thermal layer (m)");
            for(int i=0;i<sea.Length;i++){
                Caption(sea[i],i==0?T("随天气","Weather"):(i-1).ToString());
                sea[i].image.color=selected==i-1?Selected:Normal;
                sea[i].interactable=readError==null;
            }
            for(int i=0;i<layers.Length;i++){
                int value=Layers[i];
                Caption(layers[i],i==0?T("默认","Default"):i==1?T("无","None"):value.ToString());
                layers[i].image.color=layer==value?Selected:Normal;
                layers[i].interactable=readError==null;
            }
            message.text=error??T("使用编辑器的「保存任务」写入设置。","Use Save Mission in the editor to save these settings.");
        }
    }
}
