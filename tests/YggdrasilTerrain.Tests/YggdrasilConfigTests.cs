using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using YggdrasilTerrain.Config;
using Zolantris.ModUtils;

namespace YggdrasilTerrain.Tests;

[TestFixture]
[NonParallelizable]
public class YggdrasilConfigTests
{
  private const string HarmonyId = "com.yggdrasilterrain.tests.config";
  private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo BoundKeysField =
    AccessTools.Field(typeof(BepInExConfigUtils), "BoundKeys")!;
  private static readonly FieldInfo BranchInstanceField =
    AccessTools.Field(typeof(YggdrasilBranch), "_branchInstance")!;
  private static readonly FieldInfo OriginalBranchLayerField =
    AccessTools.Field(typeof(YggdrasilBranch), "_originalBranchLayer")!;
  private static readonly FieldInfo DefaultCollisionMaskField =
    AccessTools.Field(typeof(YggdrasilConfig), "DefaultCollisionMask")!;

  private static readonly string[] ConfigBackingFieldNames =
  {
    "<Config>k__BackingField",
    "<AllowCollisionsOnYggdrasilBranch>k__BackingField",
    "<BranchCollisionLayerMask>k__BackingField",
    "<BranchLayer>k__BackingField",
    "<Debug>k__BackingField",
    "<OverridesSectionEnabled>k__BackingField"
  };

  private static readonly List<string> LoggedErrors = new();
  private static readonly List<string> LoggedDebugs = new();
  private static readonly Dictionary<MeshCollider, bool> MeshColliderConvex = new();
  private static readonly Dictionary<MeshCollider, Mesh?> MeshColliderSharedMeshes = new();
  private static readonly Dictionary<MeshFilter, Mesh?> MeshFilterSharedMeshes = new();
  private static readonly Dictionary<Collider, LayerMask> ColliderIncludeLayers = new();

  private UnityTestHarness _unity = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private Harmony _harmony = null!;
  private readonly List<string> _tempFiles = new();

  private HashSet<string> _prevBoundKeys = null!;
  private List<string> _prevCollisionLayerNames = null!;
  private Dictionary<string, object?> _prevConfigFields = null!;
  private object? _prevBranchInstance;
  private object? _prevOriginalBranchLayer;
  private ConfigEntry<bool>? _boundAllowCollisionsEntry;

  [SetUp]
  public void SetUp()
  {
    LoggedErrors.Clear();
    LoggedDebugs.Clear();
    MeshColliderConvex.Clear();
    MeshColliderSharedMeshes.Clear();
    MeshFilterSharedMeshes.Clear();
    ColliderIncludeLayers.Clear();

    _rendering = new UnityRenderingHarnessModule();
    _unity = new UnityTestHarness().UseModule(_rendering);

    // Ensure YggdrasilConfig static constructor runs under NUnity so LayerMask calls are intercepted.
    _prevCollisionLayerNames = new List<string>(YggdrasilConfig.collisionLayerNames);
    _prevConfigFields = new Dictionary<string, object?>(StringComparer.Ordinal);
    foreach (var fieldName in ConfigBackingFieldNames)
    {
      var field = typeof(YggdrasilConfig).GetField(fieldName, AnyStatic)!;
      _prevConfigFields[fieldName] = field.GetValue(null);
    }

    var boundKeys = (HashSet<string>)BoundKeysField.GetValue(null)!;
    _prevBoundKeys = new HashSet<string>(boundKeys, boundKeys.Comparer);
    boundKeys.Remove("Main.AllowCollisionsOnYggdrasilBranch");
    boundKeys.Remove("Main.Debug");
    boundKeys.Remove("Layers.LayerOverridesEnabled");
    boundKeys.Remove("Layers.BranchCollisionLayerMask");
    boundKeys.Remove("Layers.BranchLayer");

    _prevBranchInstance = BranchInstanceField.GetValue(null);
    _prevOriginalBranchLayer = OriginalBranchLayerField.GetValue(null);
    BranchInstanceField.SetValue(null, null);
    OriginalBranchLayerField.SetValue(null, null);
    _boundAllowCollisionsEntry = null;

    _harmony = new Harmony(HarmonyId);
    PatchJotunnLoggerMethod("LogError", nameof(CaptureLogError));
    PatchJotunnLoggerMethod("LogDebug", nameof(CaptureLogDebug));
    PatchUnityPhysicsAndMeshStubs();
  }

  [TearDown]
  public void TearDown()
  {
    if (_boundAllowCollisionsEntry != null)
    {
      _boundAllowCollisionsEntry.SettingChanged -= YggdrasilBranch.OnBranchCollisionChange!;
      _boundAllowCollisionsEntry = null;
    }

    _harmony.UnpatchAll(_harmony.Id);

    var boundKeys = (HashSet<string>)BoundKeysField.GetValue(null)!;
    boundKeys.Clear();
    foreach (var key in _prevBoundKeys)
    {
      boundKeys.Add(key);
    }

    YggdrasilConfig.collisionLayerNames.Clear();
    YggdrasilConfig.collisionLayerNames.AddRange(_prevCollisionLayerNames);

    foreach (var kvp in _prevConfigFields)
    {
      var field = typeof(YggdrasilConfig).GetField(kvp.Key, AnyStatic)!;
      field.SetValue(null, kvp.Value);
    }

    BranchInstanceField.SetValue(null, _prevBranchInstance);
    OriginalBranchLayerField.SetValue(null, _prevOriginalBranchLayer);

    LoggedErrors.Clear();
    LoggedDebugs.Clear();
    MeshColliderConvex.Clear();
    MeshColliderSharedMeshes.Clear();
    MeshFilterSharedMeshes.Clear();
    ColliderIncludeLayers.Clear();

    _unity.Dispose();
    CleanupTempFiles();
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    CleanupTempFiles();
  }

  private void CleanupTempFiles()
  {
    foreach (var path in _tempFiles)
    {
      try
      {
        if (File.Exists(path))
        {
          File.Delete(path);
        }
      }
      catch
      {
        // Best-effort cleanup of temp config files.
      }
    }
    _tempFiles.Clear();
  }

  private string CreateTempConfigPath(string? initialContents = null)
  {
    var path = Path.Combine(
      Path.GetTempPath(),
      $"yggdrasil_config_test_{Guid.NewGuid():N}.cfg");
    _tempFiles.Add(path);
    if (initialContents != null)
    {
      File.WriteAllText(path, initialContents);
    }
    return path;
  }

  private ConfigFile BindTempConfig(string? initialContents = null)
  {
    var path = CreateTempConfigPath(initialContents);
    var config = new ConfigFile(path, saveOnInit: false);
    YggdrasilConfig.BindConfig(config);
    _boundAllowCollisionsEntry = YggdrasilConfig.AllowCollisionsOnYggdrasilBranch;
    return config;
  }

  private void PatchJotunnLoggerMethod(string methodName, string prefixName)
  {
    var target = AccessTools.Method(typeof(Jotunn.Logger), methodName, new[] { typeof(object) });
    if (target == null)
    {
      Assert.Fail($"Could not locate Jotunn.Logger.{methodName}(object).");
    }

    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(YggdrasilConfigTests), prefixName));
  }

  private void PatchUnityPhysicsAndMeshStubs()
  {
    PatchPrefix(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MC_SetConvex));
    PatchPrefix(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MC_GetConvex));
    PatchPrefix(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MC_SetSharedMesh));
    PatchPrefix(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MC_GetSharedMesh));
    PatchPrefix(AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MF_GetSharedMesh));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Col_SetIncludeLayers));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Col_GetIncludeLayers));
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null)
    {
      Assert.Fail($"Could not locate target method for prefix '{prefixName}'.");
    }

    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(YggdrasilConfigTests), prefixName));
  }

  private static bool MC_SetConvex(MeshCollider __instance, bool value)
  {
    MeshColliderConvex[__instance] = value;
    return false;
  }

  private static bool MC_GetConvex(MeshCollider __instance, ref bool __result)
  {
    __result = MeshColliderConvex.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool MC_SetSharedMesh(MeshCollider __instance, Mesh? value)
  {
    MeshColliderSharedMeshes[__instance] = value;
    return false;
  }

  private static bool MC_GetSharedMesh(MeshCollider __instance, ref Mesh? __result)
  {
    __result = MeshColliderSharedMeshes.TryGetValue(__instance, out var m) ? m : null;
    return false;
  }

  private static bool MF_GetSharedMesh(MeshFilter __instance, ref Mesh? __result)
  {
    __result = MeshFilterSharedMeshes.TryGetValue(__instance, out var m) ? m : null;
    return false;
  }

  private static bool Col_SetIncludeLayers(Collider __instance, LayerMask value)
  {
    ColliderIncludeLayers[__instance] = value;
    return false;
  }

  private static bool Col_GetIncludeLayers(Collider __instance, ref LayerMask __result)
  {
    __result = ColliderIncludeLayers.TryGetValue(__instance, out var mask) ? mask : default;
    return false;
  }

  private static bool CaptureLogError(object data)
  {
    LoggedErrors.Add(data?.ToString() ?? string.Empty);
    return false;
  }

  private static bool CaptureLogDebug(object data)
  {
    LoggedDebugs.Add(data?.ToString() ?? string.Empty);
    return false;
  }

  private static int GetDefaultCollisionMask()
  {
    return (int)DefaultCollisionMaskField.GetValue(null)!;
  }

  [Test]
  public void BindConfig_WithFreshConfig_BindsDefaultsAndMetadata()
  {
    var config = BindTempConfig();

    Assert.That(YggdrasilConfig.Config, Is.SameAs(config));
    Assert.That(YggdrasilConfig.AllowCollisionsOnYggdrasilBranch.Value, Is.True);
    Assert.That(YggdrasilConfig.Debug.Value, Is.False);
    Assert.That(YggdrasilConfig.OverridesSectionEnabled.Value, Is.False);
    Assert.That(YggdrasilConfig.BranchCollisionLayerMask.Value, Is.EqualTo(GetDefaultCollisionMask()));
    Assert.That(YggdrasilConfig.BranchLayer.Value, Is.EqualTo(LayerMask.NameToLayer("piece")));

    Assert.That(YggdrasilConfig.AllowCollisionsOnYggdrasilBranch.Definition.Section, Is.EqualTo("Main"));
    Assert.That(YggdrasilConfig.AllowCollisionsOnYggdrasilBranch.Definition.Key, Is.EqualTo("AllowCollisionsOnYggdrasilBranch"));
    Assert.That(YggdrasilConfig.Debug.Definition.Section, Is.EqualTo("Main"));
    Assert.That(YggdrasilConfig.Debug.Definition.Key, Is.EqualTo("Debug"));
    Assert.That(YggdrasilConfig.OverridesSectionEnabled.Definition.Section, Is.EqualTo("Layers"));
    Assert.That(YggdrasilConfig.OverridesSectionEnabled.Definition.Key, Is.EqualTo("LayerOverridesEnabled"));
    Assert.That(YggdrasilConfig.BranchCollisionLayerMask.Definition.Section, Is.EqualTo("Layers"));
    Assert.That(YggdrasilConfig.BranchCollisionLayerMask.Definition.Key, Is.EqualTo("BranchCollisionLayerMask"));
    Assert.That(YggdrasilConfig.BranchLayer.Definition.Section, Is.EqualTo("Layers"));
    Assert.That(YggdrasilConfig.BranchLayer.Definition.Key, Is.EqualTo("BranchLayer"));

    var range = YggdrasilConfig.BranchLayer.Description.AcceptableValues as AcceptableValueRange<int>;
    Assert.That(range, Is.Not.Null);
    Assert.That(range!.MinValue, Is.EqualTo(0));
    Assert.That(range.MaxValue, Is.EqualTo(31));

    Assert.That(YggdrasilConfig.AllowCollisionsOnYggdrasilBranch.Description.Tags, Has.Length.GreaterThan(0));
    var allowAttrs = YggdrasilConfig.AllowCollisionsOnYggdrasilBranch.Description.Tags[0] as ConfigurationManagerAttributes;
    Assert.That(allowAttrs, Is.Not.Null);
    Assert.That(allowAttrs!.IsAdminOnly, Is.True);
    Assert.That(allowAttrs.IsAdvanced, Is.False);

    var branchLayerAttrs = YggdrasilConfig.BranchLayer.Description.Tags[0] as ConfigurationManagerAttributes;
    Assert.That(branchLayerAttrs, Is.Not.Null);
    Assert.That(branchLayerAttrs!.IsAdminOnly, Is.True);
    Assert.That(branchLayerAttrs.IsAdvanced, Is.True);

    Assert.That(LoggedErrors, Is.Empty);
    Assert.That(LoggedDebugs, Is.Empty);
  }

  [Test]
  public void BindConfig_WhenOverridesDisabled_ResetsBranchMaskAndLayerToDefaults()
  {
    const string ini = """
      [Layers]
      LayerOverridesEnabled = false
      BranchCollisionLayerMask = 12345
      BranchLayer = 25
      """;

    BindTempConfig(ini);

    Assert.That(YggdrasilConfig.OverridesSectionEnabled.Value, Is.False);
    Assert.That(YggdrasilConfig.BranchCollisionLayerMask.Value, Is.EqualTo(GetDefaultCollisionMask()));
    Assert.That(YggdrasilConfig.BranchLayer.Value, Is.EqualTo(10));
    Assert.That(LoggedErrors, Is.Empty);
  }

  [Test]
  public void BindConfig_WhenOverridesDisabledWithCustomPieceLayer_UsesMappedLayerIndex()
  {
    _rendering.SetLayerMapping("piece", 21);

    const string ini = """
      [Layers]
      LayerOverridesEnabled = false
      BranchLayer = 5
      """;

    BindTempConfig(ini);

    Assert.That(YggdrasilConfig.BranchLayer.Value, Is.EqualTo(21));
    Assert.That(LoggedErrors, Is.Empty);
  }

  [Test]
  public void BindConfig_WhenOverridesEnabled_PreservesUserOverrides()
  {
    const string ini = """
      [Layers]
      LayerOverridesEnabled = true
      BranchCollisionLayerMask = 12345
      BranchLayer = 25
      """;

    BindTempConfig(ini);

    Assert.That(YggdrasilConfig.OverridesSectionEnabled.Value, Is.True);
    Assert.That(YggdrasilConfig.BranchCollisionLayerMask.Value, Is.EqualTo(12345));
    Assert.That(YggdrasilConfig.BranchLayer.Value, Is.EqualTo(25));
    Assert.That(LoggedErrors, Is.Empty);
  }

  [Test]
  public void BindConfig_WhenDefaultPieceLayerIsMissing_LogsErrorAndFallsBackToLayer10()
  {
    _rendering.SetLayerMapping("piece", -1);

    BindTempConfig();

    Assert.That(LoggedErrors, Has.Count.EqualTo(1));
    Assert.That(LoggedErrors[0], Does.Contain("piece").And.Contain("NameToLayer"));
    Assert.That(YggdrasilConfig.BranchLayer.Value, Is.EqualTo(10));
  }

  [Test]
  public void BindConfig_WhenDefaultPieceLayerIsMissingAndOverridesEnabled_LogsErrorAndPreservesOverride()
  {
    _rendering.SetLayerMapping("piece", -1);

    const string ini = """
      [Layers]
      LayerOverridesEnabled = true
      BranchCollisionLayerMask = 77
      BranchLayer = 22
      """;

    BindTempConfig(ini);

    Assert.That(LoggedErrors, Has.Count.EqualTo(1));
    Assert.That(LoggedErrors[0], Does.Contain("piece"));
    Assert.That(YggdrasilConfig.BranchCollisionLayerMask.Value, Is.EqualTo(77));
    Assert.That(YggdrasilConfig.BranchLayer.Value, Is.EqualTo(22));
  }

  [Test]
  public void BindConfig_WhenDebugEnabled_LogsDiagnosticMessages()
  {
    const string ini = """
      [Main]
      Debug = true
      """;

    BindTempConfig(ini);

    Assert.That(YggdrasilConfig.Debug.Value, Is.True);
    Assert.That(LoggedDebugs, Has.Count.EqualTo(2));
    Assert.That(LoggedDebugs[0], Does.Contain("collisionLayer defaultLayerNames").And.Contain("CollisionMask"));
    Assert.That(LoggedDebugs[1], Does.Contain("BranchLayer NameToLayer").And.Contain("piece"));
  }

  [Test]
  public void BindConfig_WhenAllowCollisionsToggled_InvokesYggdrasilBranchHandler()
  {
    var branchGo = new GameObject("branch")
    {
      layer = 13
    };
    branchGo.AddComponent<MeshFilter>();
    BranchInstanceField.SetValue(null, branchGo);

    const string ini = """
      [Main]
      AllowCollisionsOnYggdrasilBranch = false
      """;

    BindTempConfig(ini);

    // Toggle false -> true: adds MeshCollider and applies BranchLayer.
    Assert.DoesNotThrow(() => YggdrasilConfig.AllowCollisionsOnYggdrasilBranch.Value = true);
    var meshCollider = branchGo.GetComponent<MeshCollider>();
    Assert.That(meshCollider, Is.Not.Null);
    Assert.That(meshCollider.convex, Is.False);
    Assert.That(meshCollider.includeLayers.value, Is.EqualTo(YggdrasilConfig.BranchCollisionLayerMask.Value));
    Assert.That(branchGo.layer, Is.EqualTo(YggdrasilConfig.BranchLayer.Value));

    // Toggle true -> false: restores original layer and destroys MeshCollider.
    Assert.DoesNotThrow(() => YggdrasilConfig.AllowCollisionsOnYggdrasilBranch.Value = false);
    Assert.That(branchGo.layer, Is.EqualTo(13));
    Assert.That(branchGo.GetComponent<MeshCollider>(), Is.Null);
  }
}
