// Copy alongside the UI lifecycle harness into Assets/Editor in its isolated fixture.
// Call TeslaRoadster.EditorTools.AuroraCameraQueryRegression.Run().
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using TeslaRoadster.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraCameraQueryRegression
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;

        public static void Run()
        {
            const int denseCount = 600;
            var root = new GameObject("Aurora camera saturated-query regression");
            root.hideFlags = HideFlags.DontSave;
            try
            {
                // Keep the camera inactive: query coverage needs no gameplay Awake/Start side effects.
                var cameraObject = new GameObject("Inactive query camera");
                cameraObject.SetActive(false);
                cameraObject.transform.SetParent(root.transform, false);
                AuroraIslandCamera camera = cameraObject.AddComponent<AuroraIslandCamera>();
                var origin = new Vector3(20000f, 20000f, 20000f);
                var colliders = new Collider[denseCount];
                for (int i = 0; i < colliders.Length; i++)
                {
                    var obstacle = new GameObject("Query obstacle " + i);
                    obstacle.transform.SetParent(root.transform, false);
                    obstacle.transform.position = origin + Vector3.down * (i + 1f);
                    var collider = obstacle.AddComponent<BoxCollider>();
                    collider.size = Vector3.one * .5f;
                    colliders[i] = collider;
                    if (i >= 512) obstacle.SetActive(false);
                }

                MethodInfo sphere = typeof(AuroraIslandCamera).GetMethod("SphereCastLobby", Members);
                MethodInfo ray = typeof(AuroraIslandCamera).GetMethod("RaycastLobby", Members);
                FieldInfo sphereBuffer = typeof(AuroraIslandCamera).GetField("lobbySphereHits", Members);
                FieldInfo rayBuffer = typeof(AuroraIslandCamera).GetField("lobbyGroundHits", Members);
                Require(sphere != null && ray != null && sphereBuffer != null && rayBuffer != null,
                    "Camera reusable physics query methods and buffers must exist.");

                foreach (int hitCount in new[] { 512, denseCount })
                {
                    for (int i = 512; i < colliders.Length; i++)
                        colliders[i].gameObject.SetActive(i < hitCount);
                    Physics.SyncTransforms();
                    // Each case must exercise initial growth and the allocating saturation fallback.
                    sphereBuffer.SetValue(camera, new RaycastHit[32]);
                    rayBuffer.SetValue(camera, new RaycastHit[32]);
                    VerifyQuery(camera, sphere,
                        new object[] { origin, .24f, Vector3.down, denseCount + 2f, null }, 4,
                        colliders, hitCount, "Sphere cast");
                    VerifyQuery(camera, ray,
                        new object[] { origin, Vector3.down, denseCount + 2f, null }, 3,
                        colliders, hitCount, "Ground ray");
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
                Physics.SyncTransforms();
            }
        }

        private static void VerifyQuery(AuroraIslandCamera camera, MethodInfo query, object[] args,
            int bufferIndex, Collider[] expected, int expectedCount, string label)
        {
            RaycastHit[] warmedBuffer = null;
            for (int pass = 0; pass < 4; pass++)
            {
                args[bufferIndex] = null;
                int count = (int)query.Invoke(camera, args);
                var buffer = (RaycastHit[])args[bufferIndex];
                Require(count == expectedCount && buffer != null && buffer.Length > count,
                    label + " must preserve all " + expectedCount + " hits with spare capacity (pass " + pass + ").");
                if (pass == 0) warmedBuffer = buffer;
                else Require(ReferenceEquals(warmedBuffer, buffer),
                    label + " must reuse its warmed buffer for stable saturation (pass " + pass + ").");

                var actual = new HashSet<Collider>();
                for (int i = 0; i < count; i++) actual.Add(buffer[i].collider);
                Require(actual.Count == expectedCount,
                    label + " must return every collider exactly once.");
                for (int i = 0; i < expectedCount; i++)
                    Require(actual.Contains(expected[i]), label + " omitted fixture collider " + i + ".");
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
#endif
