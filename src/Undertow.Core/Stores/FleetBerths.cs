using System;
using Undertow.Content;
using Undertow.Helm;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    internal static class FleetBerths
    {
        internal static string MissionKey()
        {
            var mission = MissionManager.CurrentMission;
            return mission == null || string.IsNullOrEmpty(mission.MapKey.Path) || string.IsNullOrEmpty(mission.Name)
                ? null : mission.MapKey.Path + "|" + mission.Name;
        }

        internal static bool CanRetrieve(FleetRecord record, GreycapeBase port)
        {
            return port && port.Native && FleetHome.Allows(record.Harbor, port.Native.NetworkUniqueName, record.LastMission, MissionKey(), FacilityExists);
        }

        private static bool FacilityExists(string harbor)
        {
            // Disabled/captured buildings and units waiting to spawn still belong to this mission.
            foreach (var other in UnityEngine.Object.FindObjectsByType<GreycapeBase>(UnityEngine.FindObjectsInactive.Include,UnityEngine.FindObjectsSortMode.InstanceID))
                if (other.Native && other.Native.NetworkUniqueName == harbor) return true;
            var saved = MissionManager.CurrentMission.buildings;
            if (saved != null)
                foreach (var other in saved)
                    if (other != null && other.type == GreycapeBase.Key && other.UniqueName == harbor) return true;
            return false;
        }

        internal static SubmarinePlatform FindShip(string vessel)
        {
            foreach (var boat in SubmarineRegistry.All)
                if (boat && boat.Ship && boat.Ship.NetworkUniqueName == vessel) return boat;
            return null;
        }

        private static Vector2 Plan(Vector3 value) { return new Vector2(value.x, value.z); }

        // Check oriented hull rectangles, so a long vessel across a berth blocks more than its own pivot.
        private static bool Clear(Vector2 at, Vector2 heading, SubmarineSpec spec, Ship other)
        {
            float length = other.definition ? other.definition.length : 0f;
            float beam = other.definition ? other.definition.width : 0f;
            var platform = SubmarineRegistry.PlatformOf(other);
            if (platform && platform.Spec != null) { length = platform.Spec.LengthM; beam = platform.Spec.BeamM; }
            var offset = Plan(other.transform.position) - at;
            var otherForward = Plan(other.transform.forward).normalized;
            var right = new Vector2(heading.y, -heading.x);
            var otherRight = new Vector2(otherForward.y, -otherForward.x);
            foreach (var axis in new[] { heading, right, otherForward, otherRight })
            {
                float extent = Mathf.Abs(Vector2.Dot(heading, axis)) * spec.LengthM / 2f +
                    Mathf.Abs(Vector2.Dot(right, axis)) * spec.BeamM / 2f +
                    Mathf.Abs(Vector2.Dot(otherForward, axis)) * Mathf.Max(10f, length) / 2f +
                    Mathf.Abs(Vector2.Dot(otherRight, axis)) * Mathf.Max(5f, beam) / 2f;
                if (Mathf.Abs(Vector2.Dot(offset, axis)) > extent + 3f) return true;
            }
            return false;
        }

        internal static int Free(GreycapeBase port, SubmarineSpec spec, int prefer)
        {
            if (spec == null) return -1;
            var ships = UnityEngine.Object.FindObjectsByType<Ship>(UnityEngine.FindObjectsSortMode.InstanceID);
            if (prefer < 0 || prefer >= 3) prefer = 0;
            for (int n = 0; n < 3; n++)
            {
                int index = (n + prefer) % 3;
                var socket = port.Berth(index);
                if (!socket) continue;
                var heading = Plan(socket.forward).normalized;
                if (heading.sqrMagnitude < .9f) continue;
                bool free = true;
                foreach (var ship in ships)
                    if (ship && ship.isActiveAndEnabled && !Clear(Plan(socket.position), heading, spec, ship))
                    { free = false; break; }
                if (free) return index;
            }
            return -1;
        }

        internal static int Docked(SubmarinePlatform boat, GreycapeBase site)
        {
            if (!boat.Ready || !boat.Surfaced || !boat.Ship || !boat.Ship.LocalSim || !boat.Ship.IsServer ||
                boat.Ship.disabled || !boat.Ship.rb ||
                Plan(boat.Ship.rb.linearVelocity).magnitude > HarborStation.LimitKnots * SubmarineSpecs.KnotsToMps) return -1;
            float least = float.PositiveInfinity;
            int slot = -1;
            for (int i = 0; i < 3; i++)
            {
                var socket = site.Berth(i);
                if (!socket) continue;
                float gap = Plan(socket.position - boat.Ship.rb.position).magnitude;
                if (gap <= HarborStation.RadiusMetres && gap < least) { least = gap; slot = i; }
            }
            return slot;
        }

        private static bool PatrolPoint(GreycapeBase port,SubmarineSpec spec,ref GlobalPosition point,ref Vector3 heading)
        {
            var grid=Ocean.WaterColumn.Grid;
            if(grid==null) return false;
            var ships=UnityEngine.Object.FindObjectsByType<Ship>(UnityEngine.FindObjectsSortMode.InstanceID);
            Ship carrier=null;
            float nearest=float.PositiveInfinity;
            foreach(var ship in ships)
            {
                if(!ship || ship.disabled || ship.NetworkHQ!=port.Native.NetworkHQ || !ship.definition) continue;
                string name=(ship.definition.jsonKey+" "+ship.definition.unitName).ToLowerInvariant();
                if(!name.Contains("carrier") && !name.Contains("annex") && !name.Contains("hyperion")) continue;
                float gap=(ship.transform.position-port.transform.position).sqrMagnitude;
                if(gap<nearest) {carrier=ship;nearest=gap;}
            }
            if (spec==null) return false;
            Func<Vector3,bool> deep=delegate(Vector3 sample) {
                var pos=sample.ToGlobalPosition();
                return pos.x>=grid.MinX+grid.Cell && pos.z>=grid.MinZ+grid.Cell &&
                    pos.x<=grid.NodeX(grid.Nx-2) && pos.z<=grid.NodeZ(grid.Nz-2) &&
                    Mathf.Min(grid.SampleShallowest(pos.x,pos.z),SubmarinePlatform.EchoDepth(sample))>=150f;
            };
            Func<Vector3,Vector3,bool> clear=delegate(Vector3 at,Vector3 direction) {
                if (Physics.CheckBox(at,new Vector3(spec.BeamM,spec.HeightM,spec.LengthM)*.5f+Vector3.one*2f,
                    Quaternion.LookRotation(direction),Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) return false;
                foreach (var ship in ships) if (ship && !Clear(Plan(at),Plan(direction),spec,ship)) return false;
                return true;
            };
            Vector3 chosen;
            if (!FindPatrol(port.transform.position,heading,carrier ? (Vector3?)carrier.transform.position : null,
                carrier ? carrier.transform.forward : Vector3.zero,Datum.LocalSeaY-60f,spec.LengthM,spec.BeamM,deep,clear,out chosen,out heading)) return false;
            point=chosen.ToGlobalPosition();
            return true;
        }

        internal static bool FindPatrol(Vector3 port,Vector3 portForward,Vector3? carrier,Vector3 carrierForward,
            float y,float length,float beam,Func<Vector3,bool> deep,Func<Vector3,Vector3,bool> clear,out Vector3 chosen,out Vector3 heading)
        {
            chosen=heading=Vector3.zero;
            for (int route=carrier.HasValue ? 0 : 1;route<2;route++)
            {
                bool forwardPatrol=route==0;
                var origin=forwardPatrol ? carrier.Value : port;
                var axis=forwardPatrol ? carrierForward : portForward;
                axis.y=0; axis=axis.normalized;
                if (axis.sqrMagnitude<.9f) continue;
                for(int ring=0;ring<5;ring++)
                    for(int i=0;i<(forwardPatrol ? 9 : 24);i++)
                    {
                        double angle=((i+1)/2)*(i%2==0 ? -1 : 1)*(forwardPatrol ? 10 : 15)*Math.PI/180.0;
                        float sin=(float)Math.Sin(angle),cos=(float)Math.Cos(angle);
                        var direction=new Vector3(axis.x*cos+axis.z*sin,0,axis.z*cos-axis.x*sin);
                        var at=origin+direction*(forwardPatrol ? 4000f+1000f*ring : 10000f+1250f*ring);
                        at.y=y;
                        if (!DeepFootprint(at,direction,length,beam,deep) || !clear(at,direction)) continue;
                        chosen=at; heading=direction;
                        return true;
                    }
            }
            return false;
        }

        internal static bool DeepFootprint(Vector3 at,Vector3 direction,float length,float beam,Func<Vector3,bool> deep)
        {
            int halfSteps=Math.Max(1,(int)Math.Ceiling(length/40f));
            var side=new Vector3(direction.z,0,-direction.x)*(.5f*beam);
            for (int i=-halfSteps;i<=halfSteps;i++)
            {
                var centre=at+direction*(.5f*length*i/halfSteps);
                if (!deep(centre) || !deep(centre-side) || !deep(centre+side)) return false;
            }
            return true;
        }

        internal static FleetVessel Spawn(NuclearOption.Networking.Player player, GreycapeBase port, FleetRecord record, bool forward=false,bool purchasing=false)
        {
            if (!GameEncyclopedia.Current || !NetworkSceneSingleton<Spawner>.i || FindShip(record.Vessel)) return null;
            var def = GameEncyclopedia.Current.ships.Find(entry => entry && entry.jsonKey == record.Hull);
            var socket = port.Berth(record.Slot);
            if (!def || !def.unitPrefab || !socket) return null;
            var cargo = BoatStores.ForClass(record.Hull);
            if (!cargo.RestoreFleetCounts(record.Stores)) return null;
            var position = GlobalPositionExtensions.ToGlobalPosition(socket.position);
            position.y = Datum.SeaLevel.y + Mathf.Max(0f, def.spawnOffset.y) + .5f;
            var heading = socket.forward;
            heading.y = 0f;
            if (forward && !PatrolPoint(port,SubmarineSpecs.Find(record.Hull),ref position,ref heading)) return null;
            Ship ship = null;
            bool ready = false;
            try
            {
                ship = NetworkSceneSingleton<Spawner>.i.SpawnShip(def.unitPrefab, position,
                    Quaternion.LookRotation(heading, Vector3.up), player.HQ, record.Vessel, 1f, true);
                if (!ship || !ship.IsServer || !ship.LocalSim || !ship.ServerObjectManager || ship.NetworkHQ != player.HQ ||
                    ship.NetworkUniqueName != record.Vessel) return null;
                var boat = ship.GetComponent<SubmarinePlatform>();
                if (!boat || boat.Spec == null || boat.Spec.Key != record.Hull || !boat.InstallFleetStores(cargo)) return null;
                if (forward) boat.OrderedDepth = 60f;
                var marker = boat.gameObject.AddComponent<FleetVessel>();
                marker.Prepare(boat, record,purchasing);
                ready = true;
                return marker;
            }
            finally { if (!ready && ship) FleetVessel.Remove(ship); }
        }
    }
}
