using System;
using System.Collections.Generic;
using UnityEngine;
using Undertow.Acoustics;
using Undertow.Stores;
using Undertow.Tracks;

namespace Undertow.Display
{
    // One source pass for both map sizes. Coordinates remain global across origin shifts.
    internal sealed class MapSnapshot
    {
        internal struct Mark
        {
            internal double X,Z;
            internal Buoy Buoy;
            internal OrdnanceEntry Entry;
            internal string Text,Short;
            internal Vector2 Project(Vector2 origin,Vector2 east,float scale)
            {return origin+TacticalMapOverlay.MapVectorToGui(east,X,Z,scale);}
        }
        internal readonly List<Mark> Marks=new List<Mark>(256);
        internal readonly List<Track> Contacts=new List<Track>(128);
        internal static readonly MapSnapshot Shared=new MapSnapshot();
        internal const float Interval=.1f;
        internal int Visits;
        float next;
        int previousSide=-1;
        FactionHQ faction;
        bool silent;
        AcousticWorld world;
        TrackPicture picture;
        internal void Reset()
        {
            Marks.Clear();Contacts.Clear();world=null;picture=null;faction=null;previousSide=-1;next=0;
        }
        internal bool ValidFor(AcousticDriver driver,int side,FactionHQ hq)
        {
            return world==driver.World && previousSide==side && faction==hq && silent==SubmarineMapFog.Silent;
        }
        internal bool Matches(AcousticDriver driver,int side,FactionHQ hq,TrackPicture shown)
        {
            return ValidFor(driver,side,hq) && picture==shown;
        }
        internal bool Refresh(AcousticDriver driver,int side,FactionHQ hq,TrackPicture shown)
        {
            float now=Time.unscaledTime;
            bool quiet=SubmarineMapFog.Silent;
            if(now<next && Matches(driver,side,hq,shown)) return false;
            next=now+Interval;previousSide=side;world=driver.World;faction=hq;silent=quiet;picture=shown;
            Build(OrdnanceTracker.Live,driver.Buoys==null?null:driver.Buoys.Buoys,side,OrdnanceTracker.Now,quiet);
            driver.SnapshotContacts(shown,Contacts);
            var helm=Helm.HelmStation.Instance;
            var field=helm && helm.Network!=null?helm.Network.Field:null;
            if(!quiet && field!=null && hq) field.Append(hq.NetId,side,this,!Helm.HelmStation.AtHelm);
            else if(!quiet && Content.SonobuoyVisual.Remote) Content.SonobuoyVisual.AppendRemote(hq,this);
            return true;
        }
        internal void AddBuoy(Buoy b,bool friend)
        {
            int depth=friend && b.Type!=BuoyType.Bathy?(int)Math.Round(b.State==BuoyState.Falling?b.OrderedDepth:b.Depth):-1;
            if(b.MapTag==null) b.MapTag=TacticalMapOverlay.BuoyTag(b);
            if(depth!=b.MapDepth || b.MapText==null)
            {
                b.MapDepth=depth;b.MapText=depth<0?b.MapTag:b.MapTag+" "+depth+"m";
            }
            Marks.Add(new Mark{X=b.X,Z=b.Z,Buoy=b,Short=b.MapTag,Text=b.MapText});
        }
        internal void Build(List<OrdnanceEntry> live,List<Buoy> buoys,int side,double now,bool quiet)
        {
            Marks.Clear();Visits=0;
            if(!quiet && buoys!=null)
                for(int i=0;i<buoys.Count;i++)
                {
                    var b=buoys[i];Visits++;
                    if(b.ShownTo(side)) AddBuoy(b,b.Side==side);
                }
            for(int i=0;i<live.Count;i++)
            {
                var e=live[i];Visits++;
                if(e.Retired || !e.VisibleTo(side,now) || quiet && !SubmarineMapFog.OwnOrdnance(e)) continue;
                if(e.IsTorpedo && !e.IsCountermeasure && !e.IsMissile)
                {
                    int heading=(int)Math.Round(e.HeadingDeg),speed=(int)Math.Round(e.SpeedMps/AcousticModel.KnotsToMps);
                    if(e.MapText==null || e.MapHeading!=heading || e.MapSpeed!=speed || !e.MapWater)
                    {
                        e.MapHeading=heading;e.MapSpeed=speed;e.MapWater=true;
                        e.MapText="TORP "+Painter.Brg(e.HeadingDeg)+" "+speed+"kn";
                    }
                }
                else if(e.MapText==null || e.MapWater)
                {
                    e.MapWater=false;
                    e.MapText=e.IsCountermeasure?TacticalMapOverlay.CountermeasureMapTag(e):TacticalMapOverlay.ShortName(e.Model,true);
                }
                Marks.Add(new Mark{X=e.X,Z=e.Z,Entry=e,Text=e.MapText});
            }
        }
    }
}
