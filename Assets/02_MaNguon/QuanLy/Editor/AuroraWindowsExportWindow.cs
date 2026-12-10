using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TeslaRoadster.EditorTools
{
    internal static class AuroraWindowsExporter
    {
        internal const string ExecutableName = "AuroraMetropolisDrive.exe";
        internal const string IconPath = "Assets/09_HinhAnh/AuroraGameIcon.png";
        internal static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);
        internal static string DefaultOutputParent => Path.Combine(ProjectRoot, "Builds");

        internal static BuildReport Build(string parent, out string outputDirectory)
        {
            outputDirectory = null;
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64))
                throw new InvalidOperationException("Cài mô-đun Windows Build Support cho phiên bản Unity đang dùng.");

            string[] scenes = EditorBuildSettings.globalScenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            if (!scenes.Contains("Assets/01_Canh/MainScene.unity") || !scenes.Contains("Assets/01_Canh/AuroraIsland.unity"))
                throw new InvalidOperationException("Bật MainScene và AuroraIsland trong danh sách cảnh của Build Profiles.");
            foreach (string scene in scenes)
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scene) == null)
                    throw new InvalidOperationException("Không tìm thấy cảnh " + scene);

            var artwork = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
            if (artwork == null || artwork.width != artwork.height)
                throw new InvalidOperationException("Thiếu ảnh biểu tượng vuông tại " + IconPath + ".");
            int[] iconSizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Application);
            Texture2D[] icons = PlayerSettings.GetIcons(NamedBuildTarget.Standalone, IconKind.Application);
            if (iconSizes.Length == 0) throw new InvalidOperationException("Unity không cung cấp kích thước biểu tượng Windows.");
            if (icons.Length != iconSizes.Length || icons.Any(icon => icon != artwork))
            {
                PlayerSettings.SetIcons(NamedBuildTarget.Standalone,
                    Enumerable.Repeat(artwork, iconSizes.Length).ToArray(), IconKind.Application);
                AssetDatabase.SaveAssets();
            }

            outputDirectory = CreateOutputDirectory(parent);
            return BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                targetGroup = BuildTargetGroup.Standalone,
                target = BuildTarget.StandaloneWindows64,
                scenes = scenes,
                locationPathName = Path.Combine(outputDirectory, ExecutableName),
                options = BuildOptions.None
            });
        }

        internal static string CreateOutputDirectory(string parent)
        {
            string normalized = Path.GetFullPath(parent);
            if (normalized.Length > Path.GetPathRoot(normalized).Length)
                normalized = normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string folder in new[] { "Assets", "Packages", "ProjectSettings", "Library", "Temp" })
            {
                string managed = Path.Combine(ProjectRoot, folder);
                if (string.Equals(normalized, managed, StringComparison.OrdinalIgnoreCase) ||
                    normalized.StartsWith(managed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Chọn thư mục xuất bên ngoài " + folder + ".");
            }

            string name = "Aurora-Windows-x64-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string candidate = Path.Combine(normalized, name);
            for (int suffix = 2; Directory.Exists(candidate) || File.Exists(candidate); suffix++)
                candidate = Path.Combine(normalized, name + "-" + suffix);
            Directory.CreateDirectory(candidate);
            return candidate;
        }
    }

    internal sealed class AuroraWindowsExportWindow : EditorWindow
    {
        [SerializeField] private string outputParent;
        [SerializeField] private string lastExport;
        private Texture2D icon;
        private bool exporting;
        private string status;
        private MessageType statusType = MessageType.Info;

        [MenuItem("Tools/Aurora Island/Xuất game Windows", false, 100)]
        internal static void Open()
        {
            var window = GetWindow<AuroraWindowsExportWindow>();
            window.titleContent = new GUIContent("Xuất game Windows");
            window.minSize = new Vector2(430f, 224f);
            window.Show();
        }

        private void OnEnable()
        {
            if (string.IsNullOrWhiteSpace(outputParent)) outputParent = AuroraWindowsExporter.DefaultOutputParent;
            icon = AssetDatabase.LoadAssetAtPath<Texture2D>(AuroraWindowsExporter.IconPath);
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(10f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(6f);
                Rect artwork = GUILayoutUtility.GetRect(52f, 52f, GUILayout.Width(52f), GUILayout.Height(52f));
                if (icon != null) GUI.DrawTexture(artwork, icon, ScaleMode.ScaleToFit);
                using (new EditorGUILayout.VerticalScope())
                {
                    GUILayout.Space(4f);
                    EditorGUILayout.LabelField(PlayerSettings.productName, EditorStyles.boldLabel);
                    EditorGUILayout.LabelField("Bản phát hành Windows 64-bit", EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.Space(10f);
            EditorGUILayout.LabelField("Thư mục chứa các bản xuất", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.SelectableLabel(outputParent, EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                using (new EditorGUI.DisabledScope(exporting))
                {
                    if (GUILayout.Button("Chọn thư mục", GUILayout.Width(106f)))
                    {
                        string directory = Directory.Exists(outputParent) ? outputParent : AuroraWindowsExporter.ProjectRoot;
                        string selected = EditorUtility.OpenFolderPanel("Chọn thư mục chứa các bản xuất", directory, string.Empty);
                        if (!string.IsNullOrEmpty(selected)) outputParent = selected;
                    }
                }
            }

            EditorGUILayout.Space(7f);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(exporting || BuildPipeline.isBuildingPlayer ||
                    EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button("Xuất game", GUILayout.Height(32f))) ScheduleExport();
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(lastExport) || !Directory.Exists(lastExport)))
                {
                    if (GUILayout.Button("Mở bản xuất", GUILayout.Height(32f), GUILayout.Width(106f)))
                        EditorUtility.RevealInFinder(lastExport);
                }
            }
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, statusType);
        }

        private void ScheduleExport()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            exporting = true;
            status = "Đang xuất game Windows…";
            statusType = MessageType.Info;
            string parent = outputParent;
            EditorApplication.delayCall += () => RunExport(parent);
        }

        private void RunExport(string parent)
        {
            string folder = null;
            try
            {
                BuildReport report = AuroraWindowsExporter.Build(parent, out folder);
                if (report.summary.result != BuildResult.Succeeded)
                {
                    TryRemoveEmptyDirectory(folder);
                    status = report.summary.result == BuildResult.Cancelled ? "Đã hủy xuất game." : "Xuất game thất bại. Xem chi tiết trong Console của Unity.";
                    statusType = report.summary.result == BuildResult.Cancelled ? MessageType.Info : MessageType.Error;
                    return;
                }

                lastExport = folder;
                status = "Đã xuất " + AuroraWindowsExporter.ExecutableName + ".";
                statusType = MessageType.Info;
            }
            catch (Exception error)
            {
                TryRemoveEmptyDirectory(folder);
                status = error.Message;
                statusType = MessageType.Error;
                Debug.LogException(error);
            }
            finally
            {
                exporting = false;
                if (this != null) Repaint();
            }
        }

        private static void TryRemoveEmptyDirectory(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            try
            {
                if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder, false);
            }
            catch { }
        }
    }
}
