using System;
using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Stores
{
    public enum PracticeTarget { None, Opponent, Friendly }

    /// <summary>The two teams printed on this practice card are fictional. Its counters never refer to a scene target.</summary>
    public sealed class PracticeBoard : MonoBehaviour
    {
        private const int Capacity=3;
        private sealed class Cursor
        {
            public PracticeTarget Selected;
            public int Uses, LastDebit, LastCard;
            public float FlashUntil;
        }
        private readonly Dictionary<Unit,Cursor> cursors=new Dictionary<Unit,Cursor>();
        private int remaining=Capacity,number=1;
        private Unit pending;
        private string pendingModel;
        private GUIStyle button;

        internal static bool Local(Unit carrier)
        {
            if(!carrier || !carrier.IsServer || carrier.disabled || !carrier.NetworkHQ) return false;
            var aircraft=carrier as Aircraft;
            if(aircraft) { Aircraft current; return GameManager.GetLocalAircraft(out current) && current==aircraft; }
            FactionHQ local;
            return carrier.LocalSim && carrier.GetComponent<Undertow.Content.SurfaceEscort>() && GameManager.GetLocalHQ(out local) && local==carrier.NetworkHQ;
        }
        private static PracticeBoard For(Unit carrier,bool create)
        {
            if(!carrier || !carrier.NetworkHQ || !carrier.IsServer) return null;
            var board=carrier.NetworkHQ.GetComponent<PracticeBoard>();
            return !board && create ? carrier.NetworkHQ.gameObject.AddComponent<PracticeBoard>() : board;
        }
        private Cursor Get(Unit carrier,bool create)
        {
            Cursor c;
            if(!cursors.TryGetValue(carrier,out c) && create) cursors[carrier]=c=new Cursor();
            return c;
        }
        private static Cursor Read(Unit carrier)
        {
            var board=For(carrier,false);
            return board ? board.Get(carrier,false) : null;
        }
        public static PracticeTarget Selection(Unit carrier) { var c=Read(carrier); return c==null?PracticeTarget.None:c.Selected; }
        public static int HitPoints(Unit carrier) { var board=For(carrier,false);return board?board.remaining:Capacity; }
        public static int CardNumber(Unit carrier) { var board=For(carrier,false);return board?board.number:1; }
        public static int Hits(Unit carrier) { var c=Read(carrier);return c==null?0:c.Uses; }
        public static bool Select(Unit carrier,PracticeTarget target)
        {
            if(!Local(carrier) || target<PracticeTarget.None || target>PracticeTarget.Friendly) return false;
            var b=For(carrier,true);
            if(b.pending) return false;
            if(target!=PracticeTarget.None) MapStorePoint.Clear(carrier);
            b.Get(carrier,true).Selected=target;
            return true;
        }
        public static bool NewCard(Unit carrier)
        {
            if(!Local(carrier)) return false;
            var b=For(carrier,false);
            if(!b || b.remaining>0 || b.pending) return false;
            b.number++; b.remaining=Capacity; return true;
        }
        public static bool Supported(string model)
        {
            return model=="LT-324" || model=="LT-324G" || model=="DCB-200" || model=="RDT-22" || model=="AShM-300T";
        }
        internal static DrillResult Submit(Unit carrier,string model,Func<DrillResult> ordinary)
        {
            var check=MapStorePoint.Validate(carrier,model);
            if(check!=DrillResult.Shown) return check;
            var selected=Selection(carrier);
            if(selected==PracticeTarget.None || !Supported(model)) return ordinary();
            if(!Local(carrier)) return DrillResult.NotLocal;
            if(selected==PracticeTarget.Friendly) return DrillResult.FriendlyCard;
            var board=For(carrier,false);
            if(board.remaining==0) return DrillResult.EmptyCard;
            if(board.pending) return DrillResult.AlreadyShown;
            board.pending=carrier; board.pendingModel=model;
            try { return ordinary(); }
            finally { board.pending=null; board.pendingModel=null; }
        }
        // The carrier's real inventory transaction succeeded. Close this one reserved card receipt.
        internal static bool Accepted(Unit carrier,string model,int debit)
        {
            var b=For(carrier,false);
            if(!b || b.pending!=carrier || b.pendingModel!=model) return false;
            var c=b.Get(carrier,true);
            if(debit<=c.LastDebit || b.remaining==0) return true;
            b.remaining--; c.LastDebit=debit; c.Uses++; c.LastCard=b.number; c.FlashUntil=Time.time+.85f;
            return true;
        }
        public static string Status(Unit carrier,bool chinese)
        {
            var choice=Selection(carrier);
            if(choice==PracticeTarget.None) return null;
            if(choice==PracticeTarget.Friendly) return chinese?"己方靶卡 · 受保护 · 保留库存":"Friendly card · protected · stock retained";
            var b=For(carrier,false); var c=b.Get(carrier,false);
            string id="T"+b.number.ToString("00");
            string state=b.remaining==0 ? (chinese?" · 已完成":" · clear") :
                c.Uses>0 && c.LastCard==b.number ? (chinese?" · 已记一次":" · hit logged") : "";
            return id+(chinese?" 靶卡 HP ":" card HP ")+b.remaining+"/"+Capacity+state;
        }
        internal static void DrawControls(Unit carrier,Rect area,bool chinese,Font font)
        {
            if(!Local(carrier)) return;
            var b=For(carrier,true);
            if(b.button==null) b.button=new GUIStyle(GUI.skin.button){wordWrap=false,clipping=TextClipping.Clip};
            b.button.font=font;
            b.button.fontSize=Mathf.Max(10,Mathf.RoundToInt(area.height*.28f));
            var select=Selection(carrier);
            string caption=select==PracticeTarget.None ? (chinese?"靶卡 · 无（切换）":"Target card · none (cycle)") :
                select==PracticeTarget.Opponent ? (chinese?"对方靶卡 · 切换":"Opponent card · cycle") : (chinese?"己方靶卡 · 切换":"Friendly card · cycle");
            float first=b.remaining>0 ? area.width : area.width*.72f;
            if(GUI.Button(new Rect(area.x,area.y,first,area.height*.55f),caption,b.button))
                Select(carrier,(PracticeTarget)(((int)select+1)%3));
            if(first<area.width && GUI.Button(new Rect(area.x+first,area.y,area.width-first,area.height*.55f),chinese?"新靶卡":"New card",b.button))
                NewCard(carrier);
            string status=Status(carrier,chinese);
            if(status==null) return;
            var label=new Rect(area.x,area.y+area.height*.56f,area.width,area.height*.42f);
            var cursor=b.Get(carrier,false);
            Color prior=GUI.color;
            if(select==PracticeTarget.Opponent && cursor!=null && cursor.FlashUntil>Time.time) {
                GUI.color=new Color(.18f,.75f,.65f,Mathf.Clamp01((cursor.FlashUntil-Time.time)/.85f)*.8f);
                GUI.DrawTexture(label,Texture2D.whiteTexture);
            }
            GUI.color=prior;
            GUI.Label(label,status,b.button);
        }
    }
}
