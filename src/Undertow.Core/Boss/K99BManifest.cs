using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Undertow.Boss
{
    // Newtonsoft is already part of Nuclear Option's managed runtime.
    internal sealed class K99BManifest
    {
        internal const string Key = "UT_K99B";
        internal const string Json="K99B_Rev15_Unity_Setup.json", Glb="K99B_Rev15_Undertow.glb";
        internal static string Folder { get { return Path.Combine(Path.GetDirectoryName(typeof(K99BManifest).Assembly.Location),"models","K99B"); } }
        internal const string Reload="K99B_04_Railgun_Fire_Reload";
        internal const int ReloadEnd=180;
        internal readonly JObject Data;
        internal readonly Dictionary<string,string> Zones = new Dictionary<string,string>();
        internal readonly List<Cell> Cells = new List<Cell>();
        internal readonly Dictionary<string,int> Clips = new Dictionary<string,int>();
        internal class Cell
        {
            internal string Id, Hatch, Type, Zone;
            internal Vector3 Position, Aim;
        }

        internal static Vector3 XYZ(JToken t) { return new Vector3((float)t[0],(float)t[1],(float)t[2]); }
        internal static Vector3 FromArt(JToken t) { return new Vector3((float)t[0],(float)t[2],-(float)t[1]); }
        internal static void Require(bool ok,string what) { if (!ok) throw new InvalidDataException("K99B " + what); }

        internal K99BManifest(string folder)
        {
            Data = JObject.Parse(File.ReadAllText(Path.Combine(folder,Json)));
            Require((int)Data["revision"]==15 && (int)Data["fps"]==30 &&
                (string)Data["files"]["glb"]==Glb && (string)Data["files"]["manifest"]==Json &&
                (bool)Data["reload_requires_full_lift"] && (int)Data["clips"][Reload][1]==ReloadEnd,"revision");
            foreach (var zone in ((JObject)Data["UnitPart"]).Properties())
                foreach (string bone in zone.Value["bones"]) Zones.Add(bone,zone.Name);
            foreach (var clip in ((JObject)Data["clips"]).Properties())
                Clips.Add(clip.Name,int.Parse(clip.Name.Substring(5,2)));
            foreach (var group in ((JObject)Data["vls_cells"]).Properties())
                foreach (var c in group.Value)
                {
                    string hatch=(string)c["hatch"];
                    Require((string)c["well"]["shape"]=="circle",hatch);
                    Cells.Add(new Cell { Id=(string)c["id"], Hatch=hatch, Type=(string)c["type"], Zone=Zones[hatch],
                        Position=FromArt(c["pos"]), Aim=FromArt(c["aim"]).normalized });
                }
            Require(Zones.Count==431 && Zones["DEF_Breech_Act_Mid"]=="spine" && Zones["DEF_Breech_Block"]=="spine" &&
                 (int?)Data["magazine"]["ap"]==K99BRailgun.Load &&
                new[]{"NUC","FLAK","AP"}.All(t=>Zones.ContainsKey("DEF_Hoist_Shell_"+t)) && new HashSet<string>(Zones.Keys).SetEquals(((JObject)Data["bones"]).Properties().Select(p=>p.Name)) &&
                Zones.Values.Count(v=>v=="railgun_cooling")==104 && Clips.Count==16 && Clips["K99B_16_TD1_Deploy"]==16 &&
                Data["hardpoints"].Count()==77 && Data["sockets"].Count()==10 &&
                Data["sockets"]["Sock_RAM_1"]!=null && Data["sockets"]["Sock_RAM_2"]!=null &&
                (int)Data["magazine"]["nuc"]==K99BRailgun.Load && (int)Data["magazine"]["flak"]==K99BRailgun.Load &&
                Zones.Values.Distinct().Count()==22 && Cells.Count==352 &&
                Cells.Select(c=>c.Id).Distinct().Count()==352 && Cells.Select(c=>c.Hatch).Distinct().Count()==124,"inventory");
        }
    }
}
