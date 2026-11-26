#if UNITY_EDITOR
using UnityEditor;

namespace TeslaRoadster.EditorTools
{
    /// <summary>Retains the authored panel surfaces and optical normals of the replacement Roadster.</summary>
    public sealed class RoadsterModelImporter : AssetPostprocessor
    {
        private void OnPreprocessModel()
        {
            if (!assetPath.StartsWith("Assets/03_Xe/TeslaRoadsterClassic/")) return;
            var importer = (ModelImporter)assetImporter;
            importer.globalScale = 1f;
            importer.useFileScale = false;
            importer.importAnimation = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.weldVertices = true;
            importer.optimizeMeshPolygons = true;
            importer.optimizeMeshVertices = true;
            importer.generateSecondaryUV = false;
            importer.addCollider = false;
        }
    }
}
#endif
