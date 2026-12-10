using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Spawns and animates articulated 3D wildlife strictly outdoors on Aurora Island:
    /// Seagulls over the coast, scattering park pigeons, golden retrievers &amp; shiba dogs,
    /// tabby cats, wild sika deer &amp; rabbits in upland clearings, and sunlit butterflies.
    /// Every ground animal enforces 2D building footprint exclusion + top-down terrain hit verification.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuroraIslandWildlife : MonoBehaviour
    {
        private enum Species
        {
            Seagull,
            ParkPigeon,
            DogGolden,
            DogShiba,
            CatTabby,
            SikaDeer,
            Rabbit,
            Butterfly
        }

        private sealed class Critter
        {
            internal Species species;
            internal Transform root;
            internal Transform body, neck, head, tail, wingL, wingR;
            internal Transform legFL, legFR, legBL, legBR;
            internal Quaternion neckRest, headRest, tailRest, wingLRest, wingRRest;
            internal Quaternion legFLRest, legFRRest, legBLRest, legBRRest;
            internal Vector3 homePos, pos, targetPos;
            internal float yaw, speed, cruiseSpeed;
            internal float minRoadDist;
            internal float pauseUntil;
            internal float panicUntil;
            internal float phase;
            internal float orbitRadius;
            internal int tier; // 1 = sparse, 2 = medium (default), 3 = abundant
            internal bool active;
            internal bool fleeing;
        }

        public static AuroraIslandWildlife Current { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = null;
        }

        private const float GroundHideDistSq = 165f * 165f;
        private const float AerialHideDistSq = 250f * 250f;
        private const float AnimateDistSq = 78f * 78f;

        private readonly List<Critter> critters = new List<Critter>(110);
        private readonly List<Bounds> buildingFootprints = new List<Bounds>(256);
        private Transform container;
        private AuroraNavigationMap navMap;
        private Terrain[] terrains;
        private bool built;
        private bool forceHidden;
        private int appliedDensity = -1;
        private RoadsterIslandDrive cachedDrive;
        private CharacterController cachedWalker;
        private float nextPlayerProbeTime;

        public static AuroraIslandWildlife Ensure(GameObject host)
        {
            if (Current != null) return Current;
            AuroraIslandWildlife existing = host != null ? host.GetComponent<AuroraIslandWildlife>() : null;
            if (existing == null) existing = FindAnyObjectByType<AuroraIslandWildlife>();
            if (existing == null)
            {
                GameObject go = host != null ? host : new GameObject("Aurora Island Wildlife");
                existing = go.AddComponent<AuroraIslandWildlife>();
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
            critters.Clear();
            buildingFootprints.Clear();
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
            appliedDensity = settings != null ? settings.WildlifeDensity : 2;
            for (int i = 0; i < critters.Count; i++)
            {
                Critter c = critters[i];
                if (c.root == null) continue;
                bool want = !forceHidden && appliedDensity > 0 && c.tier <= appliedDensity;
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

            AuroraGameSettings settings = AuroraGameSettings.HasInstance ? AuroraGameSettings.Instance : null;
            int density = settings != null ? settings.WildlifeDensity : 2;
            if (density <= 0)
            {
                if (appliedDensity != 0) ApplyDensityFilter();
                return;
            }

            if (!built)
            {
                BuildWildlife();
                if (!built) return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 camPos = cam.transform.position;

            if (Time.time >= nextPlayerProbeTime)
            {
                nextPlayerProbeTime = Time.time + 2f;
                if (cachedWalker == null || !cachedWalker.gameObject.activeInHierarchy)
                    cachedWalker = FindAnyObjectByType<CharacterController>();
                if (cachedDrive == null || !cachedDrive.gameObject.activeInHierarchy)
                    cachedDrive = FindAnyObjectByType<RoadsterIslandDrive>();
            }

            bool hasPlayer = false;
            Vector3 playerPos = Vector3.zero;
            float playerSpeed = 0f;
            if (cachedWalker != null && cachedWalker.enabled && cachedWalker.gameObject.activeInHierarchy)
            {
                hasPlayer = true;
                playerPos = cachedWalker.transform.position;
                playerSpeed = cachedWalker.velocity.magnitude;
            }
            else if (cachedDrive != null && cachedDrive.gameObject.activeInHierarchy)
            {
                hasPlayer = true;
                playerPos = cachedDrive.transform.position;
                if (cachedDrive.TryGetComponent(out Rigidbody rb))
                    playerSpeed = rb.linearVelocity.magnitude;
            }

            AuroraEnvironmentController env = AuroraEnvironmentController.Current;
            float rain = env != null ? env.RainIntensity : 0f;
            float hour = settings != null ? settings.TimeOfDayHours : 11.5f;
            bool sunDryDay = rain < .10f && hour >= 7.0f && hour <= 18.5f;
            float now = Time.time;

            for (int i = 0; i < critters.Count; i++)
            {
                Critter c = critters[i];
                if (c.root == null || c.tier > appliedDensity) continue;

                if (c.species == Species.Butterfly && !sunDryDay)
                {
                    if (c.active) { c.root.gameObject.SetActive(false); c.active = false; }
                    continue;
                }

                Vector3 d = c.pos - camPos;
                float distSq = d.x * d.x + d.y * d.y + d.z * d.z;
                float hideSq = c.species == Species.Seagull ? AerialHideDistSq : GroundHideDistSq;
                bool visible = distSq <= hideSq;
                if (c.active != visible)
                {
                    c.root.gameObject.SetActive(visible);
                    c.active = visible;
                }
                if (!visible) continue;

                bool animateBones = distSq <= AnimateDistSq;
                StepCritter(c, dt, now, hasPlayer, playerPos, playerSpeed, animateBones);
            }
        }

        private void StepCritter(Critter c, float dt, float now, bool hasPlayer, Vector3 playerPos, float playerSpeed, bool animate)
        {
            if (c.species == Species.Seagull)
            {
                float ang = now * (c.cruiseSpeed / Mathf.Max(8f, c.orbitRadius)) + c.phase;
                Vector3 next = c.homePos + new Vector3(Mathf.Cos(ang) * c.orbitRadius,
                    Mathf.Sin(ang * 2f + c.phase) * 2.4f, Mathf.Sin(ang) * c.orbitRadius);
                Vector3 dir = next - c.pos;
                c.pos = next;
                if (dir.sqrMagnitude > 1e-4f)
                {
                    float targetYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                    c.yaw = Mathf.MoveTowardsAngle(c.yaw, targetYaw, dt * 90f);
                }
                c.root.SetPositionAndRotation(c.pos, Quaternion.Euler(0f, c.yaw, -11f));
                if (animate)
                {
                    float glideCycle = Mathf.Sin(now * .55f + c.phase);
                    float flap = glideCycle > -.25f ? Mathf.Sin(now * 9.5f + c.phase) * 34f : 7f;
                    if (c.wingL != null) c.wingL.localRotation = c.wingLRest * Quaternion.Euler(0f, 0f, -flap);
                    if (c.wingR != null) c.wingR.localRotation = c.wingRRest * Quaternion.Euler(0f, 0f, flap);
                }
                return;
            }

            if (c.species == Species.Butterfly)
            {
                float t = now * 1.4f + c.phase;
                c.pos = c.homePos + new Vector3(
                    Mathf.Sin(t * .9f) * c.orbitRadius,
                    .65f + Mathf.Sin(t * 2.3f) * .35f,
                    Mathf.Cos(t * 1.1f) * c.orbitRadius);
                c.yaw = Mathf.Repeat(Mathf.Atan2(Mathf.Cos(t * .9f), -Mathf.Sin(t * 1.1f)) * Mathf.Rad2Deg, 360f);
                c.root.SetPositionAndRotation(c.pos, Quaternion.Euler(0f, c.yaw, 0f));
                if (animate)
                {
                    float flutter = Mathf.Sin(now * 24f + c.phase) * 48f;
                    if (c.wingL != null) c.wingL.localRotation = c.wingLRest * Quaternion.Euler(0f, 0f, -Mathf.Abs(flutter) - 8f);
                    if (c.wingR != null) c.wingR.localRotation = c.wingRRest * Quaternion.Euler(0f, 0f, Mathf.Abs(flutter) + 8f);
                }
                return;
            }

            // Ground wildlife AI
            float fleeRange = c.species == Species.SikaDeer ? 22f : (c.species == Species.Rabbit ? 14f : (c.species == Species.ParkPigeon ? 8.5f : 6.5f));
            if (hasPlayer)
            {
                Vector3 fromPlayer = c.pos - playerPos;
                fromPlayer.y = 0f;
                float pSq = fromPlayer.sqrMagnitude;
                bool threatening = pSq < fleeRange * fleeRange &&
                    (c.species == Species.SikaDeer || c.species == Species.Rabbit || c.species == Species.ParkPigeon || playerSpeed > 4.5f);
                if (threatening && fromPlayer.sqrMagnitude > .01f)
                {
                    c.fleeing = true;
                    c.panicUntil = now + (c.species == Species.ParkPigeon ? 2.4f : 3.2f);
                    c.pauseUntil = 0f;
                    Vector3 fleeDir = fromPlayer.normalized;
                    Vector3 desired = c.pos + fleeDir * (c.species == Species.ParkPigeon ? 12f : 14f);
                    if (TryValidateOutdoorGround(desired, c.minRoadDist, out Vector3 safeFlee))
                        c.targetPos = safeFlee;
                    else
                        c.targetPos = c.homePos;
                }
            }

            if (now >= c.panicUntil) c.fleeing = false;

            Vector3 toTarget = c.targetPos - c.pos;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude < .45f * .45f)
            {
                c.speed = Mathf.MoveTowards(c.speed, 0f, dt * 6f);
                if (now >= c.pauseUntil)
                {
                    float idleDur = c.species == Species.ParkPigeon ? 2.8f : (c.species == Species.CatTabby ? 5.5f : 3.8f);
                    c.pauseUntil = now + idleDur + (c.phase % 2.4f);
                    PickNewWanderTarget(c);
                }
            }
            else if (now >= c.pauseUntil || c.fleeing)
            {
                float desiredSpeed = c.fleeing
                    ? (c.species == Species.ParkPigeon ? 6.5f : c.cruiseSpeed * 2.35f)
                    : c.cruiseSpeed;
                c.speed = Mathf.MoveTowards(c.speed, desiredSpeed, dt * 7f);
                float stepDist = Mathf.Min(toTarget.magnitude, c.speed * dt);
                Vector3 candidate = c.pos + toTarget.normalized * stepDist;
                if (TryValidateOutdoorGround(candidate, c.minRoadDist * .8f, out Vector3 grounded))
                {
                    c.pos = grounded;
                }
                else
                {
                    c.targetPos = c.homePos;
                    c.pauseUntil = now + 1f;
                }
                float targetYaw = Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg;
                c.yaw = Mathf.MoveTowardsAngle(c.yaw, targetYaw, dt * (c.fleeing ? 320f : 180f));
            }
            else
            {
                c.speed = Mathf.MoveTowards(c.speed, 0f, dt * 6f);
            }

            // Pigeon brief flight arc while fleeing
            float liftY = 0f;
            if (c.species == Species.ParkPigeon && c.fleeing)
            {
                float rem = Mathf.Clamp01((c.panicUntil - now) / 2.4f);
                liftY = Mathf.Sin(rem * Mathf.PI) * 3.8f;
            }

            float hopY = 0f;
            if (c.species == Species.Rabbit && c.speed > .35f && animate)
            {
                hopY = Mathf.Abs(Mathf.Sin(now * 9.5f + c.phase)) * .16f;
            }

            c.root.SetPositionAndRotation(c.pos + Vector3.up * (liftY + hopY), Quaternion.Euler(0f, c.yaw, 0f));

            if (!animate) return;

            if (c.species == Species.ParkPigeon)
            {
                if (liftY > .15f)
                {
                    float flap = Mathf.Sin(now * 22f + c.phase) * 42f;
                    if (c.wingL != null) c.wingL.localRotation = c.wingLRest * Quaternion.Euler(0f, 0f, -flap);
                    if (c.wingR != null) c.wingR.localRotation = c.wingRRest * Quaternion.Euler(0f, 0f, flap);
                }
                else
                {
                    if (c.wingL != null) c.wingL.localRotation = c.wingLRest;
                    if (c.wingR != null) c.wingR.localRotation = c.wingRRest;
                    float peck = c.speed < .2f ? Mathf.Max(0f, Mathf.Sin(now * 5.2f + c.phase)) * 26f : Mathf.Sin(now * 10f + c.phase) * 9f;
                    if (c.head != null) c.head.localRotation = c.headRest * Quaternion.Euler(peck, 0f, 0f);
                }
                return;
            }

            // Quadruped locomotion + tail + grazing/sniffing head
            float strideFreq = c.speed > .25f ? Mathf.Clamp(c.speed * 3.2f, 4f, 13f) : 0f;
            float swing = c.speed > .25f ? Mathf.Sin(now * strideFreq + c.phase) * (c.species == Species.Rabbit ? 32f : 26f) : 0f;
            float rearSwing = c.species == Species.Rabbit ? swing : -swing;

            if (c.legFL != null) c.legFL.localRotation = c.legFLRest * Quaternion.Euler(swing, 0f, 0f);
            if (c.legFR != null) c.legFR.localRotation = c.legFRRest * Quaternion.Euler(c.species == Species.Rabbit ? swing : -swing, 0f, 0f);
            if (c.legBL != null) c.legBL.localRotation = c.legBLRest * Quaternion.Euler(rearSwing, 0f, 0f);
            if (c.legBR != null) c.legBR.localRotation = c.legBRRest * Quaternion.Euler(c.species == Species.Rabbit ? swing : swing, 0f, 0f);

            if (c.tail != null)
            {
                float tailWag = (c.species == Species.DogGolden || c.species == Species.DogShiba)
                    ? Mathf.Sin(now * 9.5f + c.phase) * 26f
                    : Mathf.Sin(now * 2.5f + c.phase) * 12f;
                c.tail.localRotation = c.tailRest * Quaternion.Euler(0f, tailWag, 0f);
            }

            float lookAround = c.speed < .2f ? Mathf.Sin(now * 1.4f + c.phase) * 18f : 0f;
            float grazePitch = 0f;
            if (c.species == Species.SikaDeer && c.speed < .2f)
                grazePitch = Mathf.Clamp(Mathf.Sin(now * 1.1f + c.phase) * 22f + 16f, 0f, 34f);
            if (c.neck != null) c.neck.localRotation = c.neckRest * Quaternion.Euler(grazePitch * .6f, lookAround * .4f, 0f);
            if (c.head != null) c.head.localRotation = c.headRest * Quaternion.Euler(grazePitch * .4f, lookAround * .6f, 0f);
        }

        private void PickNewWanderTarget(Critter c)
        {
            float rad = c.species == Species.SikaDeer ? 18f : (c.species == Species.ParkPigeon ? 5.5f : 9.5f);
            for (int a = 0; a < 5; a++)
            {
                float ang = (c.phase * 7.3f + Time.time * 1.7f + a * 1.37f) % (Mathf.PI * 2f);
                float r = rad * (.35f + .65f * ((a + 1) / 5f));
                Vector3 cand = c.homePos + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                if (TryValidateOutdoorGround(cand, c.minRoadDist, out Vector3 ok))
                {
                    c.targetPos = ok;
                    return;
                }
            }
            c.targetPos = c.homePos;
        }

        private void BuildWildlife()
        {
            GameObject[] prefabs = Resources.LoadAll<GameObject>("AuroraWildlife");
            if (prefabs == null || prefabs.Length == 0) return;
            built = true;

            var byName = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (GameObject go in prefabs)
                if (go != null) byName[go.name] = go;

            terrains = Terrain.activeTerrains;
            TextAsset roadGraph = Resources.Load<TextAsset>("AuroraMap/Roads");
            if (roadGraph != null) navMap = new AuroraNavigationMap(roadGraph);

            BuildBuildingExclusions();

            GameObject rootGo = new GameObject("Aurora Island Wildlife");
            rootGo.transform.SetParent(transform, false);
            container = rootGo.transform;

            // Collect curated outdoor anchors around parks, landmarks, harbour coast, and green hills
            var parkAnchors = new List<Vector3>();
            var coastAnchors = new List<Vector3>();
            Transform[] sceneObjs = FindObjectsByType<Transform>();
            for (int i = 0; i < sceneObjs.Length; i++)
            {
                Transform t = sceneObjs[i];
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                string n = t.name;
                if (n.StartsWith("Park_Fountain", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("Park_Gazebo", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("Park_Playground", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("Park_Sculpture", StringComparison.OrdinalIgnoreCase))
                {
                    parkAnchors.Add(t.position);
                }
                else if (n.StartsWith("Harbour_Terminal", StringComparison.OrdinalIgnoreCase) ||
                         n.StartsWith("Bay_Cafe", StringComparison.OrdinalIgnoreCase))
                {
                    coastAnchors.Add(t.position);
                }
            }

            if (parkAnchors.Count == 0) parkAnchors.Add(new Vector3(2680f, 4f, -260f));
            if (coastAnchors.Count == 0) coastAnchors.Add(new Vector3(2600f, 3f, 80f));

            int seed = 313;
            // 1. Seagulls (coastal sky over bay, harbour & shoreline)
            for (int i = 0; i < 16; i++)
            {
                Vector3 anchor = coastAnchors[i % coastAnchors.Count];
                float ang = i * 2.1f;
                Vector3 skyCenter = new Vector3(anchor.x + Mathf.Cos(ang) * (40f + (i % 4) * 35f),
                    17f + (i % 5) * 3.5f, anchor.z + Mathf.Sin(ang) * (45f + (i % 3) * 30f));
                SpawnCritter(byName, "Seagull", Species.Seagull, skyCenter, ref seed,
                    tier: i < 6 ? 1 : (i < 11 ? 2 : 3), orbitRadius: 18f + (i % 5) * 6f);
            }

            // 2. Park Pigeons in park lawns (small scattering flocks)
            for (int a = 0; a < parkAnchors.Count; a++)
            {
                int flockSize = 5;
                for (int k = 0; k < flockSize; k++)
                {
                    float ang = (k * 1.25f + a * .9f);
                    Vector3 cand = parkAnchors[a] + new Vector3(Mathf.Cos(ang) * (7.5f + (k % 3) * 2.5f), 0f,
                        Mathf.Sin(ang) * (7.5f + (k % 3) * 2.5f));
                    if (TryValidateOutdoorGround(cand, 10.5f, out Vector3 g))
                    {
                        SpawnCritter(byName, "ParkPigeon", Species.ParkPigeon, g, ref seed,
                            tier: k < 2 ? 1 : (k < 4 ? 2 : 3), orbitRadius: 0f);
                    }
                }
            }

            // 3. Butterflies near sunny park lawns / flowerbeds
            for (int a = 0; a < parkAnchors.Count; a++)
            {
                for (int k = 0; k < 3; k++)
                {
                    Vector3 cand = parkAnchors[a] + new Vector3(Mathf.Cos(k * 2.1f + a) * 6.5f, 0f,
                        Mathf.Sin(k * 2.1f + a) * 6.5f);
                    if (TryValidateOutdoorGround(cand, 9.0f, out Vector3 g))
                    {
                        SpawnCritter(byName, "Butterfly", Species.Butterfly, g, ref seed,
                            tier: k == 0 ? 1 : (k == 1 ? 2 : 3), orbitRadius: 2.2f + k * .6f);
                    }
                }
            }

            // 4. Island Dogs (Golden & Shiba) and Cats on validated parks/coastal lawns
            for (int i = 0; i < 16; i++)
            {
                Vector3 anchor = parkAnchors[i % parkAnchors.Count];
                Vector3 cand = anchor + new Vector3(Mathf.Cos(i * 1.67f) * (10f + (i % 4) * 5f), 0f,
                    Mathf.Sin(i * 1.67f) * (10f + (i % 4) * 5f));
                if (TryValidateOutdoorGround(cand, 15f, out Vector3 g))
                {
                    Species sp = (i % 3 == 0) ? Species.DogGolden : ((i % 3 == 1) ? Species.DogShiba : Species.CatTabby);
                    string key = sp == Species.DogGolden ? "Dog_Golden" : (sp == Species.DogShiba ? "Dog_Shiba" : "Cat_Tabby");
                    SpawnCritter(byName, key, sp, g, ref seed, tier: i < 5 ? 1 : (i < 11 ? 2 : 3), orbitRadius: 0f);
                }
            }

            // 5. Wild Sika Deer & Rabbits scattered across open green island terrain & clearings
            float centerX = 2400f, centerZ = 400f;
            if (terrains != null && terrains.Length > 0 && terrains[0] != null)
            {
                Bounds tb = terrains[0].terrainData.bounds;
                Vector3 tp = terrains[0].transform.position;
                centerX = tp.x + tb.center.x;
                centerZ = tp.z + tb.center.z;
            }

            int deerPlaced = 0, rabbitPlaced = 0;
            for (int probe = 0; probe < 180 && (deerPlaced < 12 || rabbitPlaced < 14); probe++)
            {
                float ang = probe * 2.39996f;
                float rad = 180f + (probe % 19) * 65f;
                Vector3 cand = new Vector3(centerX + Mathf.Cos(ang) * rad, 10f, centerZ + Mathf.Sin(ang) * rad);
                if (!TryValidateOutdoorGround(cand, 24f, out Vector3 g)) continue;
                if (g.y < 6.5f) continue;

                if (deerPlaced < 12 && (probe % 2) == 0)
                {
                    SpawnCritter(byName, "SikaDeer", Species.SikaDeer, g, ref seed,
                        tier: deerPlaced < 4 ? 1 : (deerPlaced < 9 ? 2 : 3), orbitRadius: 0f);
                    deerPlaced++;
                }
                else if (rabbitPlaced < 14)
                {
                    SpawnCritter(byName, "Rabbit", Species.Rabbit, g, ref seed,
                        tier: rabbitPlaced < 5 ? 1 : (rabbitPlaced < 10 ? 2 : 3), orbitRadius: 0f);
                    rabbitPlaced++;
                }
            }

            ApplyDensityFilter();
        }

        private void BuildBuildingExclusions()
        {
            buildingFootprints.Clear();
            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null || !mr.gameObject.activeInHierarchy) continue;
                Bounds b = mr.bounds;
                // Only large architectural buildings need exclusion footprints
                if (b.size.y < 3.6f || b.size.x < 4.0f || b.size.z < 4.0f) continue;
                if (b.size.x > 160f || b.size.z > 160f) continue; // Terrain / sea / large road patches handled by navMap + raycast

                string n = mr.gameObject.name;
                if (n.IndexOf("Terrain", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Road", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Asphalt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Pine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Tree", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Park_", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                b.Expand(new Vector3(7.0f, 16f, 7.0f));
                buildingFootprints.Add(b);
            }
        }

        private float SampleTerrainY(float x, float z)
        {
            if (terrains != null)
            {
                for (int i = 0; i < terrains.Length; i++)
                {
                    Terrain t = terrains[i];
                    if (t == null || t.terrainData == null) continue;
                    Vector3 tp = t.transform.position;
                    Vector3 size = t.terrainData.size;
                    if (x >= tp.x && x <= tp.x + size.x && z >= tp.z && z <= tp.z + size.z)
                        return t.SampleHeight(new Vector3(x, 0f, z)) + tp.y;
                }
            }
            return 0f;
        }

        private bool TryValidateOutdoorGround(Vector3 candidate, float minRoadDist, out Vector3 grounded)
        {
            grounded = candidate;
            for (int i = 0; i < buildingFootprints.Count; i++)
            {
                Bounds b = buildingFootprints[i];
                if (candidate.x >= b.min.x && candidate.x <= b.max.x &&
                    candidate.z >= b.min.z && candidate.z <= b.max.z)
                    return false;
            }

            if (navMap != null)
            {
                var p2 = new Vector2(candidate.x, candidate.z);
                if (navMap.TryRoadDirection(p2, minRoadDist, out Vector2 nearRoad, out _))
                {
                    if ((nearRoad - p2).sqrMagnitude < minRoadDist * minRoadDist)
                        return false;
                }
            }

            float terrainY = SampleTerrainY(candidate.x, candidate.z);
            if (terrainY < 2.4f) return false;

            // Top-down raycast from high above terrain guarantees NO roof, bridge, overhang, or interior floor gets picked
            Vector3 skyOrigin = new Vector3(candidate.x, terrainY + 120f, candidate.z);
            if (!Physics.Raycast(skyOrigin, Vector3.down, out RaycastHit hit, 140f, ~0, QueryTriggerInteraction.Ignore))
                return false;

            if (hit.normal.y < .78f) return false;
            if (Mathf.Abs(hit.point.y - terrainY) > 1.25f) return false;

            string hitName = hit.collider != null ? hit.collider.name : string.Empty;
            bool validOutdoorCollider = (hit.collider is TerrainCollider) ||
                hitName.IndexOf("Terrain", StringComparison.OrdinalIgnoreCase) >= 0 ||
                hitName.IndexOf("Park", StringComparison.OrdinalIgnoreCase) >= 0 ||
                hitName.IndexOf("Grass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                hitName.IndexOf("Sand", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!validOutdoorCollider) return false;

            grounded = new Vector3(candidate.x, hit.point.y, candidate.z);
            return true;
        }

        private void SpawnCritter(Dictionary<string, GameObject> byName, string modelName, Species species,
            Vector3 pos, ref int seed, int tier, float orbitRadius)
        {
            if (!byName.TryGetValue(modelName, out GameObject prefab) || prefab == null) return;

            var go = Instantiate(prefab, container, false);
            go.name = "Wildlife_" + modelName + "_" + critters.Count;
            float yaw = Mathf.Repeat(seed * 47.3f, 360f);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));

            foreach (Collider col in go.GetComponentsInChildren<Collider>(true))
                col.enabled = false;

            Transform body = null, neck = null, head = null, tail = null, wingL = null, wingR = null;
            Transform legFL = null, legFR = null, legBL = null, legBR = null;
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name;
                if (n.EndsWith("_Body", StringComparison.Ordinal)) body = t;
                else if (n.EndsWith("_Neck", StringComparison.Ordinal)) neck = t;
                else if (n.EndsWith("_Head", StringComparison.Ordinal)) head = t;
                else if (n.EndsWith("_Tail", StringComparison.Ordinal)) tail = t;
                else if (n.EndsWith("_Wing_L", StringComparison.Ordinal)) wingL = t;
                else if (n.EndsWith("_Wing_R", StringComparison.Ordinal)) wingR = t;
                else if (n.EndsWith("_Leg_FL", StringComparison.Ordinal)) legFL = t;
                else if (n.EndsWith("_Leg_FR", StringComparison.Ordinal)) legFR = t;
                else if (n.EndsWith("_Leg_BL", StringComparison.Ordinal)) legBL = t;
                else if (n.EndsWith("_Leg_BR", StringComparison.Ordinal)) legBR = t;
            }

            float cruise = species == Species.Seagull ? 9.5f :
                           species == Species.SikaDeer ? 2.4f :
                           species == Species.DogGolden || species == Species.DogShiba ? 1.85f :
                           species == Species.CatTabby ? 1.35f :
                           species == Species.Rabbit ? 1.75f : .85f;
            float roadDist = species == Species.SikaDeer ? 24f :
                             species == Species.Rabbit ? 20f :
                             species == Species.DogGolden || species == Species.DogShiba || species == Species.CatTabby ? 15f : 10f;

            critters.Add(new Critter
            {
                species = species,
                root = go.transform,
                body = body,
                neck = neck,
                head = head,
                tail = tail,
                wingL = wingL,
                wingR = wingR,
                legFL = legFL,
                legFR = legFR,
                legBL = legBL,
                legBR = legBR,
                neckRest = neck != null ? neck.localRotation : Quaternion.identity,
                headRest = head != null ? head.localRotation : Quaternion.identity,
                tailRest = tail != null ? tail.localRotation : Quaternion.identity,
                wingLRest = wingL != null ? wingL.localRotation : Quaternion.identity,
                wingRRest = wingR != null ? wingR.localRotation : Quaternion.identity,
                legFLRest = legFL != null ? legFL.localRotation : Quaternion.identity,
                legFRRest = legFR != null ? legFR.localRotation : Quaternion.identity,
                legBLRest = legBL != null ? legBL.localRotation : Quaternion.identity,
                legBRRest = legBR != null ? legBR.localRotation : Quaternion.identity,
                homePos = pos,
                pos = pos,
                targetPos = pos,
                yaw = yaw,
                cruiseSpeed = cruise,
                minRoadDist = roadDist,
                pauseUntil = Time.time + (seed % 7) * .6f,
                phase = (seed % 41) * .37f,
                orbitRadius = orbitRadius,
                tier = tier,
                active = true
            });
            seed += 13;
        }
    }
}
