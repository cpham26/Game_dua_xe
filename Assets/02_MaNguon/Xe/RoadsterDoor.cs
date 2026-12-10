using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.Vehicle
{
    /// <summary>
    /// Splits the actual shell and glass into the Apex's frameless driver door or
    /// the replacement Classic's two upward-opening leaves, including their sills.
    /// No input or occupancy state is owned here. Coordinates are vehicle-local:
    /// -X driver, +Z front; the retained sill is 0.31 m high.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(200)]
    public sealed class RoadsterDoor : MonoBehaviour
    {
        private const float RearEdge = -0.88f;
        private const float FrontEdge = 0.78f;
        private const float SillHeight = 0.31f;
        private const float BeltHeight = 0.835f;
        private static readonly Vector3 Hinge = new Vector3(-0.90f, 0.55f, FrontEdge);
        private static readonly Vector3 ButterflyDriverHinge = new Vector3(-.778f, .830f, .790f);
        private const float ButterflyOuterX = .565f;
        private const float ButterflyRearEdge = -.96f;
        private const float ButterflyFrontEdge = .775f;
        private const float ButterflySillY = .265f;
        private const int CurrentPreparedGeometryVersion = 6;
        private const float CargoLimit = 61f;
        private static readonly Vector3 CargoHinge = new Vector3(0f, .768f, .96f);

        [SerializeField, Range(55f, 80f)] private float openAngle = 68f;
        [SerializeField, Min(15f)] private float degreesPerSecond = 105f;
        [SerializeField, Min(0f)] private float clearancePadding = 0.015f;
        [SerializeField] private LayerMask obstructionLayers = ~0;

        // Imported OBJ meshes are not CPU-readable in a player. The scene build
        // processor below embeds BOTH model variants, without modifying importers.
        [SerializeField, HideInInspector] private List<PreparedMesh> preparedMeshes = new List<PreparedMesh>();
        [SerializeField, HideInInspector] private int preparedGeometryVersion;

        private enum PartKind { Paint, Glass, MirrorMount, Tub, Cargo }

        [Serializable]
        private sealed class PreparedMesh
        {
            public Mesh source;
            public PartKind kind;
            public Mesh stationary;
            public Mesh moving;
            public Mesh lining;
            public Mesh jamb;
            public bool butterfly;
            public bool passenger;
        }

        private sealed class Binding
        {
            public MeshFilter filter;
            public PreparedMesh prepared;
            public PreparedMesh passenger;
            public PreparedMesh cargo;
            public Mesh Stationary => cargo?.stationary ?? passenger?.stationary ?? prepared.stationary;
        }

        private struct DoorBox
        {
            public Vector3 center;
            public Vector3 size;
        }

        private readonly List<Binding> bindings = new List<Binding>(4);
        private readonly List<Mesh> ownedMeshes = new List<Mesh>();
        private readonly List<DoorBox> doorBoxes = new List<DoorBox>(12);
        private readonly List<BoxCollider> leafColliders = new List<BoxCollider>(12);
        private readonly List<DoorBox> passengerBoxes = new List<DoorBox>(40);
        private readonly List<BoxCollider> passengerColliders = new List<BoxCollider>(40);
        private readonly List<BoxCollider> apertureColliders = new List<BoxCollider>(4);
        private readonly Collider[] overlaps = new Collider[64];
        private RoadsterColorCustomizer customizer;
        private Transform visualFrame;
        private Transform doorRoot;
        private Transform doorVisualRoot;
        private Transform jambRoot;
        private Transform stationaryRoot;
        private Rigidbody doorBody;
        private Transform passengerVisualRoot, passengerRoot;
        private Rigidbody passengerBody;
        private float passengerAngle, passengerTargetAngle;
        private Transform cargoVisual, cargoTray;
        private BoxCollider cargoCollider;
        private Bounds cargoBounds;
        private float cargoAngle, cargoTarget;
        private BoxCollider chassis;
        private bool chassisWasEnabled;
        private bool apertureActive;
        private bool initialized;
        private bool initializing;
        private bool warned;
        private int modelIndex = -1;
        private bool butterflyStyle;
        private float angle;
        private float targetAngle;
        private float nextInitializeTime;
        private string lastPreparation = "not initialized";
        private string lastObstruction = "none";
        private Collider lastObstructionCollider;
        private float lastObstructionAngle;
        private Collider[] cachedVehicleColliders;
        public string MechanismDiagnostics
        {
            get
            {
                string obstacleText = lastObstructionCollider != null
                    ? lastObstructionCollider.name + " at " + lastObstructionAngle.ToString("F1") + " deg"
                    : lastObstruction;
                return $"initialized={initialized}, butterfly={butterflyStyle}, bindings={bindings.Count}, shapes={doorBoxes.Count}/{passengerBoxes.Count}, preparation={lastPreparation}, obstacle={obstacleText}";
            }
        }

        /// <summary>True only when the leaf has actually finished opening.</summary>
        public bool IsOpen => initialized && angle >= openAngle - 0.1f;
        public bool IsClosed => angle <= 0.05f && targetAngle <= .05f;
        public bool IsPassengerOpen => initialized && passengerVisualRoot != null && passengerAngle >= openAngle-.1f;
        public bool IsPassengerClosed => passengerAngle <= .05f && passengerTargetAngle <= .05f;
        internal bool IsCargoOpen => cargoVisual != null && cargoAngle >= CargoLimit - .1f;
        internal bool IsCargoClosed => cargoAngle <= .05f && cargoTarget <= .05f;
        internal bool WantsOpen(AuroraAccessPoint access) => access switch
        {
            AuroraAccessPoint.Driver => targetAngle > .05f,
            AuroraAccessPoint.FrontPassenger => passengerTargetAngle > .05f,
            AuroraAccessPoint.Cargo => cargoTarget > .05f,
            _ => false
        };

        private void Start() { Initialize(); }

        /// <summary>Idempotent. Also repairs the split after a customizer/model rebuild.</summary>
        public void Initialize()
        {
            if (initializing || GeometryIsCurrent()) return;
            initializing = true;
            try
            {
                ReleaseGeometry();
                customizer = GetComponent<RoadsterColorCustomizer>();
                modelIndex = customizer != null ? customizer.CurrentCarModelIndex : 0;
                if (modelIndex >= 2) return;
                butterflyStyle = modelIndex == 1;
                if (preparedGeometryVersion != CurrentPreparedGeometryVersion)
                {
                    preparedMeshes.Clear();
                    preparedGeometryVersion = CurrentPreparedGeometryVersion;
                }
                Transform meshRoot = transform.Find("TeslaRoadster_3D_Mesh");
                if (meshRoot == null) return;
                visualFrame = meshRoot;

                Transform body = meshRoot.Find("TeslaRoadster_Body");
                if (body == null || !Bind(body.GetComponent<MeshFilter>(), PartKind.Paint))
                {
                    if (!warned)
                    {
                        Debug.LogWarning("[RoadsterDoor] No prepared/readable body mesh; door remains closed. " +
                            "Scene builds bake both models automatically. Runtime-spawned prefabs must carry the baked RoadsterDoor cache.", this);
                        warned = true;
                    }
                    ReleaseGeometry();
                    return;
                }

                if (!BindChild(meshRoot, "TeslaRoadster_Glass", PartKind.Glass))
                {
                    ReleaseGeometry();
                    return;
                }
                BindChild(meshRoot, "TeslaRoadster_Carbon", PartKind.MirrorMount);
                Transform cockpit = transform.Find("Tesla_Cockpit_Interior");
                if (cockpit != null)
                    BindChild(cockpit, RoadsterQuickSetup.MONOCOQUE_CHASSIS_NAME, PartKind.Tub);

                CreateDoorPhysics();
                CreatePassengerPhysics();
                CreateApertureCollision();
                initialized = true;
                lastPreparation = "ready";
                SnapClosed();
            }
            finally { initializing = false; }
        }

        /// <summary>
        /// Returns false if ANY part of the entire swing is obstructed. Does not
        /// teleport an obstruction or ignore the avatar. Animation keeps checking.
        /// </summary>
        public bool TryOpen()
        {
            Initialize();
            if (!initialized) return false;
            Physics.SyncTransforms();
            if (!SwingIsClear(angle, openAngle)) return false;
            targetAngle = openAngle;
            return true;
        }

        /// <summary>Requests closing; an obstruction pauses it until the path clears.</summary>
        public void Close() { targetAngle = 0f; }

        public bool TryOpenPassenger()
        {
            Initialize();
            if(!initialized || passengerVisualRoot == null || passengerBoxes.Count == 0)return false;
            Physics.SyncTransforms();
            if(!SwingIsClear(passengerAngle,openAngle,true))return false;
            passengerTargetAngle=openAngle;
            return true;
        }

        internal void ClosePassenger() => passengerTargetAngle = 0f;
        internal void CloseCargo() => cargoTarget = 0f;

        internal bool TryOpenCargo()
        {
            Initialize();
            if (!initialized || cargoVisual == null) return false;
            Physics.SyncTransforms();
            if (!CargoSweepClear(cargoAngle, CargoLimit)) return false;
            cargoTarget = CargoLimit;
            return true;
        }

        /// <summary>Reset-only forced close, bypassing sweep checks.</summary>
        public void SnapClosed()
        {
            angle = targetAngle = 0f;
            passengerAngle=passengerTargetAngle=0f;
            cargoAngle = cargoTarget = 0f;
            if (cargoCollider != null) cargoCollider.enabled = false;
            SetApertureActive(false);
            if (doorRoot != null)
            {
                Transform frame = visualFrame != null ? visualFrame : transform;
                doorRoot.SetPositionAndRotation(frame.TransformPoint(CurrentHinge), frame.rotation * LeafRotation(angle));
                if (doorBody != null)
                {
                    doorBody.position = doorRoot.position;
                    doorBody.rotation = doorRoot.rotation;
                }
            }
            if(passengerBody!=null && visualFrame!=null)
            {
                passengerBody.position=visualFrame.TransformPoint(PassengerHinge);
                passengerBody.rotation=visualFrame.rotation;
            }
            UpdateVisualPose();
        }

        private void LateUpdate()
        {
            if (!GeometryIsCurrent() && Time.unscaledTime >= nextInitializeTime)
            {
                nextInitializeTime = Time.unscaledTime + 0.25f;
                Initialize();
            }
            UpdateVisualPose();
        }

        /// <summary>Presentation-only winged-door preview; never enables, moves or ignores colliders.</summary>
        public void SetShowroomPreview(bool open)
        {
            if (!butterflyStyle || !initialized) return;
            showroomPreview = true;
            showroomPreviewAngle = open ? openAngle : 0f;
            UpdateVisualPose();
        }

        public void ClearShowroomPreview()
        {
            if (!showroomPreview) return;
            showroomPreview = false;
            showroomPreviewAngle = 0f;
            UpdateVisualPose();
        }

        private void FixedUpdate()
        {
            if (!initialized || doorBody == null) return;
            if (cargoVisual != null && !Mathf.Approximately(cargoAngle, cargoTarget))
            {
                float nextCargo = Mathf.MoveTowards(cargoAngle, cargoTarget, Time.fixedDeltaTime * 92f);
                if (CargoSweepClear(cargoAngle, nextCargo)) cargoAngle = nextCargo;
                cargoCollider.enabled = cargoAngle > 3f;
            }
            // The original chassis owns all closed-door collision, including its
            // high-speed CCD. Do not drive a redundant kinematic body alongside it.
            if (angle <= 0.05f && targetAngle <= 0.05f && passengerAngle <= .05f && passengerTargetAngle <= .05f)
            {
                angle = 0f;
                passengerAngle = 0f;
                SetApertureActive(false);
                return;
            }
            float next = Mathf.MoveTowards(angle, targetAngle, degreesPerSecond * Time.fixedDeltaTime);
            if (!Mathf.Approximately(next, angle) && SwingIsClear(angle, next)) angle = next;
            if(passengerVisualRoot != null)
            {
                float nextPassenger=Mathf.MoveTowards(passengerAngle,passengerTargetAngle,degreesPerSecond*Time.fixedDeltaTime);
                if(!Mathf.Approximately(nextPassenger,passengerAngle) && SwingIsClear(passengerAngle,nextPassenger,true))passengerAngle=nextPassenger;
            }
            SetApertureActive(angle > 0.05f || passengerAngle > .05f);
            if (!apertureActive) return;
            // A separate kinematic body makes the animated solid collide with an
            // avatar/traffic, without a rotating compound collider kicking the car.
            Transform frame = visualFrame != null ? visualFrame : transform;
            doorBody.MovePosition(frame.TransformPoint(CurrentHinge));
            doorBody.MoveRotation(frame.rotation * LeafRotation(angle));
            if(passengerBody!=null)
            {
                passengerBody.MovePosition(frame.TransformPoint(PassengerHinge));
                passengerBody.MoveRotation(frame.rotation*LeafRotation(passengerAngle,true));
            }
        }

        private void UpdateVisualPose()
        {
            // The controller tilts the body/cockpit in LateUpdate independently
            // of the vehicle Rigidbody. A renderer under its visual frame follows
            // that suspension exactly, while the separate solid follows in FixedUpdate.
            if (doorVisualRoot == null) return;
            if (cargoVisual != null)
            {
                cargoVisual.localRotation = CargoRotation(cargoAngle);
                bool open = cargoAngle > .05f;
                if (cargoTray != null && cargoTray.gameObject.activeSelf != open) cargoTray.gameObject.SetActive(open);
            }
            float visualAngle = showroomPreview ? showroomPreviewAngle : angle;
            doorVisualRoot.localPosition = CurrentHinge;
            doorVisualRoot.localRotation = LeafRotation(visualAngle);
            if(passengerVisualRoot!=null)
            {
                passengerVisualRoot.localPosition=PassengerHinge;
                passengerVisualRoot.localRotation=LeafRotation(showroomPreview?showroomPreviewAngle:passengerAngle,true);
            }
        }

        private bool GeometryIsCurrent()
        {
            if (!initialized || doorRoot == null || visualFrame == null || bindings.Count == 0) return false;
            if (customizer != null && customizer.CurrentCarModelIndex != modelIndex) return false;
            for (int i = 0; i < bindings.Count; i++)
            {
                Binding b = bindings[i];
                if (b.filter == null || b.filter.sharedMesh != b.Stationary) return false;
            }
            return true;
        }

        private bool BindChild(Transform parent, string name, PartKind kind)
        {
            Transform child = parent.Find(name);
            return child != null && Bind(child.GetComponent<MeshFilter>(), kind);
        }

        private bool Bind(MeshFilter filter, PartKind kind)
        {
            if (filter == null || filter.sharedMesh == null) return false;
            MeshRenderer sourceRenderer = filter.GetComponent<MeshRenderer>();
            if (sourceRenderer == null) return false;
            PreparedMesh prepared = GetPrepared(filter.sharedMesh, kind,
                visualFrame.worldToLocalMatrix * filter.transform.localToWorldMatrix, butterflyStyle);
            if (prepared == null || prepared.moving == null || prepared.moving.vertexCount == 0)
            {
                lastPreparation = "no moving geometry: " + kind;
                return false;
            }
            Matrix4x4 toVehicle = visualFrame.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            PreparedMesh passenger = GetPrepared(prepared.stationary, kind, toVehicle, butterflyStyle, true);
            PreparedMesh cargo = kind == PartKind.Paint && passenger != null
                ? GetPrepared(passenger.stationary, PartKind.Cargo, toVehicle, butterflyStyle) : null;
            if (cargo?.moving == null) cargo = null;

            if (doorRoot == null)
            {
                doorRoot = NewRoot("DriverDoor_Hinge", transform);
                doorRoot.localPosition = CurrentHinge;
                doorVisualRoot = NewRoot("DriverDoor_VisualHinge", visualFrame);
                doorVisualRoot.localPosition = CurrentHinge;
                jambRoot = NewRoot("DriverDoor_Jambs", visualFrame);
                stationaryRoot = NewRoot("DriverDoor_Aperture", transform);
                passengerRoot=NewRoot("PassengerDoor_Hinge",transform);
                passengerRoot.localPosition=PassengerHinge;
                passengerVisualRoot=NewRoot("PassengerDoor_VisualHinge",visualFrame);
                passengerVisualRoot.localPosition=PassengerHinge;
            }
            var binding = new Binding { filter = filter, prepared = prepared, passenger = passenger, cargo = cargo };
            filter.sharedMesh = binding.Stationary;
            bindings.Add(binding);
            string label = kind == PartKind.Glass ? "Glass" :
                kind == PartKind.Tub ? "Monocoque_Carbon" : kind == PartKind.MirrorMount ? "Mirror_Carbon" : "Paint";
            CreateRenderer(doorVisualRoot, "DriverDoor_" + label, prepared.moving, sourceRenderer.sharedMaterials, -CurrentHinge, sourceRenderer);
            if(passenger!=null && passenger.moving!=null)
            {
                CreateRenderer(passengerVisualRoot,"PassengerDoor_"+label,passenger.moving,sourceRenderer.sharedMaterials,-PassengerHinge,sourceRenderer);
                if (butterflyStyle) AddButterflyDoorBoxes(passenger.moving, true);
                else if (kind == PartKind.Paint || kind == PartKind.Glass) AddDoorBoxes(passenger.moving, kind, true);
                if(passenger.lining!=null)CreateRenderer(passengerVisualRoot,"PassengerDoor_Inner_Carbon",passenger.lining,CarbonMaterials(sourceRenderer.sharedMaterials),-PassengerHinge,sourceRenderer);
                if(passenger.jamb!=null)CreateRenderer(jambRoot,"PassengerDoor_Jamb_Carbon",passenger.jamb,CarbonMaterials(sourceRenderer.sharedMaterials),Vector3.zero,sourceRenderer);
            }

            if (prepared.lining != null)
            {
                Material[] carbon = CarbonMaterials(sourceRenderer.sharedMaterials);
                CreateRenderer(doorVisualRoot, "DriverDoor_Inner_Carbon", prepared.lining, carbon, -CurrentHinge, sourceRenderer);
                CreateRenderer(jambRoot, "DriverDoor_Jamb_Carbon", prepared.jamb, carbon, Vector3.zero, sourceRenderer);
            }
            if (butterflyStyle && prepared.butterfly) AddButterflyDoorBoxes(prepared.moving);
            else if (kind == PartKind.Paint || kind == PartKind.Glass) AddDoorBoxes(prepared.moving, kind);
            if (cargo != null) CreateCargo(cargo, sourceRenderer);
            return true;
        }

        private bool showroomPreview;
        private float showroomPreviewAngle;
        private Vector3 CurrentHinge => butterflyStyle ? ButterflyDriverHinge : Hinge;
        private Vector3 PassengerHinge => new Vector3(-CurrentHinge.x,CurrentHinge.y,CurrentHinge.z);
        private Quaternion LeafRotation(float degrees,bool passenger=false) => butterflyStyle
            ? Quaternion.AngleAxis(degrees*(passenger?.21f:-.21f), Vector3.forward) *
              Quaternion.AngleAxis(degrees*1.08f, Vector3.right) *
              Quaternion.AngleAxis(degrees*(passenger?-.13f:.13f), Vector3.up)
            : Quaternion.AngleAxis(passenger ? -degrees : degrees, Vector3.up);

        private static float CanopyTop(float z)
        {
            float[] s = { -1.43f, -1.08f, -.66f, -.28f, .06f, .38f, .86f };
            float[] h = { .894f, 1.037f, 1.168f, 1.186f, 1.175f, 1.036f, .796f };
            if (z <= s[0]) return h[0];
            for (int i = 0; i + 1 < s.Length; i++)
                if (z <= s[i + 1]) return Mathf.Lerp(h[i], h[i + 1], Mathf.InverseLerp(s[i], s[i + 1], z));
            return h[h.Length - 1];
        }

        // CCW side-profile of the complete painted door and its frameless glass.
        private static List<Vector3> ButterflyOpening()
        {
            return new List<Vector3>(8)
            {
                new Vector3(0f, ButterflySillY, -.70f),
                new Vector3(0f, ButterflySillY, ButterflyFrontEdge),
                new Vector3(0f, CanopyTop(ButterflyFrontEdge)+.006f, ButterflyFrontEdge),
                new Vector3(0f, CanopyTop(.38f)+.006f, .38f),
                new Vector3(0f, CanopyTop(-.28f)+.006f, -.28f),
                new Vector3(0f, CanopyTop(-.66f)+.006f, -.66f),
                new Vector3(0f, CanopyTop(ButterflyRearEdge)+.006f, ButterflyRearEdge)
            };
        }

        private bool IsButterflyLeaf(PartKind kind, Vector3 a, Vector3 b, Vector3 c,
            Vector3 faceNormal, bool sideGlass, bool mirror)
        {
            if (!butterflyStyle) return false;
            float cx = (a.x+b.x+c.x)/3f;
            float cy = (a.y+b.y+c.y)/3f;
            float outward = faceNormal.x * (ButterflyDriverHinge.x < 0f ? -1f : 1f);
            bool sidePanel = outward > .43f && Mathf.Abs(faceNormal.x) > Mathf.Abs(faceNormal.y)*.72f &&
                             Mathf.Abs(faceNormal.x) > Mathf.Abs(faceNormal.z)*.72f && cx < -ButterflyOuterX;
            // The shoulder is the door's upper return, not a stationary bar
            // across the open doorway. Keep the roof/A-pillar rail on the car.
            bool shoulder = cx < -.746f && cy < .88f && faceNormal.y > .43f;
            if (kind == PartKind.Paint) return sidePanel || shoulder;
            if (kind == PartKind.Glass) return sideGlass && sidePanel;
            if (kind == PartKind.MirrorMount) return mirror && cx < -ButterflyOuterX+.12f || sidePanel || cx < -.746f;
            if (kind == PartKind.Tub) return cx < -ButterflyOuterX;
            return false;
        }

        private Plane[] ButterflyPlanes()
        {
            var polygon = ButterflyOpening();
            float area = 0f;
            for (int i = 0; i < polygon.Count; i++)
            {
                Vector3 a = polygon[i], b = polygon[(i+1)%polygon.Count];
                area += a.z*b.y-b.z*a.y;
            }
            if (area < 0f) polygon.Reverse();
            var planes = new Plane[polygon.Count+1];
            planes[0] = new Plane(Vector3.right, new Vector3(-ButterflyOuterX,0f,0f));
            for (int i = 0; i < polygon.Count; i++)
            {
                Vector3 a = polygon[i], b = polygon[(i+1)%polygon.Count];
                float dz=b.z-a.z, dy=b.y-a.y;
                // Signed distance is the negative 2-D edge cross-product:
                // the retained door polygon therefore remains <= 0.
                planes[i+1] = new Plane(new Vector3(0f,-dz,dy),a);
            }
            return planes;
        }

        private void AddButterflyDoorBoxes(Mesh mesh,bool passenger=false)
        {
            if (mesh == null) return;
            Vector3[] vertices = mesh.vertices;
            const int zBands = 8, yBands = 4;
            var bounds = new Bounds[zBands*yBands];
            var used = new bool[zBands*yBands];
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 p = vertices[i];
                if ((passenger?-p.x:p.x) > -ButterflyOuterX+.03f || p.z < ButterflyRearEdge-.012f ||
                    p.z > ButterflyFrontEdge+.012f || p.y < .17f || p.y > 1.24f) continue;
                int iz = Mathf.Clamp((int)((p.z-ButterflyRearEdge)/(ButterflyFrontEdge-ButterflyRearEdge)*zBands),0,zBands-1);
                int iy = Mathf.Clamp((int)((p.y-.17f)/1.07f*yBands),0,yBands-1);
                int cell=iz*yBands+iy;
                if (!used[cell]) { bounds[cell]=new Bounds(p,Vector3.zero); used[cell]=true; }
                else bounds[cell].Encapsulate(p);
            }
            for (int i=0;i<bounds.Length;i++)
            {
                if (!used[i]) continue;
                Bounds b=bounds[i]; b.Expand(new Vector3(.02f,.018f,.018f));
                Vector3 size=b.size;
                size.x=Mathf.Max(.018f,size.x); size.y=Mathf.Max(.018f,size.y); size.z=Mathf.Max(.018f,size.z);
                (passenger?passengerBoxes:doorBoxes).Add(new DoorBox { center=b.center-(passenger?PassengerHinge:CurrentHinge),size=size });
            }
        }

        private Material[] CarbonMaterials(Material[] fallback)
        {
            Transform carbon = transform.Find("TeslaRoadster_3D_Mesh/TeslaRoadster_Carbon");
            Renderer r = carbon != null ? carbon.GetComponent<Renderer>() : null;
            return r != null && r.sharedMaterial != null ? new[] { r.sharedMaterial } : fallback;
        }

        private static Transform NewRoot(string name, Transform parent)
        {
            GameObject go = new GameObject(name) { layer = parent.gameObject.layer };
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static void CreateRenderer(Transform parent, string name, Mesh mesh, Material[] materials,
            Vector3 position, Renderer source)
        {
            if (mesh == null) return;
            Transform child = NewRoot(name, parent);
            child.localPosition = position;
            child.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = child.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = source.shadowCastingMode;
            renderer.receiveShadows = source.receiveShadows;
            renderer.reflectionProbeUsage = source.reflectionProbeUsage;
            renderer.lightProbeUsage = source.lightProbeUsage;
        }

        private void AddDoorBoxes(Mesh mesh, PartKind kind, bool passenger = false)
        {
            // Thin longitudinal bands follow both sculpted variants. Separate glass
            // bands follow its inward lean; no huge invisible rectangular wing.
            Vector3[] vertices = mesh.vertices;
            int heightBands = kind == PartKind.Glass ? 2 : 1;
            float bottom = kind == PartKind.Glass ? 0.76f : SillHeight;
            float top = kind == PartKind.Glass ? 1.18f : BeltHeight;
            for (int h = 0; h < heightBands; h++)
            {
                float y0 = Mathf.Lerp(bottom, top, h / (float)heightBands);
                float y1 = Mathf.Lerp(bottom, top, (h + 1f) / heightBands);
                for (int slice = 0; slice < 4; slice++)
                {
                    float z0 = Mathf.Lerp(RearEdge, FrontEdge, slice / 4f);
                    float z1 = Mathf.Lerp(RearEdge, FrontEdge, (slice + 1f) / 4f);
                    bool found = false;
                    Bounds bounds = default;
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        Vector3 v = vertices[i];
                        if (passenger) v.x = -v.x;
                        if (v.z < z0 - 0.025f || v.z > z1 + 0.025f || v.y < y0 - 0.025f || v.y > y1 + 0.025f) continue;
                        if (!found) { bounds = new Bounds(v, Vector3.zero); found = true; }
                        else bounds.Encapsulate(v);
                    }
                    if (!found) continue;
                    Vector3 min = bounds.min;
                    Vector3 max = bounds.max;
                    min.x -= 0.012f;
                    if (kind == PartKind.Paint) max.x += 0.065f;
                    else max.x += 0.012f;
                    // Fit the actual vertices, clipped to this longitudinal band.
                    min.z = Mathf.Max(RearEdge, z0);
                    max.z = Mathf.Min(FrontEdge, z1);
                    min.y = Mathf.Max(bottom, Mathf.Min(min.y, y0));
                    max.y = Mathf.Min(top, Mathf.Max(max.y, y1));
                    Vector3 size = max - min;
                    size.x = Mathf.Max(size.x, 0.035f);
                    Vector3 center = (min + max) * .5f;
                    if (passenger) center.x = -center.x;
                    (passenger ? passengerBoxes : doorBoxes).Add(new DoorBox { center = center - (passenger ? PassengerHinge : Hinge), size = size });
                }
            }
            if (kind == PartKind.Paint)
                (passenger ? passengerBoxes : doorBoxes).Add(new DoorBox { center = new Vector3(passenger ? .94f : -.94f, .82f, .575f) - (passenger ? PassengerHinge : Hinge),
                    size = new Vector3(0.22f, 0.13f, 0.19f) });
        }

        private static Quaternion CargoRotation(float degrees) => Quaternion.AngleAxis(-degrees, Vector3.right);

        private void CreateCargo(PreparedMesh cargo, MeshRenderer source)
        {
            cargoVisual = NewRoot("FrontTrunk_Hinge", visualFrame);
            cargoVisual.localPosition = CargoHinge;
            cargoBounds = cargo.moving.bounds;
            CreateRenderer(cargoVisual, "FrontTrunk_Paint", cargo.moving, source.sharedMaterials, -CargoHinge, source);
            Material[] lining = CarbonMaterials(source.sharedMaterials);
            CreateRenderer(cargoVisual, "FrontTrunk_Inner", cargo.lining, lining, -CargoHinge, source);
            cargoCollider = cargoVisual.gameObject.AddComponent<BoxCollider>();
            cargoCollider.center = cargoBounds.center - CargoHinge;
            cargoCollider.size = cargoBounds.size;
            cargoCollider.enabled = false;

            cargoTray = NewRoot("FrontTrunk_LinedTray", visualFrame);
            Material material = lining[0];
            var trayVerts = new List<Vector3>(19 * 24);
            var trayNorms = new List<Vector3>(19 * 24);
            var trayUvs = new List<Vector2>(19 * 24);
            var trayTris = new List<int>(19 * 36);
            AddTrayPiece(new Vector3(0f, .245f, 1.405f), new Vector3(1.23f, .065f, .85f));
            AddTrayPiece(new Vector3(0f, .443f, .989f), new Vector3(1.25f, .385f, .055f));
            AddTrayPiece(new Vector3(0f, .364f, 1.825f), new Vector3(1.25f, .235f, .046f));
            foreach (float side in new[] { -1f, 1f })
            {
                AddTrayPiece(new Vector3(side * .603f, .389f, 1.41f), new Vector3(.047f, .280f, .84f));
                AddTrayPiece(new Vector3(side * .627f, .638f, 1.427f), new Vector3(.148f, .026f, .891f), 9f);
            }
            AddTrayPiece(new Vector3(0f, .708f, .987f), new Vector3(1.28f, .033f, .115f));
            AddTrayPiece(new Vector3(0f, .568f, 1.842f), new Vector3(1.28f, .034f, .137f));
            for (int i = -5; i <= 5; i++)
                AddTrayPiece(new Vector3(i * .099f, .286f, 1.41f), new Vector3(.048f, .021f, .76f));

            var trayMesh = new Mesh { name = "Mesh_FrontTrunk_LinedTray", hideFlags = HideFlags.DontSave };
            trayMesh.SetVertices(trayVerts);
            trayMesh.SetNormals(trayNorms);
            trayMesh.SetUVs(0, trayUvs);
            trayMesh.SetTriangles(trayTris, 0);
            trayMesh.RecalculateBounds();
            TrackMesh(trayMesh);
            cargoTray.gameObject.AddComponent<MeshFilter>().sharedMesh = trayMesh;
            MeshRenderer trayRenderer = cargoTray.gameObject.AddComponent<MeshRenderer>();
            trayRenderer.sharedMaterial = material;
            trayRenderer.shadowCastingMode = ShadowCastingMode.Off;
            trayRenderer.receiveShadows = true;

            void AddTrayPiece(Vector3 position, Vector3 size, float pitch = 0f)
            {
                Matrix4x4 xform = Matrix4x4.TRS(position, Quaternion.Euler(pitch, 0f, 0f), size);
                Matrix4x4 normalM = xform.inverse.transpose;
                Vector3[] normals = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down };
                Vector3[] uDirs = { Vector3.right, Vector3.left, Vector3.back, Vector3.forward, Vector3.right, Vector3.right };
                Vector3[] vDirs = { Vector3.up, Vector3.up, Vector3.up, Vector3.up, Vector3.back, Vector3.forward };
                for (int f = 0; f < 6; f++)
                {
                    int b = trayVerts.Count;
                    Vector3 n = normals[f];
                    Vector3 u = uDirs[f] * 0.5f;
                    Vector3 v = vDirs[f] * 0.5f;
                    Vector3 c = n * 0.5f;
                    Vector3 wn = normalM.MultiplyVector(n).normalized;
                    trayVerts.Add(xform.MultiplyPoint3x4(c - u - v)); trayNorms.Add(wn); trayUvs.Add(Vector2.zero);
                    trayVerts.Add(xform.MultiplyPoint3x4(c + u - v)); trayNorms.Add(wn); trayUvs.Add(Vector2.right);
                    trayVerts.Add(xform.MultiplyPoint3x4(c + u + v)); trayNorms.Add(wn); trayUvs.Add(Vector2.one);
                    trayVerts.Add(xform.MultiplyPoint3x4(c - u + v)); trayNorms.Add(wn); trayUvs.Add(Vector2.up);
                    trayTris.Add(b); trayTris.Add(b + 2); trayTris.Add(b + 1);
                    trayTris.Add(b); trayTris.Add(b + 3); trayTris.Add(b + 2);
                }
            }
        }

        private bool CargoSweepClear(float from, float to)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(to - from) / 3f));
            Vector3 offset = cargoBounds.center - CargoHinge;
            float pad = .02f + (offset.magnitude + cargoBounds.extents.magnitude) * Mathf.Abs(to - from) * Mathf.Deg2Rad / (steps * 2f);
            for (int i = 0; i < steps; i++)
            {
                Quaternion rotation = CargoRotation(Mathf.Lerp(from, to, (i + .5f) / steps));
                int count = Physics.OverlapBoxNonAlloc(visualFrame.TransformPoint(CargoHinge + rotation * offset),
                    cargoBounds.extents + Vector3.one * pad, overlaps, visualFrame.rotation * rotation, obstructionLayers, QueryTriggerInteraction.Ignore);
                if (count >= overlaps.Length) return false;
                for (int hit = 0; hit < count; hit++)
                    if (overlaps[hit] != null && !overlaps[hit].transform.IsChildOf(transform)) return false;
            }
            return true;
        }

        private void CreateDoorPhysics()
        {
            doorBody = doorRoot.gameObject.AddComponent<Rigidbody>();
            doorBody.isKinematic = true;
            doorBody.useGravity = false;
            doorBody.detectCollisions = false;
            doorBody.interpolation = RigidbodyInterpolation.Interpolate;
            doorBody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            for (int i = 0; i < doorBoxes.Count; i++)
            {
                BoxCollider box = doorRoot.gameObject.AddComponent<BoxCollider>();
                box.center = doorBoxes[i].center;
                box.size = doorBoxes[i].size;
                box.contactOffset = 0.005f;
                box.enabled = false;
                leafColliders.Add(box);
            }
        }

        private void CreatePassengerPhysics()
        {
            if(passengerRoot==null)return;
            passengerBody=passengerRoot.gameObject.AddComponent<Rigidbody>();
            passengerBody.isKinematic=true;passengerBody.useGravity=false;passengerBody.detectCollisions=false;
            passengerBody.interpolation=RigidbodyInterpolation.Interpolate;
            passengerBody.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
            foreach(var shape in passengerBoxes)
            {
                var box=passengerRoot.gameObject.AddComponent<BoxCollider>();
                box.center=shape.center;box.size=shape.size;box.contactOffset=.005f;box.enabled=false;
                passengerColliders.Add(box);
            }
        }

        private void CreateApertureCollision()
        {
            chassis = GetComponent<BoxCollider>();
            if (chassis == null) return;
            chassisWasEnabled = chassis.enabled;
            Vector3 min = chassis.center - chassis.size * 0.5f;
            Vector3 max = chassis.center + chassis.size * 0.5f;
            // Preserve the original collider's external bounds and material. Only
            // the driver-side cabin above the low sill is removed while open.
            float rear = butterflyStyle ? ButterflyRearEdge : RearEdge;
            float front = butterflyStyle ? ButterflyFrontEdge : FrontEdge;
            AddApertureBox(new Vector3(min.x, min.y, min.z), new Vector3(max.x, max.y, rear));
            AddApertureBox(new Vector3(min.x, min.y, front), max);
            AddApertureBox(new Vector3(-0.05f, min.y, rear), new Vector3(.05f, max.y, front));
            AddApertureBox(new Vector3(min.x, min.y, rear), new Vector3(max.x, butterflyStyle ? .24f : .285f, front));
            AddStationaryRoofCollision();

            for (int i = 0; i < leafColliders.Count; i++)
                leafColliders[i].sharedMaterial = chassis.sharedMaterial;
            foreach(var box in passengerColliders)box.sharedMaterial=chassis.sharedMaterial;
        }

        private void AddStationaryRoofCollision()
        {
            // Recover the upper stationary canopy from THIS model's split shell
            // and glass, excluding the detached side window and vertical pillars.
            // The proxies follow the same suspension frame as the visible roof.
            float top = float.NegativeInfinity;
            var sources = new List<Vector3[]>(2);
            var sourceIndices = new List<int[]>(2);
            for (int binding = 0; binding < bindings.Count; binding++)
            {
                Binding b = bindings[binding];
                if (b.prepared.kind != PartKind.Paint && b.prepared.kind != PartKind.Glass) continue;
                Mesh mesh = b.prepared.stationary;
                Vector3[] positions = mesh.vertices;
                Matrix4x4 toVisual = visualFrame.worldToLocalMatrix * b.filter.transform.localToWorldMatrix;
                for (int i = 0; i < positions.Length; i++)
                {
                    Vector3 position = toVisual.MultiplyPoint3x4(positions[i]);
                    positions[i] = position;
                    top = Mathf.Max(top, position.y);
                }
                sources.Add(positions);
                sourceIndices.Add(mesh.triangles);
            }
            if (top < 1.0f) return; // No visible upper canopy: do not invent one.

            float lower = Mathf.Max(1.0f, top - 0.14f);
            var roof = new List<Vertex>();
            var polygon = new List<Vertex>(8);
            var inside = new List<Vertex>(8);
            var outside = new List<Vertex>(8);
            bool hasBounds = false;
            Bounds roofBounds = default;
            float projectedArea = 0f;
            for (int source = 0; source < sources.Count; source++)
            {
                Vector3[] vertices = sources[source];
                int[] indices = sourceIndices[source];
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    Vertex a = new Vertex { position = vertices[indices[i]] };
                    Vertex b = new Vertex { position = vertices[indices[i + 1]] };
                    Vertex c = new Vertex { position = vertices[indices[i + 2]] };
                    Vector3 normal = Vector3.Cross(b.position - a.position, c.position - a.position).normalized;
                    if (Mathf.Abs(normal.y) < 0.65f) continue;
                    polygon.Clear(); polygon.Add(a); polygon.Add(b); polygon.Add(c);
                    Clip(polygon, new Plane(Vector3.down, lower), Matrix4x4.identity, inside, outside);
                    for (int v = 1; v + 1 < inside.Count; v++)
                    {
                        Vertex p = inside[0], q = inside[v], r = inside[v + 1];
                        projectedArea += Mathf.Abs(Vector3.Cross(q.position - p.position, r.position - p.position).y) * 0.5f;
                        roof.Add(p); roof.Add(q); roof.Add(r);
                    }
                    for (int v = 0; v < inside.Count; v++)
                    {
                        Vector3 p = inside[v].position;
                        if (!hasBounds) { roofBounds = new Bounds(p, Vector3.zero); hasBounds = true; }
                        else roofBounds.Encapsulate(p);
                    }
                }
            }
            if (!hasBounds || projectedArea < 0.08f || roofBounds.size.x < 0.4f || roofBounds.size.z < 0.3f) return;

            // Six short, shallow sections follow roof curvature. Clipping before
            // taking bounds avoids using a windshield's low corner as a tall wall.
            for (int section = 0; section < 6; section++)
            {
                float z0 = Mathf.Lerp(roofBounds.min.z, roofBounds.max.z, section / 6f);
                float z1 = Mathf.Lerp(roofBounds.min.z, roofBounds.max.z, (section + 1f) / 6f);
                bool found = false;
                Bounds bounds = default;
                for (int i = 0; i + 2 < roof.Count; i += 3)
                {
                    polygon.Clear(); polygon.Add(roof[i]); polygon.Add(roof[i + 1]); polygon.Add(roof[i + 2]);
                    Clip(polygon, new Plane(Vector3.back, z0), Matrix4x4.identity, inside, outside);
                    if (inside.Count < 3) continue;
                    Clip(inside, new Plane(Vector3.forward, -z1), Matrix4x4.identity, polygon, outside);
                    for (int v = 0; v < polygon.Count; v++)
                    {
                        Vector3 p = polygon[v].position;
                        if (!found) { bounds = new Bounds(p, Vector3.zero); found = true; }
                        else bounds.Encapsulate(p);
                    }
                }
                if (!found || bounds.size.x < 0.04f || bounds.size.z < 0.005f) continue;
                Vector3 min = bounds.min, max = bounds.max;
                min.y -= 0.03f;
                max.y += 0.005f;
                Transform proxy = NewRoot("DriverRoof_Proxy_" + section, jambRoot);
                BoxCollider box = proxy.gameObject.AddComponent<BoxCollider>();
                box.center = (min + max) * 0.5f;
                box.size = max - min;
                box.sharedMaterial = chassis.sharedMaterial;
                box.contactOffset = 0.005f;
                box.enabled = false;
                apertureColliders.Add(box);
            }
        }

        private void AddApertureBox(Vector3 min, Vector3 max)
        {
            if (max.x <= min.x || max.y <= min.y || max.z <= min.z) return;
            BoxCollider box = stationaryRoot.gameObject.AddComponent<BoxCollider>();
            box.center = (min + max) * 0.5f;
            box.size = max - min;
            box.sharedMaterial = chassis.sharedMaterial;
            box.enabled = false;
            apertureColliders.Add(box);
        }

        private void SetApertureActive(bool active)
        {
            if (apertureActive == active) return;
            if (active && doorBody != null)
            {
                // Closed-door driving leaves this body dormant. Teleport it to
                // the current hinge BEFORE enabling collision, never sweep from
                // a stale high-speed/interpolated pose on the first opening tick.
                Transform frame = visualFrame != null ? visualFrame : transform;
                doorBody.position = frame.TransformPoint(CurrentHinge);
                doorBody.rotation = frame.rotation * LeafRotation(angle);
                if(passengerBody!=null)
                {
                    passengerBody.position=frame.TransformPoint(PassengerHinge);
                    passengerBody.rotation=frame.rotation*LeafRotation(passengerAngle,true);
                }
            }
            apertureActive = active;
            if (chassis != null) chassis.enabled = chassisWasEnabled && !active;
            for (int i = 0; i < apertureColliders.Count; i++)
                if (apertureColliders[i] != null) apertureColliders[i].enabled = chassisWasEnabled && active;
            if (doorBody != null) doorBody.detectCollisions = active;
            if(passengerBody!=null)passengerBody.detectCollisions=active;
            for (int i = 0; i < leafColliders.Count; i++)
                if (leafColliders[i] != null) leafColliders[i].enabled = active;
            foreach(var box in passengerColliders)if(box!=null)box.enabled=active;
            if (active)
            {
                // Reapply after enabling: disabling a collider can discard its
                // per-pair ignore state. World and avatar collision stay enabled.
                if (cachedVehicleColliders == null) cachedVehicleColliders = GetComponentsInChildren<Collider>(true);
                Collider[] all = cachedVehicleColliders;
                for (int i = 0; i < leafColliders.Count; i++)
                    for (int j = 0; j < all.Length; j++)
                        if (all[j] != null && !all[j].transform.IsChildOf(doorRoot))
                            Physics.IgnoreCollision(leafColliders[i], all[j]);
                for (int i = 0; i < passengerColliders.Count; i++)
                {
                    BoxCollider leaf = passengerColliders[i];
                    for (int j = 0; j < all.Length; j++)
                        if (all[j] != null && !all[j].transform.IsChildOf(passengerRoot))
                            Physics.IgnoreCollision(leaf, all[j]);
                }
            }
        }

        private bool SwingIsClear(float from, float to,bool passenger=false)
        {
            PhysicsScene physicsScene = gameObject.scene.GetPhysicsScene();
            if (!physicsScene.IsValid()) physicsScene = Physics.defaultPhysicsScene;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(to - from) / 3.5f));
            Transform frame = visualFrame != null ? visualFrame : transform;
            Vector3 scale = frame.lossyScale;
            scale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            float maxScale = Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z));
            var shapes = passenger ? passengerBoxes : doorBoxes;
            Vector3 hinge = passenger ? PassengerHinge : CurrentHinge;
            for (int step = 0; step < steps; step++)
            {
                float a = Mathf.Lerp(from, to, step / (float)steps);
                float b = Mathf.Lerp(from, to, (step + 1f) / steps);
                float mid = (a + b) * .5f;
                Quaternion rotation = LeafRotation(mid, passenger);
                Quaternion worldRot = frame.rotation * rotation;
                float stepArcScale = Mathf.Abs(b - a) * (butterflyStyle ? 1.5f : 1f) * Mathf.Deg2Rad * 0.5f;
                for (int i = 0; i < shapes.Count; i++)
                {
                    DoorBox box = shapes[i];
                    // Bound every corner's arc about the hinge, including between
                    // samples. A thin post cannot slip between endpoint overlaps.
                    float radius = (box.center.magnitude + box.size.magnitude * 0.5f) * maxScale;
                    float arcPad = radius * stepArcScale;
                    Vector3 half = Vector3.Scale(box.size * 0.5f, scale) +
                        Vector3.one * (clearancePadding + arcPad);
                    int count = physicsScene.OverlapBox(frame.TransformPoint(hinge + rotation * box.center),
                        half, overlaps, worldRot, obstructionLayers, QueryTriggerInteraction.Ignore);
                    if (count >= overlaps.Length)
                    {
                        lastObstructionCollider = null;
                        lastObstruction = "query capacity";
                        return false;
                    }
                    for (int hit = 0; hit < count; hit++)
                    {
                        Collider obstacle = overlaps[hit];
                        if (obstacle != null && !obstacle.transform.IsChildOf(transform))
                        {
                            lastObstructionCollider = obstacle;
                            lastObstructionAngle = mid;
                            return false;
                        }
                    }
                }
            }
            lastObstructionCollider = null;
            lastObstruction = "none";
            return true;
        }

        private void OnDisable() { SnapClosed(); }

        private void OnDestroy()
        {
            ReleaseGeometry();
            for (int i = 0; i < ownedMeshes.Count; i++) DestroyOwned(ownedMeshes[i]);
        }

        private void ReleaseGeometry()
        {
            SetApertureActive(false);
            for (int i = 0; i < bindings.Count; i++)
            {
                Binding b = bindings[i];
                if (b.filter != null && b.filter.sharedMesh == b.Stationary)
                    b.filter.sharedMesh = b.prepared.source;
            }
            bindings.Clear();
            doorBoxes.Clear();
            leafColliders.Clear();
            apertureColliders.Clear();
            passengerBoxes.Clear();passengerColliders.Clear();
            if(passengerRoot!=null){passengerRoot.gameObject.SetActive(false);DestroyOwned(passengerRoot.gameObject);}
            if(passengerVisualRoot!=null){passengerVisualRoot.gameObject.SetActive(false);DestroyOwned(passengerVisualRoot.gameObject);}
            if (doorRoot != null) { doorRoot.gameObject.SetActive(false); DestroyOwned(doorRoot.gameObject); }
            if (doorVisualRoot != null) { doorVisualRoot.gameObject.SetActive(false); DestroyOwned(doorVisualRoot.gameObject); }
            if (jambRoot != null) { jambRoot.gameObject.SetActive(false); DestroyOwned(jambRoot.gameObject); }
            if (stationaryRoot != null) { stationaryRoot.gameObject.SetActive(false); DestroyOwned(stationaryRoot.gameObject); }
            if (cargoVisual != null) { cargoVisual.gameObject.SetActive(false); DestroyOwned(cargoVisual.gameObject); }
            if (cargoTray != null) { cargoTray.gameObject.SetActive(false); DestroyOwned(cargoTray.gameObject); }
            doorRoot = stationaryRoot = null;
            visualFrame = doorVisualRoot = jambRoot = null;
            doorBody = null;
            chassis = null;
            apertureActive = initialized = false;
            angle = targetAngle = 0f;
            passengerAngle=passengerTargetAngle=0f;
            passengerRoot=passengerVisualRoot=null;passengerBody=null;
            cargoVisual = cargoTray = null;
            cargoCollider = null;
            cargoAngle = cargoTarget = 0f;
            showroomPreview = false;
            lastObstructionCollider = null;
            cachedVehicleColliders = null;
        }

        private static void DestroyOwned(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private PreparedMesh GetPrepared(Mesh mesh, PartKind kind, Matrix4x4 toVehicle, bool butterfly = false,bool passenger=false)
        {
            if (mesh == null) return null;
            for (int i = 0; i < preparedMeshes.Count; i++)
                if (preparedMeshes[i].source == mesh && preparedMeshes[i].kind == kind &&
                    preparedMeshes[i].butterfly == butterfly && preparedMeshes[i].passenger==passenger) return preparedMeshes[i];
#if !UNITY_EDITOR
            if (!mesh.isReadable) return null;
#endif
            PreparedMesh prepared = SplitMesh(mesh, kind, toVehicle, butterfly,passenger);
            preparedMeshes.Add(prepared);
            return prepared;
        }

        private struct Vertex
        {
            public Vector3 position;
            public Vector3 normal;
            public Vector2 uv;
            public Vector4 tangent;

            public static Vertex Lerp(Vertex a, Vertex b, float t)
            {
                return new Vertex { position = Vector3.LerpUnclamped(a.position, b.position, t),
                    normal = Vector3.LerpUnclamped(a.normal, b.normal, t).normalized,
                    uv = Vector2.LerpUnclamped(a.uv, b.uv, t), tangent = Vector4.LerpUnclamped(a.tangent, b.tangent, t) };
            }
        }

        private sealed class MeshBuilder
        {
            public readonly List<Vector3> positions = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> uvs = new List<Vector2>();
            private readonly List<Vector4> tangents = new List<Vector4>();
            private readonly List<int>[] indices;

            public MeshBuilder(int submeshes)
            {
                indices = new List<int>[submeshes];
                for (int i = 0; i < submeshes; i++) indices[i] = new List<int>();
            }

            public void Triangle(Vertex a, Vertex b, Vertex c, int submesh)
            {
                if (Vector3.Cross(b.position - a.position, c.position - a.position).sqrMagnitude < 1e-14f) return;
                int first = positions.Count;
                Add(a); Add(b); Add(c);
                indices[submesh].Add(first); indices[submesh].Add(first + 1); indices[submesh].Add(first + 2);
            }

            private void Add(Vertex v)
            {
                positions.Add(v.position); normals.Add(v.normal); uvs.Add(v.uv); tangents.Add(v.tangent);
            }

            public Mesh Build(string name)
            {
                if (positions.Count == 0) return null;
                Mesh mesh = new Mesh { name = name,
                    indexFormat = positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(positions); mesh.SetNormals(normals); mesh.SetUVs(0, uvs); mesh.SetTangents(tangents);
                mesh.subMeshCount = indices.Length;
                for (int i = 0; i < indices.Length; i++) mesh.SetTriangles(indices[i], i);
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        private PreparedMesh SplitMesh(Mesh mesh, PartKind kind, Matrix4x4 toVehicle, bool butterfly,bool passenger)
        {
#if UNITY_EDITOR
            using (Mesh.MeshDataArray snapshot = UnityEditor.MeshUtility.AcquireReadOnlyMeshData(mesh))
#else
            using (Mesh.MeshDataArray snapshot = Mesh.AcquireReadOnlyMeshData(mesh))
#endif
            {
                Mesh.MeshData data = snapshot[0];
                int count = data.vertexCount;
                using (var positions = new NativeArray<Vector3>(count, Allocator.Temp))
                using (var normals = new NativeArray<Vector3>(count, Allocator.Temp))
                using (var uvs = new NativeArray<Vector2>(count, Allocator.Temp))
                using (var tangents = new NativeArray<Vector4>(count, Allocator.Temp))
                {
                    data.GetVertices(positions);
                    bool hasNormals = data.HasVertexAttribute(VertexAttribute.Normal);
                    bool hasTangents = data.HasVertexAttribute(VertexAttribute.Tangent);
                    if (hasNormals) data.GetNormals(normals);
                    if (hasTangents) data.GetTangents(tangents);
                    if (data.HasVertexAttribute(VertexAttribute.TexCoord0)) data.GetUVs(0, uvs);
                    Vertex[] vertices = new Vertex[count];
                    for (int i = 0; i < count; i++) vertices[i] = new Vertex { position = positions[i],
                        normal = hasNormals ? normals[i] : Vector3.up, uv = uvs[i],
                        tangent = hasTangents ? tangents[i] : new Vector4(0f, 0f, 1f, 1f) };
                    MeshBuilder fixedBuilder = new MeshBuilder(data.subMeshCount);
                    MeshBuilder leafBuilder = new MeshBuilder(data.subMeshCount);
                    MeshBuilder innerBuilder = new MeshBuilder(1);
                    MeshBuilder jambBuilder = new MeshBuilder(1);
                    var edges = new Dictionary<EdgeKey, BoundaryEdge>();
                    bool cargo = kind == PartKind.Cargo;
                    Plane[] planes = cargo ? CargoPlanes() : butterfly ? ButterflyPlanes() : AperturePlanes(kind);
                    Matrix4x4 clipMatrix=passenger?Matrix4x4.Scale(new Vector3(-1f,1f,1f))*toVehicle:toVehicle;
                    Matrix4x4 normalMatrix = toVehicle.inverse.transpose;
                    var candidate = new List<Vertex>(12);
                    var inside = new List<Vertex>(12);
                    var outside = new List<Vertex>(12);

                    for (int submesh = 0; submesh < data.subMeshCount; submesh++)
                    {
                        SubMeshDescriptor sub = data.GetSubMesh(submesh);
                        if (sub.topology != MeshTopology.Triangles) continue;
                        using (var triangles = new NativeArray<int>(sub.indexCount, Allocator.Temp))
                        {
                            data.GetIndices(triangles, submesh);
                            for (int i = 0; i + 2 < triangles.Length; i += 3)
                            {
                                Vertex a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                                Vector3 ra = toVehicle.MultiplyPoint3x4(a.position);
                                Vector3 rb = toVehicle.MultiplyPoint3x4(b.position);
                                Vector3 rc = toVehicle.MultiplyPoint3x4(c.position);
                                // Move the ENTIRE mirror, including the Apex's
                                // painted top above the belt and carbon stalk.
                                bool mirror = (kind == PartKind.Paint || kind == PartKind.MirrorMount) &&
                                    IsMirror(ra) && IsMirror(rb) && IsMirror(rc);
                                Vector3 faceNormal = Vector3.Cross(rb - ra, rc - ra).normalized;
                                if(passenger){ra.x=-ra.x;rb.x=-rb.x;rc.x=-rc.x;faceNormal.x=-faceNormal.x;}
                                if(passenger)mirror=(kind==PartKind.Paint||kind==PartKind.MirrorMount)&&IsMirror(ra)&&IsMirror(rb)&&IsMirror(rc);
                                bool sideGlass = Mathf.Abs(faceNormal.x) > 0.4f &&
                                    Mathf.Abs(faceNormal.x) > Mathf.Abs(faceNormal.z) * 0.9f &&
                                    Mathf.Abs(faceNormal.x) > Mathf.Abs(faceNormal.y) * 0.6f;
                                if (mirror && !butterfly)
                                {
                                    EmitLeaf(a, b, c, submesh, toVehicle, normalMatrix, leafBuilder);
                                    continue;
                                }
                                bool oldStyle = !butterfly && (kind == PartKind.MirrorMount || kind == PartKind.Glass && !sideGlass);
                                bool newStyleFixed = cargo ? Mathf.Abs(faceNormal.y) < .22f :
                                    butterfly && !IsButterflyLeaf(kind, ra, rb, rc, faceNormal, sideGlass, mirror);
                                if (oldStyle || newStyleFixed)
                                {
                                    fixedBuilder.Triangle(a, b, c, submesh);
                                    continue;
                                }
                                candidate.Clear(); candidate.Add(a); candidate.Add(b); candidate.Add(c);
                                for (int p = 0; p < planes.Length && candidate.Count >= 3; p++)
                                {
                                    Clip(candidate, planes[p], clipMatrix, inside, outside);
                                    EmitPolygon(outside, submesh, fixedBuilder);
                                    List<Vertex> swap = candidate; candidate = inside; inside = swap;
                                }
                                for (int v = 1; v + 1 < candidate.Count; v++)
                                {
                                    Vertex va = InVehicle(candidate[0], toVehicle, normalMatrix);
                                    Vertex vb = InVehicle(candidate[v], toVehicle, normalMatrix);
                                    Vertex vc = InVehicle(candidate[v + 1], toVehicle, normalMatrix);
                                    leafBuilder.Triangle(va, vb, vc, submesh);
                                    if (kind == PartKind.Paint || cargo)
                                    {
                                        Vector3 inset = cargo ? Vector3.down * .028f : Vector3.right * (passenger ? -.065f : .065f);
                                        Vertex ia = Inner(va, inset), ib = Inner(vb, inset), ic = Inner(vc, inset);
                                        innerBuilder.Triangle(ia, ic, ib, 0);
                                        AddBoundary(edges, va, vb); AddBoundary(edges, vb, vc); AddBoundary(edges, vc, va);
                                    }
                                }
                            }
                        }
                    }
                    foreach (BoundaryEdge edge in edges.Values)
                    {
                        if (edge.count != 1) continue;
                        AddReturn(innerBuilder, edge.a, edge.b, cargo ? Vector3.down * .028f : Vector3.right * (passenger ? -.065f : .065f));
                        if (!cargo) AddReturn(jambBuilder, edge.b, edge.a, Vector3.right * (passenger ? -.04f : .04f));
                    }
                    var result = new PreparedMesh { source = mesh, kind = kind, butterfly = butterfly,passenger=passenger,
                        stationary = fixedBuilder.Build(mesh.name + "_DoorAperture"),
                        moving = leafBuilder.Build(mesh.name + "_DriverDoor"),
                        lining = innerBuilder.Build(mesh.name + "_DoorInner"),
                        jamb = jambBuilder.Build(mesh.name + "_DoorJamb") };
                    TrackMesh(result.stationary); TrackMesh(result.moving); TrackMesh(result.lining); TrackMesh(result.jamb);
                    return result;
                }
            }
        }

        private void TrackMesh(Mesh mesh) { if (mesh != null) ownedMeshes.Add(mesh); }

        private static Plane[] AperturePlanes(PartKind kind)
        {
            return new[] { new Plane(Vector3.right, kind == PartKind.Glass ? 0.48f : 0.60f),
                new Plane(Vector3.down, kind == PartKind.Glass ? 0.75f : SillHeight),
                new Plane(Vector3.up, -(kind == PartKind.Glass ? 1.20f : BeltHeight)),
                new Plane(Vector3.back, RearEdge), new Plane(Vector3.forward, -FrontEdge) };
        }

        private static Plane[] CargoPlanes() => new[]
        {
            new Plane(Vector3.right, -.64f), new Plane(Vector3.left, -.64f),
            new Plane(Vector3.back, .96f), new Plane(Vector3.forward, -1.885f), new Plane(Vector3.down, .515f)
        };

        private static bool IsMirror(Vector3 p)
        {
            return p.x < -0.70f && p.x > -1.08f && p.y > 0.72f && p.y < 0.90f && p.z > 0.45f && p.z < 0.70f;
        }

        private static void Clip(List<Vertex> polygon, Plane plane, Matrix4x4 toVehicle,
            List<Vertex> inside, List<Vertex> outside)
        {
            inside.Clear(); outside.Clear();
            Vertex previous = polygon[polygon.Count - 1];
            float previousDistance = plane.GetDistanceToPoint(toVehicle.MultiplyPoint3x4(previous.position));
            for (int i = 0; i < polygon.Count; i++)
            {
                Vertex current = polygon[i];
                float distance = plane.GetDistanceToPoint(toVehicle.MultiplyPoint3x4(current.position));
                bool currentInside = distance <= 0f;
                if (currentInside != (previousDistance <= 0f))
                {
                    Vertex crossing = Vertex.Lerp(previous, current, previousDistance / (previousDistance - distance));
                    inside.Add(crossing); outside.Add(crossing);
                }
                if (currentInside) inside.Add(current); else outside.Add(current);
                previous = current; previousDistance = distance;
            }
        }

        private static void EmitPolygon(List<Vertex> polygon, int submesh, MeshBuilder builder)
        {
            for (int i = 1; i + 1 < polygon.Count; i++) builder.Triangle(polygon[0], polygon[i], polygon[i + 1], submesh);
        }

        private static Vertex InVehicle(Vertex vertex, Matrix4x4 matrix, Matrix4x4 normalMatrix)
        {
            vertex.position = matrix.MultiplyPoint3x4(vertex.position);
            vertex.normal = normalMatrix.MultiplyVector(vertex.normal).normalized;
            Vector3 tangent = matrix.MultiplyVector(new Vector3(vertex.tangent.x, vertex.tangent.y, vertex.tangent.z)).normalized;
            vertex.tangent = new Vector4(tangent.x, tangent.y, tangent.z, vertex.tangent.w);
            return vertex;
        }

        private static void EmitLeaf(Vertex a, Vertex b, Vertex c, int submesh, Matrix4x4 matrix,
            Matrix4x4 normals, MeshBuilder builder)
        {
            builder.Triangle(InVehicle(a, matrix, normals), InVehicle(b, matrix, normals), InVehicle(c, matrix, normals), submesh);
        }

        private static Vertex Inner(Vertex v, Vector3 inset)
        {
            v.position += inset; v.normal = -v.normal; v.tangent.w = -v.tangent.w;
            return v;
        }

        private struct EdgeKey : IEquatable<EdgeKey>
        {
            private readonly Vector3Int a;
            private readonly Vector3Int b;
            public EdgeKey(Vector3 p, Vector3 q)
            {
                Vector3Int x = Vector3Int.RoundToInt(p * 10000f), y = Vector3Int.RoundToInt(q * 10000f);
                bool order = x.x < y.x || (x.x == y.x && (x.y < y.y || (x.y == y.y && x.z <= y.z)));
                a = order ? x : y; b = order ? y : x;
            }
            public bool Equals(EdgeKey other) { return a == other.a && b == other.b; }
            public override bool Equals(object obj) { return obj is EdgeKey other && Equals(other); }
            public override int GetHashCode() { unchecked { return a.GetHashCode() * 397 ^ b.GetHashCode(); } }
        }

        private sealed class BoundaryEdge { public Vertex a; public Vertex b; public int count; }

        private static void AddBoundary(Dictionary<EdgeKey, BoundaryEdge> edges, Vertex a, Vertex b)
        {
            var key = new EdgeKey(a.position, b.position);
            if (edges.TryGetValue(key, out BoundaryEdge edge)) edge.count++;
            else edges.Add(key, new BoundaryEdge { a = a, b = b, count = 1 });
        }

        private static void AddReturn(MeshBuilder builder, Vertex a, Vertex b, Vector3 thickness)
        {
            Vertex ia = a, ib = b;
            ia.position += thickness; ib.position += thickness;
            Vector3 normal = Vector3.Cross(b.position - a.position, ia.position - a.position).normalized;
            a.normal = b.normal = ia.normal = ib.normal = normal;
            builder.Triangle(a, b, ia, 0); builder.Triangle(b, ib, ia, 0);
        }

#if UNITY_EDITOR
        internal void PrepareBuildMeshes(RoadsterColorCustomizer source)
        {
            source.EnsureSerializedMeshCache();
            if (preparedGeometryVersion != CurrentPreparedGeometryVersion) preparedMeshes.Clear();
            preparedGeometryVersion = CurrentPreparedGeometryVersion;
            var serialized = new UnityEditor.SerializedObject(source);
            foreach (string field in new[] { "cached2026Meshes", "cachedClassicMeshes" })
            {
                UnityEditor.SerializedProperty cache = serialized.FindProperty(field);
                if (cache == null || cache.arraySize < 3)
                    throw new UnityEditor.Build.BuildFailedException("RoadsterDoor requires both serialized model mesh caches.");
                for (int i = 0; i < 3; i++)
                {
                    Mesh mesh = cache.GetArrayElementAtIndex(i).objectReferenceValue as Mesh;
                    if (mesh == null) throw new UnityEditor.Build.BuildFailedException("RoadsterDoor model mesh is missing: " + field);
                    bool retained = butterflyStyle;
                    butterflyStyle = field == "cachedClassicMeshes";
                    PartKind kind = (PartKind)i;
                    PreparedMesh driver = GetPrepared(mesh, kind, Matrix4x4.identity, butterflyStyle);
                    PreparedMesh passenger = GetPrepared(driver?.stationary, kind, Matrix4x4.identity, butterflyStyle, true);
                    if (kind == PartKind.Paint)
                    {
                        PreparedMesh cargo = GetPrepared(passenger?.stationary, PartKind.Cargo, Matrix4x4.identity, butterflyStyle);
                        if (driver?.moving == null || passenger?.moving == null || cargo?.moving == null)
                            throw new UnityEditor.Build.BuildFailedException("Cannot prepare both doors and front trunk for " + field);
                    }
                    butterflyStyle = retained;
                }
            }
            // The generated tub is readable in players; it is split on demand if
            // the controller upgrades/recreates the cockpit after scene loading.
            // Baked meshes must survive destruction of the editor-side component.
            ownedMeshes.Clear();
        }
#endif
    }

#if UNITY_EDITOR
    // This runs on the build's scene copy, never saves or opens the live scene.
    // Kept in this file deliberately: the feature has no importer/scene dependency.
    internal sealed class RoadsterDoorSceneProcessor : UnityEditor.Build.IProcessSceneWithReport
    {
        public int callbackOrder => 100;

        public void OnProcessScene(UnityEngine.SceneManagement.Scene scene, UnityEditor.Build.Reporting.BuildReport report)
        {
            if (report == null) return;
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (RoadsterColorCustomizer customizer in root.GetComponentsInChildren<RoadsterColorCustomizer>(true))
                {
                    RoadsterDoor door = customizer.GetComponent<RoadsterDoor>();
                    if (door == null) door = customizer.gameObject.AddComponent<RoadsterDoor>();
                    door.PrepareBuildMeshes(customizer);
                }
        }
    }
#endif
}
