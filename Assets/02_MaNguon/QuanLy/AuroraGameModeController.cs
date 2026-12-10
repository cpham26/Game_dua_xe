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

    internal enum AuroraRaceDifficulty { Easy, Normal, Hard }

    /// <summary>
    /// Controls the Aurora Island lobby, race selection, course containment and race HUD.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuroraGameModeController : MonoBehaviour
    {
        public const float DirtRaceHalfWidth = 8.2f;
        private const string BestCircuitLapPrefKey = "Aurora.BestCircuitLapSeconds";
        private const string BestDirtStagePrefKey = "Aurora.BestDirtStageSeconds";
        private const string BestStreetLapPrefKey = "Aurora.BestStreetLapSeconds";
        private const float CircuitPaddockY = 23.20f;
        private const float CircuitAccessCenterX = 480f;
        private const float CircuitAccessBarrierZ = -4355.5f;
        private const float CircuitAccessBarrierWidth = 35.5f;
        private const float BarrierHeight = 2.8f;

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
        private bool showRaceResults;
        private AuroraRaceDifficulty selectedDifficulty = AuroraRaceDifficulty.Normal;
        private AuroraRaceDifficulty activeDifficulty = AuroraRaceDifficulty.Normal;
        private Vector2 raceResultsScroll;

        // Splines & physical containment barriers
        private SampledSpline2D circuitSpline;
        private SampledSpline2D dirtSpline;
        private SampledSpline2D streetSpline;
        private float circuitStartStation;
        private float dirtStartStation;
        private float dirtFinishStation;
        private GameObject circuitBarrierRoot;

        private readonly List<Material> ownedMaterials = new List<Material>(8);
        private readonly List<Texture2D> ownedTextures = new List<Texture2D>(4);
        private readonly List<Rect> lobbyInteractiveRects = new List<Rect>(8);

        private AuroraStreetTraffic streetTraffic;
        private AuroraRaceSession race;
        private float bestCircuitLapSeconds;
        private float bestDirtStageSeconds;
        private float bestStreetLapSeconds;
        private string bestCircuitCarName = string.Empty;
        private string bestDirtStageCarName = string.Empty;
        private string bestStreetCarName = string.Empty;
        private string bestCircuitDifficultyName = string.Empty;
        private string bestDirtStageDifficultyName = string.Empty;
        private string bestStreetDifficultyName = string.Empty;

        internal AuroraRaceSession ActiveRace => race;
        internal bool IsRaceResultsOpen => showRaceResults;

        private Vector2 lobbyScroll;
        private Vector2 modeSelectScroll;
        private Texture2D[] modePreviews;
        private Vector2 driverSelectScroll;
        private Vector2 carSelectScroll;
        private AuroraPlayMode pendingDriveMode;
        private AuroraDriverPreview driverPreview;
        private AuroraCarPreview carPreview;
        private bool choseCarBeforeMode;
        private bool driverLoadFailed;
        private bool hasPausedVelocity;
        private Vector3 pausedLinearVelocity;
        private Vector3 pausedAngularVelocity;
        private int cachedHudRank = -1;
        private int cachedHudField = -1;
        private string cachedHudRankText = string.Empty;
        private int cachedHudCountdown = -1;
        private int cachedHudTimeCenti = -1;
        private bool cachedHudFinished;
        private string cachedHudStatusText = string.Empty;

        // Local cloned GUIStyles (never mutate shared AuroraLiquidGlass styles)
        private GUIStyle leftBadgeStyle;
        private GUIStyle rightMutedStyle;
        private GUIStyle centeredHeaderStyle;
        private GUIStyle centeredMutedStyle;
        private GUIStyle wrappedMutedStyle;
        private GUIStyle compactModeHeadingStyle;
        private GUIStyle pillCenterStyle;
        private GUIStyle telemetryTitleStyle;
        private GUIStyle telemetryValueStyle;

        public AuroraPlayMode Mode => mode;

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
                    case AuroraPlayMode.DriverSelect: return "Chọn tay đua";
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
            AuroraCityLife.Ensure(gameObject);
            AuroraIslandWildlife.Ensure(gameObject);
            AuroraIslandGreenery.Ensure(gameObject);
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
            AuroraNavigationHud.CancelLandmarkTourForModeTransition(driver != null ? driver.transform : vehicleDriver?.transform);
            CloseDriverPreview();
            CloseCarPreview();
            choseCarBeforeMode = false;
            hasPausedVelocity = false;
            islandCamera?.CloseNavigationMap();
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
            EnsureCircuitBarrierBuilt();
            SetCircuitBarrierActive(false);

            isCustomizerOpen = false;
            mode = AuroraPlayMode.Lobby;
            returnMode = AuroraPlayMode.Lobby;

            if (driver != null)
            {
                driver.SpawnAt(RoadsterIslandDrive.SpawnZone.Town, parkForShowcase: true);
            }
            islandCamera?.SnapLobbyShowcaseCamera();
        }

        public void OpenLobby()
        {
            AuroraNavigationHud.CancelLandmarkTourForModeTransition(driver != null ? driver.transform : null);
            islandCamera?.ExitPhotoMode();
            islandCamera?.EndWalkaround();
            CloseDriverPreview();
            CloseCarPreview();
            choseCarBeforeMode = false;
            hasPausedVelocity = false;
            EndRace();
            islandCamera?.CloseNavigationMap();
            SetCircuitBarrierActive(false);
            isCustomizerOpen = false;
            mode = AuroraPlayMode.Lobby;
            returnMode = AuroraPlayMode.Lobby;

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
            AuroraNavigationHud.CancelLandmarkTourForModeTransition(driver != null ? driver.transform : null);
            islandCamera?.ExitPhotoMode();
            if (mode == AuroraPlayMode.DriverSelect)
            {
                CloseModeSelectIfOpen();
                return;
            }

            islandCamera?.EndWalkaround();
            islandCamera?.CloseNavigationMap();
            choseCarBeforeMode = mode == AuroraPlayMode.CarSelect;
            CloseCarPreview();
            returnMode = choseCarBeforeMode ? AuroraPlayMode.Lobby : mode;
            bool wasDriving = returnMode != AuroraPlayMode.Lobby;
            mode = AuroraPlayMode.ModeSelect;
            modeSelectScroll = Vector2.zero;

            if (driver != null)
            {
                if (wasDriving && !driver.IsShowcaseParked && driver.TryGetComponent(out Rigidbody rb) && !rb.isKinematic)
                {
                    pausedLinearVelocity = rb.linearVelocity;
                    pausedAngularVelocity = rb.angularVelocity;
                    hasPausedVelocity = true;
                }
                else
                {
                    hasPausedVelocity = false;
                }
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
                hasPausedVelocity = false;
                if (driver != null) driver.SetShowcaseParked(true);
            }
            else
            {
                hud?.CloseShowcasePreviews(resetAeroAutomatic: true);
                if (driver != null)
                {
                    driver.SetShowcaseParked(false);
                    if (hasPausedVelocity && (race == null || (race.Countdown <= 0f && !race.Finished)) &&
                        driver.TryGetComponent(out Rigidbody rb) && !rb.isKinematic)
                    {
                        rb.linearVelocity = pausedLinearVelocity;
                        rb.angularVelocity = pausedAngularVelocity;
                    }
                }
                hasPausedVelocity = false;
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

        public void StartMode(AuroraPlayMode targetMode) => StartModeWithDifficulty(targetMode, selectedDifficulty);

        private void StartModeWithDifficulty(AuroraPlayMode targetMode, AuroraRaceDifficulty difficulty)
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

            AuroraNavigationHud.CancelLandmarkTourForModeTransition(driver != null ? driver.transform : null);
            islandCamera?.ExitPhotoMode();
            islandCamera?.EndWalkaround();
            islandCamera?.CloseNavigationMap();
            EnsureSplinesInitialized();
            EnsureCircuitBarrierBuilt();
            isCustomizerOpen = false;
            hud?.CloseShowcasePreviews(resetAeroAutomatic: true);

            CloseDriverPreview();
            CloseCarPreview();
            choseCarBeforeMode = false;
            hasPausedVelocity = false;
            EndRace();
            mode = targetMode;
            returnMode = targetMode;
            activeDifficulty = difficulty;

            SetCircuitBarrierActive(mode == AuroraPlayMode.RaceCircuit);
            StartDrivingMode();
        }

        public void RestartActiveMode()
        {
            if (IsInLobbyOrMenu) return;
            StartModeWithDifficulty(mode, activeDifficulty);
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
                streetTraffic = AuroraStreetTraffic.Current ?? FindAnyObjectByType<AuroraStreetTraffic>();
                if (streetTraffic != null) streetTraffic.SetRaceClosed(true);
            }
            driver.SpawnAt(spawn, parkForShowcase: false);
            // A busy spawn slot can leave the pose unchanged. Entering a race still releases showroom physics.
            if (driver.IsShowcaseParked) driver.SetShowcaseParked(false);
            switch (mode)
            {
                case AuroraPlayMode.RaceCircuit:
                    race = new AuroraRaceSession(circuitSpline, driver, mode,
                        circuitStartStation, circuitSpline.TotalLength, null, activeDifficulty);
                    break;
                case AuroraPlayMode.RaceDirtPass:
                    race = new AuroraRaceSession(dirtSpline, driver, mode,
                        dirtStartStation, dirtFinishStation - dirtStartStation, dirtRoadCollider, activeDifficulty);
                    break;
                case AuroraPlayMode.RaceStreet:
                    race = new AuroraRaceSession(streetSpline, driver, mode, 0f, streetSpline.TotalLength, null, activeDifficulty);
                    break;
            }
        }

        private void EndRace()
        {
            race?.Dispose();
            race = null;
            showRaceResults = false;
            if (streetTraffic != null) streetTraffic.SetRaceClosed(false);
            streetTraffic = null;
        }

        private bool HandleResetRequested(bool automatic)
        {
            if (IsInLobbyOrMenu) return true;
            if (race == null) return false;
            if (race.Countdown <= 0f && !race.Finished) race.RecoverPlayer();
            return true;
        }

        private void Update()
        {
            if (!Application.isPlaying) return;

            driverPreview?.Render();
            carPreview?.Render();
        }

        private void FixedUpdate()
        {
            if (race == null || driver == null || driver.IsShowcaseParked || AuroraSettingsOverlay.IsOpen) return;

            bool wasFinished = race.Finished;
            race.Step(Time.fixedDeltaTime);
            if (!wasFinished && race.Finished) SaveRaceResult();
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
                // Run along the 4-lane right-hand carriageways (8.15 m offset from road centerlines) to clear central medians.
                Vector2[] corners =
                {
                    new Vector2(2693.15f, -218.15f), new Vector2(2693.15f, 123.15f),
                    new Vector2(2326.85f, 123.15f), new Vector2(2326.85f, -218.15f)
                };
                const float radius = 8.5f;
                var points = new List<Vector2> { new Vector2(2415f, -218.15f) };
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

        private void EnsureCircuitBarrierBuilt()
        {
            if (circuitBarrierRoot != null) return;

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
            Material concreteMat = CreateSolidMaterial("Mat_Aurora_BarrierConcrete", new Color(0.76f, 0.78f, 0.80f, 1f), 0.08f, 0.28f);
            Material steelMat = CreateSolidMaterial("Mat_Aurora_BarrierSteel", new Color(0.18f, 0.21f, 0.25f, 1f), 0.78f, 0.56f);
            Material circuitBeaconMat = CreateEmissiveMaterial("Mat_Aurora_CircuitBeacon", new Color(1.00f, 0.22f, 0.22f, 1f), 1.4f);
            // Circuit north access gate leaves the pit lane open.
            float circuitY = FindRoadGroundY(new Vector2(CircuitAccessCenterX, CircuitAccessBarrierZ));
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

            SetCircuitBarrierActive(false);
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
            if (col != null)
            {
                col.enabled = false;
                SafeDestroy(col);
            }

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

        private void SetCircuitBarrierActive(bool active)
        {
            if (circuitBarrierRoot != null) circuitBarrierRoot.SetActive(active);
        }

        private float FindRoadGroundY(Vector2 xz)
        {
            Vector3 origin = new Vector3(xz.x, 900f, xz.y);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 1100f, ~0, QueryTriggerInteraction.Ignore);
            float ground = float.NegativeInfinity;
            foreach (RaycastHit hit in hits)
            {
                if (hit.rigidbody != null || (driver != null && hit.collider.transform.IsChildOf(driver.transform))) continue;
                ground = Mathf.Max(ground, hit.point.y);
            }
            return float.IsNegativeInfinity(ground) ? CircuitPaddockY : ground;
        }

        private void SaveRaceResult()
        {
            showRaceResults = true;
            driver.SetRaceStartHold(true);
            raceResultsScroll = Vector2.zero;
            string key;
            float previous;
            string carKey;
            string difficultyKey;
            switch (mode)
            {
                case AuroraPlayMode.RaceCircuit:
                    key = BestCircuitLapPrefKey;
                    previous = bestCircuitLapSeconds;
                    carKey = key + ".Car";
                    difficultyKey = key + ".Difficulty";
                    break;
                case AuroraPlayMode.RaceDirtPass:
                    key = BestDirtStagePrefKey;
                    previous = bestDirtStageSeconds;
                    carKey = key + ".Car";
                    difficultyKey = key + ".Difficulty";
                    break;
                default:
                    key = BestStreetLapPrefKey;
                    previous = bestStreetLapSeconds;
                    carKey = key + ".Car";
                    difficultyKey = key + ".Difficulty";
                    break;
            }

            bool record = previous <= .01f || race.Time < previous;
            if (record)
            {
                PlayerPrefs.SetFloat(key, race.Time);
                PlayerPrefs.SetString(carKey, race.CarName);
                PlayerPrefs.SetString(difficultyKey, race.DifficultyName);
                PlayerPrefs.Save();
                LoadBestTimes();
            }
        }

        private void LoadBestTimes()
        {
            bestCircuitLapSeconds = Mathf.Max(0f, PlayerPrefs.GetFloat(BestCircuitLapPrefKey, 0f));
            bestDirtStageSeconds = Mathf.Max(0f, PlayerPrefs.GetFloat(BestDirtStagePrefKey, 0f));
            bestStreetLapSeconds = Mathf.Max(0f, PlayerPrefs.GetFloat(BestStreetLapPrefKey, 0f));
            bestCircuitCarName = PlayerPrefs.GetString(BestCircuitLapPrefKey + ".Car", string.Empty);
            bestDirtStageCarName = PlayerPrefs.GetString(BestDirtStagePrefKey + ".Car", string.Empty);
            bestStreetCarName = PlayerPrefs.GetString(BestStreetLapPrefKey + ".Car", string.Empty);
            bestCircuitDifficultyName = PlayerPrefs.GetString(BestCircuitLapPrefKey + ".Difficulty", string.Empty);
            bestDirtStageDifficultyName = PlayerPrefs.GetString(BestDirtStagePrefKey + ".Difficulty", string.Empty);
            bestStreetDifficultyName = PlayerPrefs.GetString(BestStreetLapPrefKey + ".Difficulty", string.Empty);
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
            int columns = innerW >= 510f ? 3 : innerW >= 294f ? 2 : 1;
            int rows = (count + columns - 1) / columns;
            float availableH = height - 72f;
            float cardH = Mathf.Clamp((availableH - (rows - 1) * gap) / rows, 125f, 278f);
            bool compact = cardH < 182f;
            float contentH = rows * cardH + (rows - 1) * gap;
            float contentW = innerW - (contentH > availableH ? 16f : 0f);
            float cardW = (contentW - gap * (columns - 1)) / columns;
            var viewport = new Rect(x, y + 45f, innerW, availableH);
            int selected = customizer.CurrentCarModelIndex;
            int picked = -1;
            carSelectScroll = GUI.BeginScrollView(viewport, carSelectScroll,
                new Rect(0f, 0f, contentW, contentH));
            for (int i = 0; i < count; i++)
            {
                AuroraPlayerCar model = AuroraPlayerCars.Get(i);
                int row = i / columns;
                int carsInRow = Mathf.Min(columns, count - row * columns);
                float rowOffset = (columns - carsInRow) * (cardW + gap) * .5f;
                var card = new Rect(rowOffset + (i % columns) * (cardW + gap), row * (cardH + gap), cardW, cardH);
                bool active = i == selected;
                AuroraLiquidGlass.DrawGlassPanel(card, 17f, active ? 1.16f : .97f, highlighted: active);
                var image = new Rect(card.x + 9f, card.y + 8f, cardW - 18f, cardH - (compact ? 65f : 101f));
                Texture frame = carPreview?.Frame(i);
                if (frame != null && Event.current.type == EventType.Repaint)
                    GUI.DrawTexture(image, frame, ScaleMode.ScaleToFit);
                float textX = card.x + 14f;
                float textW = cardW - 28f;
                float textY = image.yMax + 2f;
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(textX, textY, textW, 23f), model.Name, AuroraLiquidGlass.HeaderStyle);
                if (!compact)
                    AuroraLiquidGlass.DrawShadowedLabel(new Rect(textX, textY + 24f, textW, 28f), model.Description, wrappedMutedStyle);
                if (AuroraLiquidGlass.GlassButton(new Rect(textX, card.yMax - (compact ? 32f : 42f), textW, compact ? 24f : 31f),
                    active && textW >= 145f ? "Tiếp tục với xe này" : "Chọn xe", active: active, primary: active))
                    picked = i;
            }
            GUI.EndScrollView();
            if (picked >= 0) SelectCar(picked);
        }

        private void DrawDriverSelect(float sw, float sh)
        {
            AuroraLiquidGlass.DrawBackdropDim(new Rect(0f, 0f, sw, sh), .69f);
            float width = Mathf.Min(sw - 26f, 1060f);
            float height = Mathf.Min(sh - 24f, 580f);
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

            float cardsTop = y + (driverLoadFailed ? 61f : 43f);
            float availableH = panel.yMax - cardsTop - 16f;
            int count = AuroraDriverRoster.Drivers.Length;
            const float gap = 14f;
            int columns = innerW >= 480f ? count : innerW >= 278f ? 2 : 1;
            int rows = (count + columns - 1) / columns;
            float cardH = Mathf.Clamp((availableH - (rows - 1) * gap) / rows, 168f, 504f);
            bool compact = cardH < 310f;
            float contentH = cardH * rows + gap * (rows - 1);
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
                var image = new Rect(card.x + 10f, card.y + 10f, cardW - 20f, cardH - (compact ? 94f : 143f));
                Texture portrait = driverPreview?.GetPortrait(i);
                if (portrait != null && Event.current.type == EventType.Repaint)
                    GUI.DrawTexture(image, portrait, ScaleMode.ScaleToFit);
                float tx = card.x + 15f;
                float tw = cardW - 30f;
                float ty = image.yMax + 2f;
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(tx, ty, tw, 24f), entry.Name, AuroraLiquidGlass.HeaderStyle);
                var specialty = new Rect(tx, ty + 25f, Mathf.Min(tw, 156f), 23f);
                AuroraLiquidGlass.DrawGlassPill(specialty, active: true, accent: entry.Accent);
                AuroraLiquidGlass.DrawShadowedLabel(specialty, entry.Specialty, pillCenterStyle);
                if (!compact)
                    AuroraLiquidGlass.DrawShadowedLabel(new Rect(tx, ty + 51f, tw, 28f), entry.Description, wrappedMutedStyle);
                if (AuroraLiquidGlass.GlassButton(new Rect(tx, card.yMax - (compact ? 31f : 45f), tw, compact ? 24f : 34f),
                    "Lái với " + entry.Name, active: lastUsed, primary: lastUsed))
                    picked = i;
            }
            GUI.EndScrollView();
            if (picked >= 0) SelectDriverAndStart(picked);
        }

        internal readonly struct ModePickerLayout
        {
            internal readonly Rect Panel, Cards;
            internal readonly int Columns;
            internal readonly float CardWidth, CardHeight, Gap, ContentHeight;
            internal readonly bool RequiresScroll;

            internal ModePickerLayout(Rect panel, Rect cards, int columns, float gap, float cardHeight, float contentHeight)
            {
                Panel = panel;
                Cards = cards;
                Columns = columns;
                Gap = gap;
                CardHeight = cardHeight;
                ContentHeight = contentHeight;
                RequiresScroll = contentHeight > cards.height + .5f;
                CardWidth = (cards.width - (RequiresScroll ? 16f : 0f) - gap * (columns - 1)) / columns;
            }

            internal Rect Card(int index) => new Rect(index % Columns * (CardWidth + Gap),
                index / Columns * (CardHeight + Gap), CardWidth, CardHeight);
        }

        internal static ModePickerLayout ComputeModePickerLayout(float sw, float sh)
        {
            const float header = 85f;
            float margin = sh < 470f ? 10f : 18f;
            float padding = sh < 470f ? 12f : 22f;
            float gap = sh < 470f ? 8f : 14f;
            float width = Mathf.Min(1060f, sw - 2f * margin);
            const int columns = 2;
            const int rows = 2;
            float maxHeight = sh - 2f * margin;
            float cardHeight = Mathf.Clamp((maxHeight - header - padding - (rows - 1) * gap) / rows, 117f, 286f);
            float contentHeight = rows * cardHeight + (rows - 1) * gap;
            float height = Mathf.Min(maxHeight, header + contentHeight + padding);
            var panel = new Rect((sw - width) * .5f, (sh - height) * .5f, width, height);
            var cards = new Rect(panel.x + padding, panel.y + header, width - 2f * padding, Mathf.Max(1f, height - header - padding));
            return new ModePickerLayout(panel, cards, columns, gap, cardHeight, contentHeight);
        }

        private void DrawModeSelectModal(float sw, float sh)
        {
            if (modePreviews == null)
                modePreviews = new[]
                {
                    Resources.Load<Texture2D>("AuroraTerrainPreview/Circuit"),
                    Resources.Load<Texture2D>("AuroraTerrainPreview/Pass"),
                    Resources.Load<Texture2D>("AuroraTerrainPreview/Street"),
                    Resources.Load<Texture2D>("AuroraTerrainPreview/Explore")
                };
            AuroraLiquidGlass.DrawBackdropDim(new Rect(0f, 0f, sw, sh), .65f);
            ModePickerLayout layout = ComputeModePickerLayout(sw, sh);
            Rect panel = layout.Panel;
            Rect cards = layout.Cards;
            lobbyInteractiveRects.Add(panel);
            AuroraLiquidGlass.DrawGlassPanel(panel, 24f, 1.12f, highlighted: true);

            float y = panel.y + 11f;
            const float backWidth = 103f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(cards.x, y, cards.width - backWidth - 9f, 29f),
                panel.width >= 365f ? "CHỌN CHẾ ĐỘ CHƠI" : "CHẾ ĐỘ CHƠI", AuroraLiquidGlass.TitleStyle);
            if (AuroraLiquidGlass.GlassButton(new Rect(cards.xMax - backWidth, y, backWidth, 28f), "Quay lại (Esc)"))
            {
                CloseModeSelectIfOpen();
                return;
            }

            y += 35f;
            float labelWidth = Mathf.Min(140f, cards.width * .41f);
            float difficultyWidth = Mathf.Min(76f, (cards.width - labelWidth - 12f) / 3f);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(cards.x, y, labelWidth, 27f),
                cards.width < 318f ? "Độ khó" : "Độ khó đối thủ", AuroraLiquidGlass.LabelStyle);
            DrawDifficulty(0, AuroraRaceDifficulty.Easy, "Dễ");
            DrawDifficulty(1, AuroraRaceDifficulty.Normal, "Vừa");
            DrawDifficulty(2, AuroraRaceDifficulty.Hard, "Khó");
            AuroraLiquidGlass.DrawGlassDivider(new Rect(cards.x, y + 31f, cards.width, 2f));

            if (layout.RequiresScroll)
                modeSelectScroll = GUI.BeginScrollView(cards, modeSelectScroll,
                    new Rect(0f, 0f, cards.width - 16f, layout.ContentHeight), false, false);
            else
            {
                modeSelectScroll = Vector2.zero;
                GUI.BeginGroup(cards);
            }

            AuroraPlayMode? picked = null;
            DrawOption(0, AuroraPlayMode.RaceCircuit, "Đua trường đua", "Một vòng GP Aurora với 5 đối thủ.",
                BestOrLocation(bestCircuitLapSeconds, "GP Aurora"), new Color(.96f, .30f, .32f));
            DrawOption(1, AuroraPlayMode.RaceDirtPass, "Đua đèo đất", "Đua trên đất và sỏi với 3 đối thủ.",
                BestOrLocation(bestDirtStageSeconds, "Đèo Rừng Thông"), new Color(.96f, .66f, .22f));
            DrawOption(2, AuroraPlayMode.RaceStreet, "Đua đường phố", "Một vòng phố ven vịnh với 3 đối thủ.",
                BestOrLocation(bestStreetLapSeconds, "Phố ven vịnh"), new Color(.24f, .73f, .99f));
            DrawOption(3, AuroraPlayMode.FreeRoam, layout.CardWidth < 162f ? "Khám phá" : "Khám phá thành phố", "Lái tự do toàn đảo với bản đồ GPS.",
                "Phố ven vịnh", new Color(.24f, .90f, .68f));

            if (layout.RequiresScroll) GUI.EndScrollView();
            else GUI.EndGroup();
            if (picked.HasValue) OpenDriverSelect(picked.Value);

            void DrawDifficulty(int index, AuroraRaceDifficulty choice, string title)
            {
                bool active = selectedDifficulty == choice;
                var button = new Rect(cards.x + labelWidth + index * (difficultyWidth + 6f), y, difficultyWidth, 27f);
                if (AuroraLiquidGlass.GlassButton(button, title, active: active, primary: active)) selectedDifficulty = choice;
            }

            void DrawOption(int index, AuroraPlayMode option, string title, string description, string info, Color accent)
            {
                bool current = returnMode == option;
                bool primary = current || returnMode == AuroraPlayMode.Lobby && option == AuroraPlayMode.FreeRoam;
                if (DrawModeCard(layout.Card(index), modePreviews[index], title, description, info, accent, current, primary)) picked = option;
            }
        }

        private string BestOrLocation(float time, string location) => time > .01f ? $"Kỷ lục {FormatRaceTime(time)}" : location;

        private string BestRecordContext()
        {
            string car;
            string difficulty;
            switch (mode)
            {
                case AuroraPlayMode.RaceCircuit:
                    car = bestCircuitCarName;
                    difficulty = bestCircuitDifficultyName;
                    break;
                case AuroraPlayMode.RaceDirtPass:
                    car = bestDirtStageCarName;
                    difficulty = bestDirtStageDifficultyName;
                    break;
                default:
                    car = bestStreetCarName;
                    difficulty = bestStreetDifficultyName;
                    break;
            }
            return string.IsNullOrEmpty(car) ? "Thông tin xe/độ khó chưa được lưu" : $"{car} · Độ khó {difficulty}";
        }

        private bool DrawModeCard(Rect card, Texture2D preview, string title, string description, string info, Color accent, bool current, bool primary)
        {
            bool compact = card.height < 210f || card.width < 210f;
            float pad = compact ? 8f : 12f;
            float x = card.x + pad;
            float w = card.width - pad * 2f;
            float buttonHeight = compact ? 25f : 34f;
            float buttonY = card.yMax - pad - buttonHeight;
            AuroraLiquidGlass.DrawGlassPanel(card, 17f, current ? 1.06f : .94f, highlighted: current);
            var image = new Rect(x, card.y + pad, w, card.height - (compact ? 75f : 140f));
            if (preview != null && Event.current.type == EventType.Repaint)
                GUI.DrawTexture(image, preview, ScaleMode.ScaleAndCrop, false);
            float titleY = image.yMax + 5f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, titleY, w, 19f), title,
                w < 125f ? compactModeHeadingStyle : AuroraLiquidGlass.HeaderStyle);
            if (!compact)
            {
                float infoY = buttonY - 22f;
                float descY = titleY + 22f;
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, descY, w, Mathf.Max(0f, infoY - descY - 3f)), description, wrappedMutedStyle);
                AuroraLiquidGlass.DrawStatusDot(new Rect(x, infoY + 5f, 7f, 7f), accent);
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(x + 12f, infoY, w - 12f, 17f), info, AuroraLiquidGlass.MutedStyle);
            }
            return AuroraLiquidGlass.GlassButton(new Rect(x, buttonY, w, buttonHeight),
                current && w >= 140f ? "Đua lại với tay đua" : "Chọn tay đua", active: current, primary: primary);
        }

        public bool DrawRaceTelemetryHud(float sw, float sh, AuroraIslandCamera.DriveTopHudLayout layout)
        {
            EnsureLocalStyles();
            if (showRaceResults && race != null && race.Finished)
            {
                DrawRaceResultsPanel(sw, sh, race);
                return true;
            }

            if (race != null && layout.IsRace)
            {
                Color accent = mode switch
                {
                    AuroraPlayMode.RaceCircuit => new Color(.96f, .34f, .36f),
                    AuroraPlayMode.RaceDirtPass => new Color(.96f, .68f, .24f),
                    _ => new Color(.24f, .73f, .99f)
                };
                int pos = race.Position;
                int field = race.FieldSize;
                if (pos != cachedHudRank || field != cachedHudField)
                {
                    cachedHudRank = pos;
                    cachedHudField = field;
                    cachedHudRankText = $"Hạng {pos}/{field}";
                }
                int cd = race.Countdown > 0f ? Mathf.Max(1, Mathf.CeilToInt(race.Countdown - .001f)) : 0;
                int centi = Mathf.FloorToInt(Mathf.Max(0f, race.Time) * 100f);
                if (cd != cachedHudCountdown || race.Finished != cachedHudFinished || (cd == 0 && centi != cachedHudTimeCenti))
                {
                    cachedHudCountdown = cd;
                    cachedHudFinished = race.Finished;
                    cachedHudTimeCenti = centi;
                    cachedHudStatusText = FormatRaceHudStatus(race.Countdown, race.Finished, race.Time);
                }
                AuroraLiquidGlass.DrawShadowedLabel(layout.Mode, ActiveModeDisplayName, telemetryTitleStyle);
                AuroraLiquidGlass.DrawShadowedLabel(layout.Status, cachedHudStatusText, centeredHeaderStyle);
                AuroraLiquidGlass.DrawShadowedLabel(layout.Rank, cachedHudRankText, telemetryValueStyle);
                AuroraLiquidGlass.DrawGlassProgressBar(layout.Progress, race.Progress, accent);
            }
            return false;
        }

        public static string FormatRaceHudStatus(float countdown, bool finished, float elapsed) =>
            countdown > 0f ? $"Xuất phát sau {Mathf.Max(1, Mathf.CeilToInt(countdown - .001f))}"
            : finished ? $"Về đích · {FormatRaceTime(elapsed)}"
            : elapsed < 1.2f ? "XUẤT PHÁT!" : FormatRaceTime(elapsed);

        private void DrawRaceResultsPanel(float sw, float sh, AuroraRaceSession finishedRace)
        {
            IReadOnlyList<AuroraRaceSession.RaceStanding> standings = finishedRace.ResultsReady
                ? finishedRace.ResultStandings : finishedRace.ProvisionalStandings;
            bool compact = sh < 485f;
            float titleH = compact ? 26f : 34f;
            float rowStep = compact ? 30f : 38f;
            float buttonH = compact ? 32f : 40f;
            float tableH = standings.Count * rowStep;
            float panelW = Mathf.Min(580f, sw - 28f);
            float overhead = 14f + titleH + 26f + 20f + 20f + 40f + 22f + 8f + buttonH + 14f;
            float panelH = Mathf.Min(overhead + tableH, sh - 20f);
            Rect panel = new Rect((sw - panelW) * .5f, (sh - panelH) * .5f, panelW, panelH);

            AuroraLiquidGlass.DrawBackdropDim(new Rect(0f, 0f, sw, sh), .56f);
            AuroraLiquidGlass.DrawGlassPanel(panel, 24f, 1.10f, highlighted: true);

            float x = panel.x + 14f;
            float w = panel.width - 28f;
            float y = panel.y + 14f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, w, titleH), "KẾT QUẢ CUỘC ĐUA", AuroraLiquidGlass.TitleStyle);
            y += titleH;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, w, 23f),
                $"Hạng {finishedRace.Position}/{finishedRace.FieldSize}  ·  {FormatRaceTime(finishedRace.Time)}", centeredHeaderStyle);
            y += 26f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, w, 18f),
                $"Lượt này: {finishedRace.CarName} · Độ khó {finishedRace.DifficultyName}", AuroraLiquidGlass.MutedStyle);
            y += 20f;
            float bestTime = BestTimeForMode();
            string bestText = bestTime > .01f
                ? $"Kỷ lục: {FormatRaceTime(bestTime)} · {BestRecordContext()}"
                : "Chưa có kỷ lục cho chặng này";
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, w, 18f),
                bestText, AuroraLiquidGlass.MutedStyle);
            y += 20f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, w, 18f),
                FormatSectorPair(finishedRace, 0), telemetryValueStyle);
            y += 18f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, w, 18f),
                FormatSectorPair(finishedRace, 2), telemetryValueStyle);
            y += 22f;

            float footerY = panel.yMax - buttonH - 14f;
            float visibleH = Mathf.Max(1f, footerY - y - 30f);
            float rowsW = w - (visibleH < tableH ? 18f : 0f);
            float rankW = Mathf.Min(72f, rowsW * .18f);
            float timeW = Mathf.Min(120f, rowsW * .36f);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, rankW, 19f), "Hạng", centeredMutedStyle);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x + rankW, y, rowsW - rankW - timeW, 19f), "Tay đua", telemetryTitleStyle);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x + rowsW - timeW - 8f, y, timeW, 19f), "Thời gian", telemetryValueStyle);
            y += 22f;

            raceResultsScroll = GUI.BeginScrollView(new Rect(x, y, w, visibleH), raceResultsScroll,
                new Rect(0f, 0f, rowsW, tableH), false, false);
            try
            {
                for (int i = 0; i < standings.Count; i++)
                {
                    AuroraRaceSession.RaceStanding standing = standings[i];
                    Rect row = new Rect(0f, i * rowStep, rowsW, rowStep - 4f);
                    if (standing.IsPlayer)
                        AuroraLiquidGlass.DrawGlassPanel(row, 9f, .94f, highlighted: true);
                    else
                        AuroraLiquidGlass.DrawGlassWell(row, 9f);

                    AuroraLiquidGlass.DrawShadowedLabel(new Rect(0f, row.y, rankW, row.height),
                        standing.Position > 0 ? standing.Position.ToString() : "–", centeredHeaderStyle);
                    AuroraLiquidGlass.DrawShadowedLabel(new Rect(rankW, row.y, rowsW - rankW - timeW, row.height),
                        standing.IsPlayer ? "Bạn" : standing.DriverName, telemetryTitleStyle);
                    AuroraLiquidGlass.DrawShadowedLabel(new Rect(rowsW - timeW - 8f, row.y, timeW, row.height),
                        float.IsPositiveInfinity(standing.FinishTime) ? "Đang đua" : FormatRaceTime(standing.FinishTime),
                        telemetryValueStyle);
                }
            }
            finally
            {
                GUI.EndScrollView();
            }

            const float buttonGap = 7f;
            float buttonW = (w - buttonGap) / 2f;
            if (AuroraLiquidGlass.GlassButton(new Rect(x, footerY, buttonW, buttonH), "Đua lại", primary: true))
                RestartActiveMode();
            if (AuroraLiquidGlass.GlassButton(new Rect(x + buttonW + buttonGap, footerY, buttonW, buttonH), "Về sảnh"))
                OpenLobby();
        }

        private float BestTimeForMode() => mode switch
        {
            AuroraPlayMode.RaceCircuit => bestCircuitLapSeconds,
            AuroraPlayMode.RaceDirtPass => bestDirtStageSeconds,
            _ => bestStreetLapSeconds
        };

        private static string FormatSectorPair(AuroraRaceSession finishedRace, int firstSector)
        {
            float previous = firstSector == 0 ? 0f : finishedRace.SectorSplits[firstSector - 1];
            string first = FormatSector(finishedRace, firstSector, previous);
            previous = finishedRace.SectorSplits[firstSector];
            string second = FormatSector(finishedRace, firstSector + 1, previous);
            return $"Sector {firstSector + 1}: {first}  ·  Sector {firstSector + 2}: {second}";
        }

        private static string FormatSector(AuroraRaceSession finishedRace, int index, float previous)
        {
            float cumulative = finishedRace.SectorSplits[index];
            return float.IsFinite(cumulative) ? FormatRaceTime(cumulative - previous) : "—";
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
            compactModeHeadingStyle = new GUIStyle(AuroraLiquidGlass.HeaderStyle) { fontSize = 12 };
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
