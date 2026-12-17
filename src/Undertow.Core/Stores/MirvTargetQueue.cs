using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>One aim of an SLB-36 (docs/SPEC.md 9.4): a sea point, or a unit (followed wherever it goes) or a track.</summary>
    public sealed class MirvAimEntry
    {
        /// <summary>Global metres; where the aim was when it was locked (or last seen).</summary>
        public GlobalPosition Point;
        /// <summary>The unit this aim follows; null for a sea point.</summary>
        public Unit TargetUnit;
        /// <summary>The boat's own track behind this aim; 0 for none.</summary>
        public int TrackId;
        public string Label;

        internal bool IsUnit { get { return !ReferenceEquals(TargetUnit, null); } }

        /// <summary>Where the aim is now: its unit's present position while the unit lives, the locked point otherwise.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal GlobalPosition CurrentPoint()
        {
            if (!ReferenceEquals(TargetUnit, null) && TargetUnit && !TargetUnit.disabled) return TargetUnit.GlobalPosition();
            return Point;
        }

        internal MirvAimEntry Copy()
        {
            return new MirvAimEntry { Point = Point, TargetUnit = TargetUnit, TrackId = TrackId, Label = Label };
        }

        /// <summary>The first three non-null aims (pure); null for none.</summary>
        internal static MirvAimEntry[] Compact(MirvAimEntry[] aims)
        {
            if (aims == null) return null;
            var list = new List<MirvAimEntry>();
            for (int i = 0; i < aims.Length && list.Count < MirvTargetQueue.MaxTargets; i++)
                if (aims[i] != null) list.Add(aims[i]);
            return list.Count == 0 ? null : list.ToArray();
        }

        /// <summary>The aims' locked points (pure).</summary>
        internal static GlobalPosition[] Points(MirvAimEntry[] aims)
        {
            if (aims == null) return new GlobalPosition[0];
            var points = new GlobalPosition[aims.Length];
            for (int i = 0; i < aims.Length; i++) points[i] = aims[i] != null ? aims[i].Point : default(GlobalPosition);
            return points;
        }
    }

    /// <summary>What <see cref="MirvTargetQueue.AddOrToggle"/> did.</summary>
    internal enum MirvQueueChange
    {
        None,
        Added,
        Removed,
        /// <summary>The queue was full: the oldest aim made way for this one.</summary>
        Replaced
    }

    /// <summary>
    /// The SLB-36's own aims on one boat (docs/SPEC.md 9.4): up to three independent targets, each a unit, a track or a
    /// sea point, locked by right-clicks on the map or taken from the game's own multi-target selection. The list
    /// logic is plain (no scene) and checked offline.
    /// </summary>
    public sealed class MirvTargetQueue
    {
        internal const int MaxTargets = 3;
        private static readonly Dictionary<int, MirvTargetQueue> boats = new Dictionary<int, MirvTargetQueue>();
        private readonly List<MirvAimEntry> entries = new List<MirvAimEntry>();
        /// <summary>The native hostile selection last synced, so a changed selection syncs once.</summary>
        private string nativeSignature = "";

        public int Count { get { return entries.Count; } }
        internal IList<MirvAimEntry> Entries { get { return entries.AsReadOnly(); } }
        internal MirvAimEntry this[int index] { get { return entries[index]; } }
        /// <summary>Bumped on every change, for anything drawing the list.</summary>
        internal int Revision { get; private set; }

        /// <summary>The queue of one boat if already allocated, without creating one.</summary>
        internal static MirvTargetQueue Peek(Unit boat)
        {
            if (!boat) return null;
            MirvTargetQueue queue;
            return boats.TryGetValue(boat.GetInstanceID(), out queue) ? queue : null;
        }

        /// <summary>The queue of one boat (made on first use).</summary>
        internal static MirvTargetQueue For(Unit boat)
        {
            if (!boat) return null;
            int key = boat.GetInstanceID();
            MirvTargetQueue queue;
            if (!boats.TryGetValue(key, out queue))
            {
                queue = new MirvTargetQueue();
                boats[key] = queue;
            }
            return queue;
        }

        /// <summary>The queue of one boat if it has one; nothing is made.</summary>
        internal static MirvTargetQueue Existing(Unit boat)
        {
            if (!boat) return null;
            MirvTargetQueue queue;
            return boats.TryGetValue(boat.GetInstanceID(), out queue) ? queue : null;
        }

        /// <summary>
        /// A lock on <paramref name="entry"/>: an aim already on the same unit, or within <paramref name="toggleRadiusM"/>
        /// of it, is taken off again; otherwise it is added, and when three are held already the oldest makes way.
        /// </summary>
        internal MirvQueueChange AddOrToggle(MirvAimEntry entry, float toggleRadiusM)
        {
            if (entry == null) return MirvQueueChange.None;
            for (int i = 0; i < entries.Count; i++)
            {
                MirvAimEntry held = entries[i];
                bool sameUnit = entry.IsUnit && held.IsUnit && ReferenceEquals(entry.TargetUnit, held.TargetUnit);
                bool sameTrack = entry.TrackId != 0 && held.TrackId == entry.TrackId;
                bool samePlace = !entry.IsUnit && !held.IsUnit && HorizontalDistance(held.Point, entry.Point) <= toggleRadiusM;
                if (sameUnit || sameTrack || samePlace)
                {
                    entries.RemoveAt(i);
                    Revision++;
                    return MirvQueueChange.Removed;
                }
            }
            MirvQueueChange change = MirvQueueChange.Added;
            if (entries.Count >= MaxTargets)
            {
                entries.RemoveAt(0);
                change = MirvQueueChange.Replaced;
            }
            entries.Add(entry);
            Revision++;
            return change;
        }

        internal void Clear()
        {
            if (entries.Count > 0) Revision++;
            entries.Clear();
        }

        /// <summary>The aims as an array of copies (for a launch), or null when none is held.</summary>
        internal MirvAimEntry[] Snapshot()
        {
            if (entries.Count == 0) return null;
            var copy = new MirvAimEntry[entries.Count];
            for (int i = 0; i < entries.Count; i++) copy[i] = entries[i].Copy();
            return copy;
        }

        internal static bool ShouldDowngradeQueuedEntry(bool hasTargetUnit, bool canStillFollow)
        {
            return hasTargetUnit && !canStillFollow;
        }

        /// <summary>
        /// Downgrades any previously imported live unit entry whose observation or communications authorization has
        /// expired, replacing its live reference with null (and lastKnownPosition when available). Manual pins stay intact.
        /// </summary>
        internal bool DowngradeUnobservedEntries(Platform.SubmarinePlatform boat)
        {
            return DowngradeUnobservedEntriesWith(
                delegate(Unit u) { return Display.SubmarineMapFog.CanFollowContact(boat, u); },
                delegate(Unit u)
                {
                    MirvAimEntry refreshed;
                    return Display.SubmarineMapFog.TryAuthorizedAimForUnit(boat, u, out refreshed) ? refreshed : null;
                });
        }

        internal bool DowngradeUnobservedEntriesWith(System.Func<Unit, bool> canFollow, System.Func<Unit, MirvAimEntry> refresh)
        {
            bool changed = false;
            for (int i = 0; i < entries.Count; i++)
            {
                MirvAimEntry e = entries[i];
                if (e == null) continue;
                bool hasUnit = !ReferenceEquals(e.TargetUnit, null);
                bool follow = hasUnit && canFollow != null && canFollow(e.TargetUnit);
                if (!ShouldDowngradeQueuedEntry(hasUnit, follow)) continue;
                MirvAimEntry refreshed = refresh != null ? refresh(e.TargetUnit) : null;
                if (refreshed != null)
                {
                    e.Point = refreshed.Point;
                    e.TargetUnit = refreshed.TargetUnit;
                }
                else
                {
                    e.TargetUnit = null;
                }
                changed = true;
            }
            if (changed) Revision++;
            return changed;
        }

        /// <summary>
        /// Takes the game's own hostile selection (up to three units) as the aims, replacing what is held. With no
        /// hostile unit selected nothing changes, so the captain's own sea-point pins stay. True when it changed.
        /// </summary>
        internal bool SyncFromNativeTargets(Unit ownShip, List<Unit> nativeTargets)
        {
            List<Unit> hostile = HostileOnly(ownShip, nativeTargets);
            if (hostile.Count == 0) return false;
            var picked = new List<MirvAimEntry>();
            Platform.SubmarinePlatform boat = ownShip ? ownShip.GetComponent<Platform.SubmarinePlatform>() : null;
            for (int i = 0; i < hostile.Count && picked.Count < MaxTargets; i++)
            {
                if (boat)
                {
                    MirvAimEntry aim;
                    if (!Display.SubmarineMapFog.TryAuthorizedAimForUnit(boat, hostile[i], out aim)) continue;
                    picked.Add(aim);
                }
                else picked.Add(EntryFor(hostile[i]));
            }
            return picked.Count > 0 && ReplaceWith(picked);
        }

        /// <summary>
        /// Whether the hostile selection differs from the one synced last (and remembers it). An empty selection is
        /// remembered too, so selecting the same units again after clearing them syncs again.
        /// </summary>
        internal bool NativeSelectionChanged(List<Unit> hostileUnits)
        {
            string signature = Signature(hostileUnits);
            if (signature == nativeSignature) return false;
            nativeSignature = signature;
            return hostileUnits != null && hostileUnits.Count > 0;
        }

        /// <summary>Replaces the aims with <paramref name="picked"/> (pure; at most three kept). True when the list changed.</summary>
        internal bool ReplaceWith(List<MirvAimEntry> picked)
        {
            bool same = picked != null && picked.Count == entries.Count;
            if (same)
                for (int i = 0; i < entries.Count; i++)
                {
                    MirvAimEntry a = entries[i], b = picked[i];
                    if (!(a.IsUnit && b.IsUnit && ReferenceEquals(a.TargetUnit, b.TargetUnit))) { same = false; break; }
                }
            if (same) return false;
            entries.Clear();
            if (picked != null)
                for (int i = 0; i < picked.Count && entries.Count < MaxTargets; i++)
                    if (picked[i] != null) entries.Add(picked[i]);
            Revision++;
            return true;
        }

        internal static float HorizontalDistance(GlobalPosition a, GlobalPosition b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static string Signature(List<Unit> units)
        {
            if (units == null || units.Count == 0) return "";
            var ids = new List<int>();
            for (int i = 0; i < units.Count; i++) if (!ReferenceEquals(units[i], null)) ids.Add(units[i].GetInstanceID());
            ids.Sort();
            var parts = new string[ids.Count];
            for (int i = 0; i < ids.Count; i++) parts[i] = ids[i].ToString();
            return string.Join(",", parts);
        }

        /// <summary>The live hostile units of a list, each once, in order (unit checks only; no scene queries).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<Unit> HostileOnly(Unit ownShip, List<Unit> units)
        {
            var hostile = new List<Unit>();
            if (units == null) return hostile;
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (!u || u.disabled || u == ownShip || u is Missile || hostile.Contains(u)) continue;
                if (ownShip && ownShip.NetworkHQ && u.NetworkHQ && u.NetworkHQ == ownShip.NetworkHQ) continue;
                hostile.Add(u);
            }
            return hostile;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static MirvAimEntry EntryFor(Unit unit)
        {
            string name = unit.definition ? unit.definition.unitName : unit.unitName;
            return new MirvAimEntry { Point = unit.GlobalPosition(), TargetUnit = unit, TrackId = 0, Label = name };
        }
    }
}
