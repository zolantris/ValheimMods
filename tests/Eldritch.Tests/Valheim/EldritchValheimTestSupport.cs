using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using Eldritch.Core;
using Eldritch.Core.Nav;
using Eldritch.Valheim;
using HarmonyLib;
using NUnity;
using UnityEngine;
using UnityEngine.U2D;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Valheim;

internal sealed class EldritchValheimTestScope : IDisposable
{
  private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo BoundKeysField =
    AccessTools.Field(typeof(BepInExConfigUtils), "BoundKeys")!;

  private static readonly FieldInfo PathfindingShimField =
    AccessTools.Field(typeof(Eldritch.Core.Nav.Pathfinding), "_shim")!;

  private static readonly string[] ConfigEntryFieldNames =
  {
    nameof(EldritchBepinExXenoDroneConfig.Enabled),
    nameof(EldritchBepinExXenoDroneConfig.XenoHealth),
    nameof(EldritchBepinExXenoDroneConfig.attackDamageTailAcid),
    nameof(EldritchBepinExXenoDroneConfig.attackDamageTailPierce),
    nameof(EldritchBepinExXenoDroneConfig.attackDamageTailSlash),
    nameof(EldritchBepinExXenoDroneConfig.attackDamageArmsAcid),
    nameof(EldritchBepinExXenoDroneConfig.attackDamageArmsPierce),
    nameof(EldritchBepinExXenoDroneConfig.attackDamageArmsSlash),
#if DEBUG
    nameof(EldritchBepinExXenoDroneConfig.attackDamageMouthPierce),
#endif
    nameof(EldritchBepinExXenoDroneConfig.attackDamageBloodAcid),
    nameof(EldritchBepinExXenoDroneConfig.XenoHealthMultiplier),
    nameof(EldritchBepinExXenoDroneConfig.IsTameable),
    nameof(EldritchBepinExXenoDroneConfig.Speed),
    nameof(EldritchBepinExXenoDroneConfig.XenoSwimSpeed),
    nameof(EldritchBepinExXenoDroneConfig.RunSpeed),
    nameof(EldritchBepinExXenoDroneConfig.XenoSpawnConfig),
    nameof(EldritchBepinExXenoDroneConfig.BiomeSpawn),
    nameof(EldritchBepinExXenoDroneConfig.BiomesAlwaysSpawn),
    nameof(EldritchBepinExXenoDroneConfig.GlobalKeysConditionalSpawn),
    nameof(EldritchBepinExXenoDroneConfig.SpawnChance),
    nameof(EldritchBepinExXenoDroneConfig.MinGroupSize),
    nameof(EldritchBepinExXenoDroneConfig.MaxGroupSize),
    nameof(EldritchBepinExXenoDroneConfig.SpawnInterval),
    nameof(EldritchBepinExXenoDroneConfig.SpawnAtDay),
    nameof(EldritchBepinExXenoDroneConfig.SpawnAtNight),
    nameof(EldritchBepinExXenoDroneConfig.MaxAltitude),
    nameof(EldritchBepinExXenoDroneConfig.MinAltitude),
    nameof(EldritchBepinExXenoDroneConfig.HuntPlayer),
    nameof(EldritchBepinExXenoDroneConfig.MaxLevel)
  };

  private readonly List<string> _tempFiles = new();
  private readonly HashSet<string> _prevBoundKeys;
  private readonly Dictionary<string, object?> _prevConfigFields = new();
  private readonly object? _prevPathfindingShim;
  private readonly AssetBundle _prevRegistryAssetBundle;
  private readonly SpriteAtlas _prevRegistrySprites;
  private readonly Jotunn.Configs.SpawnConfig _prevGlobalSpawnConfig;
  private readonly Jotunn.Configs.SpawnConfig _prevNoModSpawnConfig;
  private readonly HitData.DamageTypes _prevArmDamage;
  private readonly HitData.DamageTypes _prevBloodDamage;
  private readonly HitData.DamageTypes _prevTailDamage;
  private readonly Heightmap.Biome _prevDefaultAlwaysBiomes;
  private readonly Heightmap.Biome _prevDefaultAfterKeyBiomes;
  private readonly bool _prevSkipAiMovement;
  private readonly bool _prevSkipUpdateAi;
  private readonly bool _prevUseNavAttack;
  private readonly bool _prevUseNavHunt;
  private readonly bool _prevUseNavHuntCharge;
  private readonly float _prevPushForce;
  private readonly bool _prevShouldSkipSyncOnBind;

  public UnityTestHarness Unity { get; }
  public UnityRenderingHarnessModule Rendering { get; }
  public Harmony Harmony { get; }

  private static Harmony? _staticGuardHarmony;

  public static void EnsureServerSyncStaticGuard()
  {
    if (_staticGuardHarmony != null) return;
    _staticGuardHarmony = new Harmony("zolantris.eldritch.tests.serversync_guard");
    var skip = new HarmonyMethod(typeof(EldritchValheimTestScope), nameof(SkipStaticGuard));
    var csType = typeof(ServerSync.ConfigSync);
    var vcType = csType.Assembly.GetType("ServerSync.VersionCheck");
    TryPatchGuard(vcType?.TypeInitializer, skip);
    TryPatchGuard(csType.TypeInitializer, skip);
    TryPatchGuard(AccessTools.Constructor(csType, new[] { typeof(string) }),
      new HarmonyMethod(typeof(EldritchValheimTestScope), nameof(StubConfigSyncCtor)));
    TryPatchGuard(AccessTools.PropertySetter(csType, nameof(ServerSync.ConfigSync.IsLocked)),
      new HarmonyMethod(typeof(EldritchValheimTestScope), nameof(SetConfigSyncIsLocked)));
    TryPatchGuard(AccessTools.PropertyGetter(csType, nameof(ServerSync.ConfigSync.IsLocked)),
      new HarmonyMethod(typeof(EldritchValheimTestScope), nameof(GetConfigSyncIsLocked)));

    // Guard Jotunn manager static constructors that invoke HarmonyX-only PatchAll(Type).
    TryPatchGuard(typeof(Jotunn.Managers.PrefabManager).TypeInitializer, skip);
    TryPatchGuard(typeof(Jotunn.Managers.PieceManager).TypeInitializer, skip);
    TryPatchGuard(typeof(Jotunn.Managers.CreatureManager).TypeInitializer, skip);
    TryPatchGuard(typeof(Jotunn.Managers.ItemManager).TypeInitializer, skip);
    TryPatchGuard(typeof(Jotunn.Managers.GUIManager).TypeInitializer, skip);
  }

  private static void TryPatchGuard(MethodBase? target, HarmonyMethod prefix)
  {
    if (target == null || _staticGuardHarmony == null) return;
    try { _staticGuardHarmony.Patch(target, prefix: prefix); }
    catch { /* already initialized or patched */ }
  }

  private static readonly Dictionary<object, bool> ConfigSyncLockedValues = new();

  private static bool SkipStaticGuard() => false;

  private static bool StubConfigSyncCtor(ServerSync.ConfigSync __instance, string __0)
  {
    ValheimMods.TestKit.ServerSyncTestHelper.InitializeHeadlessFields(__instance, __0);
    return false;
  }

  private static bool SetConfigSyncIsLocked(object __instance, bool value)
  {
    ConfigSyncLockedValues[__instance] = value;
    return false;
  }

  private static bool GetConfigSyncIsLocked(object __instance, ref bool __result)
  {
    __result = ConfigSyncLockedValues.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool PatchCloneSingleWithParent(UnityEngine.Object data, Transform parent, bool worldPositionStays, ref UnityEngine.Object? __result)
  {
    if (data is GameObject src)
    {
      var clone = CloneGameObject(src, parent);
      __result = clone;
      return false;
    }
    __result = null;
    return false;
  }

  private static GameObject CloneGameObject(GameObject src, Transform? parent)
  {
    var clone = new GameObject(src.name + "(Clone)");
    if (parent != null)
    {
      clone.transform.SetParent(parent, false);
    }
    clone.transform.localPosition = src.transform.localPosition;
    clone.transform.localRotation = src.transform.localRotation;
    clone.transform.localScale = src.transform.localScale;
    clone.SetActive(src.activeSelf);

    foreach (var comp in src.GetComponents<Component>())
    {
      if (comp == null || comp is Transform) continue;
      clone.AddComponent(comp.GetType());
    }

    for (var i = 0; i < src.transform.childCount; i++)
    {
      CloneGameObject(src.transform.GetChild(i).gameObject, clone.transform);
    }

    return clone;
  }

  public EldritchValheimTestScope(string harmonyId)
  {
    EnsureServerSyncStaticGuard();
    Rendering = new UnityRenderingHarnessModule();
    Unity = new UnityTestHarness().UseModule(Rendering);
    Harmony = new Harmony(harmonyId);

    var cloneWithParent = AccessTools.Method(
      typeof(UnityEngine.Object),
      "Internal_CloneSingleWithParent",
      new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) });
    if (cloneWithParent != null)
    {
      PatchStrip(cloneWithParent, new HarmonyMethod(typeof(EldritchValheimTestScope), nameof(PatchCloneSingleWithParent)));
    }

    var boundKeys = (HashSet<string>)BoundKeysField.GetValue(null)!;
    _prevBoundKeys = new HashSet<string>(boundKeys, boundKeys.Comparer);
    RemoveXenoConfigKeys(boundKeys);

    foreach (var name in ConfigEntryFieldNames)
    {
      var field = typeof(EldritchBepinExXenoDroneConfig).GetField(name, AnyStatic)!;
      _prevConfigFields[name] = field.GetValue(null);
    }

    _prevShouldSkipSyncOnBind = BepInExBaseConfig<EldritchBepinExXenoDroneConfig>.ShouldSkipSyncOnBind;
    _prevPathfindingShim = PathfindingShimField.GetValue(null);

    _prevRegistryAssetBundle = EldritchPrefabRegistry.assetBundle;
    _prevRegistrySprites = EldritchPrefabRegistry.Sprites;
    _prevGlobalSpawnConfig = EldritchPrefabRegistry.xenoGlobalModifierSpawnConfig;
    _prevNoModSpawnConfig = EldritchPrefabRegistry.xenoNoModifierSpawnConfig;
    _prevArmDamage = EldritchPrefabRegistry.XenoDroneArmDamage;
    _prevBloodDamage = EldritchPrefabRegistry.XenoDroneBloodDamage;
    _prevTailDamage = EldritchPrefabRegistry.XenoDroneTailDamage;
    _prevDefaultAlwaysBiomes = EldritchPrefabRegistry.DefaultAlwaysSpawnInBiomes;
    _prevDefaultAfterKeyBiomes = EldritchPrefabRegistry.DefaultBiomesAfterGlobalKey;

    _prevSkipAiMovement = XenoDrone_MonsterAI.ShouldSkipAiMovement;
    _prevSkipUpdateAi = XenoDrone_MonsterAI.ShouldSkipUpdateAI;
    _prevUseNavAttack = XenoDrone_MonsterAI.ShouldUseNavigationOnAttack;
    _prevUseNavHunt = XenoDrone_MonsterAI.ShouldUseNavigationOnHunt;
    _prevUseNavHuntCharge = XenoDrone_MonsterAI.ShouldUseNavigationOnHuntChargeAttack;
    _prevPushForce = XenoDrone_MonsterAI.pushForce;
  }

  public ConfigFile CreateTempConfigFile()
  {
    var path = Path.Combine(Path.GetTempPath(), $"eldritch-test-{Guid.NewGuid():N}.cfg");
    _tempFiles.Add(path);
    return new ConfigFile(path, saveOnInit: false);
  }

  public ConfigFile BindFreshXenoConfig()
  {
    ClearXenoBoundKeys();
    var config = CreateTempConfigFile();
    EldritchBepinExXenoDroneConfig.BindConfig(config, null!);
    return config;
  }

  public void ClearXenoBoundKeys()
  {
    var boundKeys = (HashSet<string>)BoundKeysField.GetValue(null)!;
    RemoveXenoConfigKeys(boundKeys);
  }

  private static void RemoveXenoConfigKeys(HashSet<string> boundKeys)
  {
    boundKeys.RemoveWhere(k =>
      k.StartsWith(EldritchBepinExXenoDroneConfig.sectionKey_spawnConfig + ".", StringComparison.Ordinal) ||
      k.StartsWith(EldritchBepinExXenoDroneConfig.sectionKey_characterConfig + ".", StringComparison.Ordinal));
  }

  public static T CreateUninitialized<T>() where T : class
  {
    return (T)FormatterServices.GetUninitializedObject(typeof(T));
  }

  public static void SetAutoProperty<TTarget>(TTarget target, string propertyName, object? value)
  {
    var backing = AccessTools.Field(typeof(TTarget), $"<{propertyName}>k__BackingField")
                  ?? AccessTools.Field(target!.GetType(), $"<{propertyName}>k__BackingField");
    if (backing == null)
    {
      throw new InvalidOperationException($"Backing field for property '{propertyName}' not found on {typeof(TTarget).Name}.");
    }
    backing.SetValue(target, value);
  }

  public static void SetField(object target, string fieldName, object? value)
  {
    var field = AccessTools.Field(target.GetType(), fieldName);
    if (field == null)
    {
      throw new InvalidOperationException($"Field '{fieldName}' not found on {target.GetType().Name}.");
    }
    field.SetValue(target, value);
  }

  public static T? GetField<T>(object target, string fieldName)
  {
    var field = AccessTools.Field(target.GetType(), fieldName);
    if (field == null)
    {
      throw new InvalidOperationException($"Field '{fieldName}' not found on {target.GetType().Name}.");
    }
    return (T?)field.GetValue(target);
  }

  private static int _nextFakePtr = 0x10000;

  public static void MarkNativeAlive(UnityEngine.Object obj)
  {
    var cachedPtrField = AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr");
    cachedPtrField?.SetValue(obj, new IntPtr(System.Threading.Interlocked.Increment(ref _nextFakePtr)));
  }

  public static Type AnimatorType =>
    AccessTools.TypeByName("UnityEngine.Animator")
    ?? throw new InvalidOperationException("UnityEngine.Animator type could not be loaded.");

  public static Type AvatarIKGoalType =>
    AccessTools.TypeByName("UnityEngine.AvatarIKGoal")
    ?? throw new InvalidOperationException("UnityEngine.AvatarIKGoal type could not be loaded.");

  public void PatchStrip(MethodBase? target, HarmonyMethod prefix)
  {
    if (target == null) return;
    Harmony.Patch(
      target,
      prefix: prefix,
      transpiler: new HarmonyMethod(typeof(EldritchValheimTestScope), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    System.Reflection.Emit.ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        var local = il.DeclareLocal(mi.ReturnType);
        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldloca, local);
        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Initobj, mi.ReturnType);
        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldloc, local);
      }
      else
      {
        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ret);
  }

  public static void ResetPatchController()
  {
    var field = AccessTools.Field(typeof(PatchController), "_harmonyInstance");
    if (field?.GetValue(null) is Harmony harmony)
    {
      harmony.UnpatchAll(harmony.Id);
      field.SetValue(null, null);
    }
  }

  public void Dispose()
  {
    Harmony.UnpatchAll(Harmony.Id);

    foreach (var kvp in _prevConfigFields)
    {
      var field = typeof(EldritchBepinExXenoDroneConfig).GetField(kvp.Key, AnyStatic)!;
      field.SetValue(null, kvp.Value);
    }

    var boundKeys = (HashSet<string>)BoundKeysField.GetValue(null)!;
    boundKeys.Clear();
    foreach (var key in _prevBoundKeys)
    {
      boundKeys.Add(key);
    }

    BepInExBaseConfig<EldritchBepinExXenoDroneConfig>.ShouldSkipSyncOnBind = _prevShouldSkipSyncOnBind;
    PathfindingShimField.SetValue(null, _prevPathfindingShim);

    EldritchPrefabRegistry.assetBundle = _prevRegistryAssetBundle;
    EldritchPrefabRegistry.Sprites = _prevRegistrySprites;
    EldritchPrefabRegistry.xenoGlobalModifierSpawnConfig = _prevGlobalSpawnConfig;
    EldritchPrefabRegistry.xenoNoModifierSpawnConfig = _prevNoModSpawnConfig;
    EldritchPrefabRegistry.XenoDroneArmDamage = _prevArmDamage;
    EldritchPrefabRegistry.XenoDroneBloodDamage = _prevBloodDamage;
    EldritchPrefabRegistry.XenoDroneTailDamage = _prevTailDamage;
    EldritchPrefabRegistry.DefaultAlwaysSpawnInBiomes = _prevDefaultAlwaysBiomes;
    EldritchPrefabRegistry.DefaultBiomesAfterGlobalKey = _prevDefaultAfterKeyBiomes;

    XenoDrone_MonsterAI.ShouldSkipAiMovement = _prevSkipAiMovement;
    XenoDrone_MonsterAI.ShouldSkipUpdateAI = _prevSkipUpdateAi;
    XenoDrone_MonsterAI.ShouldUseNavigationOnAttack = _prevUseNavAttack;
    XenoDrone_MonsterAI.ShouldUseNavigationOnHunt = _prevUseNavHunt;
    XenoDrone_MonsterAI.ShouldUseNavigationOnHuntChargeAttack = _prevUseNavHuntCharge;
    XenoDrone_MonsterAI.pushForce = _prevPushForce;

    foreach (var file in _tempFiles)
    {
      try
      {
        if (File.Exists(file)) File.Delete(file);
      }
      catch
      {
        // Best-effort temp cleanup.
      }
    }

    Unity.Dispose();
  }
}
