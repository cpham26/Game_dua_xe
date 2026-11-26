using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;

namespace TeslaRoadster.UI
{
    public enum AuroraPlayMode
    {
        Lobby,
        ModeSelect,
        RaceCircuit,
        RaceDirtPass,
        FreeRoam,
        RaceStreet,
        DriverSelect,
        CarSelect
    }

    /// <summary>
    /// Controls the Aurora Island lobby, race selection, course containment and race HUD.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuroraGameModeController : MonoBehaviour
    {
        private const string BestCircuitLapPrefKey = "Aurora.BestCircuitLapSeconds";
        private const string BestDirtStagePrefKey = "Aurora.BestDirtStageSeconds";
        private const string BestStreetLapPrefKey = "Aurora.BestStreetLapSeconds";
        private const float CircuitPaddockY = 23.20f;
        private const float CircuitAccessCenterX = 480f;
        private const float CircuitAccessBarrierZ = -4355.5f;
        private const float CircuitAccessBarrierWidth = 26f;
        private const float BarrierHeight = 2.8f;
        private const float DirtBarrierWidth = 16.4f;
        private const float DirtBarrierStationInset = 38f;
        private const float DirtCorridorHalfWidth = 68f;
        private const float WarningDuration = 3.2f;
        private const float CelebrationDuration = 4.2f;

        // Exact 30 closed Catmull-Rom waypoints from AuroraIslandPlan.cs:358-363
        private static readonly Vector2[] CircuitControlPoints =
        {
            new Vector2(160f, -4370f), new Vector2(420f, -4370f), new Vector2(700f, -4370f),
            new Vector2(980f, -4370f), new Vector2(1240f, -4370f), new Vector2(1455f, -4395f),
            new Vector2(1625f, -4510f), new Vector2(1670f, -4685f), new Vector2(1560f, -4840f),
            new Vector2(1355f, -4900f), new Vector2(1145f, -4935f), new Vector2(995f, -5015f),
            new Vector2(945f, -5145f), new Vector2(1010f, -5275f), new Vector2(1165f, -5350f),
            new Vector2(1370f, -5385f), new Vector2(1530f, -5460f), new Vector2(1600f, -5600f),
            new Vector2(1540f, -5740f), new Vector2(1385f, -5820f), new Vector2(1110f, -5845f),
            new Vector2(770f, -5735f), new Vector2(410f, -5790f), new Vector2(65f, -5745f),
            new Vector2(-180f, -5570f), new Vector2(-275f, -5280f), new Vector2(-270f, -4930f),
            new Vector2(-210f, -4605f), new Vector2(-85f, -4435f), new Vector2(25f, -4382f)
        };

        // Exact 21 Dirt Pass control polyline points from AuroraIslandPlan.cs:351-354
        private static readonly Vector2[] DirtPassControlPoints =
        {
            new Vector2(-1080f, 3770f), new Vector2(-758f, 3820f), new Vector2(-386f, 4050f),
            new Vector2(18f, 4130f), new Vector2(402f, 4010f), new Vector2(638f, 3910f),
            new Vector2(824f, 4040f), new Vector2(1007f, 4370f), new Vector2(922f, 4667f),
            new Vector2(638f, 4870f), new Vector2(385f, 4795f), new Vector2(245f, 4615f),
            new Vector2(20f, 4570f), new Vector2(-225f, 4710f), new Vector2(-244f, 4950f),
            new Vector2(-6f, 5180f), new Vector2(-50f, 5380f), new Vector2(-375f, 5500f),
            new Vector2(-855f, 5500f), new Vector2(-1380f, 5430f), new Vector2(-1900f, 5350f)
        };

        internal sealed class SampledSpline2D
        {
            public readonly Vector2[] Points;
            public readonly float[] Stations;
            public readonly bool Closed;
            public readonly float TotalLength;

            public SampledSpline2D(Vector2[] controlPoints, bool closed, float stepMeters, bool linear = false)
            {
                Closed = closed;
                var samples = new List<Vector2>(512) { controlPoints[0] };
                int edges = closed ? controlPoints.Length : controlPoints.Length - 1;
                for (int i = 0; i < edges; i++)
                {
                    Vector2 a = Index(controlPoints, i - 1, closed);
                    Vector2 b = Index(controlPoints, i, closed);
                    Vector2 c = Index(controlPoints, i + 1, closed);
                    Vector2 d = Index(controlPoints, i + 2, closed);
                    int steps = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(b, c) / Mathf.Max(1f, stepMeters)));
                    for (int j = 1; j <= steps; j++)
                    {
                        float t = (float)j / steps;
                        Vector2 pt = linear || controlPoints.Length == 2
                            ? Vector2.Lerp(b, c, t)
                            : 0.5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * (t * t)
                                      + (-a + 3f * b - 3f * c + d) * (t * t * t));
                        samples.Add(pt);
                    }
                }

                Points = samples.ToArray();
                Stations = new float[Points.Length];
                for (int i = 1; i < Points.Length; i++)
                {
                    Stations[i] = Stations[i - 1] + Vector2.Distance(Points[i - 1], Points[i]);
                }
                TotalLength = Stations.Length > 0 ? Stations[Stations.Length - 1] : 0f;
            }

            private static Vector2 Index(Vector2[] pts, int i, bool wrap)
            {
                return pts[wrap ? ((i % pts.Length) + pts.Length) % pts.Length : Mathf.Clamp(i, 0, pts.Length - 1)];
            }

            public Vector2 SampleAt(float station, out Vector2 tangent)
            {
                if (Points.Length < 2)
                {
                    tangent = Vector2.up;
                    return Points.Length == 1 ? Points[0] : Vector2.zero;
                }

                float s = Closed && TotalLength > 0.01f
                    ? Mathf.Repeat(station, TotalLength)
                    : Mathf.Clamp(station, 0f, TotalLength);

                int lo = 0;
                int hi = Stations.Length - 1;
                while (hi - lo > 1)
                {
                    int mid = (lo + hi) >> 1;
                    if (Stations[mid] > s) hi = mid;
                    else lo = mid;
                }

                Vector2 a = Points[lo];
                Vector2 b = Points[hi];
                Vector2 seg = b - a;
                tangent = seg.sqrMagnitude > 1e-6f ? seg.normalized : Vector2.right;
                float u = Mathf.InverseLerp(Stations[lo], Stations[hi], s);
                return Vector2.Lerp(a, b, u);
            }

            public void Project(Vector2 p, out Vector2 nearestPoint, out float nearestStation, out float distSq, out Vector2 tangent)
            {
                nearestPoint = Points[0];
                nearestStation = 0f;
                distSq = float.PositiveInfinity;
                tangent = Vector2.right;

                for (int i = 1; i < Points.Length; i++)
                {
                    Vector2 a = Points[i - 1];
                    Vector2 b = Points[i];
                    Vector2 ab = b - a;
                    float lenSq = ab.sqrMagnitude;
                    float t = lenSq > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq) : 0f;
                    Vector2 proj = a + ab * t;
                    float sq = (p - proj).sqrMagnitude;
                    if (sq < distSq)
                    {
                        distSq = sq;
                        nearestPoint = proj;
                        nearestStation = Mathf.Lerp(Stations[i - 1], Stations[i], t);
                        tangent = lenSq > 1e-6f ? ab / Mathf.Sqrt(lenSq) : Vector2.right;
                    }
                }
            }
        }

        public static AuroraGameModeController Current { get; private set; }

        public static bool IsRestrictedMode => Current != null && IsRace(Current.Mode);

        private static bool IsRace(AuroraPlayMode value) =>
            value == AuroraPlayMode.RaceCircuit || value == AuroraPlayMode.RaceDirtPass || value == AuroraPlayMode.RaceStreet;

        public static bool IsInLobbyOrMenu =>
            Current != null && (Current.Mode == AuroraPlayMode.Lobby || Current.Mode == AuroraPlayMode.ModeSelect ||
                Current.Mode == AuroraPlayMode.DriverSelect || Current.Mode == AuroraPlayMode.CarSelect);

        private AuroraIslandCamera islandCamera;
        private RoadsterIslandDrive driver;
        private RoadsterHUD hud;
        private RoadsterColorCustomizer customizer;
        private Collider dirtRoadCollider;

        private AuroraPlayMode mode = AuroraPlayMode.Lobby;
        private AuroraPlayMode returnMode = AuroraPlayMode.Lobby;
        private bool isCustomizerOpen;

        // Splines & physical containment barriers
        private SampledSpline2D circuitSpline;
        private SampledSpline2D dirtSpline;
        private SampledSpline2D streetSpline;
        private float circuitStartStation;
        private float dirtStartStation;
        private float dirtFinishStation;
        private GameObject circuitBarrierRoot;
        private GameObject dirtSouthBarrierRoot;
        private GameObject dirtNorthBarrierRoot;
        private bool barriersBuilt;

        private readonly List<Material> ownedMaterials = new List<Material>(8);
        private readonly List<Texture2D> ownedTextures = new List<Texture2D>(4);
        private readonly List<Rect> lobbyInteractiveRects = new List<Rect>(8);

        private AuroraStreetTraffic streetTraffic;
        private AuroraRaceSession race;
        private float bestCircuitLapSeconds;
        private float bestDirtStageSeconds;
        private float bestStreetLapSeconds;

        internal IReadOnlyList<Vector2> ActiveRacePath => race?.MapPath;
        internal Vector2 NextRacePoint => race != null ? race.NextPoint : Vector2.zero;
        internal bool ShowRaceCheckpoint => race != null && !race.Finished;

        private float recoveryCooldown;
        private string warningText = string.Empty;
        private float warningTimer;
        private string celebrationText = string.Empty;
        private float celebrationTimer;
        private Vector2 lobbyScroll;
        private Vector2 modeSelectScroll;
        private Vector2 driverSelectScroll;
        private Vector2 carSelectScroll;
        private AuroraPlayMode pendingDriveMode;
        private AuroraDriverPreview driverPreview;
        private AuroraCarPreview carPreview;
        private bool choseCarBeforeMode;
        private bool driverLoadFailed;

        // Local cloned GUIStyles (never mutate shared AuroraLiquidGlass styles)
        private GUIStyle leftBadgeStyle;
        private GUIStyle rightMutedStyle;
        private GUIStyle centeredHeaderStyle;
        private GUIStyle centeredMutedStyle;
        private GUIStyle wrappedMutedStyle;
        private GUIStyle pillCenterStyle;
        private GUIStyle telemetryTitleStyle;
        private GUIStyle telemetryValueStyle;

        public AuroraPlayMode Mode => mode;
        public string BoundaryWarningText => warningTimer > 0f ? warningText : string.Empty;

        public string ActiveModeDisplayName
        {
            get
            {
                switch (mode)
                {
                    case AuroraPlayMode.RaceCircuit: return "Đua trường đua";
                    case AuroraPlayMode.RaceDirtPass: return "Đua đèo đất";
                    case AuroraPlayMode.RaceStreet: return "Đua đường phố";
                    case AuroraPlayMode.FreeRoam: return "Khám phá";
                    case AuroraPlayMode.ModeSelect: return "Chọn chế độ";
                    case AuroraPlayMode.CarSelect: return "Chọn xe";
                    default: return "Sảnh thành phố";
                }
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = null;
        }

        public static AuroraGameModeController Ensure(AuroraIslandCamera camera)
        {
            if (Current != null)
            {
                if (camera != null) Current.islandCamera = camera;
                return Current;
            }

            AuroraGameModeController existing = camera != null
                ? camera.GetComponent<AuroraGameModeController>()
                : null;
            if (existing == null) existing = FindAnyObjectByType<AuroraGameModeController>();

            if (existing == null)
            {
                GameObject host = camera != null ? camera.gameObject : new GameObject("Aurora Game Mode Controller");
                existing = host.AddComponent<AuroraGameModeController>();
            }

            if (camera != null) existing.islandCamera = camera;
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
            if (islandCamera == null) islandCamera = GetComponent<AuroraIslandCamera>();
            EnsureSplinesInitialized();
            LoadBestTimes();
        }

        private void OnDestroy()
        {
            if (driver != null && driver.OnResetRequested == HandleResetRequested)
            {
                driver.OnResetRequested = null;
            }

            CloseDriverPreview();
            CloseCarPreview();
            EndRace();
            DestroyBarrier(ref circuitBarrierRoot);
            DestroyBarrier(ref dirtSouthBarrierRoot);
            DestroyBarrier(ref dirtNorthBarrierRoot);

            for (int i = 0; i < ownedMaterials.Count; i++)
            {
                if (ownedMaterials[i] != null) SafeDestroy(ownedMaterials[i]);
            }
            ownedMaterials.Clear();

            for (int i = 0; i < ownedTextures.Count; i++)
            {
                if (ownedTextures[i] != null) SafeDestroy(ownedTextures[i]);
            }
            ownedTextures.Clear();

            if (Current == this) Current = null;
        }

        public void BindVehicle(RoadsterIslandDrive vehicleDriver, RoadsterHUD vehicleHud, RoadsterColorCustomizer vehicleCustomizer)
        {
            if (driver != null && driver.OnResetRequested == HandleResetRequested)
            {
                driver.OnResetRequested = null;
            }

            EndRace();
            driver = vehicleDriver;
            hud = vehicleHud;
            customizer = vehicleCustomizer != null
                ? vehicleCustomizer
                : (vehicleDriver != null ? vehicleDriver.GetComponent<RoadsterColorCustomizer>() : null);

            if (driver != null)
            {
                driver.OnResetRequested = HandleResetRequested;
            }

            EnsureSplinesInitialized();
            EnsureBarriersBuilt();
            SetBarriersState(circuitActive: false, dirtActive: false);

            isCustomizerOpen = false;
            mode = AuroraPlayMode.Lobby;
            returnMode = AuroraPlayMode.Lobby;
            ClearMessages();

            if (driver != null)
            {
                driver.SpawnAt(RoadsterIslandDrive.SpawnZone.Town, parkForShowcase: true);
            }
            islandCamera?.SnapLobbyShowcaseCamera();
        }

        public void OpenLobby()
        {
            CloseDriverPreview();
            CloseCarPreview();
            choseCarBeforeMode = false;
            EndRace();
            islandCamera?.CloseNavigationMap();
            SetBarriersState(circuitActive: false, dirtActive: false);
            isCustomizerOpen = false;
            mode = AuroraPlayMode.Lobby;
            returnMode = AuroraPlayMode.Lobby;
            ClearMessages();

            if (driver != null)
            {
                driver.SpawnAt(RoadsterIslandDrive.SpawnZone.Town, parkForShowcase: true);
            }
            islandCamera?.SnapLobbyShowcaseCamera();
        }

        private void OpenCarSelect()
        {
            if (customizer == null) return;
            CloseCarPreview();
            carPreview = new AuroraCarPreview(customizer);
            carSelectScroll = Vector2.zero;
            mode = AuroraPlayMode.CarSelect;
        }

        private void CloseCarPreview()
        {
            carPreview?.Dispose();
            carPreview = null;
        }

        private void SelectCar(int index)
        {
            if (mode != AuroraPlayMode.CarSelect || customizer == null) return;
            if (hud != null) hud.SwitchModel(index);
            else customizer.ApplyCarModel(index);
            OpenModeSelect();
        }

        public void OpenModeSelect()
        {
            if (mode == AuroraPlayMode.ModeSelect) return;
            if (mode == AuroraPlayMode.DriverSelect)
            {
                CloseModeSelectIfOpen();
                return;
            }

            islandCamera?.CloseNavigationMap();
            choseCarBeforeMode = mode == AuroraPlayMode.CarSelect;
            CloseCarPreview();
            returnMode = choseCarBeforeMode ? AuroraPlayMode.Lobby : mode;
            bool wasDriving = returnMode != AuroraPlayMode.Lobby;
            mode = AuroraPlayMode.ModeSelect;
            modeSelectScroll = Vector2.zero;

            if (driver != null)
            {
                driver.SetShowcaseParked(true);
            }
            if (wasDriving)
            {
                islandCamera?.SnapLobbyShowcaseCamera();
            }
        }

        public bool CloseModeSelectIfOpen()
        {
            if (mode == AuroraPlayMode.CarSelect)
            {
                CloseCarPreview();
                choseCarBeforeMode = false;
                mode = AuroraPlayMode.Lobby;
                return true;
            }
            if (mode == AuroraPlayMode.DriverSelect)
            {
                CloseDriverPreview();
                mode = AuroraPlayMode.ModeSelect;
                return true;
            }
            if (mode != AuroraPlayMode.ModeSelect) return false;
            if (choseCarBeforeMode && customizer != null)
            {
                OpenCarSelect();
                return true;
            }

            mode = returnMode;
            if (mode == AuroraPlayMode.Lobby)
            {
                if (driver != null) driver.SetShowcaseParked(true);
            }
            else
            {
                hud?.CloseShowcasePreviews(resetAeroAutomatic: true);
                if (driver != null) driver.SetShowcaseParked(false);
            }
            return true;
        }

        private void OpenDriverSelect(AuroraPlayMode targetMode)
        {
            pendingDriveMode = targetMode;
            driverSelectScroll = Vector2.zero;
            driverLoadFailed = false;
            mode = AuroraPlayMode.DriverSelect;
            driverPreview = new AuroraDriverPreview();
        }

        private void SelectDriverAndStart(int index)
        {
            if (mode != AuroraPlayMode.DriverSelect) return;
            if (driver == null || !driver.TrySelectDriver(index))
            {
                driverLoadFailed = true;
                return;
            }

            AuroraDriverRoster.Remember(index);
            StartMode(pendingDriveMode);
        }

        private void CloseDriverPreview()
        {
            driverPreview?.Dispose();
            driverPreview = null;
        }

        public void StartMode(AuroraPlayMode targetMode)
        {
            if (targetMode == AuroraPlayMode.Lobby)
            {
                OpenLobby();
                return;
            }
            if (targetMode == AuroraPlayMode.DriverSelect || targetMode == AuroraPlayMode.CarSelect) return;
            if (targetMode == AuroraPlayMode.ModeSelect)
            {
                OpenModeSelect();
                return;
            }

            islandCamera?.CloseNavigationMap();
            EnsureSplinesInitialized();
            EnsureBarriersBuilt();
            isCustomizerOpen = false;
            hud?.CloseShowcasePreviews(resetAeroAutomatic: true);
            ClearMessages();

            CloseDriverPreview();
            CloseCarPreview();
            choseCarBeforeMode = false;
            EndRace();
            mode = targetMode;
            returnMode = targetMode;
            recoveryCooldown = 0.5f;

            SetBarriersState(mode == AuroraPlayMode.RaceCircuit, mode == AuroraPlayMode.RaceDirtPass);
            StartDrivingMode();
        }

        public void RestartActiveMode()
        {
            if (IsInLobbyOrMenu) return;
            StartMode(mode);
        }

        private void StartDrivingMode()
        {
            if (driver == null) return;
            RoadsterIslandDrive.SpawnZone spawn = mode switch
            {
                AuroraPlayMode.RaceCircuit => RoadsterIslandDrive.SpawnZone.Circuit,
                AuroraPlayMode.RaceDirtPass => RoadsterIslandDrive.SpawnZone.Pass,
                _ => RoadsterIslandDrive.SpawnZone.Town
            };
            if (mode == AuroraPlayMode.RaceStreet)
            {
                streetTraffic = FindAnyObjectByType<AuroraStreetTraffic>();
                if (streetTraffic != null) streetTraffic.SetRaceClosed(true);
            }
            driver.SpawnAt(spawn, parkForShowcase: false);
            switch (mode)
            {
                case AuroraPlayMode.RaceCircuit:
                    race = new AuroraRaceSession(circuitSpline, driver, mode,
                        circuitStartStation, circuitSpline.TotalLength, null);
                    break;
                case AuroraPlayMode.RaceDirtPass:
                    race = new AuroraRaceSession(dirtSpline, driver, mode,
                        dirtStartStation, dirtFinishStation - dirtStartStation, dirtRoadCollider);
                    break;
                case AuroraPlayMode.RaceStreet:
                    race = new AuroraRaceSession(streetSpline, driver, mode, 0f, streetSpline.TotalLength, null);
                    break;
            }
        }

        private void EndRace()
        {
            race?.Dispose();
            race = null;
            if (streetTraffic != null) streetTraffic.SetRaceClosed(false);
            streetTraffic = null;
        }

        private bool HandleResetRequested()
        {
            if (IsInLobbyOrMenu)
            {
                return true;
            }
            RestartActiveMode();
            return true;
        }

        private void Update()
        {
            if (!Application.isPlaying) return;

            driverPreview?.Render();
            carPreview?.Render();
            if (AuroraSettingsOverlay.IsOpen) return;
            float unscaledDt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);
            if (warningTimer > 0f) warningTimer = Mathf.Max(0f, warningTimer - unscaledDt);
            if (celebrationTimer > 0f) celebrationTimer = Mathf.Max(0f, celebrationTimer - unscaledDt);
            if (recoveryCooldown > 0f) recoveryCooldown = Mathf.Max(0f, recoveryCooldown - unscaledDt);

        }

        private void FixedUpdate()
        {
            if (race == null || driver == null || driver.IsShowcaseParked || AuroraSettingsOverlay.IsOpen) return;

            bool wasFinished = race.Finished;
            race.Step(Time.fixedDeltaTime, allowRecovery: recoveryCooldown <= 0f);
            if (!wasFinished && race.Finished) SaveRaceResult();
            if (recoveryCooldown > 0f || race.Countdown > 0f) return;

            if (mode == AuroraPlayMode.RaceCircuit)
                EnforceCircuitGeofence();
            else if (mode == AuroraPlayMode.RaceDirtPass)
                EnforceDirtPassGeofence();
        }

        // ---- Splines, Barriers & Containment ----

        private void EnsureSplinesInitialized()
        {
            if (circuitSpline == null)
            {
                circuitSpline = new SampledSpline2D(CircuitControlPoints, closed: true, stepMeters: 8f);
                circuitSpline.Project(new Vector2(684f, -4370f), out _, out circuitStartStation, out _, out _);
            }

            if (dirtSpline == null)
            {
                dirtSpline = new SampledSpline2D(DirtPassControlPoints, closed: false, stepMeters: 5f);
                dirtSpline.Project(new Vector2(-758f, 3820f), out _, out dirtStartStation, out _, out _);
                dirtStartStation += 34f;
                dirtFinishStation = dirtSpline.TotalLength - 115f;
            }

            if (streetSpline == null)
            {
                // A closed course across four existing streets in Phố ven vịnh.
                Vector2[] corners =
                {
                    new Vector2(2685f, -210f), new Vector2(2685f, 115f),
                    new Vector2(2335f, 115f), new Vector2(2335f, -210f)
                };
                const float radius = 6.5f;
                var points = new List<Vector2> { new Vector2(2415f, -210f) };
                for (int i = 0; i < corners.Length; i++)
                {
                    Vector2 corner = corners[i];
                    Vector2 back = (corners[(i + 3) % 4] - corner).normalized;
                    Vector2 forward = (corners[(i + 1) % 4] - corner).normalized;
                    Vector2 center = corner + radius * (back + forward);
                    for (int step = 0; step <= 10; step++)
                    {
                        float angle = step * (Mathf.PI * .05f);
                        points.Add(center - radius * (forward * Mathf.Cos(angle) + back * Mathf.Sin(angle)));
                    }
                }
                streetSpline = new SampledSpline2D(points.ToArray(), closed: true, stepMeters: 3f, linear: true);
            }
        }

        private void EnsureBarriersBuilt()
        {
            if (barriersBuilt) return;
            barriersBuilt = true;

            EnsureSplinesInitialized();
            if (dirtRoadCollider == null)
            {
                GameObject dirtObj = GameObject.Find("Mặt đèo đất nện");
                if (dirtObj != null) dirtRoadCollider = dirtObj.GetComponent<Collider>();
            }

            // Shared procedural textures & materials (cleaned up in OnDestroy)
            Material circuitChevronMat = CreateChevronMaterial(
                "Mat_Aurora_CircuitBarrierChevron",
                new Color(0.86f, 0.13f, 0.16f, 1f),
                new Color(0.96f, 0.97f, 0.99f, 1f));
            Material dirtChevronMat = CreateChevronMaterial(
                "Mat_Aurora_DirtBarrierChevron",
                new Color(0.95f, 0.74f, 0.08f, 1f),
                new Color(0.10f, 0.11f, 0.13f, 1f));
            Material concreteMat = CreateSolidMaterial("Mat_Aurora_BarrierConcrete", new Color(0.76f, 0.78f, 0.80f, 1f), 0.08f, 0.28f);
            Material steelMat = CreateSolidMaterial("Mat_Aurora_BarrierSteel", new Color(0.18f, 0.21f, 0.25f, 1f), 0.78f, 0.56f);
            Material circuitBeaconMat = CreateEmissiveMaterial("Mat_Aurora_CircuitBeacon", new Color(1.00f, 0.22f, 0.22f, 1f), 1.4f);
            Material dirtBeaconMat = CreateEmissiveMaterial("Mat_Aurora_DirtBeacon", new Color(1.00f, 0.72f, 0.12f, 1f), 1.3f);

            // 1. Circuit North Access Barrier Gate (seals x = 468.5..491.5 at z = -4355.5, leaving pit lane x = 510..940 open)
            float circuitY = FindRoadGroundY(new Vector2(CircuitAccessCenterX, CircuitAccessBarrierZ), preferDirt: false, fallbackY: CircuitPaddockY);
            circuitBarrierRoot = BuildBarrierGate(
                "Aurora_Circuit_Race_Barrier",
                new Vector3(CircuitAccessCenterX, circuitY, CircuitAccessBarrierZ),
                Quaternion.identity,
                CircuitAccessBarrierWidth,
                BarrierHeight,
                circuitChevronMat,
                concreteMat,
                steelMat,
                circuitBeaconMat);

            // 2. Dirt Pass South Barrier Gate (~38m inside south entrance from (-1080, 3770) toward (-758, 3820))
            Vector2 southXZ = dirtSpline.SampleAt(DirtBarrierStationInset, out Vector2 southTan);
            float southY = FindRoadGroundY(southXZ, preferDirt: true, fallbackY: 16f);
            Quaternion southRot = Quaternion.LookRotation(new Vector3(southTan.x, 0f, southTan.y), Vector3.up);
            dirtSouthBarrierRoot = BuildBarrierGate(
                "Aurora_DirtPass_South_Barrier",
                new Vector3(southXZ.x, southY, southXZ.y),
                southRot,
                DirtBarrierWidth,
                BarrierHeight,
                dirtChevronMat,
                concreteMat,
                steelMat,
                dirtBeaconMat);

            // 3. Dirt Pass North Barrier Gate (~38m inside north exit from (-1900, 5350) toward (-1380, 5430))
            float northStation = Mathf.Max(DirtBarrierStationInset + 50f, dirtSpline.TotalLength - DirtBarrierStationInset);
            Vector2 northXZ = dirtSpline.SampleAt(northStation, out Vector2 northTan);
            float northY = FindRoadGroundY(northXZ, preferDirt: true, fallbackY: 16f);
            Quaternion northRot = Quaternion.LookRotation(new Vector3(northTan.x, 0f, northTan.y), Vector3.up);
            dirtNorthBarrierRoot = BuildBarrierGate(
                "Aurora_DirtPass_North_Barrier",
                new Vector3(northXZ.x, northY, northXZ.y),
                northRot,
                DirtBarrierWidth,
                BarrierHeight,
                dirtChevronMat,
                concreteMat,
                steelMat,
                dirtBeaconMat);

            SetBarriersState(circuitActive: false, dirtActive: false);
        }

        private GameObject BuildBarrierGate(
            string gateName,
            Vector3 position,
            Quaternion rotation,
            float width,
            float height,
            Material chevronMat,
            Material concreteMat,
            Material steelMat,
            Material beaconMat)
        {
            var root = new GameObject(gateName)
            {
                layer = 0,
                hideFlags = HideFlags.DontSave
            };
            root.transform.SetPositionAndRotation(position, rotation);

            // Single solid impassable BoxCollider spanning the entire road & shoulders
            BoxCollider solid = root.AddComponent<BoxCollider>();
            solid.center = new Vector3(0f, height * 0.5f, 0f);
            solid.size = new Vector3(width, height + 0.8f, 1.35f);

            // Lower concrete jersey base (sunk -0.35m into terrain so sloped shoulders never show gaps)
            CreateBarrierVisualPart(root.transform, "JerseyBase", PrimitiveType.Cube,
                new Vector3(0f, 0.30f, 0f), new Vector3(width, 1.30f, 0.86f), concreteMat);

            // Upper beveled concrete cap
            CreateBarrierVisualPart(root.transform, "JerseyCap", PrimitiveType.Cube,
                new Vector3(0f, 1.00f, 0f), new Vector3(width - 0.12f, 0.18f, 0.56f), concreteMat);

            // Main high-visibility striped chevron board (facing both sides cleanly)
            CreateBarrierVisualPart(root.transform, "ChevronBoard", PrimitiveType.Cube,
                new Vector3(0f, 1.56f, 0f), new Vector3(width - 0.3f, 0.92f, 0.24f), chevronMat);

            // Upper steel gate crossbar
            CreateBarrierVisualPart(root.transform, "TopCrossbar", PrimitiveType.Cube,
                new Vector3(0f, height - 0.14f, 0f), new Vector3(width, 0.16f, 0.22f), steelMat);

            // Mid accent crossbar
            CreateBarrierVisualPart(root.transform, "UpperChevronRail", PrimitiveType.Cube,
                new Vector3(0f, height - 0.46f, 0f), new Vector3(width - 0.4f, 0.22f, 0.16f), chevronMat);

            // Heavy steel stanchion posts across width + bright corner warning beacons
            int postCount = width > 20f ? 6 : 4;
            for (int i = 0; i < postCount; i++)
            {
                float u = i / (float)(postCount - 1);
                float px = Mathf.Lerp(-width * 0.48f, width * 0.48f, u);
                CreateBarrierVisualPart(root.transform, $"SteelPost_{i}", PrimitiveType.Cube,
                    new Vector3(px, (height - 0.4f) * 0.5f, 0f),
                    new Vector3(0.24f, height + 0.55f, 0.28f), steelMat);

                if (i == 0 || i == postCount - 1 || (postCount >= 6 && (i == 2 || i == 3)))
                {
                    CreateBarrierVisualPart(root.transform, $"Beacon_{i}", PrimitiveType.Cube,
                        new Vector3(px, height + 0.08f, 0f),
                        new Vector3(0.32f, 0.24f, 0.32f), beaconMat);
                }
            }

            return root;
        }

        private static void CreateBarrierVisualPart(
            Transform parent,
            string name,
            PrimitiveType primitive,
            Vector3 localPos,
            Vector3 localScale,
            Material material)
        {
            GameObject go = GameObject.CreatePrimitive(primitive);
            go.name = name;
            go.layer = 0;
            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;

            Collider col = go.GetComponent<Collider>();
            if (col != null) SafeDestroy(col);

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && material != null) mr.sharedMaterial = material;
        }

        private Material CreateChevronMaterial(string matName, Color stripeA, Color stripeB)
        {
            const int texW = 256;
            const int texH = 64;
            var tex = new Texture2D(texW, texH, TextureFormat.RGBA32, true)
            {
                name = matName + "_Tex",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4
            };

            Color[] pixels = new Color[texW * texH];
            for (int y = 0; y < texH; y++)
            {
                for (int x = 0; x < texW; x++)
                {
                    int band = ((x + y) / 20) & 1;
                    bool border = y < 4 || y >= texH - 4;
                    pixels[y * texW + x] = border
                        ? Color.Lerp(stripeB, Color.black, 0.22f)
                        : (band == 0 ? stripeA : stripeB);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(true, true);
            ownedTextures.Add(tex);

            Shader shader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            var mat = new Material(shader)
            {
                name = matName,
                hideFlags = HideFlags.DontSave,
                mainTexture = tex
            };
            mat.mainTextureScale = new Vector2(4.5f, 1f);
            mat.color = Color.white;
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.12f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.42f);
            ownedMaterials.Add(mat);
            return mat;
        }

        private Material CreateSolidMaterial(string matName, Color color, float metallic, float glossiness)
        {
            Shader shader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            var mat = new Material(shader)
            {
                name = matName,
                hideFlags = HideFlags.DontSave,
                color = color
            };
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", glossiness);
            ownedMaterials.Add(mat);
            return mat;
        }

        private Material CreateEmissiveMaterial(string matName, Color color, float emissionMul)
        {
            Material mat = CreateSolidMaterial(matName, color, 0.15f, 0.80f);
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * emissionMul);
            }
            return mat;
        }

        private void SetBarriersState(bool circuitActive, bool dirtActive)
        {
            if (circuitBarrierRoot != null) circuitBarrierRoot.SetActive(circuitActive);
            if (dirtSouthBarrierRoot != null) dirtSouthBarrierRoot.SetActive(dirtActive);
            if (dirtNorthBarrierRoot != null) dirtNorthBarrierRoot.SetActive(dirtActive);
        }

        private float FindRoadGroundY(Vector2 xz, bool preferDirt, float fallbackY)
        {
            Vector3 origin = new Vector3(xz.x, 900f, xz.y);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 1100f, ~0, QueryTriggerInteraction.Ignore);
            float bestAny = float.NegativeInfinity;
            float bestDirt = float.NegativeInfinity;

            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.collider == null) continue;
                if (hit.rigidbody != null) continue;
                if (driver != null && hit.collider.transform.IsChildOf(driver.transform)) continue;
                if (IsBarrierCollider(hit.collider)) continue;

                if (preferDirt && dirtRoadCollider != null && hit.collider == dirtRoadCollider)
                {
                    if (hit.point.y > bestDirt) bestDirt = hit.point.y;
                }
                if (hit.point.y > bestAny) bestAny = hit.point.y;
            }

            if (preferDirt && bestDirt > float.NegativeInfinity) return bestDirt;
            return bestAny > float.NegativeInfinity ? bestAny : fallbackY;
        }

        private bool IsBarrierCollider(Collider col)
        {
            if (col == null) return false;
            Transform t = col.transform;
            return (circuitBarrierRoot != null && t.IsChildOf(circuitBarrierRoot.transform)) ||
                   (dirtSouthBarrierRoot != null && t.IsChildOf(dirtSouthBarrierRoot.transform)) ||
                   (dirtNorthBarrierRoot != null && t.IsChildOf(dirtNorthBarrierRoot.transform));
        }

        private void EnforceCircuitGeofence()
        {
            if (circuitSpline == null || driver == null) return;

            Vector3 p = driver.transform.position;
            bool inPitPaddock = p.x >= 505f && p.x <= 945f && p.z >= -4375f && p.z <= -4302f;
            bool outsidePerimeter = p.x < -340f || p.x > 1740f || p.z < -5910f || p.z > -4295f;
            bool northAccessExit = p.z > -4354.0f && p.x < 508.0f;
            bool northEastExit = p.z > -4354.0f && p.x > 942.0f;

            circuitSpline.Project(new Vector2(p.x, p.z), out Vector2 nearestXZ, out _, out float distSq, out Vector2 tangent);
            bool leftCorridor = !inPitPaddock && distSq > 44f * 44f;

            if (!outsidePerimeter && !northAccessExit && !northEastExit && !leftCorridor)
            {
                return;
            }

            float groundY = FindRoadGroundY(nearestXZ, preferDirt: false, fallbackY: CircuitPaddockY);
            Vector3 recoverPos = new Vector3(nearestXZ.x, groundY, nearestXZ.y);
            Vector3 recoverHeading = new Vector3(tangent.x, 0f, tangent.y);
            if (recoverHeading.sqrMagnitude < 0.01f) recoverHeading = Vector3.right;

            driver.TeleportToPose(recoverPos, recoverHeading.normalized, keepSpeed: false);
            recoveryCooldown = 0.45f;
            ShowBoundaryWarning("Khu vực Trường đua — Không thể rời khỏi đường đua!");
        }

        private void EnforceDirtPassGeofence()
        {
            if (dirtSpline == null || driver == null) return;

            Vector3 p = driver.transform.position;
            dirtSpline.Project(new Vector2(p.x, p.z), out _, out float station, out float distSq, out _);

            float minAllowedS = DirtBarrierStationInset + 6f;
            float maxAllowedS = dirtSpline.TotalLength - (DirtBarrierStationInset + 6f);
            bool pastSouthGate = station < minAllowedS;
            bool pastNorthGate = station > maxAllowedS;
            bool outsideCorridor = distSq > DirtCorridorHalfWidth * DirtCorridorHalfWidth;

            if (!pastSouthGate && !pastNorthGate && !outsideCorridor)
            {
                return;
            }

            float safeStation = Mathf.Clamp(station, DirtBarrierStationInset + 22f, dirtSpline.TotalLength - (DirtBarrierStationInset + 22f));
            Vector2 safeXZ = dirtSpline.SampleAt(safeStation, out Vector2 safeTangent);
            float groundY = FindRoadGroundY(safeXZ, preferDirt: true, fallbackY: p.y);
            Vector3 recoverPos = new Vector3(safeXZ.x, groundY, safeXZ.y);

            Vector2 dir2D = pastNorthGate ? -safeTangent : safeTangent;
            Vector3 recoverHeading = new Vector3(dir2D.x, 0f, dir2D.y);
            if (recoverHeading.sqrMagnitude < 0.01f) recoverHeading = Vector3.forward;

            driver.TeleportToPose(recoverPos, recoverHeading.normalized, keepSpeed: false);
            recoveryCooldown = 0.45f;
            ShowBoundaryWarning("Khu vực Đèo đất — Không thể rời khỏi chặng đua!");
        }

        private void SaveRaceResult()
        {
            string key;
            float previous;
            switch (mode)
            {
                case AuroraPlayMode.RaceCircuit:
                    key = BestCircuitLapPrefKey;
                    previous = bestCircuitLapSeconds;
                    break;
                case AuroraPlayMode.RaceDirtPass:
                    key = BestDirtStagePrefKey;
                    previous = bestDirtStageSeconds;
                    break;
                default:
                    key = BestStreetLapPrefKey;
                    previous = bestStreetLapSeconds;
                    break;
            }

            bool record = previous <= .01f || race.Time < previous;
            if (record)
            {
                PlayerPrefs.SetFloat(key, race.Time);
                PlayerPrefs.Save();
                LoadBestTimes();
            }
            ShowCelebration($"VỀ ĐÍCH · HẠNG {race.Position}/{race.FieldSize} · {FormatRaceTime(race.Time)}" +
                (record ? " · KỶ LỤC MỚI!" : string.Empty));
        }

        private void LoadBestTimes()
        {
            bestCircuitLapSeconds = Mathf.Max(0f, PlayerPrefs.GetFloat(BestCircuitLapPrefKey, 0f));
            bestDirtStageSeconds = Mathf.Max(0f, PlayerPrefs.GetFloat(BestDirtStagePrefKey, 0f));
            bestStreetLapSeconds = Mathf.Max(0f, PlayerPrefs.GetFloat(BestStreetLapPrefKey, 0f));
        }

        private void ShowBoundaryWarning(string message)
        {
            warningText = message;
            warningTimer = WarningDuration;
        }

        private void ShowCelebration(string message)
        {
            celebrationText = message;
            celebrationTimer = CelebrationDuration;
        }

        private void ClearMessages()
        {
            warningText = string.Empty;
            warningTimer = 0f;
            celebrationText = string.Empty;
            celebrationTimer = 0f;
        }

        // ---- Liquid Glass Lobby, Mode Picker & Race Telemetry UI ----

        public void DrawLobbyAndModeUi(float sw, float sh, out bool pointerOverUi, out float desiredFramingOffset)
        {
            EnsureLocalStyles();
            lobbyInteractiveRects.Clear();

            AuroraGameSettings settings = AuroraGameSettings.Instance;
            bool settingsOpen = AuroraSettingsOverlay.IsOpen;
            ReserveFpsRect(settings, sw, sh);

            bool prevEnabled = GUI.enabled;
            if (settingsOpen) GUI.enabled = false;

            try
            {
                if (mode == AuroraPlayMode.CarSelect)
                {
                    desiredFramingOffset = 0f;
                    DrawCarSelect(sw, sh);
                    pointerOverUi = true;
                    return;
                }
                if (mode == AuroraPlayMode.ModeSelect)
                {
                    desiredFramingOffset = 0f;
                    DrawModeSelectModal(sw, sh);
                    pointerOverUi = true;
                    return;
                }
                if (mode == AuroraPlayMode.DriverSelect)
                {
                    desiredFramingOffset = 0f;
                    DrawDriverSelect(sw, sh);
                    pointerOverUi = true;
                    return;
                }

                // Live In-City Lobby UI
                if (isCustomizerOpen && hud != null)
                {
                    desiredFramingOffset = sw < 780f ? 0f : 0.78f;
                    DrawLobbyCustomizerView(settings, sw, sh);
                }
                else
                {
                    desiredFramingOffset = sw < 780f ? 0f : 1.05f;
                    DrawLobbyHeroView(settings, sw, sh);
                }
            }
            finally
            {
                GUI.enabled = prevEnabled;
            }

            if (settingsOpen)
            {
                pointerOverUi = true;
                return;
            }

            Vector2 mousePos = Event.current != null ? Event.current.mousePosition : AuroraLiquidGlass.MousePos;
            pointerOverUi = false;
            for (int i = 0; i < lobbyInteractiveRects.Count; i++)
            {
                if (lobbyInteractiveRects[i].Contains(mousePos))
                {
                    pointerOverUi = true;
                    break;
                }
            }
        }

        private void DrawLobbyHeroView(AuroraGameSettings settings, float sw, float sh)
        {
            float topLeftReserve = (settings != null && settings.ShowFps && settings.FpsCorner == 1) ? 48f : 0f;
            float bottomRightReserve = (settings != null && settings.ShowFps && settings.FpsCorner == 2) ? 48f : 0f;

            float cardW = Mathf.Min(sw - 32f, Mathf.Clamp(sw * 0.35f, 398f, 438f));
            float cardX = sw < 740f ? (sw - cardW) * 0.5f : Mathf.Clamp(sw * 0.03f, 20f, 46f);
            const float contentH = 386f;
            float maxCardH = Mathf.Max(300f, sh - 40f - topLeftReserve);
            float cardH = Mathf.Min(contentH, maxCardH);
            float cardY = Mathf.Max(20f + topLeftReserve, (sh - cardH) * 0.5f);

            Rect heroRect = new Rect(cardX, cardY, cardW, cardH);
            lobbyInteractiveRects.Add(heroRect);
            AuroraLiquidGlass.DrawGlassPanel(heroRect, 22f, 1.04f, highlighted: true);

            const float padX = 22f;
            const float padY = 20f;
            bool needsScroll = contentH > cardH + 2f;
            Rect viewRect = new Rect(heroRect.x + padX, heroRect.y + padY, heroRect.width - padX * 2f, heroRect.height - padY * 2f);
            float innerW = needsScroll ? Mathf.Max(180f, viewRect.width - 16f) : viewRect.width;

            if (needsScroll)
            {
                lobbyScroll = GUI.BeginScrollView(viewRect, lobbyScroll, new Rect(0f, 0f, innerW, contentH - padY * 2f), false, false);
            }

            float ox = needsScroll ? 0f : viewRect.x;
            float oy = needsScroll ? 0f : viewRect.y;
            float y = oy;

            // Eyebrow pill
            Rect eyebrowRect = new Rect(ox, y, Mathf.Min(232f, innerW), 24f);
            AuroraLiquidGlass.DrawGlassPill(eyebrowRect, active: false);
            AuroraLiquidGlass.DrawStatusDot(new Rect(eyebrowRect.x + 10f, eyebrowRect.y + 8f, 8f, 8f), new Color(0.32f, 0.94f, 0.64f, 1f));
            AuroraLiquidGlass.DrawShadowedLabel(
                new Rect(eyebrowRect.x + 24f, eyebrowRect.y, eyebrowRect.width - 30f, eyebrowRect.height),
                "SẢNH TRỰC TIẾP · ĐẢO AURORA", leftBadgeStyle);
            y += 32f;

            // Hero title & subtitle
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(ox, y, innerW, 36f), "AURORA ISLAND", AuroraLiquidGlass.HeroStyle);
            y += 36f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(ox, y, innerW, 18f), "THÀNH PHỐ & ĐƯỜNG ĐUA", AuroraLiquidGlass.SubtitleStyle);
            y += 28f;

            AuroraLiquidGlass.DrawGlassDivider(new Rect(ox, y, innerW, 2f));
            y += 14f;

            // Active vehicle pill with live body color dot + quick Đổi mẫu
            Rect vehicleCard = new Rect(ox, y, innerW, 56f);
            AuroraLiquidGlass.DrawGlassPanel(vehicleCard, 12f, 0.86f);
            Color bodyColor = customizer != null ? customizer.CurrentBodyColor : new Color(0.85f, 0.05f, 0.08f, 1f);
            AuroraLiquidGlass.DrawStatusDot(new Rect(vehicleCard.x + 14f, vehicleCard.y + 15f, 26f, 26f), bodyColor);

            float switchBtnW = 86f;
            float infoX = vehicleCard.x + 50f;
            float infoW = Mathf.Max(80f, vehicleCard.width - 50f - switchBtnW - 18f);
            string modelName = hud != null ? hud.ActiveModelShortName : (driver != null ? driver.ModelName : "Roadster Apex");
            string paintSummary = hud != null ? hud.ActivePaintSummary : "Đỏ Ultra Red · Kim loại";
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(infoX, vehicleCard.y + 8f, infoW, 22f), modelName, AuroraLiquidGlass.HeaderStyle);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(infoX, vehicleCard.y + 30f, infoW, 18f), paintSummary, AuroraLiquidGlass.MutedStyle);

            Rect quickSwitchRect = new Rect(vehicleCard.xMax - switchBtnW - 10f, vehicleCard.y + 13f, switchBtnW, 30f);
            if (AuroraLiquidGlass.GlassButton(quickSwitchRect, "Đổi mẫu") && customizer != null)
            {
                int nextModel = (customizer.CurrentCarModelIndex + 1) % AuroraPlayerCars.All.Length;
                if (hud != null) hud.SwitchModel(nextModel);
                else customizer.ApplyCarModel(nextModel);
            }
            y += 66f;

            if (AuroraLiquidGlass.GlassButton(
                new Rect(ox, y, innerW, 56f),
                "Bắt đầu",
                active: false,
                primary: true,
                subtitle: "Chọn xe · Chế độ chơi · Tay đua"))
            {
                OpenCarSelect();
            }
            y += 66f;

            // Live Customizer button
            if (AuroraLiquidGlass.GlassButton(
                new Rect(ox, y, innerW, 44f),
                "Tùy biến xe",
                active: false,
                primary: false,
                subtitle: "Đổi mẫu xe, màu sơn, mâm, kính, LED gầm & cánh gió"))
            {
                isCustomizerOpen = true;
            }
            y += 54f;

            // Settings + Quit row
            const float rowGap = 10f;
            float settingsW = (innerW - rowGap) * 0.52f;
            float quitW = innerW - rowGap - settingsW;
            if (AuroraLiquidGlass.GlassButton(new Rect(ox, y, settingsW, 36f), "Cài đặt"))
            {
                AuroraSettingsOverlay.Open(0);
            }
            if (AuroraLiquidGlass.GlassButton(new Rect(ox + settingsW + rowGap, y, quitW, 36f), "Thoát game"))
            {
                QuitGame();
            }

            if (needsScroll)
            {
                GUI.EndScrollView();
            }

            // Bottom-Right Live Location & Orbit Hint Badge
            float badgeW = Mathf.Clamp(sw * 0.40f, 340f, 476f);
            float badgeH = 54f;
            float badgeX = sw - badgeW - 20f;
            float badgeY = sh - badgeH - 18f - bottomRightReserve;
            if (badgeX > heroRect.xMax + 14f || badgeY > heroRect.yMax + 10f)
            {
                Rect badgeRect = new Rect(badgeX, badgeY, badgeW, badgeH);
                lobbyInteractiveRects.Add(badgeRect);
                AuroraLiquidGlass.DrawGlassPanel(badgeRect, 14f, 0.90f);

                AuroraLiquidGlass.DrawStatusDot(new Rect(badgeRect.x + 14f, badgeRect.y + 13f, 8f, 8f), new Color(0.32f, 0.94f, 0.64f, 1f));
                AuroraLiquidGlass.DrawShadowedLabel(
                    new Rect(badgeRect.x + 28f, badgeRect.y + 7f, badgeRect.width - 40f, 20f),
                    "Phố ven vịnh · Đảo Aurora", AuroraLiquidGlass.HeaderStyle);
                AuroraLiquidGlass.DrawShadowedLabel(
                    new Rect(badgeRect.x + 14f, badgeRect.y + 29f, badgeRect.width - 28f, 18f),
                    "Kéo chuột xoay 360° · Cuộn thu phóng · Esc: Cài đặt", AuroraLiquidGlass.MutedStyle);
            }
        }

        private void DrawLobbyCustomizerView(AuroraGameSettings settings, float sw, float sh)
        {
            float topLeftReserve = (settings != null && settings.ShowFps && settings.FpsCorner == 1) ? 48f : 0f;
            float bottomLeftReserve = (settings != null && settings.ShowFps && settings.FpsCorner == 3) ? 48f : 0f;
            float bottomRightReserve = (settings != null && settings.ShowFps && settings.FpsCorner == 2) ? 48f : 0f;

            float customW = Mathf.Min(sw - 32f, Mathf.Clamp(sw * 0.29f, 326f, 368f));
            float customY = 16f + topLeftReserve;
            float customH = Mathf.Max(260f, sh - customY - 16f - bottomLeftReserve);
            Rect customRect = new Rect(16f, customY, customW, customH);
            lobbyInteractiveRects.Add(customRect);

            hud.DrawEmbeddedCustomizerCard(customRect, () => isCustomizerOpen = false);

            // Compact Bottom-Right Start Dock & Orbit Hint (when room allows)
            float availRight = sw - customRect.xMax - 32f;
            if (availRight >= 312f)
            {
                float dockW = Mathf.Min(availRight, 380f);
                const float dockH = 84f;
                Rect dockRect = new Rect(sw - dockW - 16f, sh - dockH - 16f - bottomRightReserve, dockW, dockH);
                lobbyInteractiveRects.Add(dockRect);
                AuroraLiquidGlass.DrawGlassPanel(dockRect, 18f, 0.96f, highlighted: true);

                const float pad = 14f;
                float innerW = dockRect.width - pad * 2f;
                float x = dockRect.x + pad;
                float y = dockRect.y + 10f;

                AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, innerW * 0.58f, 18f),
                    "Phố ven vịnh · Đảo Aurora", AuroraLiquidGlass.HeaderStyle);
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(x + innerW * 0.54f, y, innerW * 0.46f, 18f),
                    "Kéo xoay 360°", rightMutedStyle);
                y += 23f;

                if (AuroraLiquidGlass.GlassButton(new Rect(x, y, innerW, 39f), "Bắt đầu · Chọn xe", primary: true))
                {
                    OpenCarSelect();
                }
            }
        }

        private void DrawCarSelect(float sw, float sh)
        {
            AuroraLiquidGlass.DrawBackdropDim(new Rect(0f, 0f, sw, sh), .70f);
            float width = Mathf.Min(sw - 24f, 1190f);
            float height = Mathf.Min(sh - 24f, 690f);
            var panel = new Rect((sw - width) * .5f, (sh - height) * .5f, width, height);
            AuroraLiquidGlass.DrawGlassPanel(panel, 24f, 1.16f, highlighted: true);
            const float pad = 20f;
            const float gap = 12f;
            float innerW = width - pad * 2f;
            float x = panel.x + pad;
            float y = panel.y + 15f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, innerW - 115f, 30f),
                "CHỌN XE", AuroraLiquidGlass.TitleStyle);
            if (AuroraLiquidGlass.GlassButton(new Rect(panel.xMax - pad - 110f, y, 110f, 31f), "Quay lại (Esc)"))
            {
                CloseModeSelectIfOpen();
                return;
            }
            AuroraLiquidGlass.DrawGlassDivider(new Rect(x, y + 37f, innerW, 2f));

            int count = AuroraPlayerCars.All.Length;
            int columns = innerW >= 840f ? 3 : innerW >= 493f ? 2 : 1;
            int rows = (count + columns - 1) / columns;
            float cardH = columns == 1 ? 262f : 278f;
            float availableH = height - 72f;
            float contentH = rows * cardH + (rows - 1) * gap;
            float contentW = innerW - (contentH > availableH ? 16f : 0f);
            float cardW = (contentW - gap * (columns - 1)) / columns;
            var viewport = new Rect(x, y + 45f, innerW, availableH);
            int selected = customizer.CurrentCarModelIndex;
            int picked = -1;
            int hover = -1;
            bool withinViewport = viewport.Contains(Event.current.mousePosition);
            carSelectScroll = GUI.BeginScrollView(viewport, carSelectScroll,
                new Rect(0f, 0f, contentW, contentH));
            for (int i = 0; i < count; i++)
            {
                AuroraPlayerCar model = AuroraPlayerCars.Get(i);
                var card = new Rect((i % columns) * (cardW + gap), (i / columns) * (cardH + gap), cardW, cardH);
                bool active = i == selected;
                if (withinViewport && card.Contains(Event.current.mousePosition)) hover = i;
                AuroraLiquidGlass.DrawGlassPanel(card, 17f, active ? 1.16f : .97f, highlighted: active);
                var image = new Rect(card.x + 11f, card.y + 10f, cardW - 22f, cardH - 110f);
                Texture frame = carPreview?.Frame(i);
                if (frame != null && Event.current.type == EventType.Repaint)
                    GUI.DrawTexture(image, frame, ScaleMode.ScaleToFit);
                float textX = card.x + 14f;
                float textW = cardW - 28f;
                float textY = image.yMax + 4f;
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(textX, textY, textW, 23f), model.Name, AuroraLiquidGlass.HeaderStyle);
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(textX, textY + 24f, textW, 28f),
                    model.Description, wrappedMutedStyle);
                if (AuroraLiquidGlass.GlassButton(new Rect(textX, card.yMax - 42f, textW, 31f),
                    active ? "Tiếp tục với xe này" : "Chọn xe", active: active, primary: active))
                    picked = i;
            }
            GUI.EndScrollView();
            carPreview?.Focus(hover);
            if (picked >= 0) SelectCar(picked);
        }

        private void DrawDriverSelect(float sw, float sh)
        {
            AuroraLiquidGlass.DrawBackdropDim(new Rect(0f, 0f, sw, sh), .69f);
            float width = Mathf.Min(sw - 26f, 960f);
            float height = Mathf.Min(sh - 24f, 639f);
            var panel = new Rect((sw - width) * .5f, (sh - height) * .5f, width, height);
            AuroraLiquidGlass.DrawGlassPanel(panel, 25f, 1.16f, highlighted: true);

            float x = panel.x + 22f;
            float y = panel.y + 17f;
            float innerW = width - 44f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, innerW - 122f, 30f),
                "CHỌN TAY ĐUA", AuroraLiquidGlass.TitleStyle);
            if (AuroraLiquidGlass.GlassButton(new Rect(panel.xMax - 133f, y, 111f, 31f), "Quay lại (Esc)"))
            {
                CloseModeSelectIfOpen();
                return;
            }

            if (driverLoadFailed)
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y + 34f, innerW, 24f),
                    "Chưa tải được mô hình. Hãy chọn lại tay đua.", AuroraLiquidGlass.MutedStyle);

            float cardsTop = y + 66f;
            float availableH = panel.yMax - cardsTop - 20f;
            int count = AuroraDriverRoster.Drivers.Length;
            const float gap = 14f;
            int columns = innerW >= 610f ? count : 1;
            float cardH = columns == 1 ? 372f : Mathf.Max(424f, availableH - 1f);
            float contentH = cardH * (count / columns) + gap * (count / columns - 1);
            float contentW = innerW - (contentH > availableH ? 16f : 0f);
            float cardW = (contentW - gap * (columns - 1)) / columns;
            var viewport = new Rect(x, cardsTop, innerW, availableH);
            driverSelectScroll = GUI.BeginScrollView(viewport, driverSelectScroll, new Rect(0f, 0f, contentW, contentH));
            int picked = -1;
            for (int i = 0; i < count; i++)
            {
                var entry = AuroraDriverRoster.Drivers[i];
                var card = new Rect((i % columns) * (cardW + gap), (i / columns) * (cardH + gap), cardW, cardH);
                bool lastUsed = i == AuroraDriverRoster.Selected;
                AuroraLiquidGlass.DrawGlassPanel(card, 18f, lastUsed ? 1.13f : .97f, highlighted: lastUsed);
                var image = new Rect(card.x + 10f, card.y + 10f, cardW - 20f, cardH - 146f);
                Texture portrait = driverPreview?.GetPortrait(i);
                if (portrait != null && Event.current.type == EventType.Repaint)
                    GUI.DrawTexture(image, portrait, ScaleMode.ScaleToFit);
                float tx = card.x + 15f;
                float tw = cardW - 30f;
                float ty = image.yMax + 7f;
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(tx, ty, tw, 24f), entry.Name, AuroraLiquidGlass.HeaderStyle);
                var specialty = new Rect(tx, ty + 25f, Mathf.Min(tw, 156f), 23f);
                AuroraLiquidGlass.DrawGlassPill(specialty, active: true, accent: entry.Accent);
                AuroraLiquidGlass.DrawShadowedLabel(specialty, entry.Specialty, pillCenterStyle);
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(tx, ty + 51f, tw, 28f), entry.Description, wrappedMutedStyle);
                if (AuroraLiquidGlass.GlassButton(new Rect(tx, card.yMax - 47f, tw, 34f),
                    "Lái với " + entry.Name, active: lastUsed, primary: lastUsed))
                    picked = i;
            }
            GUI.EndScrollView();
            if (picked >= 0) SelectDriverAndStart(picked);
        }

        private void DrawModeSelectModal(float sw, float sh)
        {
            AuroraLiquidGlass.DrawBackdropDim(new Rect(0f, 0f, sw, sh), 0.56f);

            float modalW = Mathf.Min(sw - 28f, 948f);
            bool wideCards = modalW >= 720f;
            float desiredH = wideCards ? 590f : 560f;
            float modalH = Mathf.Min(sh - 32f, desiredH);
            Rect modalRect = new Rect((sw - modalW) * 0.5f, (sh - modalH) * 0.5f, modalW, modalH);
            lobbyInteractiveRects.Add(modalRect);

            AuroraLiquidGlass.DrawGlassPanel(modalRect, 24f, 1.12f, highlighted: true);

            const float padX = 24f;
            const float padY = 20f;
            float innerX = modalRect.x + padX;
            float innerW = modalRect.width - padX * 2f;
            float y = modalRect.y + padY;

            // Top eyebrow + Close/Back button
            Rect eyebrow = new Rect(innerX, y, Mathf.Min(232f, innerW - 124f), 24f);
            AuroraLiquidGlass.DrawGlassPill(eyebrow, active: false);
            AuroraLiquidGlass.DrawStatusDot(new Rect(eyebrow.x + 10f, eyebrow.y + 8f, 8f, 8f), new Color(0.92f, 0.96f, 1f, 1f));
            AuroraLiquidGlass.DrawShadowedLabel(
                new Rect(eyebrow.x + 24f, eyebrow.y, eyebrow.width - 30f, eyebrow.height),
                "AURORA ISLAND · 4 CHẾ ĐỘ", leftBadgeStyle);

            if (AuroraLiquidGlass.GlassButton(new Rect(modalRect.xMax - padX - 116f, y, 116f, 30f), "Quay lại (Esc)"))
            {
                CloseModeSelectIfOpen();
                return;
            }
            y += 30f;

            AuroraLiquidGlass.DrawShadowedLabel(new Rect(innerX, y, innerW - 124f, 30f),
                "CHỌN CHẾ ĐỘ CHƠI", AuroraLiquidGlass.TitleStyle);
            y += 36f;

            AuroraLiquidGlass.DrawGlassDivider(new Rect(innerX, y, innerW, 2f));
            y += 14f;

            float footerH = 44f;
            float cardsAreaH = Mathf.Max(140f, modalRect.yMax - padY - footerH - y);

            const float cardH = 194f;
            const float gap = 12f;
            int columns = wideCards ? 2 : 1;
            int rows = 4 / columns;
            float contentH = rows * (cardH + gap) - gap;
            float usableW = contentH > cardsAreaH ? innerW - 16f : innerW;
            float cardW = (usableW - gap * (columns - 1)) / columns;
            modeSelectScroll = GUI.BeginScrollView(new Rect(innerX, y, innerW, cardsAreaH), modeSelectScroll,
                new Rect(0f, 0f, usableW, contentH), false, false);
            DrawOption(0, AuroraPlayMode.RaceCircuit, "ĐUA GP", "Đua Trường Đua",
                "Một vòng GP Aurora với 5 đối thủ cùng mẫu xe. Lợi thế đến từ phanh, giữ đường chạy và thoát cua.",
                BestOrLocation(bestCircuitLapSeconds, "Trường đua GP Aurora"), new Color(.96f, .30f, .32f));
            DrawOption(1, AuroraPlayMode.RaceDirtPass, "RALLY", "Đua Đèo Đất",
                "Đua chặng Rừng Thông với 3 đối thủ. Kiểm soát độ bám trên mặt đất và sỏi.",
                BestOrLocation(bestDirtStageSeconds, "Đèo đất Rừng Thông"), new Color(.96f, .66f, .22f));
            DrawOption(2, AuroraPlayMode.RaceStreet, "PHỐ VEN VỊNH", "Đua Đường Phố",
                "Một vòng phố ven vịnh với 3 đối thủ. Tuyến phố đóng cho cuộc đua.",
                BestOrLocation(bestStreetLapSeconds, "Phố ven vịnh"), new Color(.24f, .73f, .99f));
            DrawOption(3, AuroraPlayMode.FreeRoam, "THẾ GIỚI MỞ", "Khám Phá Thành Phố",
                "Lái tự do toàn đảo, đặt điểm đến bằng bản đồ GPS.",
                "Khởi hành tại Phố ven vịnh", new Color(.24f, .90f, .68f));
            GUI.EndScrollView();

            void DrawOption(int index, AuroraPlayMode option, string badge, string title, string description,
                string footer, Color accent)
            {
                bool current = returnMode == option;
                DrawModeCard(new Rect(index % columns * (cardW + gap), index / columns * (cardH + gap), cardW, cardH),
                    badge, title, description, footer, accent, current,
                    current || returnMode == AuroraPlayMode.Lobby && option == AuroraPlayMode.FreeRoam,
                    () => OpenDriverSelect(option));
            }

            string BestOrLocation(float time, string location) =>
                time > .01f ? $"Kỷ lục {FormatRaceTime(time)}" : location;

            // Modal footer
            float footerY = modalRect.yMax - padY - 34f;
            AuroraLiquidGlass.DrawGlassDivider(new Rect(innerX, footerY - 8f, innerW, 2f));
            AuroraLiquidGlass.DrawShadowedLabel(
                new Rect(innerX, footerY + 6f, innerW, 22f),
                "Shift: Kích hoạt Nitro  ·  R: Đặt lại xe  ·  Esc: Quay lại",
                AuroraLiquidGlass.MutedStyle);
        }

        private void DrawModeCard(
            Rect cardRect,
            string badgeText,
            string title,
            string description,
            string footerInfo,
            Color accentColor,
            bool isCurrent,
            bool primaryButton,
            Action onClick)
        {
            AuroraLiquidGlass.DrawGlassPanel(cardRect, 18f, isCurrent ? 1.06f : 0.94f, highlighted: isCurrent);

            const float pad = 16f;
            float x = cardRect.x + pad;
            float w = cardRect.width - pad * 2f;
            float y = cardRect.y + 14f;

            // Accent pill badge
            Rect pillRect = new Rect(x, y, Mathf.Min(w, 198f), 22f);
            AuroraLiquidGlass.DrawGlassPill(pillRect, active: true, accent: accentColor);
            AuroraLiquidGlass.DrawShadowedLabel(pillRect, badgeText, pillCenterStyle);
            y += 30f;

            // Mode title
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, w, 24f), title, AuroraLiquidGlass.HeaderStyle);
            y += 28f;

            // Compact or tall layout check
            bool compact = cardRect.height < 185f;
            float btnH = compact ? 32f : 38f;
            float footerH = 20f;
            float btnY = cardRect.yMax - 14f - btnH;
            float footerY = btnY - footerH - 8f;
            float descH = Mathf.Max(22f, footerY - y - 6f);

            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, w, descH), description, wrappedMutedStyle);

            // Subtle divider & info row (best time / starting location)
            AuroraLiquidGlass.DrawStatusDot(new Rect(x, footerY + 5f, 8f, 8f), accentColor);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x + 14f, footerY, w - 14f, footerH), footerInfo, AuroraLiquidGlass.LabelStyle);

            string btnText = isCurrent ? "Đua lại với tay đua" : "Chọn tay đua";
            if (AuroraLiquidGlass.GlassButton(new Rect(x, btnY, w, btnH), btnText, active: isCurrent, primary: primaryButton))
            {
                onClick?.Invoke();
            }
        }

        public void DrawRaceTelemetryHud(float sw, float sh, float topY)
        {
            EnsureLocalStyles();

            AuroraGameSettings settings = AuroraGameSettings.Instance;
            float dockTop = (settings != null && settings.ShowFps && settings.FpsCorner == 1) ? 52f : 14f;
            float dockRight = 14f + Mathf.Min(416f, sw - 28f);
            float dockBottom = dockTop + 88f;

            float leftBound = (topY < dockBottom + 6f) ? (dockRight + 12f) : 16f;
            float rightBound = sw - 16f;
            if (settings != null && settings.ShowFps && settings.FpsCorner == 0 && topY < 50f)
            {
                float fpsW = settings.ShowDetailedMetrics ? 248f : 104f;
                rightBound = sw - fpsW - 26f;
            }

            float cursorY = topY;
            float availW = rightBound - leftBound;
            if (availW < 340f)
            {
                cursorY = Mathf.Max(topY, dockBottom + 8f);
                leftBound = 16f;
                rightBound = sw - 16f;
                availW = rightBound - leftBound;
            }

            float centerAnchorX(float w) => Mathf.Clamp((sw - w) * 0.5f, leftBound, Mathf.Max(leftBound, rightBound - w));

            if (race != null)
            {
                float barW = Mathf.Min(availW, 490f);
                Rect rect = new Rect(centerAnchorX(barW), cursorY, barW, 57f);
                AuroraLiquidGlass.DrawGlassPanel(rect, 16f, .98f, highlighted: true);
                Color accent = mode switch
                {
                    AuroraPlayMode.RaceCircuit => new Color(.96f, .34f, .36f),
                    AuroraPlayMode.RaceDirtPass => new Color(.96f, .68f, .24f),
                    _ => new Color(.24f, .73f, .99f)
                };
                string status = race.Countdown > 0f ? $"Xuất phát sau {Mathf.CeilToInt(race.Countdown - .001f)}"
                    : race.Finished ? $"Về đích · {FormatRaceTime(race.Time)}"
                    : race.Time < 1.2f ? "XUẤT PHÁT!" : FormatRaceTime(race.Time);
                float innerW = rect.width - 28f;
                float sideW = innerW * .30f;
                float rowY = rect.y + 9f;
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(rect.x + 14f, rowY, sideW, 22f),
                    ActiveModeDisplayName, telemetryTitleStyle);
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(rect.x + 14f + sideW, rowY, innerW - sideW * 2f, 22f),
                    status, centeredHeaderStyle);
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(rect.xMax - 14f - sideW, rowY, sideW, 22f),
                    $"Hạng {race.Position}/{race.FieldSize}", telemetryValueStyle);
                AuroraLiquidGlass.DrawGlassProgressBar(new Rect(rect.x + 14f, rect.y + 37f, innerW, 9f),
                    race.Progress, accent);
                cursorY = rect.yMax + 8f;
            }

            if (race != null && race.Finished)
            {
                float toastW = Mathf.Min(availW, 450f);
                var toast = new Rect(centerAnchorX(toastW), cursorY, toastW, 32f);
                AuroraLiquidGlass.DrawGlassPill(toast, active: true, accent: new Color(.24f, .88f, .58f));
                AuroraLiquidGlass.DrawShadowedLabel(toast, celebrationTimer > 0f
                    ? celebrationText : "Nhấn R để đua lại", centeredHeaderStyle);
                cursorY = toast.yMax + 8f;
            }

            // Boundary Containment Warning Toast
            if (warningTimer > 0f && !string.IsNullOrEmpty(warningText))
            {
                float pulse = 0.72f + 0.28f * Mathf.Sin(Time.unscaledTime * 10f);
                Color warnAccent = Color.Lerp(
                    new Color(0.96f, 0.52f, 0.16f, 1f),
                    new Color(1.00f, 0.24f, 0.24f, 1f),
                    pulse);
                float warnW = Mathf.Min(availW, 456f);
                Rect warnRect = new Rect(centerAnchorX(warnW), cursorY, warnW, 34f);
                AuroraLiquidGlass.DrawGlassPill(warnRect, active: true, accent: warnAccent);
                AuroraLiquidGlass.DrawShadowedLabel(warnRect, warningText, centeredHeaderStyle);
            }
        }

        // ---- Helpers & Styles ----

        private void ReserveFpsRect(AuroraGameSettings settings, float sw, float sh)
        {
            if (settings == null || !settings.ShowFps) return;
            float pillW = settings.ShowDetailedMetrics ? 248f : 104f;
            const float pillH = 30f;
            const float margin = 14f;
            float x = (settings.FpsCorner == 0 || settings.FpsCorner == 2) ? (sw - pillW - margin) : margin;
            float y = (settings.FpsCorner == 2 || settings.FpsCorner == 3) ? (sh - pillH - margin) : margin;
            lobbyInteractiveRects.Add(new Rect(x - 2f, y - 2f, pillW + 4f, pillH + 4f));
        }

        private void EnsureLocalStyles()
        {
            if (leftBadgeStyle != null) return;

            leftBadgeStyle = new GUIStyle(AuroraLiquidGlass.BadgeStyle)
            {
                alignment = TextAnchor.MiddleLeft
            };
            rightMutedStyle = new GUIStyle(AuroraLiquidGlass.MutedStyle)
            {
                alignment = TextAnchor.MiddleRight
            };
            centeredHeaderStyle = new GUIStyle(AuroraLiquidGlass.HeaderStyle)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13
            };
            centeredMutedStyle = new GUIStyle(AuroraLiquidGlass.MutedStyle)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 11
            };
            wrappedMutedStyle = new GUIStyle(AuroraLiquidGlass.MutedStyle)
            {
                alignment = TextAnchor.UpperLeft,
                wordWrap = true,
                fontSize = 12
            };
            pillCenterStyle = new GUIStyle(AuroraLiquidGlass.BadgeStyle)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 10
            };
            telemetryTitleStyle = new GUIStyle(AuroraLiquidGlass.BadgeStyle)
            {
                alignment = TextAnchor.MiddleLeft,
                fontSize = 11
            };
            telemetryValueStyle = new GUIStyle(AuroraLiquidGlass.ValueStyle)
            {
                alignment = TextAnchor.MiddleRight,
                fontSize = 12
            };
        }

        private static string FormatRaceTime(float seconds)
        {
            float clamped = Mathf.Max(0f, seconds);
            int mins = Mathf.FloorToInt(clamped / 60f);
            float rem = clamped - mins * 60f;
            int secs = Mathf.FloorToInt(rem);
            int hundredths = Mathf.FloorToInt((rem - secs) * 100f);
            return $"{mins:00}:{secs:00}.{hundredths:00}";
        }

        private static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private static void DestroyBarrier(ref GameObject barrier)
        {
            if (barrier == null) return;
            SafeDestroy(barrier);
            barrier = null;
        }

        private static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
