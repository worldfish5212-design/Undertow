using UnityEngine;

namespace Undertow.Content
{
    /// <summary>Move an aircraft cabin door along its two authored straight rails, in either direction.</summary>
    internal sealed class CabinDoorSlide
    {
        private readonly Vector3 closed, clear, open;
        private readonly float clearanceTravel, travel;
        private float distance;
        internal bool WantOpen;

        private CabinDoorSlide(Vector3 closed, Vector3 clear, Vector3 open)
        {
            this.closed = closed;
            this.clear = clear;
            this.open = open;
            clearanceTravel = Vector3.Distance(closed, clear);
            travel = clearanceTravel + Vector3.Distance(clear, open);
        }

        // The 0.9.5 pack has a closed door with only a window-sized hole in the cabin. It has no travel markers.
        internal static CabinDoorSlide FromMarkers(Vector3 closed, Vector3? clear, Vector3? open)
        {
            if (!clear.HasValue || !open.HasValue || closed == clear.Value || clear.Value == open.Value || closed == open.Value) return null;
            return new CabinDoorSlide(closed, clear.Value, open.Value);
        }

        internal Vector3 Step(float dt)
        {
            distance = Mathf.MoveTowards(distance, WantOpen ? travel : 0f, travel * dt / 1.5f);
            return distance <= clearanceTravel ? Vector3.Lerp(closed, clear, distance / clearanceTravel)
                : Vector3.Lerp(clear, open, (distance - clearanceTravel) / (travel - clearanceTravel));
        }
    }
}
