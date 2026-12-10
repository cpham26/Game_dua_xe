using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.Vehicle
{
    internal sealed class AuroraOffroadDoor
    {
        private static readonly string[] PartNames = { "Body", "Carbon", "Glass" };
        private static readonly string[] MeshRoles = { "Leaf", "Passenger", "RearLeft", "RearRight", "Cargo" };

        private sealed class Panel
        {
            internal Transform Pivot;
            internal Bounds[] Shapes;
            internal BoxCollider[] Colliders;
            internal Vector3 Hinge, Axis;
            internal float Limit, Angle, Target;
        }

        private readonly struct Part
        {
            internal readonly MeshFilter Filter;
            internal readonly Mesh Original, Fixed;

            internal Part(MeshFilter filter, Mesh stationary)
            {
                Filter = filter;
                Original = filter.sharedMesh;
                Fixed = stationary;
            }
        }

        private readonly Part[] parts = new Part[PartNames.Length];
        private readonly Panel[] panels = new Panel[MeshRoles.Length];
        private readonly Collider[] overlaps = new Collider[32];
        private readonly List<BoxCollider> apertureColliders = new List<BoxCollider>(4);
        private Transform frame;
        private Transform apertureRoot;
        private BoxCollider chassis;
        private bool chassisWasEnabled;
        private bool apertureActive;
        private AuroraPlayerCar model;

        internal Transform leaf => panels[0]?.Pivot;
        internal string LastIssue { get; private set; }

        internal bool IsOpen(AuroraAccessPoint access) => panels[(int)access] is Panel panel &&
            Mathf.Abs(panel.Angle - panel.Limit) < .1f;
        internal bool IsClosed(AuroraAccessPoint access) => !(panels[(int)access] is Panel panel) ||
            Mathf.Abs(panel.Angle) < .05f && Mathf.Abs(panel.Target) < .05f;
        internal bool WantsOpen(AuroraAccessPoint access) => panels[(int)access] is Panel panel &&
            Mathf.Abs(panel.Target) > .05f;

        internal bool TryOpen(RoadsterIslandDrive driver, AuroraAccessPoint access)
        {
            LastIssue = null;
            if (!EnsureInstalled(driver) || panels[(int)access] == null) return false;
            Panel panel = panels[(int)access];
            Physics.SyncTransforms();
            if (!SweepClear(panel, panel.Angle, panel.Limit)) return false;
            panel.Target = panel.Limit;
            RefreshApertureState();
            return true;
        }

        internal void Close(AuroraAccessPoint access)
        {
            Panel panel = panels[(int)access];
            if (panel != null) panel.Target = 0f;
            RefreshApertureState();
        }

        internal void CloseAll()
        {
            foreach (Panel panel in panels)
                if (panel != null) panel.Target = 0f;
            RefreshApertureState();
        }

        internal void SnapClosedAll()
        {
            foreach (Panel panel in panels)
            {
                if (panel == null) continue;
                panel.Angle = panel.Target = 0f;
                if (panel.Pivot != null) panel.Pivot.localRotation = Quaternion.identity;
                if (panel.Colliders != null)
                {
                    foreach (BoxCollider collider in panel.Colliders)
                        if (collider != null) collider.enabled = false;
                }
            }
            SetApertureActive(false);
        }

        internal void Step(float dt)
        {
            foreach (Panel panel in panels)
            {
                if (panel == null || panel.Pivot == null || Mathf.Approximately(panel.Angle, panel.Target)) continue;
                float next = Mathf.MoveTowards(panel.Angle, panel.Target, 165f * dt);
                if (!SweepClear(panel, panel.Angle, next)) continue;
                panel.Angle = next;
                panel.Pivot.localRotation = Quaternion.AngleAxis(next, panel.Axis);
                foreach (BoxCollider collider in panel.Colliders)
                    if (collider != null) collider.enabled = Mathf.Abs(next) > 3f;
            }
            RefreshApertureState();
        }

        private bool EnsureInstalled(RoadsterIslandDrive driver)
        {
            if (frame != null && model == driver.VehicleModel) return true;
            Reset();
            model = driver.VehicleModel;
            frame = driver.transform.Find("TeslaRoadster_3D_Mesh");
            if (frame == null)
            {
                LastIssue = "Missing vehicle frame";
                return false;
            }

            string prefix = "Doors/" + model.Asset + "_";
            for (int role = 0; role < panels.Length; role++)
            {
                if (role >= model.SeatCount && (role != (int)AuroraAccessPoint.Cargo || model.Cargo == AuroraCargoKind.None))
                    continue;
                var meshes = new Mesh[PartNames.Length];
                for (int i = 0; i < meshes.Length; i++)
                    meshes[i] = AuroraPlayerCars.LoadPart(prefix + PartNames[i] + "_" + MeshRoles[role]);
                if (meshes[0] == null)
                {
                    LastIssue = "Missing moving body for " + model.Asset + " " + MeshRoles[role];
                    Reset();
                    return false;
                }
                for (int i = 0; i < meshes.Length; i++)
                {
                    if (meshes[i] == null || parts[i].Filter != null) continue;
                    Mesh fixedMesh = AuroraPlayerCars.LoadPart(prefix + PartNames[i] + "_Fixed");
                    Transform existing = frame.Find("TeslaRoadster_" + PartNames[i]);
                    if (fixedMesh == null || existing == null || !existing.TryGetComponent(out MeshFilter filter))
                    {
                        LastIssue = "Missing stationary panel for " + model.Asset + " " + PartNames[i];
                        Reset();
                        return false;
                    }
                    parts[i] = new Part(filter, fixedMesh);
                }
                panels[role] = MakePanel((AuroraAccessPoint)role, meshes);
            }
            foreach (Part part in parts)
                if (part.Filter != null) part.Filter.sharedMesh = part.Fixed;
            CreateApertureCollision(driver);
            return true;
        }

        private void CreateApertureCollision(RoadsterIslandDrive driver)
        {
            chassis = driver.GetComponent<BoxCollider>();
            if (chassis == null) return;
            chassisWasEnabled = chassis.enabled;

            float doorMinZ = float.PositiveInfinity;
            float doorMaxZ = float.NegativeInfinity;
            float doorMinY = float.PositiveInfinity;
            for (int role = 0; role < model.SeatCount && role < panels.Length; role++)
            {
                Panel panel = panels[role];
                if (panel == null || panel.Shapes == null || panel.Shapes.Length == 0) continue;
                Bounds b = panel.Shapes[0];
                if (b.size.sqrMagnitude < .0001f) continue;
                doorMinZ = Mathf.Min(doorMinZ, b.min.z);
                doorMaxZ = Mathf.Max(doorMaxZ, b.max.z);
                doorMinY = Mathf.Min(doorMinY, b.min.y);
            }
            if (float.IsPositiveInfinity(doorMinZ) || doorMaxZ <= doorMinZ) return;

            Vector3 min = chassis.center - chassis.size * 0.5f;
            Vector3 max = chassis.center + chassis.size * 0.5f;
            float rear = Mathf.Clamp(doorMinZ, min.z + .05f, max.z - .05f);
            float front = Mathf.Clamp(doorMaxZ, rear + .05f, max.z - .05f);
            float sillY = Mathf.Clamp(doorMinY, min.y + .05f, max.y - .15f);

            var rootObj = new GameObject("AuroraOffroad_DoorAperture") { hideFlags = HideFlags.DontSave, layer = driver.gameObject.layer };
            rootObj.transform.SetParent(driver.transform, false);
            apertureRoot = rootObj.transform;

            AddApertureBox(new Vector3(min.x, min.y, min.z), new Vector3(max.x, max.y, rear));
            AddApertureBox(new Vector3(min.x, min.y, front), max);
            AddApertureBox(new Vector3(-0.08f, min.y, rear), new Vector3(0.08f, max.y, front));
            AddApertureBox(new Vector3(min.x, min.y, rear), new Vector3(max.x, sillY, front));
        }

        private void AddApertureBox(Vector3 min, Vector3 max)
        {
            if (apertureRoot == null || max.x <= min.x || max.y <= min.y || max.z <= min.z) return;
            BoxCollider box = apertureRoot.gameObject.AddComponent<BoxCollider>();
            box.center = (min + max) * 0.5f;
            box.size = max - min;
            box.sharedMaterial = chassis != null ? chassis.sharedMaterial : null;
            box.enabled = false;
            apertureColliders.Add(box);
        }

        private void RefreshApertureState()
        {
            if (model == null) return;
            bool anySideOpen = false;
            int sideCount = Mathf.Min(model.SeatCount, panels.Length);
            for (int i = 0; i < sideCount; i++)
            {
                Panel p = panels[i];
                if (p != null && (Mathf.Abs(p.Angle) > .05f || Mathf.Abs(p.Target) > .05f))
                {
                    anySideOpen = true;
                    break;
                }
            }
            SetApertureActive(anySideOpen);
        }

        private void SetApertureActive(bool active)
        {
            if (apertureActive == active) return;
            apertureActive = active;
            if (chassis != null) chassis.enabled = chassisWasEnabled && !active;
            for (int i = 0; i < apertureColliders.Count; i++)
                if (apertureColliders[i] != null) apertureColliders[i].enabled = chassisWasEnabled && active;
        }

        private Panel MakePanel(AuroraAccessPoint access, Mesh[] meshes)
        {
            Bounds body = meshes[0].bounds;
            float side = Mathf.Sign(body.center.x);
            Vector3 hinge = new Vector3(body.center.x, body.center.y, body.max.z - .035f);
            Vector3 axis = Vector3.up;
            float angle = -side * 62f;
            if (access == AuroraAccessPoint.Cargo)
            {
                bool pickup = model.Cargo == AuroraCargoKind.PickupTailgate;
                hinge = pickup ? new Vector3(0f, body.min.y + .03f, body.min.z + .065f) :
                    new Vector3(body.max.x - .065f, body.center.y, body.center.z);
                axis = pickup ? Vector3.right : Vector3.up;
                angle = pickup ? -86f : -83f;
            }
            var pivot = new GameObject("Aurora " + model.AccessName(access)) { hideFlags = HideFlags.DontSave, layer = frame.gameObject.layer };
            pivot.transform.SetParent(frame, false);
            pivot.transform.localPosition = hinge;
            var panel = new Panel
            {
                Pivot = pivot.transform, Hinge = hinge, Axis = axis, Limit = angle,
                Shapes = new Bounds[meshes.Length], Colliders = new BoxCollider[meshes.Length]
            };

            for (int i = 0; i < meshes.Length; i++)
            {
                Mesh mesh = meshes[i];
                if (mesh == null) continue;
                var panelObject = new GameObject(PartNames[i] + "_" + MeshRoles[(int)access]) { layer = frame.gameObject.layer };
                panelObject.transform.SetParent(pivot.transform, false);
                panelObject.transform.localPosition = -hinge;
                panelObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer source = parts[i].Filter.GetComponent<MeshRenderer>();
                MeshRenderer renderer = panelObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = source.sharedMaterials;
                renderer.shadowCastingMode = source.shadowCastingMode;
                renderer.receiveShadows = source.receiveShadows;
                Bounds bounds = mesh.bounds;
                var collider = pivot.AddComponent<BoxCollider>();
                collider.center = bounds.center - hinge;
                collider.size = Vector3.Max(bounds.size, Vector3.one * .025f);
                collider.enabled = false;
                panel.Shapes[i] = bounds;
                panel.Colliders[i] = collider;
            }
            return panel;
        }

        private bool SweepClear(Panel panel, float from, float to)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(to - from) / 5f));
            for (int step = 0; step < steps; step++)
            {
                Quaternion rotation = Quaternion.AngleAxis(Mathf.Lerp(from, to, (step + .5f) / steps), panel.Axis);
                foreach (Bounds bounds in panel.Shapes)
                {
                    if (bounds.size.sqrMagnitude < .0001f) continue;
                    Vector3 offset = bounds.center - panel.Hinge;
                    float pad = .023f + (offset.magnitude + bounds.extents.magnitude) * Mathf.Abs(to - from) * Mathf.Deg2Rad / (2f * steps);
                    int count = Physics.OverlapBoxNonAlloc(frame.TransformPoint(panel.Hinge + rotation * offset),
                        bounds.extents + Vector3.one * pad, overlaps, frame.rotation * rotation, ~0, QueryTriggerInteraction.Ignore);
                    if (count == overlaps.Length)
                    {
                        LastIssue = "Door collision search filled its buffer";
                        return false;
                    }
                    for (int i = 0; i < count; i++)
                    {
                        if (overlaps[i] == null || overlaps[i].transform.IsChildOf(frame.parent)) continue;
                        LastIssue = "Door intersects " + overlaps[i].name;
                        return false;
                    }
                }
            }
            return true;
        }

        internal void Reset()
        {
            SetApertureActive(false);
            if (chassis != null) chassis.enabled = chassisWasEnabled;
            chassis = null;
            apertureColliders.Clear();
            if (apertureRoot != null)
            {
                apertureRoot.gameObject.SetActive(false);
                RoadsterQuickSetup.SafeDestroy(apertureRoot.gameObject);
                apertureRoot = null;
            }
            for (int i = 0; i < panels.Length; i++)
            {
                Transform pivot = panels[i]?.Pivot;
                if (pivot != null)
                {
                    pivot.gameObject.SetActive(false);
                    RoadsterQuickSetup.SafeDestroy(pivot.gameObject);
                }
                panels[i] = null;
            }
            for (int i = 0; i < parts.Length; i++)
            {
                Part part = parts[i];
                if (part.Filter != null && part.Filter.sharedMesh == part.Fixed)
                    part.Filter.sharedMesh = part.Original;
                parts[i] = default;
            }
            frame = null;
            model = null;
        }
    }
}
