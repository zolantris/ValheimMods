using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Prefabs;

namespace ValheimRAFT.Tests;

[TestFixture]
[NonParallelizable]
public class LoadValheimRaftAssetsTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private static readonly FieldInfo CachedPtrField =
    AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr");
  private static AssetBundle? _raftBundle;
  private static AssetBundle? _coreBundle;
  private static AssetBundle? _toolsBundle;
  private static bool _coreReturnsNull;
  private static bool _toolsReturnsNull;

  private static readonly HashSet<string> MissingOnRaft = new(StringComparer.OrdinalIgnoreCase)
  {
    "anchor_rope.prefab",
    "rope_ladder.prefab",
    "dirt_floor.prefab",
    "pirate_skull_uncompressed.png",
    "stag.png"
  };

  private static readonly HashSet<string> PresentOnCore = new(StringComparer.OrdinalIgnoreCase)
  {
    "dirt_floor.prefab",
    "pirate_skull_uncompressed.png",
    "stag.png"
  };

  private static readonly HashSet<string> PresentOnTools = new(StringComparer.OrdinalIgnoreCase)
  {
    "anchor_rope.prefab",
    "rope_ladder.prefab"
  };

  private static T CreateFakeUnityObject<T>() where T : UnityEngine.Object
  {
    var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    CachedPtrField.SetValue(obj, new IntPtr(1));
    return obj;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.loadraftassets.{Guid.NewGuid():N}");
    AssetBundleRegistry.Reset();

    _coreReturnsNull = false;
    _toolsReturnsNull = false;
    _raftBundle = CreateFakeUnityObject<AssetBundle>();
    _coreBundle = CreateFakeUnityObject<AssetBundle>();
    _toolsBundle = CreateFakeUnityObject<AssetBundle>();

    var loadAsset = AccessTools.Method(typeof(AssetBundle), "LoadAsset", new[] { typeof(string), typeof(Type) });
    _harmony.Patch(
      loadAsset,
      prefix: new HarmonyMethod(typeof(LoadValheimRaftAssetsTests), nameof(LoadAssetPrefix)),
      transpiler: new HarmonyMethod(typeof(LoadValheimRaftAssetsTests), nameof(StripBody)));
  }

  [TearDown]
  public void TearDown()
  {
    AssetBundleRegistry.Reset();
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private static IEnumerable<CodeInstruction> StripBody(IEnumerable<CodeInstruction> _, MethodBase __)
  {
    yield return new CodeInstruction(OpCodes.Ldnull);
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool LoadAssetPrefix(AssetBundle __instance, string __0, Type __1, ref UnityEngine.Object? __result)
  {
    if (ReferenceEquals(__instance, _raftBundle) && MissingOnRaft.Contains(__0))
    {
      __result = null;
      return false;
    }

    if (ReferenceEquals(__instance, _coreBundle) && (_coreReturnsNull || !PresentOnCore.Contains(__0)))
    {
      __result = null;
      return false;
    }

    if (ReferenceEquals(__instance, _toolsBundle) && (_toolsReturnsNull || !PresentOnTools.Contains(__0)))
    {
      __result = null;
      return false;
    }

    if (__1 == typeof(GameObject))
    {
      __result = new GameObject(__0);
    }
    else
    {
      var asset = (UnityEngine.Object)RuntimeHelpers.GetUninitializedObject(__1);
      CachedPtrField.SetValue(asset, new IntPtr(1));
      __result = asset;
    }

    return false;
  }

  [Test]
  public void Init_HandlesNullAndCrossBundleResolution()
  {
    Assert.DoesNotThrow(() => LoadValheimRaftAssets.Instance.Init(null!));

    AssetBundleRegistry.RegisterBundle("valheim-vehicles-core", _coreBundle!);
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", _toolsBundle!);
    LoadValheimRaftAssets.Instance.Init(_raftBundle!);

    Assert.Multiple(() =>
    {
      Assert.That(LoadValheimRaftAssets.editPanel != null, Is.True);
      Assert.That(LoadValheimRaftAssets.editTexturePanel != null, Is.True);
      Assert.That(LoadValheimRaftAssets.sailTexture != null, Is.True);
      Assert.That(LoadValheimRaftAssets.boardingRampAsset != null, Is.True);
      Assert.That(LoadValheimRaftAssets.sailMat != null, Is.True);
      Assert.That(LoadValheimRaftAssets.logoPirateSkull != null, Is.True);
      Assert.That(LoadValheimRaftAssets.logoStag != null, Is.True);
      Assert.That(LoadValheimRaftAssets.dirtFloor != null, Is.True);
      Assert.That(LoadValheimRaftAssets.anchor_rope != null, Is.True);
      Assert.That(LoadValheimRaftAssets.ropeLadder != null, Is.True);
    });
  }

  [Test]
  public void Init_FallsBackToRaftBundleWhenSplitBundlesUnregisteredOrMissingAsset()
  {
    // Unregistered split bundles fall back to _raftBundle (null for MissingOnRaft).
    LoadValheimRaftAssets.Instance.Init(_raftBundle!);
    Assert.Multiple(() =>
    {
      Assert.That(LoadValheimRaftAssets.editPanel != null, Is.True);
      Assert.That(LoadValheimRaftAssets.logoPirateSkull == null, Is.True);
      Assert.That(LoadValheimRaftAssets.logoStag == null, Is.True);
      Assert.That(LoadValheimRaftAssets.dirtFloor == null, Is.True);
      Assert.That(LoadValheimRaftAssets.anchor_rope == null, Is.True);
      Assert.That(LoadValheimRaftAssets.ropeLadder == null, Is.True);
    });

    // Registered split bundles returning null also fall back to _raftBundle cleanly.
    _coreReturnsNull = true;
    _toolsReturnsNull = true;
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-core", _coreBundle!);
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", _toolsBundle!);
    LoadValheimRaftAssets.Instance.Init(_raftBundle!);

    Assert.Multiple(() =>
    {
      Assert.That(LoadValheimRaftAssets.logoPirateSkull == null, Is.True);
      Assert.That(LoadValheimRaftAssets.logoStag == null, Is.True);
      Assert.That(LoadValheimRaftAssets.dirtFloor == null, Is.True);
      Assert.That(LoadValheimRaftAssets.anchor_rope == null, Is.True);
      Assert.That(LoadValheimRaftAssets.ropeLadder == null, Is.True);
    });
  }
}