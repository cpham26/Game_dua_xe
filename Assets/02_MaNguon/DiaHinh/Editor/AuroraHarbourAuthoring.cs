using System;
using UnityEditor;
using UnityEngine;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;
using TeslaRoadster.UI;

namespace TeslaRoadster.EditorTools
{
    internal static class AuroraHarbourAuthoring
    {
        internal static Transform Build(Vector3 quay, Terrain terrain)
        {
            var harbour = new GameObject("Tuyến đường thủy và tuần tra trên không").transform;
            Vector2 FromQuay(float x, float z) => new Vector2(quay.x + x, quay.z + z);
            Add("Ferry", "Tàu khách tham quan vịnh", 6.5f, 16f, Sea, new[] {
                FromQuay(243,-21), FromQuay(273,-21), FromQuay(386,-39), FromQuay(530,-100),
                FromQuay(711,-255), FromQuay(621,-355), FromQuay(396,-295), FromQuay(246,-170),
                FromQuay(205,-70), FromQuay(208,-34), FromQuay(223,-21) });
            Add("FishingBoat", "Tàu cá ngoài khơi", 4.2f, 28f, Sea, new[] {
                FromQuay(425,-437), FromQuay(585,-424), FromQuay(830,-513), FromQuay(915,-735),
                FromQuay(710,-905), FromQuay(447,-821), FromQuay(336,-625) });
            Add("Helicopter", "Trực thăng tuần tra ven vịnh", 33f, 0f, Town + 160f, new[] {
                FromQuay(-240,80), FromQuay(210,-305), FromQuay(548,-665), FromQuay(90,-1120),
                FromQuay(-1150,-1240), FromQuay(-1890,-645), FromQuay(-1885,265),
                FromQuay(-1410,670), FromQuay(-745,455) });
            return harbour;

            void Add(string id, string label, float speed, float dwell, float level, Vector2[] controls)
            {
                var route = new Route(label, Surface.Highway, controls, closed: true, level: level);
                foreach (Vector3 point in route.Positions)
                {
                    float ground = terrain.SampleHeight(point) + terrain.transform.position.y;
                    float clearance = level == Sea ? 1.6f : 55f;
                    if (point.y - ground < clearance)
                        throw new InvalidOperationException($"Tuyến {label} quá gần địa hình tại {point} ({ground:F2} m).");
                }
                string file = $"{AuroraTownTrafficAuthoring.TrafficArt}/{id}.fbx";
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(file);
                if (!model) throw new InvalidOperationException("Thiếu mô hình Blender " + file);
                var actor = new GameObject(label);
                actor.transform.SetParent(harbour, false);
                var visual = (GameObject)PrefabUtility.InstantiatePrefab(model, actor.transform);
                Transform rotor = null, tail = null;
                if (id == "Helicopter")
                {
                    foreach (var child in visual.GetComponentsInChildren<Transform>())
                    {
                        if (child.name == "MainRotor") rotor = child;
                        if (child.name == "TailRotor") tail = child;
                    }
                    if (!rotor || !tail) throw new InvalidOperationException("Thiếu trục cánh quạt trực thăng.");
                }
                var renderers = visual.GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0)
                    throw new InvalidOperationException("Thiếu Renderer cho " + label);
                Bounds bounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
                var box = actor.AddComponent<BoxCollider>();
                box.center = actor.transform.InverseTransformPoint(bounds.center);
                box.size = bounds.size;
                var body = actor.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                actor.AddComponent<AuroraHarbourService>().Configure(route.Positions, speed, dwell, rotor, tail);
            }
        }
    }
}
