using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
[NonParallelizable]
public class DeletionChestPrefabTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  private static PrefabManager? _fakePrefabManager;
  private static readonly Dictionary<string, GameObject> RegisteredSourcePrefabs = new();
  private static readonly List<GameObject> AddedPrefabs = new();
  private static string? _lastClonedName;
  private static GameObject? _lastClonedSource;
  private static bool _returnNullClone;

  private static bool Skip() => false;

  private static bool GetPrefabManager(ref PrefabManager? __result)
  {
    __result = _fakePrefabManager;
    return false;
  }

  private static bool GetPrefab(string __0, ref GameObject? __result)
  {
    RegisteredSourcePrefabs.TryGetValue(__0, out __result);
    return false;
  }

  private static bool CreateClonedPrefab(string __0, GameObject __1, ref GameObject? __result)
  {
    _lastClonedName = __0;
    _lastClonedSource = __1;
    if (_returnNullClone)
    {
      __result = null;
      return false;
    }

    __1.name = __0;
    __result = __1;
    return false;
  }

  private static bool AddPrefab(GameObject __0)
  {
    AddedPrefabs.Add(__0);
    return false;
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(DeletionChestPrefabTests), prefixName));
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.deletionchest.{Guid.NewGuid():N}");

    RegisteredSourcePrefabs.Clear();
    AddedPrefabs.Clear();
    _lastClonedName = null;
    _lastClonedSource = null;
    _returnNullClone = false;

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));

    PatchPrefix(typeof(PrefabManager).TypeInitializer, nameof(Skip));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManager));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.GetPrefab), new[] { typeof(string) }), nameof(GetPrefab));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(CreateClonedPrefab));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.AddPrefab), new[] { typeof(GameObject) }), nameof(AddPrefab));

    PatchPrefix(AccessTools.Method(typeof(Container), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(Skip));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    RegisteredSourcePrefabs.Clear();
    AddedPrefabs.Clear();
    _fakePrefabManager = null;
    _lastClonedName = null;
    _lastClonedSource = null;
    _returnNullClone = false;
    _unity.Dispose();
  }

  [Test]
  public void OnRegister_MissingSourcePrefabs_ReturnsWithoutCloningOrAdding()
  {
    var registry = new DeletionChestPrefab();
    registry.OnRegister();

    Assert.Multiple(() =>
    {
      Assert.That(_lastClonedName, Is.Null);
      Assert.That(_lastClonedSource, Is.Null);
      Assert.That(AddedPrefabs, Is.Empty);
    });
  }

  [Test]
  public void OnRegister_NullClone_ReturnsWithoutAdding()
  {
    var source = new GameObject("piece_chest_blackmetal");
    RegisteredSourcePrefabs["piece_chest_blackmetal"] = source;
    _returnNullClone = true;

    var registry = new DeletionChestPrefab();
    registry.OnRegister();

    Assert.Multiple(() =>
    {
      Assert.That(_lastClonedName, Is.EqualTo(PrefabNames.VehicleDeletionChest));
      Assert.That(_lastClonedSource, Is.SameAs(source));
      Assert.That(AddedPrefabs, Is.Empty);
    });
  }

  [Test]
  public void OnRegister_FallsBackToPieceChestAndAddsEmptyShellWhenComponentsMissing()
  {
    var fallback = new GameObject("piece_chest");
    RegisteredSourcePrefabs["piece_chest"] = fallback;

    var registry = new DeletionChestPrefab();
    registry.OnRegister();

    Assert.Multiple(() =>
    {
      Assert.That(_lastClonedName, Is.EqualTo(PrefabNames.VehicleDeletionChest));
      Assert.That(_lastClonedSource, Is.SameAs(fallback));
      Assert.That(AddedPrefabs, Has.Count.EqualTo(1));
      Assert.That(AddedPrefabs[0], Is.SameAs(fallback));
    });
  }

  [Test]
  public void OnRegister_PrefersBlackmetalChest_ConfiguresContainerPieceAndWearNTear()
  {
    var blackmetal = new GameObject("piece_chest_blackmetal");
    var fallback = new GameObject("piece_chest");

    var container = blackmetal.AddComponent<Container>();
    container.m_name = "old";
    container.m_width = 2;
    container.m_height = 2;
    container.m_checkGuardStone = true;

    var piece = blackmetal.AddComponent<Piece>();
    piece.m_name = "old_piece";
    piece.m_description = "old_desc";
    piece.m_resources = new[] { new Piece.Requirement() };

    var wnt = blackmetal.AddComponent<WearNTear>();
    wnt.m_noRoofWear = true;
    wnt.m_noSupportWear = true;

    RegisteredSourcePrefabs["piece_chest_blackmetal"] = blackmetal;
    RegisteredSourcePrefabs["piece_chest"] = fallback;

    var registry = new DeletionChestPrefab();
    registry.OnRegister();

    Assert.Multiple(() =>
    {
      Assert.That(_lastClonedSource, Is.SameAs(blackmetal));
      Assert.That(AddedPrefabs, Has.Count.EqualTo(1));
      Assert.That(AddedPrefabs[0], Is.SameAs(blackmetal));

      Assert.That(container.m_name, Is.EqualTo("$valheim_vehicles_deletion_chest"));
      Assert.That(container.m_width, Is.EqualTo(DeletionChestPacker.DefaultChestWidth));
      Assert.That(container.m_height, Is.EqualTo(DeletionChestPacker.DefaultChestHeight));
      Assert.That(container.m_checkGuardStone, Is.False);

      Assert.That(piece.m_name, Is.EqualTo("$valheim_vehicles_deletion_chest"));
      Assert.That(piece.m_description, Is.EqualTo("$valheim_vehicles_deletion_chest_desc"));
      Assert.That(piece.m_resources, Is.Empty);

      Assert.That(wnt.m_noRoofWear, Is.False);
      Assert.That(wnt.m_noSupportWear, Is.False);
    });
  }
}
