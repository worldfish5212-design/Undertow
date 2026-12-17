using System;
using System.Collections.Generic;
using UnityEngine;
using Undertow.Acoustics;
using Undertow.Tracks;

namespace Undertow.Display
{
    // Shared by both map passes. Grid stamps avoid even a viewport-sized clear per frame.
    internal sealed class SonarCommands
    {
        internal struct Mark
        {
            internal Track Track;
            internal Vector2 Point,Text;
            internal bool Label,Ring,Motion,Focus,Sub;
            internal int Rank;
        }
        internal readonly List<Mark> Marks=new List<Mark>(128);
        internal int Calls,Labels,Rings,Visits;
        int[] cells=new int[0];
        int stride,epoch;
        Rect bounds;

        bool Reserve(float x,float y,float w)
        {
            if(x<bounds.x || x+w>bounds.xMax || y<bounds.y || y+16>bounds.yMax) return false;
            int start=(int)(x-bounds.x)/16,end=(int)(x+w-bounds.x)/16;
            int row=(int)(y-bounds.y)/16*stride;
            for(int k=row+start;k<=row+end;k++)
                if(cells[k]==epoch || cells[k+stride]==epoch) return false;
            for(int k=row+start;k<=row+end;k++) cells[k]=cells[k+stride]=epoch;
            return true;
        }
        internal bool Place(Vector2 p,int width,bool priority,out Vector2 label)
        {
            label=new Vector2(p.x+10,p.y-17);
            for(int i=0;i<(priority?12:1);i++)
            {
                label.x=(i&1)==0?p.x+10:p.x-width-10;
                label.y=p.y+((i&2)==0?-17-(i/4)*32:3+(i/4)*32);
                if(Reserve(label.x,label.y,width)) return true;
            }
            return false;
        }
        internal void Build(List<Track> tracks,Rect clip,Vector2 origin,Vector2 east,float scale,
            bool mini,Track selected,Vector2 mouse,double now)
        {
            Marks.Clear();Calls=Labels=Rings=Visits=0;
            bounds=clip;
            stride=2+(int)clip.width/16;
            int size=stride*(3+(int)clip.height/16);
            if(cells.Length<size) cells=new int[size];
            if(++epoch==0) {Array.Clear(cells,0,cells.Length);epoch=1;}
            int hover=-1;
            float best=100;
            foreach(var t in tracks)
            {
                Visits++;
                if(t.Dropped || t.Expired(now) || t.Iff==TrackIff.Friendly) continue;
                Vector2 p=origin+TacticalMapOverlay.MapVectorToGui(east,t.MapX,t.MapZ,scale);
                if(!clip.Contains(p)) continue;
                float d=(p-mouse).sqrMagnitude;
                if(d<best) {best=d;hover=Marks.Count;}
                bool sub=TacticalMapSonarLayer.IsSubmarineTrack(t) || t.Kind==SourceKind.Submarine ||
                    t.Kind==SourceKind.ConventionalSubmarine || t.Kind==SourceKind.NuclearSubmarine;
                int rank=t==selected?0:t.Expendable?4:sub || t.Kind==SourceKind.SurfaceShip?1:
                    t.Kind==SourceKind.Torpedo || t.TorpedoBand?2:3;
                Marks.Add(new Mark{Point=p,Track=t,Sub=sub,Rank=rank});
            }
            // Five bounded passes. A lower priority contact can never reserve a cell first.
            for(int rank=0;rank<=4;rank++)
            for(int i=0;i<Marks.Count;i++)
            {
                var m=Marks[i];
                if((i==hover?0:m.Rank)!=rank) continue;
                var t=m.Track;
                m.Focus=rank==0;
                bool detail=rank<2 || !mini && (rank==2 || scale>=.2f);
                m.Ring=detail && TacticalMapSonarLayer.ShouldDrawEllipseOnMap(m.Focus,t.SemiMajor*scale,t.SemiMinor*scale);
                m.Motion=t.HasMotion && detail && (!mini || m.Focus);
                m.Label=(!mini || rank<2) && Place(m.Point,mini?42:Math.Min(260,Math.Max(86,t.MapText.Length*7+8)),rank<=2,out m.Text);
                if(m.Label) Labels++;
                if(m.Ring) Rings++;
                Calls+=1+(m.Label?2:0)+(m.Motion?1:0)+(m.Ring?1:0)+(t==selected?8:0);
                Marks[i]=m;
            }
        }
    }

    internal static class SonarSprites
    {
        static readonly Texture2D[] cache=new Texture2D[8];
        static Texture2D Sprite(int index)
        {
            if(cache[index]) return cache[index];
            int n=index<2?32:index<4?64:index<6?192:512;
            var tex=new Texture2D(n,n,TextureFormat.RGBA32,true)
                {hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear};
            var pixels=new Color32[n*n];
            for(int y=0;y<n;y++) for(int x=0;x<n;x++)
            {
                float u=x+.5f-n*.5f,v=y+.5f-n*.5f;
                float a;
                if(index<2)
                {
                    a=2.75f-Math.Abs(Math.Abs(u)+Math.Abs(v)-11);
                    if(index==1 && v<-12 && Math.Abs(u)<7) a=1;
                }
                else
                {
                    a=(n<=64?2.2f:1.65f)-Math.Abs((float)Math.Sqrt(u*u+v*v)-(n*.5f-3));
                    if((index&1)!=0 && Math.Sin(16*Math.Atan2(v,u))<0) a=0;
                }
                pixels[y*n+x]=new Color32(255,255,255,(byte)(255*Math.Max(0,Math.Min(1,a))));
            }
            tex.SetPixels32(pixels);tex.Apply(true,true);
            return cache[index]=tex;
        }
        internal static void Release()
        {
            for(int i=0;i<cache.Length;i++) if(cache[i]) UnityEngine.Object.Destroy(cache[i]);
        }
        internal static void Icon(Vector2 p,Color color,bool sub,bool mini)
        {
            float r=mini?5:8;
            var old=GUI.color;GUI.color=color;
            GUI.DrawTexture(new Rect(p.x-r,p.y-r,2*r,2*r),Sprite(sub?1:0));
            GUI.color=old;
        }
        internal static void Ring(Vector2 p,float a,float b,float angle,Color color,bool dashed)
        {
            if(!(a>0 && b>0)) return;
            var tex=Sprite((a<36?2:a<125?4:6)+(dashed?1:0));
            float pad=(float)tex.width/(tex.width-6);
            a*=pad;b*=pad;
            var matrix=GUI.matrix;
            if(angle!=0) GUIUtility.RotateAroundPivot(angle,p);
            var old=GUI.color;GUI.color=color;
            GUI.DrawTexture(new Rect(p.x-a,p.y-b,2*a,2*b),tex);
            GUI.color=old;
            if(angle!=0) GUI.matrix=matrix;
        }
    }
}
