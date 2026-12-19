using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Build.Content;
using UnityEditor.Build.Pipeline;
using UnityEditor.Build.Pipeline.Interfaces;
using UnityEditor.Build.Pipeline.Utilities;
using UnityEditor.SceneManagement;
using UnityEngine;
using BuildCompression = UnityEngine.BuildCompression;
using Debug = UnityEngine.Debug;

namespace QOLUnityFixes.Editor
{
    public class FastAssetBundleBuilderWindow : EditorWindow
    {
        private const string PrefOutputDir = "VV_FastBundleBuilder_OutputDir";
        private const string PrefCopyEnabled = "VV_FastBundleBuilder_CopyEnabled";
        private const string PrefCopyDir = "VV_FastBundleBuilder_CopyDir";
        private const string PrefCompression = "VV_FastBundleBuilder_Compression";
        private const string PrefUseCache = "VV_FastBundleBuilder_UseCache";

        private enum CompressionMode
        {
            LZ4Fast = 0,
            Uncompressed = 1,
            LZ4HC = 2,
            LZMA = 3
        }

        private string _outputDir;
        private bool _copyEnabled;
        private string _copyDir;
        private CompressionMode _compression;
        private bool _useCache;
        private string _lastStatus = "Ready.";
        private MessageType _lastStatusType = MessageType.Info;

        [MenuItem("Tools/ValheimVehicles/Fast AssetBundle Builder")]
        public static void ShowWindow()
        {
            var window = GetWindow<FastAssetBundleBuilderWindow>("Fast Bundle Builder");
            window.minSize = new Vector2(420, 260);
            window.Show();
        }

        private void OnEnable()
        {
            _outputDir = EditorPrefs.GetString(PrefOutputDir, "AssetBundles/StandaloneWindows64");
            _copyEnabled = EditorPrefs.GetBool(PrefCopyEnabled, false);
            _copyDir = EditorPrefs.GetString(PrefCopyDir, string.Empty);
            _compression = (CompressionMode)EditorPrefs.GetInt(PrefCompression, (int)CompressionMode.LZ4Fast);
            _useCache = EditorPrefs.GetBool(PrefUseCache, true);
        }

        private void SavePrefs()
        {
            EditorPrefs.SetString(PrefOutputDir, _outputDir);
            EditorPrefs.SetBool(PrefCopyEnabled, _copyEnabled);
            EditorPrefs.SetString(PrefCopyDir, _copyDir);
            EditorPrefs.SetInt(PrefCompression, (int)_compression);
            EditorPrefs.SetBool(PrefUseCache, _useCache);
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Scriptable Build Pipeline (SBP) AssetBundle Builder", EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            EditorGUI.BeginChangeCheck();

            _compression = (CompressionMode)EditorGUILayout.EnumPopup("Compression", _compression);
            _useCache = EditorGUILayout.Toggle("Use Build Cache", _useCache);

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            _outputDir = EditorGUILayout.TextField("Output Folder", _outputDir);
            if (GUILayout.Button("...", GUILayout.Width(30)))
            {
                var selected = EditorUtility.OpenFolderPanel("Select Output Folder", _outputDir, "");
                if (!string.IsNullOrEmpty(selected))
                    _outputDir = selected;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4);
            _copyEnabled = EditorGUILayout.Toggle("Parallel Copy To Folder", _copyEnabled);
            using (new EditorGUI.DisabledScope(!_copyEnabled))
            {
                EditorGUILayout.BeginHorizontal();
                _copyDir = EditorGUILayout.TextField("Copy Target", _copyDir);
                if (GUILayout.Button("...", GUILayout.Width(30)))
                {
                    var selected = EditorUtility.OpenFolderPanel("Select Copy Target Folder", _copyDir, "");
                    if (!string.IsNullOrEmpty(selected))
                        _copyDir = selected;
                }
                EditorGUILayout.EndHorizontal();
            }

            if (EditorGUI.EndChangeCheck())
                SavePrefs();

            EditorGUILayout.Space(10);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Build AssetBundles", GUILayout.Height(36)))
                    EditorApplication.delayCall += RunBuild;

                if (GUILayout.Button("Open Output", GUILayout.Height(36), GUILayout.Width(100)))
                {
                    var full = Path.GetFullPath(_outputDir);
                    Directory.CreateDirectory(full);
                    EditorUtility.RevealInFinder(full);
                }
            }

            EditorGUILayout.Space(4);
            if (GUILayout.Button("Clear SBP Build Cache", GUILayout.Height(22)))
            {
                BuildCache.PurgeCache(false);
                SetStatus("Purged SBP BuildCache.", MessageType.Info);
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.HelpBox(_lastStatus, _lastStatusType);
        }

        private void RunBuild()
        {
            var totalSw = Stopwatch.StartNew();
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                SetStatus("Build cancelled (unsaved scene changes).", MessageType.Warning);
                return;
            }

            var stepSw = Stopwatch.StartNew();
            AssetDatabase.SaveAssets();
            var saveSec = stepSw.Elapsed.TotalSeconds;

            var fullOutputDir = Path.GetFullPath(_outputDir);
            Directory.CreateDirectory(fullOutputDir);

            stepSw.Restart();
            var builds = ContentBuildInterface.GenerateAssetBundleBuilds();
            var genSec = stepSw.Elapsed.TotalSeconds;
            if (builds == null || builds.Length == 0)
            {
                SetStatus("No AssetBundle labels found in the project.", MessageType.Error);
                return;
            }

            var compression = _compression switch
            {
                CompressionMode.Uncompressed => BuildCompression.Uncompressed,
                CompressionMode.LZ4HC => BuildCompression.LZ4,
                CompressionMode.LZMA => BuildCompression.LZMA,
                _ => BuildCompression.LZ4Runtime
            };

            stepSw.Restart();
            try
            {
                var buildContent = new BundleBuildContent(builds);
                var buildParams = new BundleBuildParameters(
                    BuildTarget.StandaloneWindows64,
                    BuildTargetGroup.Standalone,
                    fullOutputDir)
                {
                    BundleCompression = compression,
                    UseCache = _useCache,
                    WriteLinkXML = false
                };

                var returnCode = ContentPipeline.BuildAssetBundles(buildParams, buildContent, out IBundleBuildResults results);
                var buildSec = stepSw.Elapsed.TotalSeconds;

                if (returnCode != ReturnCode.Success)
                {
                    SetStatus($"Build failed: ReturnCode={returnCode} (save={saveSec:F2}s, gen={genSec:F2}s, build={buildSec:F2}s). See Console.", MessageType.Error);
                    return;
                }

                var bundleCount = results?.BundleInfos?.Count ?? 0;
                WriteManifests(fullOutputDir, builds, results);
                var copyMsg = string.Empty;

                if (_copyEnabled && !string.IsNullOrWhiteSpace(_copyDir))
                {
                    stepSw.Restart();
                    var copied = ParallelCopyChangedFiles(fullOutputDir, Path.GetFullPath(_copyDir));
                    copyMsg = $", copy={stepSw.Elapsed.TotalSeconds:F2}s ({copied} files)";
                }

                totalSw.Stop();
                SetStatus($"Built {bundleCount} bundle(s) ({_compression}) in {totalSw.Elapsed.TotalSeconds:F2}s [save={saveSec:F2}s, gen={genSec:F2}s, build={buildSec:F2}s{copyMsg}].", MessageType.Info);
            }
            catch (Exception ex)
            {
                totalSw.Stop();
                Debug.LogException(ex);
                SetStatus($"Exception after {totalSw.Elapsed.TotalSeconds:F2}s: {ex.Message}", MessageType.Error);
            }
        }

        private static void WriteManifests(string outputDir, AssetBundleBuild[] builds, IBundleBuildResults results)
        {
            if (results?.BundleInfos == null)
                return;

            var assetsByBundle = new System.Collections.Generic.Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in builds)
                assetsByBundle[b.assetBundleName] = b.assetNames ?? Array.Empty<string>();

            foreach (var kvp in results.BundleInfos)
            {
                var bundleName = kvp.Key;
                var info = kvp.Value;
                var manifestPath = Path.Combine(outputDir, bundleName + ".manifest");
                var sb = new StringBuilder();
                sb.AppendLine("ManifestFileVersion: 0");
                sb.AppendLine($"CRC: {info.Crc}");
                sb.AppendLine($"Hash: {info.Hash}");
                sb.AppendLine("Assets:");
                if (assetsByBundle.TryGetValue(bundleName, out var assetNames))
                {
                    foreach (var asset in assetNames)
                        sb.AppendLine($"- {asset}");
                }
                sb.AppendLine("Dependencies:");
                if (info.Dependencies != null)
                {
                    foreach (var dep in info.Dependencies)
                        sb.AppendLine($"- {dep}");
                }
                File.WriteAllText(manifestPath, sb.ToString());
            }
        }

        private static int ParallelCopyChangedFiles(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            var files = Directory.GetFiles(sourceDir, "*", SearchOption.TopDirectoryOnly);
            var copied = new ConcurrentBag<string>();

            Parallel.ForEach(files, srcPath =>
            {
                var fileName = Path.GetFileName(srcPath);
                var dstPath = Path.Combine(targetDir, fileName);

                var srcInfo = new FileInfo(srcPath);
                if (File.Exists(dstPath))
                {
                    var dstInfo = new FileInfo(dstPath);
                    if (dstInfo.Length == srcInfo.Length && dstInfo.LastWriteTimeUtc == srcInfo.LastWriteTimeUtc)
                        return;
                }

                File.Copy(srcPath, dstPath, overwrite: true);
                File.SetLastWriteTimeUtc(dstPath, srcInfo.LastWriteTimeUtc);
                copied.Add(fileName);
            });

            return copied.Count;
        }

        private void SetStatus(string message, MessageType type)
        {
            _lastStatus = message;
            _lastStatusType = type;
            if (type == MessageType.Error)
                Debug.LogError($"[FastAssetBundleBuilder] {message}");
            else
                Debug.Log($"[FastAssetBundleBuilder] {message}");
            Repaint();
        }
    }
}
