using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Builds non-overlapping split AssetBundles using Unity's built-in BuildPipeline.BuildAssetBundles:
///   Pass 1: Deduplicated vehicle-suite bundles (core, shaders, raft, land, cannons, logistics,
///           rails, tools, underwater, plus any other selected non-power bundles).
///   Pass 2: Standalone self-contained <c>power-system</c> bundle with ZERO external
///           bundle dependencies so <c>PowerSystem</c> works completely without <c>VehicleCore</c>.
/// </summary>
public static class SplitAssetBundleBuilder
{
    public const string DefaultOutputDirectory = "AssetBundle";
    public const string PowerBundleName = "power-system";
    public const string SuiteBundlePrefix = "valheim-vehicles-";

    public static bool IsSuiteBundle(string bundleName)
    {
        return !string.IsNullOrWhiteSpace(bundleName) &&
               (bundleName.StartsWith(SuiteBundlePrefix, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(bundleName, PowerBundleName, StringComparison.OrdinalIgnoreCase));
    }
    public const BuildTarget DefaultBuildTarget = BuildTarget.StandaloneWindows64;
    public const BuildAssetBundleOptions DefaultBuildOptions =
        BuildAssetBundleOptions.ChunkBasedCompression |
        BuildAssetBundleOptions.DeterministicAssetBundle;

    private static readonly HashSet<string> UnsupportedExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cs",
            ".js",
            ".boo",
            ".asmdef",
            ".asmref",
            ".cginc",
            ".hlsl",
            ".glslinc",
            ".dll",
            ".mdb",
            ".pdb",
            ".rsp",
            ".unity",
            ".md",
            ".txt"
        };

    public static readonly string[] StandalonePowerSharedAssets =
    {
        "Assets/ValheimVehicles/Prefabs/mechanism_activator_plate.prefab",
        "Assets/ValheimVehicles/VFX/EitrTransferBeam/M_EitrTransferBeam.mat",
        "Assets/ValheimVehicles/VFX/EitrTransferBeam/S_EitrTransferBeam.shader",
        "Assets/ValheimVehicles/Material/debug_line_material.mat",
        "Assets/ValheimVehicles/ExternalAssets/LightningBolt/lightning_bolt_material_animated_additive.mat",
        "Assets/ValheimVehicles/vehicle_icons.spriteatlasv2"
    };

    public static string ResolveDefaultOutputDirectory()
    {
        return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", DefaultOutputDirectory));
    }

    public static bool IsUnsupportedAssetPath(string assetPath)
    {
        if (string.IsNullOrWhiteSpace(assetPath))
        {
            return false;
        }

        var ext = Path.GetExtension(assetPath);
        return !string.IsNullOrEmpty(ext) && UnsupportedExtensions.Contains(ext);
    }

    public static List<string> FindInvalidAssetsInBundles(IEnumerable<string> bundleNames)
    {
        var invalid = new List<string>();
        if (bundleNames == null)
        {
            return invalid;
        }

        foreach (var bundleName in bundleNames)
        {
            if (string.IsNullOrWhiteSpace(bundleName))
            {
                continue;
            }

            var paths = AssetDatabase.GetAssetPathsFromAssetBundle(bundleName);
            if (paths == null)
            {
                continue;
            }

            foreach (var assetPath in paths)
            {
                if (IsUnsupportedAssetPath(assetPath))
                {
                    invalid.Add(bundleName + " -> " + assetPath);
                }
            }
        }

        invalid.Sort(StringComparer.OrdinalIgnoreCase);
        return invalid;
    }

    public static int ClearInvalidBundleLabels()
    {
        var allBundles = AssetDatabase.GetAllAssetBundleNames() ?? Array.Empty<string>();
        var cleared = 0;

        foreach (var bundleName in allBundles)
        {
            var paths = AssetDatabase.GetAssetPathsFromAssetBundle(bundleName);
            if (paths == null)
            {
                continue;
            }

            foreach (var assetPath in paths)
            {
                if (!IsUnsupportedAssetPath(assetPath))
                {
                    continue;
                }

                var importer = AssetImporter.GetAtPath(assetPath);
                if (importer != null && !string.IsNullOrEmpty(importer.assetBundleName))
                {
                    importer.assetBundleName = string.Empty;
                    importer.assetBundleVariant = string.Empty;
                    importer.SaveAndReimport();
                    cleared++;
                    Debug.Log("[SplitAssetBundleBuilder] Cleared invalid bundle label from '" + assetPath + "'.");
                }
            }
        }

        if (cleared > 0)
        {
            AssetDatabase.RemoveUnusedAssetBundleNames();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        return cleared;
    }

    public static bool AssignAssetsToBundle(
        string bundleName,
        IEnumerable<string> assetPaths,
        out int assignedCount,
        out List<string> skipped)
    {
        assignedCount = 0;
        skipped = new List<string>();

        if (string.IsNullOrWhiteSpace(bundleName) || assetPaths == null)
        {
            return false;
        }

        var normalizedBundle = bundleName.Trim().ToLowerInvariant();
        var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPath in assetPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath) || !uniquePaths.Add(rawPath))
            {
                continue;
            }

            if (AssetDatabase.IsValidFolder(rawPath))
            {
                skipped.Add(rawPath + " (folder - drop individual assets instead)");
                continue;
            }

            if (IsUnsupportedAssetPath(rawPath))
            {
                skipped.Add(rawPath + " (unsupported asset type)");
                continue;
            }

            var importer = AssetImporter.GetAtPath(rawPath);
            if (importer == null)
            {
                skipped.Add(rawPath + " (no AssetImporter)");
                continue;
            }

            if (string.Equals(importer.assetBundleName, normalizedBundle, StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrEmpty(importer.assetBundleVariant))
            {
                continue;
            }

            importer.assetBundleName = normalizedBundle;
            importer.assetBundleVariant = string.Empty;
            importer.SaveAndReimport();
            assignedCount++;
            Debug.Log("[SplitAssetBundleBuilder] Assigned '" + rawPath + "' -> '" + normalizedBundle + "'.");
        }

        if (assignedCount > 0)
        {
            AssetDatabase.RemoveUnusedAssetBundleNames();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        return assignedCount > 0;
    }

    public static bool RemoveAssetFromBundle(string assetPath)
    {
        if (string.IsNullOrWhiteSpace(assetPath))
        {
            return false;
        }

        var importer = AssetImporter.GetAtPath(assetPath);
        if (importer == null || string.IsNullOrEmpty(importer.assetBundleName))
        {
            return false;
        }

        var previousBundle = importer.assetBundleName;
        importer.assetBundleName = string.Empty;
        importer.assetBundleVariant = string.Empty;
        importer.SaveAndReimport();
        AssetDatabase.RemoveUnusedAssetBundleNames();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        Debug.Log("[SplitAssetBundleBuilder] Removed '" + assetPath + "' from '" + previousBundle + "'.");
        return true;
    }

    /// <summary>
    /// Batchmode CLI entrypoint invoked via:
    /// -batchmode -nographics -quit -executeMethod SplitAssetBundleBuilder.BuildAllFromCli
    /// </summary>
    public static void BuildAllFromCli()
    {
        var outputDir = ResolveOutputDirectoryFromArgs(Environment.GetCommandLineArgs());
        var allBundles = AssetDatabase.GetAllAssetBundleNames() ?? Array.Empty<string>();
        var suiteBundles = allBundles
            .Where(SplitAssetBundleBuilder.IsSuiteBundle)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        string summary;
        var success = BuildBundles(
            outputDir,
            suiteBundles,
            DefaultBuildTarget,
            DefaultBuildOptions,
            buildPowerStandalone: true,
            isBatchMode: true,
            summary: out summary);

        if (!success)
        {
            EditorApplication.Exit(1);
        }
    }

    private static string ResolveOutputDirectoryFromArgs(string[] args)
    {
        if (args == null)
        {
            return ResolveDefaultOutputDirectory();
        }

        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "-outputDir", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(args[i + 1]))
            {
                return args[i + 1];
            }
        }

        return ResolveDefaultOutputDirectory();
    }

    public static bool BuildBundles(
        string outputDirectory,
        IReadOnlyCollection<string> selectedBundleNames,
        BuildTarget target,
        BuildAssetBundleOptions options,
        bool buildPowerStandalone,
        bool isBatchMode,
        out string summary)
    {
        var stopwatch = Stopwatch.StartNew();
        var sb = new StringBuilder();
        var fullOutputDir = Path.GetFullPath(string.IsNullOrWhiteSpace(outputDirectory)
            ? ResolveDefaultOutputDirectory()
            : outputDirectory);
        var powerTempDir = Path.Combine(fullOutputDir, "power_standalone_tmp");

        try
        {
            Directory.CreateDirectory(fullOutputDir);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            if (selectedBundleNames == null || selectedBundleNames.Count == 0)
            {
                summary = "No bundles selected.";
                Debug.LogError("[SplitAssetBundleBuilder] " + summary);
                return false;
            }

            var orderedSelected = selectedBundleNames
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var invalidAssets = FindInvalidAssetsInBundles(orderedSelected);
            if (invalidAssets.Count > 0)
            {
                stopwatch.Stop();
                sb.AppendLine("Build aborted: " + invalidAssets.Count + " unsupported asset(s) found in selected bundles:");
                foreach (var entry in invalidAssets)
                {
                    sb.AppendLine("  - " + entry);
                }

                summary = sb.ToString().TrimEnd();
                Debug.LogError("[SplitAssetBundleBuilder] " + summary);
                return false;
            }

            var includePower = orderedSelected.Any(n => string.Equals(n, PowerBundleName, StringComparison.OrdinalIgnoreCase));
            var runPowerPass2 = buildPowerStandalone && includePower;

            var pass1Builds = new List<AssetBundleBuild>();
            foreach (var bundleName in orderedSelected)
            {
                if (runPowerPass2 && string.Equals(bundleName, PowerBundleName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var assetPaths = AssetDatabase.GetAssetPathsFromAssetBundle(bundleName);
                if (assetPaths == null || assetPaths.Length == 0)
                {
                    Debug.LogWarning("[SplitAssetBundleBuilder] Skipping empty bundle '" + bundleName + "'.");
                    continue;
                }

                pass1Builds.Add(new AssetBundleBuild
                {
                    assetBundleName = bundleName,
                    assetNames = assetPaths
                });
            }

            var builtCount = 0;

            if (pass1Builds.Count > 0)
            {
                Debug.Log(
                    "[SplitAssetBundleBuilder] Pass 1: Building " + pass1Builds.Count +
                    " deduplicated AssetBundle(s) to '" + fullOutputDir +
                    "' (target=" + target + ", options=" + options + ", batchMode=" + isBatchMode + ")...");

                var suiteManifest = BuildPipeline.BuildAssetBundles(
                    fullOutputDir,
                    pass1Builds.ToArray(),
                    options,
                    target);

                if (suiteManifest == null)
                {
                    stopwatch.Stop();
                    summary = "Pass 1 BuildPipeline.BuildAssetBundles returned null manifest after " +
                              stopwatch.Elapsed.TotalSeconds.ToString("F2") + "s. Check Console for details.";
                    Debug.LogError("[SplitAssetBundleBuilder] " + summary);
                    return false;
                }

                var builtSuiteBundles = suiteManifest.GetAllAssetBundles() ?? Array.Empty<string>();
                sb.AppendLine("Pass 1 (deduplicated): " + builtSuiteBundles.Length + " bundle(s)");
                foreach (var bundle in builtSuiteBundles.OrderBy(b => b, StringComparer.OrdinalIgnoreCase))
                {
                    var deps = suiteManifest.GetAllDependencies(bundle) ?? Array.Empty<string>();
                    var directDeps = suiteManifest.GetDirectDependencies(bundle) ?? Array.Empty<string>();
                    var directText = directDeps.Length > 0 ? string.Join(", ", directDeps) : "none";
                    var size = FormatFileSize(Path.Combine(fullOutputDir, bundle));
                    var line = "  - " + bundle + " (" + size + ", deps: " + deps.Length + ", direct: [" + directText + "])";
                    sb.AppendLine(line);
                    Debug.Log("[SplitAssetBundleBuilder]" + line);
                }

                builtCount += builtSuiteBundles.Length;
            }

            if (runPowerPass2)
            {
                var powerAssetSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var labeledPowerAssets = AssetDatabase.GetAssetPathsFromAssetBundle(PowerBundleName) ?? Array.Empty<string>();
                foreach (var assetPath in labeledPowerAssets)
                {
                    if (!string.IsNullOrWhiteSpace(assetPath) && !IsUnsupportedAssetPath(assetPath))
                    {
                        powerAssetSet.Add(assetPath);
                    }
                }

                foreach (var sharedPath in StandalonePowerSharedAssets)
                {
                    if (File.Exists(sharedPath) || AssetDatabase.LoadMainAssetAtPath(sharedPath) != null)
                    {
                        powerAssetSet.Add(sharedPath);
                    }
                    else
                    {
                        Debug.LogWarning("[SplitAssetBundleBuilder] Standalone power shared asset not found: '" + sharedPath + "'.");
                    }
                }

                if (powerAssetSet.Count == 0)
                {
                    stopwatch.Stop();
                    summary = "Pass 2 found zero assets for '" + PowerBundleName + "'.";
                    Debug.LogError("[SplitAssetBundleBuilder] " + summary);
                    return false;
                }

                if (Directory.Exists(powerTempDir))
                {
                    Directory.Delete(powerTempDir, recursive: true);
                }

                Directory.CreateDirectory(powerTempDir);

                var powerBuild = new AssetBundleBuild
                {
                    assetBundleName = PowerBundleName,
                    assetNames = powerAssetSet.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray()
                };

                Debug.Log(
                    "[SplitAssetBundleBuilder] Pass 2: Building standalone '" + PowerBundleName + "' (" +
                    powerBuild.assetNames.Length + " explicit assets) to temp dir '" + powerTempDir + "'...");

                var powerManifest = BuildPipeline.BuildAssetBundles(
                    powerTempDir,
                    new[] { powerBuild },
                    options,
                    target);

                if (powerManifest == null)
                {
                    stopwatch.Stop();
                    summary = "Pass 2 returned null manifest after " +
                              stopwatch.Elapsed.TotalSeconds.ToString("F2") + "s. Check Console for details.";
                    Debug.LogError("[SplitAssetBundleBuilder] " + summary);
                    return false;
                }

                var powerDeps = powerManifest.GetAllDependencies(PowerBundleName) ?? Array.Empty<string>();
                if (powerDeps.Length > 0)
                {
                    stopwatch.Stop();
                    summary = "Standalone '" + PowerBundleName + "' unexpectedly has external dependencies: " +
                              string.Join(", ", powerDeps);
                    Debug.LogError("[SplitAssetBundleBuilder] " + summary);
                    return false;
                }

                var srcPowerBundle = Path.Combine(powerTempDir, PowerBundleName);
                var srcPowerManifest = srcPowerBundle + ".manifest";
                if (!File.Exists(srcPowerBundle) || !File.Exists(srcPowerManifest))
                {
                    stopwatch.Stop();
                    summary = "Pass 2 output missing at '" + srcPowerBundle + "'.";
                    Debug.LogError("[SplitAssetBundleBuilder] " + summary);
                    return false;
                }

                var dstPowerBundle = Path.Combine(fullOutputDir, PowerBundleName);
                File.Copy(srcPowerBundle, dstPowerBundle, overwrite: true);
                File.Copy(srcPowerManifest, dstPowerBundle + ".manifest", overwrite: true);

                var powerSize = FormatFileSize(dstPowerBundle);
                sb.AppendLine("Pass 2 (standalone):");
                sb.AppendLine("  - " + PowerBundleName + " (" + powerSize + ", deps: 0, explicit assets: " + powerBuild.assetNames.Length + ")");
                builtCount++;
            }

            stopwatch.Stop();
            var header = "Built " + builtCount + " bundle(s) in " + stopwatch.Elapsed.TotalSeconds.ToString("F2") +
                         "s -> " + fullOutputDir;
            summary = header + "\n" + sb.ToString().TrimEnd();
            Debug.Log("[SplitAssetBundleBuilder] " + header);
            return builtCount > 0;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            Debug.LogException(ex);
            summary = "Build failed after " + stopwatch.Elapsed.TotalSeconds.ToString("F2") + "s: " + ex.Message;
            Debug.LogError("[SplitAssetBundleBuilder] " + summary);
            return false;
        }
        finally
        {
            try
            {
                if (Directory.Exists(powerTempDir))
                {
                    Directory.Delete(powerTempDir, recursive: true);
                }
            }
            catch (Exception cleanupEx)
            {
                Debug.LogWarning("[SplitAssetBundleBuilder] Could not remove temp dir '" + powerTempDir + "': " + cleanupEx.Message);
            }
        }
    }

    private static string FormatFileSize(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return "missing";
        }

        var bytes = new FileInfo(filePath).Length;
        if (bytes >= 1024L * 1024L)
        {
            return (bytes / (1024.0 * 1024.0)).ToString("F2") + " MB";
        }

        return (bytes / 1024.0).ToString("F1") + " KB";
    }
}

public class SplitAssetBundleBuilderWindow : EditorWindow
{
    private const string PrefOutputDir = "VV_SplitBundleBuilder_OutputDir";
    private const string PrefCompression = "VV_SplitBundleBuilder_Compression";
    private const string PrefDeterministic = "VV_SplitBundleBuilder_Deterministic";
    private const string PrefPowerStandalone = "VV_SplitBundleBuilder_PowerStandalone";

    private enum CompressionMode
    {
        LZ4 = 0,
        Uncompressed = 1,
        LZMA = 2
    }

    private string _outputDir;
    private CompressionMode _compression = CompressionMode.LZ4;
    private bool _deterministic = true;
    private bool _buildPowerStandalone = true;

    private string[] _bundleNames = Array.Empty<string>();
    private readonly Dictionary<string, string[]> _bundleAssets = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _bundleInvalidCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _selectedBundles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private struct LogEntry
    {
        public LogType Type;
        public string Message;
        public string StackTrace;
    }

    private string _activeBundle = string.Empty;
    private string _assetSearch = string.Empty;
    private Vector2 _bundlesScroll;
    private Vector2 _assetsScroll;
    private Vector2 _statusScroll;
    private Vector2 _logScroll;

    private readonly List<LogEntry> _runLogs = new List<LogEntry>();
    private bool _isCapturingLogs;
    private bool _errorsAndWarningsOnly;
    private bool _includeStackTraces = true;
    private string _cachedLogText = string.Empty;
    private string _copyFeedback = string.Empty;

    private string _lastStatus = "Ready. Inspect bundles below, then click Build Selected Bundles.";
    private MessageType _lastStatusType = MessageType.Info;

    [MenuItem("Tools/ValheimVehicles/Split AssetBundle Builder")]
    [MenuItem("Window/ValheimVehicles/Split AssetBundle Builder")]
    public static void ShowWindow()
    {
        var window = GetWindow<SplitAssetBundleBuilderWindow>("Split AssetBundle Builder");
        window.minSize = new Vector2(760, 620);
        window.Show();
    }

    private void OnEnable()
    {
        _outputDir = EditorPrefs.GetString(PrefOutputDir, SplitAssetBundleBuilder.ResolveDefaultOutputDirectory());
        _compression = (CompressionMode)EditorPrefs.GetInt(PrefCompression, (int)CompressionMode.LZ4);
        _deterministic = EditorPrefs.GetBool(PrefDeterministic, true);
        _buildPowerStandalone = EditorPrefs.GetBool(PrefPowerStandalone, true);
        RefreshBundles(resetSelection: true);
    }

    private void OnDisable()
    {
        Application.logMessageReceived -= OnLogMessageReceived;
        _isCapturingLogs = false;
    }

    private void OnSelectionChange()
    {
        Repaint();
    }

    private void OnLogMessageReceived(string condition, string stackTrace, LogType type)
    {
        if (!_isCapturingLogs)
        {
            return;
        }

        _runLogs.Add(new LogEntry
        {
            Type = type,
            Message = condition ?? string.Empty,
            StackTrace = stackTrace ?? string.Empty
        });
    }

    private void RebuildCachedLogText()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < _runLogs.Count; i++)
        {
            var entry = _runLogs[i];
            var isIssue = entry.Type == LogType.Error ||
                          entry.Type == LogType.Assert ||
                          entry.Type == LogType.Exception;
            if (_errorsAndWarningsOnly && !isIssue && entry.Type != LogType.Warning)
            {
                continue;
            }

            string tag;
            switch (entry.Type)
            {
                case LogType.Error:
                    tag = "[Error]";
                    break;
                case LogType.Assert:
                    tag = "[Assert]";
                    break;
                case LogType.Exception:
                    tag = "[Exception]";
                    break;
                case LogType.Warning:
                    tag = "[Warning]";
                    break;
                default:
                    tag = "[Log]";
                    break;
            }

            sb.Append(tag).Append(' ').AppendLine(entry.Message);
            if (_includeStackTraces && isIssue && !string.IsNullOrWhiteSpace(entry.StackTrace))
            {
                sb.AppendLine(entry.StackTrace.TrimEnd());
            }
        }

        if (_runLogs.Count == 0 && !string.IsNullOrEmpty(_lastStatus))
        {
            sb.AppendLine(_lastStatus);
        }

        _cachedLogText = sb.ToString().TrimEnd();
    }

    private void SavePrefs()
    {
        EditorPrefs.SetString(PrefOutputDir, _outputDir ?? string.Empty);
        EditorPrefs.SetInt(PrefCompression, (int)_compression);
        EditorPrefs.SetBool(PrefDeterministic, _deterministic);
        EditorPrefs.SetBool(PrefPowerStandalone, _buildPowerStandalone);
    }

    private void RefreshBundles(bool resetSelection)
    {
        var allBundles = (AssetDatabase.GetAllAssetBundleNames() ?? Array.Empty<string>())
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        _bundleNames = allBundles;
        _bundleAssets.Clear();
        _bundleInvalidCounts.Clear();

        foreach (var bundle in _bundleNames)
        {
            var assets = (AssetDatabase.GetAssetPathsFromAssetBundle(bundle) ?? Array.Empty<string>())
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            _bundleAssets[bundle] = assets;

            var invalidCount = 0;
            for (var i = 0; i < assets.Length; i++)
            {
                if (SplitAssetBundleBuilder.IsUnsupportedAssetPath(assets[i]))
                {
                    invalidCount++;
                }
            }

            _bundleInvalidCounts[bundle] = invalidCount;
        }

        if (resetSelection)
        {
            SelectValheimVehiclesOnly();
        }
        else
        {
            _selectedBundles.RemoveWhere(b => !_bundleAssets.ContainsKey(b));
        }

        if (string.IsNullOrEmpty(_activeBundle) || !_bundleAssets.ContainsKey(_activeBundle))
        {
            _activeBundle = _bundleNames.FirstOrDefault(SplitAssetBundleBuilder.IsSuiteBundle)
                            ?? _bundleNames.FirstOrDefault()
                            ?? string.Empty;
        }

        Repaint();
    }

    private void SelectValheimVehiclesOnly()
    {
        _selectedBundles.Clear();
        foreach (var bundle in _bundleNames)
        {
            if (SplitAssetBundleBuilder.IsSuiteBundle(bundle))
            {
                _selectedBundles.Add(bundle);
            }
        }
    }

    private BuildAssetBundleOptions GetBuildOptions()
    {
        BuildAssetBundleOptions opts = BuildAssetBundleOptions.None;
        if (_compression == CompressionMode.LZ4)
        {
            opts |= BuildAssetBundleOptions.ChunkBasedCompression;
        }
        else if (_compression == CompressionMode.Uncompressed)
        {
            opts |= BuildAssetBundleOptions.UncompressedAssetBundle;
        }

        if (_deterministic)
        {
            opts |= BuildAssetBundleOptions.DeterministicAssetBundle;
        }

        return opts;
    }

    private void OnGUI()
    {
        DrawToolbar();
        DrawSettings();
        DrawValidationBanner();

        EditorGUILayout.Space(4);
        using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))
        {
            DrawBundleListPane();
            DrawAssetDetailsPane();
        }

        EditorGUILayout.Space(6);
        DrawActionBar();
    }

    private void DrawToolbar()
    {
        using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
        {
            if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(64)))
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                RefreshBundles(resetSelection: false);
            }

            if (GUILayout.Button("Open AssetBundle Browser", EditorStyles.toolbarButton, GUILayout.Width(170)))
            {
                if (!EditorApplication.ExecuteMenuItem("Window/AssetBundle Browser"))
                {
                    _lastStatus = "Could not open 'Window/AssetBundle Browser'. Verify com.unity.assetbundlebrowser is installed.";
                    _lastStatusType = MessageType.Warning;
                }
            }

            if (GUILayout.Button("Open Output Folder", EditorStyles.toolbarButton, GUILayout.Width(130)))
            {
                var full = Path.GetFullPath(string.IsNullOrWhiteSpace(_outputDir)
                    ? SplitAssetBundleBuilder.ResolveDefaultOutputDirectory()
                    : _outputDir);
                Directory.CreateDirectory(full);
                EditorUtility.RevealInFinder(full);
            }

            GUILayout.FlexibleSpace();
            GUILayout.Label("Target: " + SplitAssetBundleBuilder.DefaultBuildTarget, EditorStyles.miniLabel);
        }
    }

    private void DrawSettings()
    {
        EditorGUI.BeginChangeCheck();

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                _outputDir = EditorGUILayout.TextField("Output Folder", _outputDir);
                if (GUILayout.Button("...", GUILayout.Width(28)))
                {
                    var selected = EditorUtility.OpenFolderPanel("Select AssetBundle Output Folder", _outputDir, "");
                    if (!string.IsNullOrEmpty(selected))
                    {
                        _outputDir = selected;
                    }
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _compression = (CompressionMode)EditorGUILayout.EnumPopup("Compression", _compression, GUILayout.MaxWidth(280));
                GUILayout.Space(12);
                _deterministic = EditorGUILayout.ToggleLeft("Deterministic", _deterministic, GUILayout.Width(105));
                GUILayout.Space(12);
                _buildPowerStandalone = EditorGUILayout.ToggleLeft(
                    "Build " + SplitAssetBundleBuilder.PowerBundleName + " Standalone (0 external deps)",
                    _buildPowerStandalone);
            }
        }

        if (EditorGUI.EndChangeCheck())
        {
            SavePrefs();
        }
    }

    private void DrawValidationBanner()
    {
        var invalidInSelected = SplitAssetBundleBuilder.FindInvalidAssetsInBundles(_selectedBundles);
        if (invalidInSelected.Count == 0)
        {
            return;
        }

        using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.HelpBox(
                invalidInSelected.Count + " unsupported asset(s) (e.g. .cs scripts) are labeled in selected bundles. " +
                "Unity refuses to build bundles containing script assets.",
                MessageType.Error);

            if (GUILayout.Button("Clear Invalid\nLabels", GUILayout.Width(105), GUILayout.Height(38)))
            {
                var cleared = SplitAssetBundleBuilder.ClearInvalidBundleLabels();
                RefreshBundles(resetSelection: false);
                _lastStatus = "Cleared invalid AssetBundle label(s) from " + cleared + " asset(s).";
                _lastStatusType = MessageType.Info;
            }
        }
    }

    private void DrawBundleListPane()
    {
        using (new EditorGUILayout.VerticalScope("box", GUILayout.Width(285), GUILayout.ExpandHeight(true)))
        {
            EditorGUILayout.LabelField("Bundles (" + _selectedBundles.Count + " / " + _bundleNames.Length + " selected)", EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("ValheimVehicles Only", EditorStyles.miniButton))
                {
                    SelectValheimVehiclesOnly();
                }

                if (GUILayout.Button("All", EditorStyles.miniButton, GUILayout.Width(38)))
                {
                    foreach (var b in _bundleNames)
                    {
                        _selectedBundles.Add(b);
                    }
                }

                if (GUILayout.Button("None", EditorStyles.miniButton, GUILayout.Width(44)))
                {
                    _selectedBundles.Clear();
                }
            }

            EditorGUILayout.Space(4);
            _bundlesScroll = EditorGUILayout.BeginScrollView(_bundlesScroll);

            foreach (var bundle in _bundleNames)
            {
                var isActive = string.Equals(_activeBundle, bundle, StringComparison.OrdinalIgnoreCase);
                var prevBg = GUI.backgroundColor;
                if (isActive)
                {
                    GUI.backgroundColor = new Color(0.55f, 0.78f, 1f, 0.9f);
                }

                Rect bundleRowRect;
                using (var rowScope = new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    bundleRowRect = rowScope.rect;
                    GUI.backgroundColor = prevBg;

                    var isSelected = _selectedBundles.Contains(bundle);
                    var nextSelected = EditorGUILayout.Toggle(isSelected, GUILayout.Width(16));
                    if (nextSelected != isSelected)
                    {
                        if (nextSelected)
                        {
                            _selectedBundles.Add(bundle);
                        }
                        else
                        {
                            _selectedBundles.Remove(bundle);
                        }
                    }

                    var assets = _bundleAssets.TryGetValue(bundle, out var list) ? list : Array.Empty<string>();
                    var invalidCount = _bundleInvalidCounts.TryGetValue(bundle, out var inv) ? inv : 0;

                    var label = bundle + " (" + assets.Length + ")";
                    if (_buildPowerStandalone && string.Equals(bundle, SplitAssetBundleBuilder.PowerBundleName, StringComparison.OrdinalIgnoreCase))
                    {
                        label += " [Standalone]";
                    }

                    var style = isActive ? EditorStyles.boldLabel : EditorStyles.label;
                    if (GUILayout.Button(label, style))
                    {
                        _activeBundle = bundle;
                    }

                    if (invalidCount > 0)
                    {
                        var prevColor = GUI.contentColor;
                        GUI.contentColor = new Color(1f, 0.35f, 0.35f);
                        GUILayout.Label("[! " + invalidCount + "]", EditorStyles.miniBoldLabel, GUILayout.Width(34));
                        GUI.contentColor = prevColor;
                    }
                }

                HandleAssetDrop(bundleRowRect, bundle);

                GUI.backgroundColor = prevBg;
            }

            EditorGUILayout.EndScrollView();
        }
    }

    private void DrawAssetDetailsPane()
    {
        Rect detailsRect;
        string pendingRemovalPath = null;

        using (var paneScope = new EditorGUILayout.VerticalScope("box", GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
        {
            detailsRect = paneScope.rect;

            if (string.IsNullOrEmpty(_activeBundle) || !_bundleAssets.TryGetValue(_activeBundle, out var assets))
            {
                EditorGUILayout.LabelField("Select a bundle on the left to inspect its included assets.", EditorStyles.centeredGreyMiniLabel);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Included Assets: " + _activeBundle + " (" + assets.Length + ")", EditorStyles.boldLabel);

                var selectedPaths = GetSelectedProjectAssetPaths();
                using (new EditorGUI.DisabledScope(selectedPaths.Count == 0))
                {
                    var addLabel = selectedPaths.Count > 0
                        ? "+ Add Selected (" + selectedPaths.Count + ")"
                        : "+ Add Selected";
                    if (GUILayout.Button(addLabel, EditorStyles.miniButton, GUILayout.Width(135)))
                    {
                        AssignAssetPathsToBundle(_activeBundle, selectedPaths);
                        GUIUtility.ExitGUI();
                    }
                }
            }

            var dropBoxRect = GUILayoutUtility.GetRect(0f, 26f, GUILayout.ExpandWidth(true));
            GUI.Box(dropBoxRect, "Drag & drop prefabs or assets here to assign to '" + _activeBundle + "'", EditorStyles.helpBox);

            using (new EditorGUILayout.HorizontalScope())
            {
                _assetSearch = EditorGUILayout.TextField("Filter", _assetSearch);
                if (!string.IsNullOrEmpty(_assetSearch) && GUILayout.Button("X", GUILayout.Width(22)))
                {
                    _assetSearch = string.Empty;
                    GUI.FocusControl(null);
                }
            }

            EditorGUILayout.Space(4);
            _assetsScroll = EditorGUILayout.BeginScrollView(_assetsScroll);

            var filter = _assetSearch == null ? string.Empty : _assetSearch.Trim();
            for (var i = 0; i < assets.Length; i++)
            {
                var assetPath = assets[i];
                if (!string.IsNullOrEmpty(filter) && assetPath.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                if (DrawAssetRow(assetPath, SplitAssetBundleBuilder.IsUnsupportedAssetPath(assetPath), null, allowRemove: true))
                {
                    pendingRemovalPath = assetPath;
                }
            }

            if (_buildPowerStandalone &&
                string.Equals(_activeBundle, SplitAssetBundleBuilder.PowerBundleName, StringComparison.OrdinalIgnoreCase))
            {
                EditorGUILayout.Space(10);
                EditorGUILayout.LabelField(
                    "Pass 2 Standalone Shared Assets (0 external deps)",
                    EditorStyles.boldLabel);

                foreach (var sharedPath in SplitAssetBundleBuilder.StandalonePowerSharedAssets)
                {
                    var exists = File.Exists(sharedPath) || AssetDatabase.LoadMainAssetAtPath(sharedPath) != null;
                    DrawAssetRow(sharedPath, !exists, exists ? "OK" : "MISSING", allowRemove: false);
                }
            }

            EditorGUILayout.EndScrollView();
        }

        if (!string.IsNullOrEmpty(pendingRemovalPath))
        {
            if (SplitAssetBundleBuilder.RemoveAssetFromBundle(pendingRemovalPath))
            {
                _lastStatus = "Removed '" + pendingRemovalPath + "' from '" + _activeBundle + "'.";
                _lastStatusType = MessageType.Info;
                RefreshBundles(resetSelection: false);
            }
        }

        if (!string.IsNullOrEmpty(_activeBundle))
        {
            HandleAssetDrop(detailsRect, _activeBundle);
        }
    }

    private static List<string> GetSelectedProjectAssetPaths()
    {
        var paths = new List<string>();
        var objects = Selection.objects;
        if (objects == null)
        {
            return paths;
        }

        for (var i = 0; i < objects.Length; i++)
        {
            var path = AssetDatabase.GetAssetPath(objects[i]);
            if (!string.IsNullOrEmpty(path))
            {
                paths.Add(path);
            }
        }

        return paths;
    }

    private void HandleAssetDrop(Rect dropArea, string targetBundle)
    {
        var evt = Event.current;
        if (evt == null || string.IsNullOrEmpty(targetBundle) || !dropArea.Contains(evt.mousePosition))
        {
            return;
        }

        if (evt.type != EventType.DragUpdated && evt.type != EventType.DragPerform)
        {
            return;
        }

        var droppedPaths = ExtractDraggedAssetPaths();
        if (droppedPaths.Count == 0)
        {
            return;
        }

        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        if (evt.type == EventType.DragPerform)
        {
            DragAndDrop.AcceptDrag();
            _activeBundle = targetBundle;
            AssignAssetPathsToBundle(targetBundle, droppedPaths);
        }

        evt.Use();
    }

    private static List<string> ExtractDraggedAssetPaths()
    {
        var paths = new List<string>();

        var draggedObjects = DragAndDrop.objectReferences;
        if (draggedObjects != null)
        {
            for (var i = 0; i < draggedObjects.Length; i++)
            {
                var path = AssetDatabase.GetAssetPath(draggedObjects[i]);
                if (!string.IsNullOrEmpty(path))
                {
                    paths.Add(path);
                }
            }
        }

        if (paths.Count == 0 && DragAndDrop.paths != null)
        {
            for (var i = 0; i < DragAndDrop.paths.Length; i++)
            {
                var path = DragAndDrop.paths[i];
                if (!string.IsNullOrEmpty(path) && path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(path);
                }
            }
        }

        return paths;
    }

    private void AssignAssetPathsToBundle(string targetBundle, IEnumerable<string> assetPaths)
    {
        int assignedCount;
        List<string> skipped;
        SplitAssetBundleBuilder.AssignAssetsToBundle(targetBundle, assetPaths, out assignedCount, out skipped);

        var sb = new StringBuilder();
        if (assignedCount > 0)
        {
            sb.Append("Assigned ").Append(assignedCount).Append(" asset(s) to '").Append(targetBundle).Append("'.");
        }
        else
        {
            sb.Append("No new assets assigned to '").Append(targetBundle).Append("'.");
        }

        if (skipped.Count > 0)
        {
            sb.Append(" Skipped ").Append(skipped.Count).Append(": ").Append(string.Join(", ", skipped));
            _lastStatusType = assignedCount > 0 ? MessageType.Warning : MessageType.Error;
        }
        else
        {
            _lastStatusType = MessageType.Info;
        }

        _lastStatus = sb.ToString();
        RefreshBundles(resetSelection: false);
    }

    private static bool DrawAssetRow(string assetPath, bool highlightRed, string badge, bool allowRemove)
    {
        var icon = AssetDatabase.GetCachedIcon(assetPath);
        var prevColor = GUI.contentColor;
        var removeClicked = false;

        if (highlightRed)
        {
            GUI.contentColor = new Color(1f, 0.35f, 0.35f);
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            var content = new GUIContent(" " + assetPath, icon, assetPath);
            if (GUILayout.Button(content, EditorStyles.label, GUILayout.Height(18), GUILayout.ExpandWidth(true)))
            {
                var obj = AssetDatabase.LoadMainAssetAtPath(assetPath);
                if (obj != null)
                {
                    EditorGUIUtility.PingObject(obj);
                    Selection.activeObject = obj;
                }
            }

            if (!string.IsNullOrEmpty(badge))
            {
                GUILayout.Label(badge, EditorStyles.miniBoldLabel, GUILayout.Width(58));
            }
            else if (highlightRed)
            {
                GUILayout.Label("INVALID", EditorStyles.miniBoldLabel, GUILayout.Width(58));
            }

            if (allowRemove)
            {
                GUI.contentColor = prevColor;
                if (GUILayout.Button(new GUIContent("-", "Remove from bundle"), EditorStyles.miniButton, GUILayout.Width(22), GUILayout.Height(18)))
                {
                    removeClicked = true;
                }
            }
        }

        GUI.contentColor = prevColor;
        return removeClicked;
    }

    private void DrawActionBar()
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(_selectedBundles.Count == 0))
            {
                if (GUILayout.Button("Build Selected Bundles (" + _selectedBundles.Count + ")", GUILayout.Height(34)))
                {
                    var toBuild = _selectedBundles.ToArray();
                    var outputDir = _outputDir;
                    var options = GetBuildOptions();
                    var standalone = _buildPowerStandalone;

                    EditorApplication.delayCall += () =>
                    {
                        _runLogs.Clear();
                        _copyFeedback = string.Empty;
                        _isCapturingLogs = true;
                        Application.logMessageReceived += OnLogMessageReceived;

                        string summary;
                        bool ok;
                        try
                        {
                            ok = SplitAssetBundleBuilder.BuildBundles(
                                outputDir,
                                toBuild,
                                SplitAssetBundleBuilder.DefaultBuildTarget,
                                options,
                                standalone,
                                isBatchMode: false,
                                summary: out summary);
                        }
                        finally
                        {
                            _isCapturingLogs = false;
                            Application.logMessageReceived -= OnLogMessageReceived;
                        }

                        _lastStatus = summary;
                        _lastStatusType = ok ? MessageType.Info : MessageType.Error;
                        RebuildCachedLogText();
                        _logScroll = Vector2.zero;
                        RefreshBundles(resetSelection: false);
                        Repaint();
                    };
                }
            }
        }

        _statusScroll = EditorGUILayout.BeginScrollView(_statusScroll, GUILayout.Height(90));
        EditorGUILayout.HelpBox(_lastStatus, _lastStatusType);
        EditorGUILayout.EndScrollView();

        DrawRunConsoleLogBox();
    }

    private void DrawRunConsoleLogBox()
    {
        using (new EditorGUILayout.VerticalScope("box"))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Run Console Log (" + _runLogs.Count + " entries)", EditorStyles.boldLabel);

                EditorGUI.BeginChangeCheck();
                _errorsAndWarningsOnly = EditorGUILayout.ToggleLeft("Errors/Warnings Only", _errorsAndWarningsOnly, GUILayout.Width(145));
                _includeStackTraces = EditorGUILayout.ToggleLeft("Stack Traces", _includeStackTraces, GUILayout.Width(95));
                if (EditorGUI.EndChangeCheck())
                {
                    RebuildCachedLogText();
                }

                if (GUILayout.Button("Copy Log", GUILayout.Width(76)))
                {
                    EditorGUIUtility.systemCopyBuffer = _cachedLogText ?? string.Empty;
                    _copyFeedback = "Copied " + (_cachedLogText == null ? 0 : _cachedLogText.Length) + " chars";
                }

                if (GUILayout.Button("Clear", GUILayout.Width(52)))
                {
                    _runLogs.Clear();
                    _cachedLogText = string.Empty;
                    _copyFeedback = string.Empty;
                }
            }

            if (!string.IsNullOrEmpty(_copyFeedback))
            {
                EditorGUILayout.LabelField(_copyFeedback, EditorStyles.miniLabel);
            }

            var logStyle = new GUIStyle(EditorStyles.textArea)
            {
                wordWrap = false
            };

            _logScroll = EditorGUILayout.BeginScrollView(_logScroll, GUILayout.Height(140));
            EditorGUILayout.TextArea(_cachedLogText ?? string.Empty, logStyle, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }
    }
}
