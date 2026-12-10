using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.UI
{
    // Braking only: callers keep their authored route stations and right-of-way rules.
    internal sealed class AuroraTrafficAvoidance
    {
        private const int MaxBufferSize = 512;
        private RaycastHit[] hits = new RaycastHit[64];
        private Collider[] overlaps = new Collider[64];

        internal float ObstacleGap(Transform owner, Vector3 center, Vector3 halfExtents, Quaternion rotation,
            Vector3 movement, HashSet<Rigidbody> routeBodies = null, Rigidbody playerBody = null, bool includeTerrain = false)
        {
            int count = Physics.OverlapBoxNonAlloc(center, halfExtents, overlaps, rotation, ~0, QueryTriggerInteraction.Ignore);
            while (count == overlaps.Length && overlaps.Length < MaxBufferSize)
            {
                System.Array.Resize(ref overlaps, Mathf.Min(MaxBufferSize, overlaps.Length * 2));
                count = Physics.OverlapBoxNonAlloc(center, halfExtents, overlaps, rotation, ~0, QueryTriggerInteraction.Ignore);
            }
            for (int i = 0; i < count; i++)
                if (IsObstacle(overlaps[i], owner, routeBodies, playerBody, includeTerrain)) return 0f;

            float length = movement.magnitude;
            if (length < .0001f) return float.PositiveInfinity;
            Vector3 dir = movement / length;
            count = Physics.BoxCastNonAlloc(center, halfExtents, dir, hits, rotation, length,
                ~0, QueryTriggerInteraction.Ignore);
            while (count == hits.Length && hits.Length < MaxBufferSize)
            {
                System.Array.Resize(ref hits, Mathf.Min(MaxBufferSize, hits.Length * 2));
                count = Physics.BoxCastNonAlloc(center, halfExtents, dir, hits, rotation, length,
                    ~0, QueryTriggerInteraction.Ignore);
            }
            float gap = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                if (!IsObstacle(hit.collider, owner, routeBodies, playerBody, includeTerrain)) continue;
                // A small upward road/sidewalk transition is support, not a wall.
                if (!(includeTerrain && hit.collider is TerrainCollider) &&
                    hit.normal.y > .65f && hit.point.y < center.y - halfExtents.y + .20f) continue;
                gap = Mathf.Min(gap, hit.distance);
            }
            return gap;
        }

        private static bool IsObstacle(Collider collider, Transform owner, HashSet<Rigidbody> routeBodies, Rigidbody playerBody,
            bool includeTerrain)
        {
            if (collider == null || collider.isTrigger || (!includeTerrain && collider is TerrainCollider) || collider.transform.IsChildOf(owner)) return false;
            Rigidbody body = collider.attachedRigidbody;
            return body == null || (body != playerBody && (routeBodies == null || !routeBodies.Contains(body)));
        }

        // Continuous relative sweep in the local road plane; unlike time samples this catches a fast crossing player.
        internal static float FootprintGap(Vector3 start, Vector3 end, float halfLength, float halfWidth,
            Vector3 obstacle, Vector3 obstacleForward, float obstacleLength, float obstacleWidth, Vector3 obstacleMovement)
        {
            Vector3 movement = end - start;
            movement.y = 0f;
            float length = movement.magnitude;
            if (length < .0001f) return float.PositiveInfinity;
            Vector3 forward = movement / length;
            Vector3 right = new Vector3(forward.z, 0f, -forward.x);
            Vector3 offset = obstacle - start;
            Vector3 relativeMovement = obstacleMovement - movement;
            float ahead = Vector3.Dot(offset, forward);
            float alongMovement = Vector3.Dot(relativeMovement, forward);
            float along = Mathf.Abs(Vector3.Dot(obstacleForward, forward));
            float across = Mathf.Abs(Vector3.Dot(obstacleForward, right));
            float extentForward = halfLength + obstacleLength * along + obstacleWidth * across;
            float extentSide = halfWidth + obstacleWidth * along + obstacleLength * across;
            float side = Vector3.Dot(offset, right);
            // Only an existing overlap may escape behind; a lateral crossing can still reach the rear footprint.
            if (ahead < 0f && alongMovement <= 0f && Mathf.Abs(side) <= extentSide) return float.PositiveInfinity;
            float enter = 0f, exit = 1f;
            if (!Clip(ahead, alongMovement, extentForward, ref enter, ref exit) ||
                !Clip(side, Vector3.Dot(relativeMovement, right), extentSide, ref enter, ref exit))
                return float.PositiveInfinity;
            return length * enter;
        }

        private static bool Clip(float position, float movement, float extent, ref float enter, ref float exit)
        {
            if (Mathf.Abs(movement) < .0001f) return Mathf.Abs(position) <= extent;
            float a = (-extent - position) / movement;
            float b = (extent - position) / movement;
            enter = Mathf.Max(enter, Mathf.Min(a, b));
            exit = Mathf.Min(exit, Mathf.Max(a, b));
            return enter <= exit;
        }
    }
}
