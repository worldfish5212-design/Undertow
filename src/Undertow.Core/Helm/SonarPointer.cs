using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace Undertow.Helm
{
    // A transparent graphic over precisely the displayed instrument receives the game's
    // normal pointer events before any covered world/UI controls.
    internal sealed class SonarPointer : MonoBehaviour,IPointerClickHandler,IScrollHandler
    {
        private HelmSonar owner;
        private RectTransform area;
        internal static SonarPointer Create(HelmStation station,HelmSonar owner)
        {
            var root=new GameObject("UT_HelmSonarInput",typeof(Canvas),typeof(GraphicRaycaster));
            root.transform.SetParent(station.transform,false);
            var c=root.GetComponent<Canvas>();c.renderMode=RenderMode.ScreenSpaceOverlay;c.sortingOrder=32000;
            var go=new GameObject("PlotAndRows",typeof(RectTransform),typeof(Image),typeof(SonarPointer));
            var p=go.GetComponent<SonarPointer>();p.owner=owner;p.area=(RectTransform)go.transform;
            p.area.SetParent(root.transform,false);p.area.anchorMin=p.area.anchorMax=p.area.pivot=new Vector2(0,1);
            go.GetComponent<Image>().color=Color.clear;return p;
        }
        internal void Place(Rect page,bool active)
        {
            gameObject.SetActive(active);
            if(!active)return;
            area.anchoredPosition=new Vector2(page.x,-page.y);area.sizeDelta=page.size;
        }
        public void OnPointerClick(PointerEventData e)
        {
            if(e.button!=PointerEventData.InputButton.Left)return;
            owner.Pointer(e.position,0,true);e.Use();
        }
        public void OnScroll(PointerEventData e){owner.Pointer(e.position,e.scrollDelta.y,false);e.Use();}
    }
}
