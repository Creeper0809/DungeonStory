using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Render-only history. Never extrapolates beyond an observed position.
    internal struct CharacterMotion
    {
        private Vector2 from, target;
        private double started, observedAt, travelSeconds;
        private bool initialized;
        private Vector2 waypoint;
        private double waypointSeconds;
        internal double WaypointAt => started + waypointSeconds;

        internal void Reset() => initialized = false;
        internal void Rebase(Vector2 offset) { from += offset; target += offset; waypoint += offset; }

        internal void Observe(Vector2 position, double now, double duration, bool continuous, float speedLimit = 0,
            bool airborne = false, Vector2? landing = null)
        {
            if (!initialized || !continuous)
            {
                from = target = position; started = observedAt = now; travelSeconds = waypointSeconds = 0; initialized = true;
                return;
            }
            double interval = System.Math.Max(0, now-observedAt);
            observedAt = now;
            if (position == target && !landing.HasValue) return;
            double remainingWaypoint = System.Math.Max(0, WaypointAt-now);
            var previousTarget = target;
            from = Read(now); target = position; started = now;
            if (!airborne && !landing.HasValue && remainingWaypoint <= 0 &&
                Mathf.Abs(target.y - previousTarget.y) < 0.01f && Mathf.Abs(from.y - target.y) > 0.05f)
                from.y = target.y;
            // A rendered frame can observe several simulation ticks at once. Do not
            // compress their complete displacement into one work tick.
            travelSeconds = System.Math.Max(duration, interval);
            // Gravity and the authored jump curve can move vertically faster than walking.
            // Limiting the whole arc by walking speed leaves the feet airborne at the next step.
            if (speedLimit > 0)
                travelSeconds = System.Math.Max(travelSeconds,
                    (airborne || landing.HasValue || remainingWaypoint > 0 ? Mathf.Abs(from.x-target.x) : Vector2.Distance(from,target))/speedLimit);
            if (remainingWaypoint > 0)
            {
                waypointSeconds = remainingWaypoint;
                travelSeconds = System.Math.Max(travelSeconds, waypointSeconds + duration);
            }
            else if (landing.HasValue)
            {
                waypoint = landing.Value;
                float before = Vector2.Distance(from,waypoint), after = Vector2.Distance(waypoint,target);
                waypointSeconds = before + after > 0 ? travelSeconds * before / (before+after) : 0;
            }
            else waypointSeconds = 0;
        }

        internal double CompletesAt() => started+travelSeconds;

        // Orientation follows the same segment as the displayed feet, including the
        // final interpolated stride after navigation has already selected a new task.
        internal Vector2 Direction(double now)
        {
            if (!initialized || now >= CompletesAt()) return Vector2.zero;
            return waypointSeconds > 0 && now < WaypointAt ? waypoint-from :
                waypointSeconds > 0 ? target-waypoint : target-from;
        }

        internal Vector2 Read(double now)
        {
            double elapsed = now-started;
            if (waypointSeconds > 0)
            {
                if (elapsed <= waypointSeconds)
                    return Vector2.Lerp(from,waypoint,Mathf.Clamp01((float)(elapsed/waypointSeconds)));
                return Vector2.Lerp(waypoint,target,Mathf.Clamp01((float)((elapsed-waypointSeconds)/System.Math.Max(.000001,travelSeconds-waypointSeconds))));
            }
            return travelSeconds <= 0 ? target : Vector2.Lerp(from,target,Mathf.Clamp01((float)(elapsed/travelSeconds)));
        }

        internal Vector2 Offset(double now, float pixelSize)
        {
            var point = Read(now);
            if (pixelSize > 0)
                point = new Vector2(Mathf.Round(point.x/pixelSize), Mathf.Round(point.y/pixelSize))*pixelSize;
            return point-target;
        }
    }

    // Furniture alignment is a local pose offset, separate from observed navigation.
    internal struct CharacterPoseOffset
    {
        private Vector2 from, target;
        private double started;
        private float speed;
        private bool initialized;
        internal void Reset() => initialized = false;
        internal void Observe(Vector2 offset, double now, float cellsPerSecond, bool continuous, double waitUntil = 0)
        {
            if (!initialized || !continuous) { from = target = offset; started = now; initialized = true; }
            else { from = Read(now); target = offset; started = System.Math.Max(now,waitUntil); }
            speed = cellsPerSecond;
        }
        internal Vector2 Read(double now) => Vector2.MoveTowards(from, target, speed * Mathf.Max(0, (float)(now-started)));
        internal Vector2 Offset(double now) => Read(now)-target;
    }
    // A bed entry owns only its displayed approach and reclining clock.
    internal struct CharacterBedEntry
    {
        private Vector2 from, doorway, standing, targetBed;
        private double started, doorwayAt, arrivedAt, previousElapsed;
        private float speed;
        private bool initialized;

        internal Vector2 Read(Vector2 current, Vector2 navigation, Vector2 bed, double now,
            double elapsed, float walkingSpeed, bool continuous, float exit, out float blend)
        {
            if (!initialized || !continuous || bed != targetBed || elapsed < previousElapsed)
            {
                initialized = true; targetBed = bed;
                from = current; doorway = navigation; standing = new Vector2(bed.x, navigation.y);
                speed = walkingSpeed; started = now;
                doorwayAt = now + (speed > 0 ? Vector2.Distance(from, doorway) / speed : 0);
                arrivedAt = doorwayAt + (speed > 0 ? Vector2.Distance(doorway, standing) / speed : 0);
                // A newly visible actor already using a bed resumes its current pose.
                if (current == bed) arrivedAt = doorwayAt = now - elapsed;
            }
            previousElapsed = elapsed;
            blend = Mathf.SmoothStep(0, 1, Mathf.Clamp01((float)((now - arrivedAt) / .55)));
            blend *= exit;
            if (now < doorwayAt) return Vector2.MoveTowards(from, doorway, speed * (float)(now - started));
            if (now < arrivedAt) return Vector2.MoveTowards(doorway, standing, speed * (float)(now - doorwayAt));
            return Vector2.Lerp(standing, bed, blend);
        }
    }

}
