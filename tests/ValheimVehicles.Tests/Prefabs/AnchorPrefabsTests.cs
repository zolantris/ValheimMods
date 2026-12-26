using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
[NonParallelizable]
public class AnchorPrefabsTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  private static PrefabManager? _fakePrefabManager;
  private static GameObject? _lastClonedPrefab;
  private static readonly List<CustomPiece> AddedPieces = new();
  private static int _addNetViewCalls;
  private static int _addPieceForPrefabCalls;
  private static string? _lastPieceForPrefabName;
  private GameObject? _prevShipAnchorWood;

  private static bool Skip() => false;
  private static bool GetPrefabManager(ref PrefabManager? __result) { __result = _fakePrefabManager; return false; }

  private static bool CreateClonedPrefab(string __0, GameObject __1, ref GameObject __result)
  {
    __1.name = __0;
    __1.SetActive(false);
    _lastClonedPrefab = __1;
    __result = __1;
    return false;
  }

  private static bool AddNetViewWithPersistencePrefix(GameObject __0, ref ZNetView __result)
  {
    _addNetViewCalls++;
    __result = __0.AddComponent<ZNetView>();
    return false;
  }

  private static bool AddPieceForPrefabPrefix(string __0, GameObject __1, ref Piece __result)
  {
    _addPieceForPrefabCalls++;
    _lastPieceForPrefabName = __0;
    var p = __1.AddComponent<Piece>();
    p.name = __0;
    __result = p;
    return false;
  }

  private static bool AddPiecePrefix(CustomPiece __0)
  {
    if (__0 != null) AddedPieces.Add(__0);
    return false;
  }

  private static bool GetPieceTableNamePrefix(ref string __result) { __result = "_ValheimVehiclesPieceTable"; return false; }
  private static bool SetCategoryNamePrefix(string __0, ref string __result) { __result = __0; return false; }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(AnchorPrefabsTests), prefixName));
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.anchorprefabs.{Guid.NewGuid():N}");

    _prevShipAnchorWood = LoadValheimVehicleAssets.ShipAnchorWood;
    _lastClonedPrefab = null;
    AddedPieces.Clear();
    _addNetViewCalls = 0;
    _addPieceForPrefabCalls = 0;
    _lastPieceForPrefabName = null;
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.ShipAnchorWood);

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));

    PatchPrefix(typeof(PrefabManager).TypeInitializer, nameof(Skip));
    PatchPrefix(typeof(PieceManager).TypeInitializer, nameof(Skip));
    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(Skip));
      }
    }
    foreach (var m in typeof(CustomPiece).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "ApplyPieceConfig") PatchPrefix(m, nameof(Skip));
    }
    foreach (var m in typeof(PieceConfig).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "Apply") PatchPrefix(m, nameof(Skip));
    }
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(Skip));

    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManager));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(CreateClonedPrefab));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence)), nameof(AddNetViewWithPersistencePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddPieceForPrefab), new[] { typeof(string), typeof(GameObject) }), nameof(AddPieceForPrefabPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }), nameof(AddPiecePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)), nameof(GetPieceTableNamePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName)), nameof(SetCategoryNamePrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleAnchorMechanismController), nameof(VehicleAnchorMechanismController.Awake)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(Skip));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    LoadValheimVehicleAssets.ShipAnchorWood = _prevShipAnchorWood!;
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.ShipAnchorWood);
    _lastClonedPrefab = null;
    AddedPieces.Clear();
    _unity.Dispose();
  }

  [Test]
  public void OnRegister_WiresAnchorHierarchyNetViewPieceAndCustomPiece()
  {
    var root = new GameObject("ship_anchor_wood_src");
    root.SetActive(false);

    var rotational = new GameObject("attachpoint_rotational").transform;
    rotational.SetParent(root.transform, false);

    var anchor = new GameObject("anchor").transform;
    anchor.SetParent(root.transform, false);

    var anchorAttach = new GameObject("attachpoint_anchor").transform;
    anchorAttach.SetParent(anchor, false);

    var anchorStart = new GameObject("attachpoint_anchor_start").transform;
    anchorStart.SetParent(root.transform, false);

    var ropeLineGo = new GameObject("rope_line");
    ropeLineGo.transform.SetParent(root.transform, false);
    var expectedLine = ropeLineGo.AddComponent<LineRenderer>();

    LoadValheimVehicleAssets.ShipAnchorWood = root;

    var registry = new AnchorPrefabs();
    registry.OnRegister();

    Assert.Multiple(() =>
    {
      Assert.That(_lastClonedPrefab, Is.SameAs(root));
      Assert.That(root.name, Is.EqualTo(PrefabNames.ShipAnchorWood));
      Assert.That(_addNetViewCalls, Is.EqualTo(1));
      Assert.That(_addPieceForPrefabCalls, Is.EqualTo(1));
      Assert.That(_lastPieceForPrefabName, Is.EqualTo(PrefabNames.ShipAnchorWood));
      Assert.That(AddedPieces, Has.Count.EqualTo(1));
    });

    var controller = root.GetComponent<VehicleAnchorMechanismController>();
    Assert.Multiple(() =>
    {
      Assert.That(controller, Is.Not.Null);
      Assert.That(controller.rotationAnchorRopeAttachpoint, Is.SameAs(rotational));
      Assert.That(controller.anchorRopeAttachmentPoint, Is.SameAs(anchorAttach));
      Assert.That(controller.anchorRopeAttachStartPoint, Is.SameAs(anchorStart));
      Assert.That(controller.anchorTransform, Is.SameAs(anchor));
      Assert.That(controller.ropeLine, Is.SameAs(expectedLine));
    });

    var customPiece = AddedPieces[0];
    Assert.That(customPiece.PiecePrefab, Is.SameAs(root));
  }
}
