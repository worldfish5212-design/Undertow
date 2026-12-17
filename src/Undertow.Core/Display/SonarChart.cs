using System;
using System.Collections.Generic;
using UnityEngine;
using Undertow.Tracks;

namespace Undertow.Display
{
    // Hit-testing uses the positions from the last completed picture, including its page rows.
    internal sealed class SonarChart
    {
        internal static readonly Rect Plot=new Rect(262,46,238,238);
        private readonly List<Mark> marks=new List<Mark>();
        private readonly List<Mark> near=new List<Mark>();
        internal sealed class Mark
        {
            internal int Id,Ordinal;
            internal TrackingInfo Info;
            internal Unit Unit;
            internal Vector2 At;
        }
        private Mark lastPick;
        internal void Symbol(TrackingInfo info,Unit unit,Vector2 at)
        {
            marks.Add(new Mark {Ordinal=marks.Count,Info=info,Unit=unit,At=at});
        }
        private readonly List<int> rows=new List<int>();
        internal float Range = 10000;
        internal double OffsetX,OffsetZ;
        private Vector2 previousClick;
        private bool repeated;
        internal void Reset(float range){Range=range;OffsetX=OffsetZ=0;repeated=false;}
        internal void Begin(){marks.Clear();rows.Clear();}
        internal void Symbol(Track t,Vector2 at){marks.Add(new Mark{Id=t.Id,At=at});}
        internal void Row(Track t){rows.Add(t.Id);}
        internal bool Zoom(Vector2 at,float steps)
        {
            if(!Plot.Contains(at) || steps==0)return false;
            float was=Range;Range=Mathf.Clamp(was*Mathf.Pow(1.3f,-Mathf.Clamp(steps,-5,5)),500,50000);
            float k=(was-Range)*2f/Plot.width;
            OffsetX+=(at.x-Plot.center.x)*k;OffsetZ-=(at.y-Plot.center.y)*k;
            repeated=false;return true;
        }
        internal Mark Pick(Vector2 at,float scale=1f)
        {
            int row=Mathf.FloorToInt((at.y-308f)/12.5f);
            if(at.x>=8 && at.x<=504 && row>=0 && row<rows.Count){repeated=false;return new Mark {Id=rows[row]};}
            if(!Plot.Contains(at)){repeated=false;return null;}
            near.Clear();
            for(int i=0;i<marks.Count;i++)if((at-marks[i].At).sqrMagnitude*scale*scale<=144f)near.Add(marks[i]);
            near.Sort(delegate(Mark a,Mark b){
                int order=(at-a.At).sqrMagnitude.CompareTo((at-b.At).sqrMagnitude);
                if (order!=0) return order;
                if (a.Info!=null && b.Info!=null) return a.Ordinal.CompareTo(b.Ordinal);
                return a.Id.CompareTo(b.Id);
            });
            int index=0;
            if(repeated && (previousClick-at).sqrMagnitude*scale*scale<=16 && near.Count>1){
                int last=lastPick==null ? -1 : near.FindIndex(p=>p.Id==lastPick.Id && ReferenceEquals(p.Unit,lastPick.Unit));
                if(last>=0)index=(last+1)%near.Count;
            }
            previousClick=at;repeated=true;
            lastPick=near.Count==0 ? null : near[index];
            return lastPick;
        }
        internal bool Position(int id,out Vector2 point)
        {
            foreach(var m in marks)if(m.Id==id){point=m.At;return true;}
            point=Vector2.zero;return false;
        }
    }
}
