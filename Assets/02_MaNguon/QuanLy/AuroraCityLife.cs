using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Populates outdoor benches, plazas, cafes, fountains, bus shelters, and coastal viewpoints
    /// on Aurora Island with real articulated citizens who sit, chat, exercise, check phones,
    /// take photos, react to walking players, and open 3D umbrellas in the rain.
    /// Strictly outdoor-only; pauses cleanly in pause menus and hides outside Free Roam.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuroraCityLife : MonoBehaviour
    {
        private enum SpotKind
        {
            BenchSit,
            ChatGroup,
            BusWait,
            ParkExercise,
            SightseePhoto
        }

        private sealed class Citizen
        {
            internal Transform root;
            internal AuroraTravellerVisuals visuals;
            internal HumanActivityMode baseActivity;
            internal SpotKind kind;
            internal Vector3 position;
            internal Vector3 baseForward;
            internal int seed;
            internal int tier; // 0 = low (35%), 1 = med (70%), 2 = high (100%)
            internal float phase;
            internal bool active;
            internal bool daytimeOnly;
        }

        public static AuroraCityLife Current { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = null;
        }

        private const float HideDistSq = 165f * 165f;
        private const float AnimateDistSq = 68f * 68f;
        private const int MaxCitizens = 96;

        private readonly List<Citizen> citizens = new List<Citizen>(MaxCitizens);
        private readonly RaycastHit[] supportHits = new RaycastHit[16];
        private Transform container;
        private AuroraNavigationMap navMap;
        private bool built;
        private bool forceHidden;
        private int appliedDensity = -1;
        private RoadsterIslandDrive cachedPlayerDrive;
        private CharacterController cachedWalker;
        private float nextActorSearchTime;

        public static AuroraCityLife Ensure(GameObject host)
        {
            if (Current != null) return Current;
            AuroraCityLife existing = host != null ? host.GetComponent<AuroraCityLife>() : null;
            if (existing == null) existing = FindAnyObjectByType<AuroraCityLife>();
            if (existing == null)
            {
                GameObject go = host != null ? host : new GameObject("Aurora City Life");
                existing = go.AddComponent<AuroraCityLife>();
            }
            Current = existing;
            return existing;
        }

        private void Awake()
        {
            if (Current != null && Current != this)
            {
                Destroy(this);
                return;
            }
            Current = this;
            AuroraGameSettings.Changed += HandleSettingsChanged;
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            AuroraGameSettings.Changed -= HandleSettingsChanged;
            for (int i = 0; i < citizens.Count; i++)
            {
                citizens[i].visuals?.Dispose();
                citizens[i].visuals = null;
            }
            citizens.Clear();
            if (container != null)
            {
                RoadsterQuickSetup.SafeDestroy(container.gameObject);
                container = null;
            }
        }

        private void HandleSettingsChanged()
        {
            ApplyDensityFilter();
        }

        private void ApplyDensityFilter()
        {
            AuroraGameSettings settings = AuroraGameSettings.HasInstance ? AuroraGameSettings.Instance : null;
            appliedDensity = settings != null ? settings.PedestrianDensity : 1;
            for (int i = 0; i < citizens.Count; i++)
            {
                Citizen c = citizens[i];
                if (c.root == null) continue;
                bool want = !forceHidden && c.tier <= appliedDensity;
                if (c.root.gameObject.activeSelf != want)
                {
                    c.root.gameObject.SetActive(want);
                    c.active = want;
                }
            }
        }

        private void Update()
        {
            if (!Application.isPlaying) return;
            AuroraGameModeController gm = AuroraGameModeController.Current;
            bool inFreeRoam = gm == null || gm.Mode == AuroraPlayMode.FreeRoam;

            if (!inFreeRoam)
            {
                if (!forceHidden)
                {
                    forceHidden = true;
                    ApplyDensityFilter();
                }
                return;
            }

            if (forceHidden)
            {
                forceHidden = false;
                if (built) ApplyDensityFilter();
            }

            if (!built)
            {
                BuildOutdoorPopulation();
                if (!built) return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 camPos = cam.transform.position;

            if (Time.time >= nextActorSearchTime)
            {
                nextActorSearchTime = Time.time + 2f;
                if (cachedWalker == null || !cachedWalker.gameObject.activeInHierarchy)
                    cachedWalker = FindAnyObjectByType<CharacterController>();
                if (cachedPlayerDrive == null || !cachedPlayerDrive.gameObject.activeInHierarchy)
                    cachedPlayerDrive = FindAnyObjectByType<RoadsterIslandDrive>();
            }

            bool walkerActive = cachedWalker != null && cachedWalker.enabled && cachedWalker.gameObject.activeInHierarchy;
            Vector3 walkerPos = walkerActive ? cachedWalker.transform.position : Vector3.zero;
            bool carFast = cachedPlayerDrive != null && cachedPlayerDrive.gameObject.activeInHierarchy &&
                           cachedPlayerDrive.TryGetComponent(out Rigidbody carRb) &&
                           (cachedPlayerDrive.NitroActive || carRb.linearVelocity.magnitude > 14f);
            Vector3 carPos = cachedPlayerDrive != null ? cachedPlayerDrive.transform.position : Vector3.zero;

            AuroraEnvironmentController env = AuroraEnvironmentController.Current;
            float rain = env != null ? env.RainIntensity : 0f;
            float hour = AuroraGameSettings.HasInstance && AuroraGameSettings.Instance != null
                ? AuroraGameSettings.Instance.TimeOfDayHours : 11.5f;
            bool daytime = hour >= 5.5f && hour <= 20.5f;
            float now = Time.time;

            for (int i = 0; i < citizens.Count; i++)
            {
                Citizen c = citizens[i];
                if (c.root == null || c.tier > appliedDensity) continue;

                if (c.daytimeOnly && !daytime)
                {
                    if (c.active)
                    {
                        c.root.gameObject.SetActive(false);
                        c.active = false;
                    }
                    continue;
                }

                Vector3 d = c.position - camPos;
                float distSq = d.x * d.x + d.y * d.y + d.z * d.z;
                bool visible = distSq <= HideDistSq;
                if (c.active != visible)
                {
                    c.root.gameObject.SetActive(visible);
                    c.active = visible;
                }
                if (!visible || distSq > AnimateDistSq) continue;

                bool rainActive = rain > .22f;
                bool holdUmbrella = rainActive && c.kind != SpotKind.BusWait && (c.seed % 6) != 0;
                bool shieldRain = rainActive && !holdUmbrella;
                bool waving = false;
                float lookYaw = Mathf.Sin(now * .55f + c.phase) * 14f;
                float lookPitch = 0f;
                HumanActivityMode activity = c.baseActivity;

                if (c.kind == SpotKind.SightseePhoto && carFast)
                {
                    Vector3 toCar = carPos - c.position;
                    if (toCar.sqrMagnitude < 24f * 24f && Mathf.Abs(toCar.y) < 4f)
                    {
                        lookYaw = Vector3.SignedAngle(c.baseForward, Vector3.ProjectOnPlane(toCar, Vector3.up), Vector3.up);
                        activity = rainActive ? HumanActivityMode.Chatting : HumanActivityMode.TakePhoto;
                    }
                }
                else if (walkerActive)
                {
                    Vector3 toWalker = walkerPos - c.position;
                    float wDistSq = toWalker.sqrMagnitude;
                    if (wDistSq < 6.5f * 6.5f && Mathf.Abs(toWalker.y) < 3f)
                    {
                        lookYaw = Vector3.SignedAngle(c.baseForward, Vector3.ProjectOnPlane(toWalker, Vector3.up), Vector3.up);
                        if (wDistSq < 4.5f * 4.5f && c.kind != SpotKind.BenchSit && (c.seed % 3) == 0)
                            waving = true;
                    }
                }

                if (activity == HumanActivityMode.CheckPhone)
                    lookPitch = 16f;

                bool holdPhone = !holdUmbrella &&
                    (activity == HumanActivityMode.CheckPhone ||
                     activity == HumanActivityMode.TakePhoto);

                c.visuals.SetHumanActivity(activity, holdUmbrella, holdPhone, now + c.phase);
                c.visuals.SetHumanExpression(lookYaw, lookPitch, shieldRain, waving, false, dt);
                c.visuals.StepHuman(0f, 0f, dt, distSq < 36f * 36f);
            }
        }

        private void BuildOutdoorPopulation()
        {
            IReadOnlyList<GameObject> pool = AuroraStreetTraffic.Current != null
                ? AuroraStreetTraffic.Current.SharedPeoplePool
                : null;
            if (pool == null || pool.Count == 0)
            {
                GameObject[] loaded = Resources.LoadAll<GameObject>("AuroraStreetNPCs");
                if (loaded == null || loaded.Length == 0) return;
                Array.Sort(loaded, (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
                pool = loaded;
            }

            built = true;
            TextAsset roadGraph = Resources.Load<TextAsset>("AuroraMap/Roads");
            if (roadGraph != null) navMap = new AuroraNavigationMap(roadGraph);

            GameObject containerGo = new GameObject("Aurora City Life Citizens");
            // The controller can live on the driving camera. World-space citizens belong to the scene.
            SceneManager.MoveGameObjectToScene(containerGo, gameObject.scene);
            container = containerGo.transform;

            Transform[] sceneTransforms = FindObjectsByType<Transform>();
            bool scheduledBuses = FindAnyObjectByType<AuroraBusStop>() != null;
            int seed = 101;
            int added = 0;

            for (int i = 0; i < sceneTransforms.Length && added < MaxCitizens; i++)
            {
                Transform t = sceneTransforms[i];
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                string name = t.name;
                // Imported fixtures also have a child named after the model's mesh.
                if (name.EndsWith(" · Mesh", StringComparison.Ordinal)) continue;
                Vector3 forward = Vector3.ProjectOnPlane(t.forward, Vector3.up);
                if (forward.sqrMagnitude < .01f)
                    forward = Vector3.ProjectOnPlane(-t.up, Vector3.up);
                forward.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, forward);

                if (name.StartsWith("Bench", StringComparison.OrdinalIgnoreCase))
                {
                    if ((seed % 2) == 0)
                    {
                        Vector3 sitPos = t.position + right * ((seed % 3 == 0 ? 1 : -1) * .36f);
                        if (TryGroundOutdoor(sitPos, 5.5f, out Vector3 grounded, out float groundY))
                        {
                            sitPos.y = groundY + .03f;
                            var mode = (seed % 4) == 0
                                ? HumanActivityMode.CheckPhone
                                : HumanActivityMode.Sitting;
                            SpawnCitizen(pool, sitPos, forward, SpotKind.BenchSit, mode, ref seed, ref added, daytimeOnly: false);
                        }
                    }
                    seed += 7;
                }
                else if (!scheduledBuses && name.StartsWith("Bus_Shelter", StringComparison.OrdinalIgnoreCase))
                {
                    int waitCount = (seed % 2) == 0 ? 2 : 1;
                    for (int w = 0; w < waitCount && added < MaxCitizens; w++)
                    {
                        Vector3 pos = t.position + forward * .35f + right * (w == 0 ? -.65f : .65f);
                        if (TryGroundOutdoor(pos, 3.2f, out Vector3 grounded, out _))
                        {
                            var mode = (w == 0)
                                ? HumanActivityMode.CheckPhone
                                : HumanActivityMode.Chatting;
                            SpawnCitizen(pool, grounded, forward, SpotKind.BusWait, mode, ref seed, ref added, daytimeOnly: false);
                        }
                    }
                    seed += 11;
                }
                else if (name.StartsWith("Bay_Cafe", StringComparison.OrdinalIgnoreCase) ||
                         name.StartsWith("Park_Fountain", StringComparison.OrdinalIgnoreCase) ||
                         name.StartsWith("Park_Gazebo", StringComparison.OrdinalIgnoreCase) ||
                         name.StartsWith("Park_Kiosk", StringComparison.OrdinalIgnoreCase) ||
                         name.StartsWith("Harbour_Terminal", StringComparison.OrdinalIgnoreCase))
                {
                    float radius = name.StartsWith("Park_Fountain", StringComparison.OrdinalIgnoreCase) ? 6.2f : 5.2f;
                    int groupCount = name.StartsWith("Park_Kiosk", StringComparison.OrdinalIgnoreCase) ? 2 : 3;
                    Vector3 center = t.position + forward * radius;
                    if (TryGroundOutdoor(center, 7.5f, out Vector3 centerGround, out _))
                    {
                        for (int g = 0; g < groupCount && added < MaxCitizens; g++)
                        {
                            float ang = g * (Mathf.PI * 2f / groupCount) + (seed % 5) * .35f;
                            Vector3 offset = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * .92f;
                            Vector3 pos = centerGround + offset;
                            if (TryGroundOutdoor(pos, 7.0f, out Vector3 grounded, out _))
                            {
                                Vector3 inward = (centerGround - pos);
                                inward.y = 0f;
                                if (inward.sqrMagnitude < .01f) inward = Vector3.forward;
                                SpawnStandingCitizen(pool, grounded, inward.normalized, SpotKind.ChatGroup,
                                    HumanActivityMode.Chatting, ref seed, ref added, daytimeOnly: false);
                            }
                        }
                    }
                    seed += 13;
                }
                else if (name.StartsWith("Park_Exercise_Set", StringComparison.OrdinalIgnoreCase) ||
                         name.StartsWith("Park_Playground", StringComparison.OrdinalIgnoreCase))
                {
                    Vector3 pos = t.position + right * 2.4f + forward * 1.4f;
                    if (TryGroundOutdoor(pos, 8.0f, out Vector3 grounded, out _))
                    {
                        SpawnStandingCitizen(pool, grounded, -right, SpotKind.ParkExercise,
                            HumanActivityMode.Exercising, ref seed, ref added, daytimeOnly: true);
                    }
                    seed += 17;
                }
                else if (name.StartsWith("Park_Sculpture", StringComparison.OrdinalIgnoreCase))
                {
                    Vector3 pos = t.position + forward * 3.8f + right * ((seed % 2 == 0 ? 1 : -1) * 1.2f);
                    if (TryGroundOutdoor(pos, 7.5f, out Vector3 grounded, out _))
                    {
                        Vector3 lookDir = t.position - grounded;
                        lookDir.y = 0f;
                        SpawnStandingCitizen(pool, grounded, lookDir.sqrMagnitude > .01f ? lookDir.normalized : Vector3.forward,
                            SpotKind.SightseePhoto, HumanActivityMode.TakePhoto, ref seed, ref added, daytimeOnly: false);
                    }
                    seed += 19;
                }
            }

            ApplyDensityFilter();
        }

        private bool TryGroundOutdoor(Vector3 pos, float minRoadDist, out Vector3 grounded, out float groundY)
        {
            grounded = pos;
            groundY = pos.y;
            if (navMap != null)
            {
                var p2 = new Vector2(pos.x, pos.z);
                if (navMap.TryRoadDirection(p2, minRoadDist, out Vector2 nearRoad, out _))
                {
                    if ((nearRoad - p2).sqrMagnitude < minRoadDist * minRoadDist)
                        return false;
                }
            }

            // The fixture determines the pedestrian level; a rooftop or balcony cannot inherit its activity.
            int hits = Physics.RaycastNonAlloc(pos + Vector3.up * .45f, Vector3.down, supportHits,
                1.20f, ~0, QueryTriggerInteraction.Ignore);
            float highest = float.NegativeInfinity;
            for (int i = 0; i < hits; i++)
            {
                var hit = supportHits[i];
                if (hit.normal.y < .78f || !IsOutdoorGround(hit.collider)) continue;
                highest = Mathf.Max(highest, hit.point.y);
            }
            if (highest < 2.1f) return false;
            groundY = highest;
            grounded = new Vector3(pos.x, highest, pos.z);
            return true;
        }

        private static bool IsOutdoorGround(Collider support)
        {
            if (support is TerrainCollider) return true;
            if (support is not MeshCollider mesh || !mesh.sharedMesh) return false;
            return mesh.sharedMesh.name is "TownPlots" or "SidewalkMesh" or "WestPlatforms" or "WestPromenade" or "MountainOverlookPad" ||
                mesh.name.StartsWith("Vỉa hè đường công cộng", StringComparison.Ordinal);
        }

        private void SpawnStandingCitizen(IReadOnlyList<GameObject> pool, Vector3 pos, Vector3 forward, SpotKind kind,
            HumanActivityMode mode, ref int seed, ref int added, bool daytimeOnly)
        {
            if (!Physics.CheckCapsule(pos + Vector3.up * .5f, pos + Vector3.up * 1.55f, .20f,
                    ~0, QueryTriggerInteraction.Ignore))
                SpawnCitizen(pool, pos, forward, kind, mode, ref seed, ref added, daytimeOnly);
        }

        private void SpawnCitizen(IReadOnlyList<GameObject> pool, Vector3 pos, Vector3 forward, SpotKind kind,
            HumanActivityMode mode, ref int seed, ref int added, bool daytimeOnly)
        {
            GameObject prefab = pool[Mathf.Abs(seed) % pool.Count];
            if (prefab == null) return;

            var root = new GameObject("Citizen_" + kind + "_" + added);
            root.transform.SetParent(container, false);
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
            root.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(forward.normalized, Vector3.up));

            GameObject visual = Instantiate(prefab, root.transform, false);
            foreach (Collider col in visual.GetComponentsInChildren<Collider>(true))
                col.enabled = false;

            var visuals = new AuroraTravellerVisuals(root.transform, visual.transform, walking: true);
            visuals.ApplyOutfitTint(seed);
            visuals.SetCadenceScale(1f, (seed % 23) * .31f);
            visuals.SetUmbrellaVariant(seed);

            int idx = added;
            int tier = (idx % 10) < 4 ? 0 : ((idx % 10) < 7 ? 1 : 2);
            citizens.Add(new Citizen
            {
                root = root.transform,
                visuals = visuals,
                baseActivity = mode,
                kind = kind,
                position = pos,
                baseForward = forward.normalized,
                seed = seed,
                tier = tier,
                phase = (seed % 31) * .23f,
                active = true,
                daytimeOnly = daytimeOnly
            });
            added++;
            seed += 5;
        }
    }
}
