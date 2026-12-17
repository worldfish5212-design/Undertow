using UnityEngine;

namespace Undertow.Display
{
    // Poll once in Update. Only the repaint consumes a hit, even if IMGUI repaints twice.
    internal static class MapInput
    {
        static int frame=-1,button;
        static Vector2 mouse;
        internal static void Poll()
        {
            button=Input.GetMouseButtonDown(0)?0:Input.GetMouseButtonDown(1)?1:-1;
            frame=Time.frameCount;
            mouse=new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y);
        }
        internal static bool Hit(Rect box,int which)
        {
            if(frame!=Time.frameCount || button!=which || !box.Contains(mouse) || !GUI.enabled) return false;
            button=-1;
            return true;
        }
        internal static bool Button(Rect box,string text,GUIStyle style)
        {
            GUI.Label(box,text,style);
            return Hit(box,0);
        }
    }
}
