using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>Local visual inspection of the two Warden foredeck covers. The art file defines both hinges.</summary>
    public sealed class WardenElytra
    {
        private sealed class Leaf
        {
            internal Transform Part;
            internal Vector3 ParentAxis;
            internal Quaternion Closed;
            internal float Angle;
        }

        private static JObject doorPoses;
        private readonly List<Leaf> leaves = new List<Leaf>();
        public bool Open { get; private set; }
        public float Fraction { get; private set; }

        private WardenElytra() {}

        internal static WardenElytra Bind(Transform ship, Transform model)
        {
            // Older content packs use the original Warden hull.
            if (model.Find("Elytra_Door_Port") == null || model.Find("Elytra_Door_Stbd") == null) return null;
            try
            {
                if (doorPoses == null)
                {
                    using (Stream stream = typeof(WardenElytra).Assembly.GetManifestResourceStream("warden_elytra.json"))
                    {
                        if (stream == null) throw new InvalidDataException("Warden_elytra.json is missing from Undertow.Core");
                        using (StreamReader reader = new StreamReader(stream))
                            doorPoses = (JObject)JObject.Parse(reader.ReadToEnd())["doors"];
                    }
                }
                WardenElytra motion = new WardenElytra();
                Transform[] all = model.GetComponentsInChildren<Transform>(true);
                foreach (JProperty named in doorPoses.Properties())
                {
                    JToken pose = named.Value["unity"];
                    JArray axis = (JArray)pose["hingeAxis"];
                    Vector3 direction = new Vector3((float)axis[0], (float)axis[1], (float)axis[2]);
                    float angle = (float)pose["openAngleDeg"];
                    if (Mathf.Abs(direction.magnitude - 1f) > 0.001f || !(Mathf.Abs(angle) > 0f && Mathf.Abs(angle) <= 180f))
                        throw new InvalidDataException("Invalid Warden hinge " + named.Name);
                    foreach (Transform part in all)
                    {
                        if (part.name != named.Name && !part.name.StartsWith(named.Name + "_LOD", StringComparison.Ordinal)) continue;
                        // FBX parent axes may be rotated by the importer. The source axes are in the ship's Unity frame.
                        Vector3 parentAxis = part.parent.InverseTransformDirection(ship.TransformDirection(direction));
                        motion.leaves.Add(new Leaf { Part = part, Closed = part.localRotation, ParentAxis = parentAxis.normalized, Angle = angle });
                    }
                }
                if (motion.leaves.Count < 2) throw new InvalidDataException("Warden deck covers missing from imported model");
                return motion;
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: Warden cover preview unavailable: " + ex.Message);
                return null;
            }
        }

        public void Toggle() { Open = !Open; }

        internal void Tick(float elapsed)
        {
            float next = Mathf.MoveTowards(Fraction, Open ? 1f : 0f, elapsed / 1.4f);
            if (next == Fraction) return;
            Fraction = next;
            float eased = Mathf.SmoothStep(0f, 1f, Fraction);
            foreach (Leaf leaf in leaves)
                leaf.Part.localRotation = Quaternion.AngleAxis(leaf.Angle * eased, leaf.ParentAxis) * leaf.Closed;
        }
    }
}
