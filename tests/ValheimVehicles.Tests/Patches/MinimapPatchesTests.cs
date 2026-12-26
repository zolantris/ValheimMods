using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Components;
using ValheimVehicles.Patches;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class MinimapPatchesTests
{
  private UnityTestHarness _unity = null!;
  private UnityUiHarnessModule _ui = null!;
  private Harmony _harmony = null!;

  private static bool _pointVisible;
  private static float _mapX;
  private static float _mapY;
  private static Vector2 _guiPos;
  private static Ship? _controlledShip;

  private static bool IsPointVisibleStub(ref bool __result)
  {
    __result = _pointVisible;
    return false;
  }

  private static bool WorldToMapPointStub(out float mx, out float my)
  {
    mx = _mapX;
    my = _mapY;
    return false;
  }

  private static bool MapPointToLocalGuiPosStub(ref Vector2 __result)
  {
    __result = _guiPos;
    return false;
  }

  private static bool GetControlledShipStub(ref Ship? __result)
  {
    __result = _controlledShip;
    return false;
  }

  private static bool SkipPrefix() => false;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _ui = new UnityUiHarnessModule();
    _unity.UseModule(_ui);
    _harmony = new Harmony($"test.minimappatches.{Guid.NewGuid():N}");

    Minimap_VehicleIcons.PinSyncInstance = null!;
    VehiclePatchHooks.Reset();
    RailServiceRegistry.Reset();

    _pointVisible = false;
    _mapX = 0.25f;
    _mapY = 0.75f;
    _guiPos = new Vector2(123f, -45f);
    _controlledShip = null;

    _harmony.Patch(AccessTools.Method(typeof(Minimap), "Awake"), prefix: new HarmonyMethod(typeof(MinimapPatchesTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Minimap), "OnDestroy"), prefix: new HarmonyMethod(typeof(MinimapPatchesTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Minimap), "IsPointVisible", new[] { typeof(Vector3), typeof(RawImage) }), prefix: new HarmonyMethod(typeof(MinimapPatchesTests), nameof(IsPointVisibleStub)));
    _harmony.Patch(AccessTools.Method(typeof(Minimap), "WorldToMapPoint", new[] { typeof(Vector3), typeof(float).MakeByRefType(), typeof(float).MakeByRefType() }), prefix: new HarmonyMethod(typeof(MinimapPatchesTests), nameof(WorldToMapPointStub)));
    _harmony.Patch(AccessTools.Method(typeof(Minimap), "MapPointToLocalGuiPos", new[] { typeof(float), typeof(float), typeof(RawImage) }), prefix: new HarmonyMethod(typeof(MinimapPatchesTests), nameof(MapPointToLocalGuiPosStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), "GetControlledShip"), prefix: new HarmonyMethod(typeof(MinimapPatchesTests), nameof(GetControlledShipStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), "Awake"), prefix: new HarmonyMethod(typeof(MinimapPatchesTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Ship), "Awake"), prefix: new HarmonyMethod(typeof(MinimapPatchesTests), nameof(SkipPrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    Minimap_VehicleIcons.PinSyncInstance = null!;
    VehiclePatchHooks.Reset();
    RailServiceRegistry.Reset();
    _controlledShip = null;
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private (GameObject go, Minimap minimap) CreateMinimap()
  {
    var go = new GameObject("MinimapRoot");
    // Keep inactive so AddComponent<MapPinSync>() does not trigger LoadSprites() during OnEnable.
    go.SetActive(false);
    var minimap = (Minimap)RuntimeHelpers.GetUninitializedObject(typeof(Minimap));
    _unity.Registry.RegisterComponent(go, minimap);

    minimap.m_smallMarker = CreateRectTransform("SmallMarker");
    minimap.m_largeMarker = CreateRectTransform("LargeMarker");
    minimap.m_smallShipMarker = CreateRectTransform("SmallShipMarker");
    minimap.m_largeShipMarker = CreateRectTransform("LargeShipMarker");

    var mapImgGo = new GameObject("LargeMapImage");
    var rawImage = (RawImage)RuntimeHelpers.GetUninitializedObject(typeof(RawImage));
    _unity.Registry.RegisterComponent(mapImgGo, rawImage);
    minimap.m_mapImageLarge = rawImage;

    return (go, minimap);
  }

  private RectTransform CreateRectTransform(string name)
  {
    var go = new GameObject(name);
    var rt = (RectTransform)RuntimeHelpers.GetUninitializedObject(typeof(RectTransform));
    _unity.Registry.RegisterComponent(go, rt);
    return rt;
  }

  private Player CreatePlayer(Vector3 position)
  {
    var go = new GameObject("TestPlayer");
    go.SetActive(false);
    go.transform.position = position;
    return go.AddComponent<Player>();
  }

  private Ship CreateShip(float yawDegrees, Vector3 position)
  {
    var go = new GameObject("ControlledShip");
    go.SetActive(false);
    go.transform.position = position;
    go.transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
    var ship = (Ship)RuntimeHelpers.GetUninitializedObject(typeof(Ship));
    _unity.Registry.RegisterComponent(go, ship);
    return ship;
  }

  [Test]
  public void InjectMapUpdater_AddsMapPinSyncAndRaisesHooks_WhenMissing()
  {
    var (go, minimap) = CreateMinimap();
    object? hookMinimap = null;
    VehiclePatchHooks.OnMinimapStart += m => hookMinimap = m;

    var railService = Substitute.For<IRailNetworkService>();
    RailServiceRegistry.Register(railService);

    Minimap_VehicleIcons.InjectMapUpdater(minimap);

    Assert.That(go.GetComponent<MapPinSync>() != null, Is.True);
    Assert.That(hookMinimap, Is.SameAs(minimap));
    railService.Received(1).OnMinimapStart(minimap);
  }

  [Test]
  public void InjectMapUpdater_DestroysExistingMapPinSyncAndReturnsEarly_WhenAlreadyPresent()
  {
    var (go, minimap) = CreateMinimap();
    var existing = go.AddComponent<MapPinSync>();
    var hookCalled = false;
    VehiclePatchHooks.OnMinimapStart += _ => hookCalled = true;

    var railService = Substitute.For<IRailNetworkService>();
    RailServiceRegistry.Register(railService);

    Minimap_VehicleIcons.InjectMapUpdater(minimap);

    Assert.That(existing == null, Is.True);
    Assert.That(go.GetComponent<MapPinSync>() == null, Is.True);
    Assert.That(hookCalled, Is.False);
    railService.DidNotReceive().OnMinimapStart(Arg.Any<object>());
  }

  [Test]
  public void DestroyInjecter_DestroysPinSyncInstanceAndHandlesNullSafely()
  {
    var (go, minimap) = CreateMinimap();
    var sync = go.AddComponent<MapPinSync>();
    Minimap_VehicleIcons.PinSyncInstance = sync;

    Minimap_VehicleIcons.DestroyInjecter(minimap);
    Assert.That(sync == null, Is.True);

    Minimap_VehicleIcons.PinSyncInstance = null!;
    Assert.DoesNotThrow(() => Minimap_VehicleIcons.DestroyInjecter(minimap));
  }

  [Test]
  public void UpdatePlayerMarker_SmallModeWithoutShip_RotatesSmallMarkerAndHidesOthers()
  {
    var (_, minimap) = CreateMinimap();
    minimap.m_mode = Minimap.MapMode.Small;
    minimap.m_largeMarker.gameObject.SetActive(true);
    minimap.m_smallShipMarker.gameObject.SetActive(true);
    minimap.m_largeShipMarker.gameObject.SetActive(true);

    var player = CreatePlayer(new Vector3(10f, 0f, 20f));
    var playerRot = Quaternion.Euler(0f, 90f, 0f);
    _controlledShip = null;

    var runOriginal = Minimap_VehicleIcons.UpdatePlayerMarker(minimap, player, playerRot);

    Assert.That(runOriginal, Is.False);
    Assert.That(minimap.m_smallMarker.rotation.eulerAngles.z, Is.EqualTo(270f).Within(0.1f));
    Assert.That(minimap.m_largeMarker.gameObject.activeSelf, Is.False);
    Assert.That(minimap.m_smallShipMarker.gameObject.activeSelf, Is.False);
    Assert.That(minimap.m_largeShipMarker.gameObject.activeSelf, Is.False);
  }

  [Test]
  public void UpdatePlayerMarker_LargeModeVisibleWithShip_UpdatesAllMarkers()
  {
    var (_, minimap) = CreateMinimap();
    minimap.m_mode = Minimap.MapMode.Large;
    _pointVisible = true;
    _guiPos = new Vector2(200f, -75f);

    var player = CreatePlayer(new Vector3(50f, 10f, -30f));
    var playerRot = Quaternion.Euler(0f, 45f, 0f);
    _controlledShip = CreateShip(120f, new Vector3(52f, 10f, -30f));

    var runOriginal = Minimap_VehicleIcons.UpdatePlayerMarker(minimap, player, playerRot);

    Assert.That(runOriginal, Is.False);
    var expectedPlayerRot = Quaternion.Euler(0f, 0f, -45f);
    var expectedShipRot = Quaternion.Euler(0f, 0f, -120f);
    Assert.That(Quaternion.Angle(minimap.m_smallMarker.rotation, expectedPlayerRot), Is.LessThan(0.1f));
    Assert.That(minimap.m_largeMarker.gameObject.activeSelf, Is.True);
    Assert.That(Quaternion.Angle(minimap.m_largeMarker.rotation, expectedPlayerRot), Is.LessThan(0.1f));
    Assert.That(minimap.m_largeMarker.anchoredPosition, Is.EqualTo(_guiPos));
    Assert.That(minimap.m_smallShipMarker.gameObject.activeSelf, Is.True);
    Assert.That(Quaternion.Angle(minimap.m_smallShipMarker.rotation, expectedShipRot), Is.LessThan(0.1f));
    Assert.That(minimap.m_largeShipMarker.gameObject.activeSelf, Is.True);
    Assert.That(minimap.m_largeShipMarker.anchoredPosition, Is.EqualTo(_guiPos));
    Assert.That(Quaternion.Angle(minimap.m_largeShipMarker.rotation, expectedShipRot), Is.LessThan(0.1f));
  }

  [Test]
  public void UpdatePlayerMarker_LargeModeNotVisibleWithoutShip_HidesLargeAndShipMarkers()
  {
    var (_, minimap) = CreateMinimap();
    minimap.m_mode = Minimap.MapMode.Large;
    _pointVisible = false;
    _controlledShip = null;

    var player = CreatePlayer(Vector3.zero);
    var runOriginal = Minimap_VehicleIcons.UpdatePlayerMarker(minimap, player, Quaternion.identity);

    Assert.That(runOriginal, Is.False);
    Assert.That(minimap.m_largeMarker.gameObject.activeSelf, Is.False);
    Assert.That(minimap.m_smallShipMarker.gameObject.activeSelf, Is.False);
    Assert.That(minimap.m_largeShipMarker.gameObject.activeSelf, Is.False);
  }

  [Test]
  public void UpdatePlayerMarker_SmallModeWithShip_ActivatesSmallShipMarkerAndLeavesLargeShipUnchanged()
  {
    var (_, minimap) = CreateMinimap();
    minimap.m_mode = Minimap.MapMode.Small;
    minimap.m_largeShipMarker.gameObject.SetActive(false);
    _controlledShip = CreateShip(60f, Vector3.right * 10f);

    var player = CreatePlayer(Vector3.zero);
    var runOriginal = Minimap_VehicleIcons.UpdatePlayerMarker(minimap, player, Quaternion.identity);

    Assert.That(runOriginal, Is.False);
    Assert.That(minimap.m_largeMarker.gameObject.activeSelf, Is.False);
    Assert.That(minimap.m_smallShipMarker.gameObject.activeSelf, Is.True);
    Assert.That(Quaternion.Angle(minimap.m_smallShipMarker.rotation, Quaternion.Euler(0f, 0f, -60f)), Is.LessThan(0.1f));
    Assert.That(minimap.m_largeShipMarker.gameObject.activeSelf, Is.False);
  }
}
