using TeslaRoadster.UI;
using UnityEditor;
using UnityEngine;

namespace TeslaRoadster.EditorTools
{
    internal sealed class AuroraSceneryImporter : AssetPostprocessor
    {
        public override uint GetVersion() => 4;

        private bool IsIslandModel => assetPath.StartsWith(AuroraIslandAuthoring.ArtFolder + "/") ||
                                      assetPath.StartsWith(AuroraIslandAuthoring.PersonArt + "/") ||
                                      assetPath.StartsWith(AuroraTownTrafficAuthoring.TrafficArt + "/");

        private void OnPreprocessModel()
        {
            if (IsIslandModel) ((ModelImporter)assetImporter).generateMeshLods = true;
        }

        private void OnPostprocessModel(GameObject model)
        {
            if (!IsIslandModel) return;

            var renderers = model.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            // Enable GPU instancing on all imported scenery/prop materials to collapse thousands of draw calls.
            foreach (var part in renderers)
            {
                Material[] mats = part.sharedMaterials;
                if (mats == null) continue;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] != null) mats[i].enableInstancing = true;
                }
            }

            // Classify the whole model so windows, wheels and other parts disappear together.
            Bounds bounds = renderers[0].bounds;
            foreach (var part in renderers) bounds.Encapsulate(part.bounds);
            float size = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            if (size >= 35f) return;
            int layer = size < 8f ? AuroraIslandCamera.DetailLayer : AuroraIslandCamera.SceneryLayer;
            foreach (var part in renderers) part.gameObject.layer = layer;
        }
    }
}
