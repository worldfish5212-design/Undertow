using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace Undertow.Platform
{
    /// <summary>
    /// What the game's own buoyancy does to a hull, computed from its ShipParts with the same formula as
    /// NuclearOption.Jobs.WaterJob_Math: per part  buoyancy = Lerp(1.2, 1000, submerged) * 9.81 * displacement,
    /// submerged = Clamp01((h/2 - y) / h), y = height of the part's job transform above sea level, h = the part's
    /// "height" field. The force acts at that one point, so a hull that is mostly under water has no waterplane
    /// stiffness of its own: it floats level only when its centre of mass sits under the centre of those forces.
    /// </summary>
    public class HullModel
    {
        private static readonly FieldInfo PartHeightField = AccessTools.Field(typeof(ShipPart), "height");

        public Ship Ship;
        public Rigidbody Body;
        public ShipPart[] Parts = new ShipPart[0];
        public float[] PartHeight = new float[0];
        /// <summary>Where each part's buoyancy acts, ship local space.</summary>
        public Vector3[] PartLocal = new Vector3[0];

        public float Mass;
        public float Weight;
        /// <summary>Displacement volume of all parts, m^3.</summary>
        public float Volume;
        /// <summary>Buoyancy with every part fully under water, N.</summary>
        public float MaxBuoyancy;
        /// <summary>Ballast that makes the fully submerged hull neutral, N.</summary>
        public float Neutral;
        /// <summary>Centre of buoyancy with every part under water, ship local space.</summary>
        public Vector3 BuoyancyCentreLocal;
        public Vector3 MassCentreLocal;
        /// <summary>
        /// Where the neutralising ballast has to act (ship local space) so that the submerged boat lies level and hangs
        /// like a pendulum: the combined weight then acts <c>gm</c> metres below the centre of buoyancy.
        /// </summary>
        public Vector3 TrimPointLocal;
        /// <summary>Mass-weighted drag coefficients of the parts, 1/m: drag acceleration = this * v^2 when submerged.</summary>
        public float VerticalDragCoeff;
        public float ForwardDragCoeff;
        /// <summary>The game's forward drag on the hull, N per (m/s)^2: fully submerged, and floating level on the surface.</summary>
        public float SubmergedForwardDrag;
        public float SurfacedForwardDrag;

        // ---- the hull's box in ship local space (from its colliders)
        public Bounds LocalBounds;
        public float KeelLocalY;
        public float TopLocalY;

        // ---- floating level with blown tanks
        /// <summary>False: the hull is heavier than the water it can displace.</summary>
        public bool Floats;
        /// <summary>Height of the ship's origin above sea level when it floats level, m.</summary>
        public float SurfacedOriginY;
        /// <summary>Centre of the buoyancy forces in that state, ship local space.</summary>
        public Vector3 SurfacedCentreLocal;
        /// <summary>Displacement-weighted submerged fraction in that state.</summary>
        public float SurfacedFraction;
        /// <summary>Keel below the surface in that state, m.</summary>
        public float SurfacedDraft;

        public static HullModel Build(Ship ship, float gm)
        {
            Rigidbody rb = ship != null ? ship.rb : null;
            if (rb == null || ship.parts == null) return null;
            HullModel h = new HullModel();
            h.Ship = ship;
            h.Body = rb;
            List<ShipPart> parts = new List<ShipPart>();
            List<float> heights = new List<float>();
            List<Vector3> locals = new List<Vector3>();
            Vector3 cb = Vector3.zero;
            float volume = 0f, dragY = 0f, dragZ = 0f;
            for (int i = 0; i < ship.parts.Count; i++)
            {
                ShipPart p = ship.parts[i];
                if (p == null) continue;
                Transform ft = p.GetJobTransforms();
                Vector3 local = ship.transform.InverseTransformPoint(ft != null ? ft.position : p.transform.position);
                parts.Add(p);
                heights.Add(PartHeightField != null ? (float)PartHeightField.GetValue(p) : 1f);
                locals.Add(local);
                if (p.IsDetached()) continue;
                float d = p.GetDisplacement();
                volume += d;
                cb += local * d;
                Vector3 drag = p.GetDirectionalDrag();
                dragY += drag.y * p.mass;
                dragZ += drag.z * p.mass;
            }
            if (volume <= 0f) return null;
            h.Parts = parts.ToArray();
            h.PartHeight = heights.ToArray();
            h.PartLocal = locals.ToArray();
            h.Volume = volume;
            h.BuoyancyCentreLocal = cb / volume;
            h.Mass = rb.mass;
            h.Weight = rb.mass * Mathf.Abs(Physics.gravity.y);
            h.MaxBuoyancy = 1000f * 9.81f * volume;
            h.Neutral = Mathf.Max(0f, h.MaxBuoyancy - h.Weight);
            h.VerticalDragCoeff = rb.mass > 0f ? dragY / rb.mass : 0f;
            h.ForwardDragCoeff = rb.mass > 0f ? dragZ / rb.mass : 0f;
            h.SubmergedForwardDrag = dragZ;
            h.MeasureBounds();
            h.SolveSurfaced();
            h.SurfacedForwardDrag = h.LevelForwardDrag(h.SurfacedOriginY);
            h.SetMassCentre(rb.centerOfMass, gm);
            return h;
        }

        /// <summary>True when every attached part already has the height the game derives from its collider.</summary>
        public bool PartsInitialised()
        {
            for (int i = 0; i < Parts.Length; i++)
                if (Parts[i] != null && !Parts[i].IsDetached() && Parts[i].GetDisplacement() > 0f && PartHeight[i] <= 0.001f) return false;
            return true;
        }

        /// <summary>Tells the model where the rigidbody's centre of mass is and places the trim point for it.</summary>
        public void SetMassCentre(Vector3 massCentreLocal, float gm)
        {
            MassCentreLocal = massCentreLocal;
            Vector3 effectiveCg = BuoyancyCentreLocal - new Vector3(0f, gm, 0f);
            if (Neutral > 0.02f * Weight)
            {
                Vector3 lever = (MaxBuoyancy / Neutral) * (effectiveCg - MassCentreLocal);
                float maxLever = 400f;
                if (lever.magnitude > maxLever) lever = lever.normalized * maxLever;
                TrimPointLocal = MassCentreLocal + lever;
            }
            else
            {
                TrimPointLocal = effectiveCg;   // (almost) no reserve buoyancy: nothing to trim with
            }
        }

        /// <summary>Buoyancy of the level hull with its origin <paramref name="originY"/> metres above the sea, N.</summary>
        public float LevelBuoyancy(float originY, out Vector3 centreLocal, out float fraction)
        {
            float sum = 0f, sub = 0f, volume = 0f;
            Vector3 c = Vector3.zero;
            for (int i = 0; i < Parts.Length; i++)
            {
                ShipPart p = Parts[i];
                if (p == null || p.IsDetached()) continue;
                float h = PartHeight[i];
                if (h <= 0.001f) continue;
                float d = p.GetDisplacement();
                float s = Mathf.Clamp01((h * 0.5f - (originY + PartLocal[i].y)) / h);
                float b = Mathf.Lerp(1.2f, 1000f, s) * 9.81f * d;
                sum += b;
                c += PartLocal[i] * b;
                sub += s * d;
                volume += d;
            }
            centreLocal = sum > 0f ? c / sum : Vector3.zero;
            fraction = volume > 0f ? sub / volume : 0f;
            return sum;
        }

        /// <summary>
        /// The game's forward drag on the level hull with its origin <paramref name="originY"/> metres above the sea,
        /// N per (m/s)^2: each part's drag scales with its own mass and its own submerged share.
        /// </summary>
        public float LevelForwardDrag(float originY)
        {
            float sum = 0f;
            for (int i = 0; i < Parts.Length; i++)
            {
                ShipPart p = Parts[i];
                if (p == null || p.IsDetached()) continue;
                float h = PartHeight[i];
                if (h <= 0.001f) continue;
                float s = Mathf.Clamp01((h * 0.5f - (originY + PartLocal[i].y)) / h);
                sum += p.GetDirectionalDrag().z * p.mass * s;
            }
            return sum;
        }

        /// <summary>Finds the level floating state with blown tanks: buoyancy = weight.</summary>
        public void SolveSurfaced()
        {
            Vector3 c;
            float f;
            Floats = MaxBuoyancy > Weight * 1.001f;
            if (!Floats)
            {
                SurfacedOriginY = 0f;
                SurfacedCentreLocal = BuoyancyCentreLocal;
                SurfacedFraction = 1f;
                SurfacedDraft = -KeelLocalY;
                return;
            }
            float lo = -500f, hi = 500f;      // buoyancy falls as the origin rises
            for (int i = 0; i < 48; i++)
            {
                float mid = 0.5f * (lo + hi);
                if (LevelBuoyancy(mid, out c, out f) > Weight) lo = mid;
                else hi = mid;
            }
            SurfacedOriginY = 0.5f * (lo + hi);
            LevelBuoyancy(SurfacedOriginY, out c, out f);
            SurfacedCentreLocal = c;
            SurfacedFraction = f;
            SurfacedDraft = -(SurfacedOriginY + KeelLocalY);
        }

        /// <summary>
        /// Stiffness of the level floating state against roll (x) and pitch (z), as metacentric heights in metres:
        /// the pendulum part (buoyancy centre above the centre of mass) plus what partly submerged parts away from the
        /// centre add. Negative = the hull would turn over or stand on end.
        /// </summary>
        public Vector2 SurfacedStability()
        {
            float pendulum = 0f, rollPlane = 0f, pitchPlane = 0f, total = 0f;
            for (int i = 0; i < Parts.Length; i++)
            {
                ShipPart p = Parts[i];
                if (p == null || p.IsDetached()) continue;
                float h = PartHeight[i];
                if (h <= 0.001f) continue;
                float d = p.GetDisplacement();
                float raw = (h * 0.5f - (SurfacedOriginY + PartLocal[i].y)) / h;
                float b = Mathf.Lerp(1.2f, 1000f, Mathf.Clamp01(raw)) * 9.81f * d;
                Vector3 r = PartLocal[i] - MassCentreLocal;
                total += b;
                pendulum += b * r.y;
                if (raw > 0f && raw < 1f)
                {
                    float k = 998.8f * 9.81f * d / h;     // N per metre of heave of this part
                    rollPlane += k * r.x * r.x;
                    pitchPlane += k * r.z * r.z;
                }
            }
            if (total <= 0f) return Vector2.zero;
            return new Vector2((pendulum + rollPlane) / total, (pendulum + pitchPlane) / total);
        }

        /// <summary>
        /// The box of all solid colliders under a transform, in that transform's space. Works on a template that was
        /// never active (it reads the collider shapes, not their live bounds). False: no collider found.
        /// </summary>
        public static bool TryLocalBounds(Transform root, bool includeInactive, out Bounds box)
        {
            bool any = false;
            box = new Bounds(Vector3.zero, Vector3.zero);
            Collider[] cols = root.GetComponentsInChildren<Collider>(includeInactive);
            Vector3[] corners = new Vector3[8];
            for (int i = 0; i < cols.Length; i++)
            {
                Collider c = cols[i];
                if (c == null || !c.enabled || c.isTrigger) continue;
                Bounds lb;
                Transform space = c.transform;
                MeshCollider mc = c as MeshCollider;
                BoxCollider bc = c as BoxCollider;
                if (mc != null && mc.sharedMesh != null) lb = mc.sharedMesh.bounds;
                else if (bc != null) lb = new Bounds(bc.center, bc.size);
                else
                {
                    lb = c.bounds;       // world box of anything else
                    space = null;
                }
                Vector3 mn = lb.min, mx = lb.max;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 p = new Vector3((k & 1) == 0 ? mn.x : mx.x, (k & 2) == 0 ? mn.y : mx.y, (k & 4) == 0 ? mn.z : mx.z);
                    corners[k] = root.InverseTransformPoint(space != null ? space.TransformPoint(p) : p);
                }
                for (int k = 0; k < 8; k++)
                {
                    if (!any)
                    {
                        box = new Bounds(corners[k], Vector3.zero);
                        any = true;
                    }
                    else box.Encapsulate(corners[k]);
                }
            }
            return any;
        }

        private void MeasureBounds()
        {
            Bounds box;
            bool any = TryLocalBounds(Ship.transform, false, out box);
            if (!any)
            {
                // no colliders: fall back to the buoyancy points
                for (int i = 0; i < PartLocal.Length; i++)
                {
                    float half = 0.5f * PartHeight[i];
                    Vector3 a = PartLocal[i] - new Vector3(0f, half, 0f), b = PartLocal[i] + new Vector3(0f, half, 0f);
                    if (!any)
                    {
                        box = new Bounds(a, Vector3.zero);
                        any = true;
                    }
                    box.Encapsulate(a);
                    box.Encapsulate(b);
                }
            }
            LocalBounds = box;
            KeelLocalY = box.min.y;
            TopLocalY = box.max.y;
        }

        /// <summary>The buoyancy the game applies to the hull right now, N.</summary>
        public float CurrentBuoyancy()
        {
            float sea = Datum.LocalSeaY;
            float sum = 0f;
            for (int i = 0; i < Parts.Length; i++)
            {
                ShipPart p = Parts[i];
                if (p == null || p.IsDetached()) continue;
                float h = PartHeight[i];
                if (h <= 0.001f) continue;
                Transform ft = p.GetJobTransforms();
                if (ft == null) continue;
                float s = Mathf.Clamp01((h * 0.5f - (ft.position.y - sea)) / h);
                sum += Mathf.Lerp(1.2f, 1000f, s) * 9.81f * p.GetDisplacement();
            }
            return sum;
        }

        /// <summary>The buoyancy the hull that is still attached would have fully under water, with its flooding as it is now, N.</summary>
        public float FloatableBuoyancy()
        {
            float volume = 0f;
            for (int i = 0; i < Parts.Length; i++)
            {
                ShipPart p = Parts[i];
                if (p == null || p.IsDetached()) continue;
                volume += p.GetDisplacement();
            }
            return 1000f * 9.81f * volume;
        }

        /// <summary>Displacement-weighted submerged fraction of the hull, 0..1.</summary>
        public float SubmergedFraction()
        {
            float sea = Datum.LocalSeaY;
            float sum = 0f, volume = 0f;
            for (int i = 0; i < Parts.Length; i++)
            {
                ShipPart p = Parts[i];
                if (p == null || p.IsDetached()) continue;
                float h = PartHeight[i];
                if (h <= 0.001f) continue;
                Transform ft = p.GetJobTransforms();
                if (ft == null) continue;
                float d = p.GetDisplacement();
                sum += Mathf.Clamp01((h * 0.5f - (ft.position.y - sea)) / h) * d;
                volume += d;
            }
            return volume > 0f ? sum / volume : 0f;
        }

        public int AttachedParts()
        {
            int n = 0;
            for (int i = 0; i < Parts.Length; i++)
                if (Parts[i] != null && !Parts[i].IsDetached()) n++;
            return n;
        }

        /// <summary>One line per part, for logs.</summary>
        public string Describe()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < Parts.Length; i++)
            {
                ShipPart p = Parts[i];
                if (p == null) continue;
                Vector3 l = PartLocal[i];
                Vector3 drag = p.GetDirectionalDrag();
                sb.Append("  part ").Append(i).Append(" '").Append(p.name).Append("' at (")
                  .Append(l.x.ToString("0.##", inv)).Append(", ").Append(l.y.ToString("0.##", inv)).Append(", ").Append(l.z.ToString("0.##", inv))
                  .Append(") height ").Append(PartHeight[i].ToString("0.##", inv))
                  .Append(" displacement ").Append(p.GetDisplacement().ToString("0.#", inv))
                  .Append(" mass ").Append(p.mass.ToString("0", inv))
                  .Append(" drag (").Append(drag.x.ToString("0.###", inv)).Append(", ").Append(drag.y.ToString("0.###", inv)).Append(", ").Append(drag.z.ToString("0.###", inv)).Append(")")
                  .Append(p.IsDetached() ? " DETACHED" : "").Append('\n');
            }
            return sb.ToString();
        }
    }
}
