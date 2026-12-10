using System;
using UnityEngine;

namespace TeslaRoadster.UI
{
    // The first point on each closed route is its berth, fishing ground or patrol origin.
    public sealed class AuroraHarbourService : MonoBehaviour
    {
        [SerializeField] private Vector3[] path;
        [SerializeField] private float cruiseSpeed, dwellSeconds;
        [SerializeField] private Transform mainRotor, tailRotor;
        private float[] metres;
        private float station, speed, waiting;
        private AuroraTrafficAvoidance avoidance;
        private BoxCollider bodyCollider;
        private Rigidbody body;
        private Vector3 probeCenter, probeHalfExtents;
        private float nextObstacleCheck;
        private float cachedObstacleGap = float.PositiveInfinity;
        private Transform visualChild;
        private Vector3 visualRestPos;
        private Quaternion visualRestRot;
        private float smoothedBank, smoothedPitch, bobPhase;
        private MeshRenderer navPort, navStarboard, navMast, heliStrobe;
        private Material ownedRedMat, ownedGreenMat, ownedWhiteMat;
        private bool navLightsLit;

        public void Configure(Vector3[] points, float cruise, float dwell, Transform rotor, Transform tail)
        {
            path = points;
            cruiseSpeed = cruise;
            dwellSeconds = dwell;
            mainRotor = rotor;
            tailRotor = tail;
            InitializeRoute();
        }

        private void PlaceAtBerth()
        {
            transform.SetPositionAndRotation(path[0], RotationAt(0f));
            if (body != null)
            {
                body.position = transform.position;
                body.rotation = transform.rotation;
            }
        }

        private void Awake()
        {
            avoidance = new AuroraTrafficAvoidance();
            bodyCollider = GetComponent<BoxCollider>();
            body = GetComponent<Rigidbody>();
            if (bodyCollider != null)
            {
                probeCenter = bodyCollider.center;
                probeHalfExtents = bodyCollider.size * .5f;
                probeHalfExtents.y = Mathf.Max(.2f, probeHalfExtents.y * .42f);
                probeCenter.y += bodyCollider.size.y * .08f;
            }
            if (transform.childCount > 0)
            {
                visualChild = transform.GetChild(0);
                visualRestPos = visualChild.localPosition;
                visualRestRot = visualChild.localRotation;
            }
            bobPhase = Mathf.Abs(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this) % 97) * .17f;
            InitializeRoute();
            if (Application.isPlaying) BuildNavigationLights();
        }

        private void OnDestroy()
        {
            DestroyOwned(ownedRedMat);
            DestroyOwned(ownedGreenMat);
            DestroyOwned(ownedWhiteMat);
            ownedRedMat = ownedGreenMat = ownedWhiteMat = null;
        }

        private static void DestroyOwned(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private void BuildNavigationLights()
        {
            if (bodyCollider == null || ownedRedMat != null) return;
            ownedRedMat = MakeBeaconMat("Aurora Harbour Red", new Color(1f, .16f, .12f), 2.4f);
            ownedGreenMat = MakeBeaconMat("Aurora Harbour Green", new Color(.14f, 1f, .42f), 2.2f);
            ownedWhiteMat = MakeBeaconMat("Aurora Harbour White", new Color(1f, .96f, .86f), 2.4f);
            Vector3 c = bodyCollider.center;
            Vector3 h = bodyCollider.size * .5f;
            Transform parent = visualChild != null ? visualChild : transform;
            if (mainRotor != null)
            {
                heliStrobe = CreateBeaconCube(parent, "Heli_Strobe",
                    new Vector3(c.x, c.y - h.y * .45f, c.z - h.z * .55f), new Vector3(.24f, .24f, .24f), ownedRedMat);
                navMast = CreateBeaconCube(parent, "Heli_NavWhite",
                    new Vector3(c.x, c.y + h.y * .15f, c.z + h.z * .68f), new Vector3(.26f, .18f, .26f), ownedWhiteMat);
            }
            else
            {
                float deckY = c.y + h.y * .32f;
                navPort = CreateBeaconCube(parent, "NavLight_Port",
                    new Vector3(c.x - h.x * .82f, deckY, c.z + h.z * .38f), new Vector3(.22f, .22f, .22f), ownedRedMat);
                navStarboard = CreateBeaconCube(parent, "NavLight_Starboard",
                    new Vector3(c.x + h.x * .82f, deckY, c.z + h.z * .38f), new Vector3(.22f, .22f, .22f), ownedGreenMat);
                navMast = CreateBeaconCube(parent, "NavLight_Mast",
                    new Vector3(c.x, c.y + h.y * .86f, c.z + h.z * .10f), new Vector3(.26f, .26f, .26f), ownedWhiteMat);
            }
        }

        private static Material MakeBeaconMat(string matName, Color color, float emissionMul)
        {
            Shader shader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            var mat = new Material(shader) { name = matName, hideFlags = HideFlags.DontSave, color = color };
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * emissionMul);
            }
            return mat;
        }

        private static MeshRenderer CreateBeaconCube(Transform parent, string label, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = label;
            go.hideFlags = HideFlags.DontSave;
            Collider col = go.GetComponent<Collider>();
            if (col != null) DestroyOwned(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.enabled = false;
            return mr;
        }

        private void InitializeRoute()
        {
            station = speed = 0f;
            waiting = dwellSeconds;
            nextObstacleCheck = 0f;
            cachedObstacleGap = float.PositiveInfinity;
            metres = null;
            if (path == null || path.Length < 2) return;
            metres = new float[path.Length];
            for (int i = 1; i < path.Length; i++)
                metres[i] = metres[i - 1] + Vector3.Distance(path[i - 1], path[i]);
            if (metres[metres.Length - 1] < .0001f) { metres = null; return; }
            PlaceAtBerth();
        }

        private Quaternion RotationAt(float distance)
        {
            Vector3 direction = PointAt(distance + 2f) - PointAt(distance - 2f);
            return direction.sqrMagnitude > .0001f ? Quaternion.LookRotation(direction) : transform.rotation;
        }

        private Vector3 PointAt(float distance)
        {
            distance = Mathf.Repeat(distance, metres[metres.Length - 1]);
            int next = Array.BinarySearch(metres, distance);
            if (next >= 0) return path[next];
            next = ~next;
            return Vector3.Lerp(path[next - 1], path[next], Mathf.InverseLerp(metres[next - 1], metres[next], distance));
        }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f || metres == null) return;
            StepRoute(dt);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || metres == null) return;
            if (!Application.isPlaying)
            {
                StepRoute(dt);
                return;
            }
            if (mainRotor) mainRotor.Rotate(transform.up, 1080f * dt, Space.World);
            if (tailRotor) tailRotor.Rotate(transform.right, 1350f * dt, Space.World);

            AuroraEnvironmentController env = AuroraEnvironmentController.Current;
            bool dark = env != null && env.ShouldAutoHeadlights;
            float t = Time.time;

            if (visualChild != null)
            {
                float damp = 1f - Mathf.Exp(-4.5f * dt);
                if (mainRotor != null)
                {
                    Vector3 fwdNow = PointAt(station + 6f) - PointAt(station - 2f);
                    Vector3 fwdAhead = PointAt(station + 24f) - PointAt(station + 10f);
                    fwdNow.y = fwdAhead.y = 0f;
                    float turn = fwdNow.sqrMagnitude > 1e-3f && fwdAhead.sqrMagnitude > 1e-3f
                        ? Vector3.SignedAngle(fwdNow, fwdAhead, Vector3.up) : 0f;
                    float targetBank = Mathf.Clamp(-turn * .75f, -18f, 18f);
                    float targetPitch = Mathf.Clamp(speed / Mathf.Max(1f, cruiseSpeed) * 7.5f, 0f, 8.5f);
                    smoothedBank = Mathf.Lerp(smoothedBank, targetBank, damp);
                    smoothedPitch = Mathf.Lerp(smoothedPitch, targetPitch, damp);
                    visualChild.localRotation = visualRestRot * Quaternion.Euler(smoothedPitch, 0f, smoothedBank);
                }
                else
                {
                    float storm = env != null ? env.StormIntensity : 0f;
                    float swellAmp = 1f + storm * .9f;
                    float heave = Mathf.Sin(t * 1.15f + bobPhase) * .12f * swellAmp;
                    float roll = Mathf.Sin(t * .92f + bobPhase * 1.3f) * 1.85f * swellAmp;
                    float pitch = Mathf.Cos(t * 1.28f + bobPhase * .7f) * 1.05f * swellAmp;
                    visualChild.localPosition = visualRestPos + new Vector3(0f, heave, 0f);
                    visualChild.localRotation = visualRestRot * Quaternion.Euler(pitch, 0f, roll);
                }
            }

            if (heliStrobe != null)
            {
                bool strobeOn = (dark || true) && Mathf.Repeat(t, 1.1f) < .14f;
                if (heliStrobe.enabled != strobeOn) heliStrobe.enabled = strobeOn;
            }
            if (dark != navLightsLit)
            {
                navLightsLit = dark;
                if (navPort != null) navPort.enabled = dark;
                if (navStarboard != null) navStarboard.enabled = dark;
                if (navMast != null) navMast.enabled = dark;
            }
        }

        private void StepRoute(float dt)
        {
            if (waiting > 0f)
            {
                waiting -= dt;
                return;
            }
            float length = metres[metres.Length - 1];
            const float acceleration = .85f;
            float target = dwellSeconds > 0f ? Mathf.Min(cruiseSpeed, Mathf.Sqrt(2f * acceleration * (length - station))) : cruiseSpeed;
            if (Time.time >= nextObstacleCheck)
            {
                nextObstacleCheck = Time.time + .16f;
                cachedObstacleGap = StaticObstacleGap();
            }
            float obstacleGap = cachedObstacleGap;
            if (obstacleGap < float.PositiveInfinity)
                target = Mathf.Min(target, Mathf.Sqrt(2f * acceleration * Mathf.Max(0f, obstacleGap)));
            speed = Mathf.MoveTowards(speed, target, acceleration * dt);
            float step = Mathf.Min(speed * dt, obstacleGap);
            speed = dt > 1e-5f ? step / dt : 0f;
            cachedObstacleGap = Mathf.Max(0f, cachedObstacleGap - step);
            station += step;
            if (station >= length || (dwellSeconds > 0f && length - station < .02f))
            {
                station = dwellSeconds > 0f ? 0f : Mathf.Repeat(station, length);
                if (dwellSeconds > 0f) { speed = 0f; waiting = dwellSeconds; }
            }
            Vector3 nextPos = PointAt(station);
            Quaternion rotation = RotationAt(station);
            if (body != null && Application.isPlaying)
            {
                body.MovePosition(nextPos);
                body.MoveRotation(rotation);
            }
            else
            {
                transform.SetPositionAndRotation(nextPos, rotation);
                if (body != null)
                {
                    body.position = nextPos;
                    body.rotation = rotation;
                }
            }
        }

        private float StaticObstacleGap()
        {
            if (avoidance == null || bodyCollider == null || metres == null) return float.PositiveInfinity;
            // High-altitude patrol aircraft cruise well above terrain/buildings; skip empty-sky BoxCasts.
            if (mainRotor != null && path != null && path.Length > 0 && path[0].y > 50f) return float.PositiveInfinity;
            float lookAheadSpeed = Mathf.Max(speed, cruiseSpeed);
            float range = Mathf.Clamp(lookAheadSpeed * lookAheadSpeed / (2f * .85f) + lookAheadSpeed * 2f + 8f, 8f, 72f);
            Vector3 start = PointAt(station);
            for (float travelled = 0f; travelled < range; travelled += 8f)
            {
                float next = Mathf.Min(range, travelled + 8f);
                Vector3 end = PointAt(station + next);
                Vector3 direction = end - start;
                Quaternion rotation = Quaternion.LookRotation(direction.sqrMagnitude > .0001f ? direction : transform.forward);
                float gap = avoidance.ObstacleGap(transform, start + rotation * probeCenter,
                    probeHalfExtents, rotation, direction, includeTerrain: true);
                if (!float.IsPositiveInfinity(gap)) return Mathf.Max(0f, travelled + gap - 2f);
                start = end;
            }
            return float.PositiveInfinity;
        }
    }
}
