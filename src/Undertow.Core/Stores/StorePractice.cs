using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>Three placement receipts complete one local arcade round. Lives on the mission's faction HQ.</summary>
    public sealed class StorePractice : MonoBehaviour
    {
        private sealed class Marker
        {
            internal int Id, Use, Frame, Round, Slot;
            internal string Model;
            internal GlobalPosition Point;
            internal float Due;
            internal bool Recorded;
        }

        private const int RoundSize = 3;
        private readonly Dictionary<Unit,Marker> latest = new Dictionary<Unit,Marker>();
        private readonly Queue<Marker> pending = new Queue<Marker>();
        private readonly List<Unit> expired = new List<Unit>();
        private int issued, points;
        private float sweepAfter;
        private Marker shown;
        private FactionHQ team;
        private GUIStyle markerStyle;

        public static bool Supported(string model)
        {
            switch (model)
            {
                case "LT-324": case "LT-324G": case "WH-650": case "ST-533": case "ST-533G":
                case "RDT-22": case "AShM-300T": case "DCB-200": case "IRM-S2U":
                case "AGM-99": case "AShM-300": return true;
                default: return false;
            }
        }

        // The caller owns the stock transaction. A committed unit receipt identifies a single local placement.
        internal static void Accepted(Unit carrier, string model, Vector3 worldDisplayPoint)
        {
            if (!Supported(model) || !carrier || !carrier.IsServer || !carrier.NetworkHQ || Datum.origin == null) return;
            var history = carrier.GetComponent<StoreDrillHistory>();
            if (!history || history.Uses < 1 || history.LastModel != model || history.LastFrame != Time.frameCount) return;
            var side = carrier.NetworkHQ;
            var game = side.GetComponent<StorePractice>() ?? side.gameObject.AddComponent<StorePractice>();
            Marker old;
            if (game.latest.TryGetValue(carrier, out old) && (old.Frame == history.LastFrame || history.Uses <= old.Use)) return;
            game.team = side;
            var mark = new Marker {
                Id = ++game.issued, Use = history.Uses, Frame = history.LastFrame, Model = model,
                Point = GlobalPositionExtensions.ToGlobalPosition(worldDisplayPoint), Due = Time.time + 1.25f
            };
            game.latest[carrier] = mark;
            game.pending.Enqueue(mark);
            game.shown = mark;
        }

        private static StorePractice For(Unit carrier)
        {
            return carrier && carrier.IsServer && carrier.NetworkHQ ? carrier.NetworkHQ.GetComponent<StorePractice>() : null;
        }

        public static int Points(Unit carrier)
        {
            var game = For(carrier);
            return game ? game.points : 0;
        }

        public static int MarkerId(Unit carrier)
        {
            var game = For(carrier);
            Marker mark;
            return game && game.latest.TryGetValue(carrier,out mark) ? mark.Id : 0;
        }

        public static bool TryGetPoint(Unit carrier,out GlobalPosition position)
        {
            var game = For(carrier);
            Marker mark;
            if (game && game.latest.TryGetValue(carrier,out mark)) { position=mark.Point; return true; }
            position=default(GlobalPosition);
            return false;
        }

        public static string Status(Unit carrier, bool chinese)
        {
            var game = For(carrier);
            Marker mark;
            if (!game || !game.latest.TryGetValue(carrier,out mark)) return null;
            string point = "P" + mark.Id.ToString("00");
            if (!mark.Recorded) return mark.Model + " · " + point + (chinese ? " 练习点登记中" : " · recording placement");
            if (chinese) return point+" 已登记 · 第"+mark.Round+"轮 "+mark.Slot+"/"+RoundSize+" · 总分 "+game.points;
            return point+" logged · round "+mark.Round+" "+mark.Slot+"/"+RoundSize+" · score "+game.points;
        }

        private void Update()
        {
            float now = Time.time;
            while (pending.Count>0 && pending.Peek().Due<=now)
            {
                var mark=pending.Dequeue();
                mark.Round=points/RoundSize+1;
                mark.Slot=points%RoundSize+1;
                mark.Recorded=true;
                points++;
            }
            if (now<sweepAfter) return;
            sweepAfter=now+15f;
            foreach(var unit in latest.Keys) if (!unit) expired.Add(unit);
            foreach(var unit in expired) latest.Remove(unit);
            expired.Clear();
        }

        private void OnGUI()
        {
            if (shown==null || Time.time>shown.Due+2f || Event.current.type!=EventType.Repaint) return;
            FactionHQ local;
            if (!GameManager.GetLocalHQ(out local) || local!=team || Datum.origin==null) return;
            var cameras=SceneSingleton<CameraStateManager>.i;
            var camera=cameras ? cameras.mainCamera : null;
            if (!camera) return;
            var p=camera.WorldToScreenPoint(GlobalPositionExtensions.ToLocalPosition(shown.Point));
            if(p.z<=camera.nearClipPlane || p.x<24 || p.x>Screen.width-24 || p.y<12 || p.y>Screen.height-12) return;
            if(markerStyle==null) markerStyle=new GUIStyle(GUI.skin.box){alignment=TextAnchor.MiddleCenter};
            GUI.Box(new Rect(p.x-27f,Screen.height-p.y-11f,54f,22f),"P"+shown.Id.ToString("00")+(shown.Recorded?" +1":""),markerStyle);
        }
    }
}

