using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Label = UnityEngine.UI.Text;

namespace Undertow.Ocean
{
    public sealed partial class MissionWaterEditor
    {
        private GameObject regionPanel;
        private Button regionsButton, regionBack, previous, nextRegion, create, reshape, remove;
        private readonly Button[] regionSea = new Button[9], regionLayers = new Button[6];
        private Label regionTitle, regionSelection, regionSeaLabel, regionLayerLabel, regionInstruction;
        private Image regionMap;
        private WaterRegionOverlay overlay;
        private MapSettings drawnMap;
        private bool regionMode, regionDirty, regionLanguage, firstCorner;
        private enum EditBounds { None, New, Change }
        private EditBounds editBounds;
        private int selectedRegion = -1, lastRevision = -1;
        private Vector2 corner, hover, extent;
        private string coordinateError;

        private void BuildRegions(RectTransform root)
        {
            var p = Node(root,"RegionPanel",-146,-258,500,487);
            regionPanel=p.gameObject; regionPanel.AddComponent<Image>().color=Background;
            regionTitle=Text(Node(p,"Title",14,4,354,34),21,TextAnchor.MiddleLeft);
            regionBack=MakeButton(p,"Back",387,6,101,29,delegate { ResetRegionEdit();regionMode=false;refresh=true;Draw(); });
            var m=Node(p,"Map",12,40,476,236);
            regionMap=m.gameObject.AddComponent<Image>(); regionMap.color=Color.white;
            m.gameObject.AddComponent<WaterMapClick>().Selected=MapClicked;
            var paint=Node(m,"Boundaries",0,0,0,0);
            paint.anchorMin=Vector2.zero; paint.anchorMax=Vector2.one; paint.offsetMin=paint.offsetMax=Vector2.zero;
            overlay=paint.gameObject.AddComponent<WaterRegionOverlay>(); overlay.raycastTarget=false; overlay.Owner=this;
            previous=MakeButton(p,"Prev",12,284,38,30,delegate { CycleRegion(-1); });
            nextRegion=MakeButton(p,"Next",54,284,38,30,delegate { CycleRegion(1); });
            create=MakeButton(p,"New",103,284,108,30,delegate { BeginRegionEdit(EditBounds.New); });
            reshape=MakeButton(p,"Reshape",216,284,143,30,delegate { BeginRegionEdit(EditBounds.Change); });
            remove=MakeButton(p,"Remove",364,284,124,30,delegate {
                if(MissionWater.RemoveRegion(current,selectedRegion)) selectedRegion=Math.Min(selectedRegion,MissionWater.RegionCount(current)-1);
                ResetRegionEdit();DrawRegions();
            });
            regionSelection=Text(Node(p,"Selection",14,317,474,26),14,TextAnchor.MiddleLeft);
            regionSeaLabel=Text(Node(p,"SeaLabel",14,347,72,30),14,TextAnchor.MiddleLeft);
            for(int i=0;i<regionSea.Length;i++){
                int value=i-2;
                float x=i==0?89:i==1?160:231+(i-2)*37;
                regionSea[i]=MakeButton(p,"Sea_"+value,x,347,i<2?67:33,30,delegate {
                    var s=MissionWater.GetRegion(current,selectedRegion);
                    if(s!=null) MissionWater.SetRegionSelection(current,selectedRegion,value,s.Layer);
                    regionDirty=true;DrawRegions();
                });
            }
            regionLayerLabel=Text(Node(p,"LayerLabel",14,389,72,31),14,TextAnchor.MiddleLeft);
            for(int i=0;i<regionLayers.Length;i++){
                int value=Layers[i];
                regionLayers[i]=MakeButton(p,"Layer_"+value,89+i*67,389,63,30,delegate {
                    var s=MissionWater.GetRegion(current,selectedRegion);
                    if(s!=null) MissionWater.SetRegionSelection(current,selectedRegion,s.Sea,value);
                    regionDirty=true;DrawRegions();
                });
            }
            regionInstruction=Text(Node(p,"Status",14,432,471,49),14,TextAnchor.UpperLeft);
            regionPanel.SetActive(false);
        }

        private void ResetRegionEdit()
        {
            editBounds=EditBounds.None;firstCorner=false;coordinateError=null;regionDirty=true;
        }

        private void BeginRegionEdit(EditBounds mode)
        {
            bool cancel=editBounds==mode;
            ResetRegionEdit();
            if(!cancel) editBounds=mode;
            DrawRegions();
        }

        private void CycleRegion(int dir)
        {
            int count=MissionWater.RegionCount(current);
            if(count<1) return;
            selectedRegion=selectedRegion<0?(dir>0?0:count-1):(selectedRegion+dir+count)%count;
            ResetRegionEdit();DrawRegions();
        }

        private Vector2 GlobalAt(Vector2 uv)
        {
            return new Vector2((uv.x-.5f)*extent.x,(uv.y-.5f)*extent.y);
        }

        private Vector2 NormalizedAt(double x, double z)
        {
            return new Vector2((float)(x/extent.x)+.5f,(float)(z/extent.y)+.5f);
        }

        private void MapClicked(Vector2 uv)
        {
            if(!open || !regionMode || !drawnMap || current==null) return;
            var at=GlobalAt(uv); coordinateError=null;
            if(editBounds==EditBounds.None) selectedRegion=MissionWater.RegionAt(current,at.x,at.y);
            else if(!firstCorner) {corner=hover=uv;firstCorner=true;}
            else
            {
                var a=GlobalAt(corner);
                if(a.x==at.x || a.y==at.y) coordinateError=T("请选宽和高均非零的矩形。","Choose a rectangle with nonzero width and height.");
                else
                {
                    if(editBounds==EditBounds.New) selectedRegion=MissionWater.AddRegion(current,a.x,a.y,at.x,at.y);
                    else MissionWater.SetRegionBounds(current,selectedRegion,a.x,a.y,at.x,at.y);
                    ResetRegionEdit();
                }
            }
            regionDirty=true;DrawRegions();
        }

        private void DrawRegions()
        {
            var level=NetworkSceneSingleton<LevelInfo>.i;
            var map=level?level.LoadedMapSettings:null;
            if(map!=drawnMap || (map && extent!=map.MapSize)){
                drawnMap=map;extent=map?map.MapSize:Vector2.zero; regionDirty=true;
                regionMap.sprite=map?map.MapImage:null;
                regionMap.color=regionMap.sprite?Color.white:new Color(.11f,.22f,.27f);
                if(extent.x>0 && extent.y>0){
                    float scale=Mathf.Min(476f/extent.x,236f/extent.y);
                    var size=extent*scale;
                    regionMap.rectTransform.sizeDelta=size;
                    regionMap.rectTransform.anchoredPosition=new Vector2(12+(476-size.x)*.5f,-40-(236-size.y)*.5f);
                }
            }
            if(firstCorner){
                Vector2 local; var rt=regionMap.rectTransform;
                if(RectTransformUtility.ScreenPointToLocalPointInRectangle(rt,Input.mousePosition,null,out local)){
                    var uv=Rect.PointToNormalized(rt.rect,local);
                    if(uv!=hover){hover=uv;overlay.SetVerticesDirty();}
                }
            }
            bool chinese=Undertow.Helm.HelmSettings.Chinese();
            int revision=MissionWater.RegionRevision(current);
            if(!regionDirty && revision==lastRevision && chinese==regionLanguage) return;
            regionDirty=false;lastRevision=revision;regionLanguage=chinese;
            int count=MissionWater.RegionCount(current);
            if(selectedRegion>=count) selectedRegion=count-1;
            var selected=MissionWater.GetRegion(current,selectedRegion);
            string err=MissionWater.ReadError(current)??MissionWater.SaveError(current);
            bool editable=MissionWater.ReadError(current)==null && drawnMap && extent.x>0 && extent.y>0;
            regionTitle.text=T("任务水域分区","Mission water regions");
            Caption(regionBack,T("返回","Back"));Caption(previous,"‹");Caption(nextRegion,"›");
            Caption(create,editBounds==EditBounds.New?T("取消","Cancel"):T("新增分区","Add region"));
            Caption(reshape,editBounds==EditBounds.Change?T("取消","Cancel"):T("重画范围","Redraw bounds"));
            Caption(remove,T("删除分区","Delete region"));
            previous.interactable=nextRegion.interactable=count>0;
            create.interactable=editable; reshape.interactable=remove.interactable=editable && selected!=null;
            regionSelection.text=selected==null?T("未选择分区","No region selected"):
                string.Format(CultureInfo.InvariantCulture,T("分区 {0}/{1}　X {2:0}…{3:0}　Z {4:0}…{5:0} 米","Region {0}/{1}    X {2:0}…{3:0}    Z {4:0}…{5:0} m"),
                    selectedRegion+1,count,selected.West,selected.East,selected.South,selected.North);
            regionSeaLabel.text=T("海况","Sea state");regionLayerLabel.text=T("层深 (米)","Layer (m)");
            for(int i=0;i<regionSea.Length;i++){
                Caption(regionSea[i],i==0?T("全图","Global"):i==1?T("天气","Weather"):(i-2).ToString());
                regionSea[i].interactable=editable && selected!=null;
                regionSea[i].image.color=selected!=null && selected.Sea==i-2?Selected:Normal;
            }
            for(int i=0;i<regionLayers.Length;i++){
                Caption(regionLayers[i],i==0?T("全图","Global"):i==1?T("无","None"):Layers[i].ToString());
                regionLayers[i].interactable=editable && selected!=null;
                regionLayers[i].image.color=selected!=null && selected.Layer==Layers[i]?Selected:Normal;
            }
            regionInstruction.text=err??coordinateError??(!editable?T("等待原版地图加载。","Waiting for the native map."):
                editBounds==EditBounds.None?T("点地图选择分区。重叠处取序号最大的分区；全图设置用于继承项和区外。","Click the map to select. At overlaps the last region wins. Global settings apply outside regions and to inherited fields."):
                firstCorner?T("在图上点另一对角以完成矩形。","Click the opposite corner to finish the rectangle."):
                    T("在图上点矩形的第一个角。","Click the first corner on the map."));
            overlay.SetVerticesDirty();
        }

        internal void PaintRegions(VertexHelper vh, Rect rect)
        {
            if(current==null || extent.x<=0f || extent.y<=0f)return;
            int count=MissionWater.RegionCount(current);
            for(int i=0;i<count;i++){
                var r=MissionWater.GetRegion(current,i);
                if(i!=selectedRegion) WaterRegionOverlay.Box(vh,rect,NormalizedAt(r.West,r.South),NormalizedAt(r.East,r.North),false);
            }
            var sel=MissionWater.GetRegion(current,selectedRegion);
            if(sel!=null) WaterRegionOverlay.Box(vh,rect,NormalizedAt(sel.West,sel.South),NormalizedAt(sel.East,sel.North),true);
            if(firstCorner) WaterRegionOverlay.Box(vh,rect,corner,hover,true);
        }
    }

    public sealed class WaterMapClick : MonoBehaviour, IPointerClickHandler
    {
        internal Action<Vector2> Selected;
        public void OnPointerClick(PointerEventData e)
        {
            if(e.button!=PointerEventData.InputButton.Left || Selected==null)return;
            var rt=(RectTransform)transform;
            Vector2 local;
            if(RectTransformUtility.ScreenPointToLocalPointInRectangle(rt,e.position,e.pressEventCamera,out local))
                Selected(Rect.PointToNormalized(rt.rect,local));
        }
    }

    public sealed class WaterRegionOverlay : MaskableGraphic
    {
        internal MissionWaterEditor Owner;
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if(Owner) Owner.PaintRegions(vh,rectTransform.rect);
        }

        internal static void Box(VertexHelper vh, Rect rect, Vector2 a, Vector2 b, bool focus)
        {
            var lo=Vector2.Min(a,b);var hi=Vector2.Max(a,b);
            if(hi.x<0 || hi.y<0 || lo.x>1 || lo.y>1) return;
            lo=Rect.NormalizedToPoint(rect,Vector2.Max(Vector2.zero,lo));
            hi=Rect.NormalizedToPoint(rect,Vector2.Min(Vector2.one,hi));
            var line=focus?new Color(1f,.83f,.3f,1):new Color(.23f,.92f,.94f,.95f);
            var fill=line;fill.a=focus?.19f:.1f;
            Quad(vh,lo.x,lo.y,hi.x,hi.y,fill);
            float w=focus?2:1;
            Quad(vh,lo.x,lo.y,hi.x,lo.y+w,line);Quad(vh,lo.x,hi.y-w,hi.x,hi.y,line);
            Quad(vh,lo.x,lo.y,lo.x+w,hi.y,line);Quad(vh,hi.x-w,lo.y,hi.x,hi.y,line);
        }

        private static void Quad(VertexHelper vh,float x0,float y0,float x1,float y1,Color col)
        {
            int n=vh.currentVertCount;
            vh.AddVert(new Vector3(x0,y0),col,Vector2.zero);vh.AddVert(new Vector3(x0,y1),col,Vector2.zero);
            vh.AddVert(new Vector3(x1,y1),col,Vector2.zero);vh.AddVert(new Vector3(x1,y0),col,Vector2.zero);
            vh.AddTriangle(n,n+1,n+2);vh.AddTriangle(n,n+2,n+3);
        }
    }
}
