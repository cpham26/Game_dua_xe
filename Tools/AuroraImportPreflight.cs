#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TeslaRoadster.EditorTools
{
    // Runs once before the audit suites so a fresh fixture can finish importing every
    // upgraded scenery FBX before any suite timeout or scene assertion begins.
    public static class AuroraImportPreflight
    {
        private const string ManifestPath = "Assets/05_DiaHinh/Realism/Manifest.json";
        private const string ScenePath = "Assets/01_Canh/AuroraIsland.unity";

        [Serializable]
        private sealed class Manifest
        {
            public Model[] models;
        }

        [Serializable]
        private sealed class Model
        {
            public string id;
            public string destination;
        }

        public static void RunBatch()
        {
            var report = new StringBuilder("Aurora scenery import preflight\n");
            string reportPath = "AuroraImportPreflight.txt";
            try
            {
                if (!File.Exists("AuroraFullAudit.fixture"))
                    throw new InvalidOperationException("Import preflight must run only in a disposable audit fixture.");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(ManifestPath));
                if (manifest?.models == null || manifest.models.Length != 68)
                    throw new InvalidDataException("Expected all 68 upgraded scenery models in the fixture manifest.");

                int imported = 0;
                foreach (Model row in manifest.models)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(row.destination);
                    if (!prefab) throw new InvalidOperationException("Scenery FBX did not import: " + row.id);

                    var filters = prefab.GetComponentsInChildren<MeshFilter>(true);
                    if (filters.Length == 0 || filters.Any(filter => !filter.sharedMesh || filter.sharedMesh.vertexCount == 0))
                        throw new InvalidOperationException("Scenery FBX has a missing or empty mesh: " + row.id);

                    var renderers = prefab.GetComponentsInChildren<Renderer>(true);
                    if (renderers.Length == 0 || renderers.Any(renderer =>
                        renderer.sharedMaterials.Any(material => !material || !material.shader)))
                        throw new InvalidOperationException("Scenery FBX has a missing renderer material: " + row.id);

                    imported++;
                }
                report.AppendLine("Imported scenery FBXs: " + imported + "/" + manifest.models.Length);

                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                Model cornerResidence = manifest.models.FirstOrDefault(model => model.id == "Residence_Corner_Midrise");
                if (cornerResidence == null) throw new InvalidDataException("Corner-residence model is absent from the manifest.");
                int sceneReferences = 0;
                foreach (var root in scene.GetRootGameObjects())
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                    if (filter.sharedMesh && AssetDatabase.GetAssetPath(filter.sharedMesh) == cornerResidence.destination)
                        sceneReferences++;

                if (sceneReferences == 0)
                    throw new InvalidOperationException("The saved island scene did not resolve its Residence_Corner_Midrise mesh references.");
                report.AppendLine("Resolved saved-scene corner-residence meshes: " + sceneReferences);
                report.AppendLine("Outcome: PASS");
                File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                Debug.Log(report.ToString());
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                report.AppendLine("FAIL: " + error);
                report.AppendLine("Outcome: FAIL");
                File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
#endif
