using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class HudPatchTests
{
  private static readonly FieldInfo VehicleSpeedField =
    typeof(VehicleMovementController).GetField("vehicleSpeed", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private DockingTestScope _scope = null!;
  private Harmony _harmony = null!;
  private GameObject? _prevHudAnchor;
  private GameObject? _prevAnchorHud;

  private static object? _fakeControlledShip;
  private static Camera? _fakeMainCamera;
  private static Vector3 _fakeWindDir = Vector3.forward;

  [SetUp]
  public void SetUp()
  {
    _scope = new DockingTestScope(enableRigidbody: true, enableUi: true, seedGameGlobals: true);
    _harmony = new Harmony($"com.valheimvehicles.tests.hudpatch.{Guid.NewGuid():N}");

    _prevHudAnchor = LoadValheimVehicleAssets.HudAnchor;
    _prevAnchorHud = Hud_Patch.AnchorHud;
    _fakeControlledShip = null;
    _fakeMainCamera = null;
    _fakeWindDir = Vector3.forward;

    _harmony.Patch(
      AccessTools.Method(typeof(Player_Patch), nameof(Player_Patch.HandleGetControlledShip), new[] { typeof(Player) }),
      prefix: new HarmonyMethod(typeof(HudPatchTests), nameof(HandleGetControlledShip_Prefix)));

    var utilsType = AccessTools.TypeByName("Utils");
    if (utilsType != null)
    {
      var getMainCam = AccessTools.Method(utilsType, "GetMainCamera");
      if (getMainCam != null)
      {
        _harmony.Patch(getMainCam, prefix: new HarmonyMethod(typeof(HudPatchTests), nameof(GetMainCamera_Prefix)));
      }
    }

    var candidateAssemblies = new[] { typeof(Hud).Assembly, typeof(Utils).Assembly };
    foreach (var asm in candidateAssemblies)
    {
      Type?[] types;
      try { types = asm.GetTypes(); }
      catch (ReflectionTypeLoadException ex) { types = ex.Types; }

      foreach (var type in types)
      {
        if (type == null || !type.IsAbstract || !type.IsSealed) continue;
        var m = type.GetMethod("WorldToScreenPointScaled", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (m != null)
        {
          _harmony.Patch(m, prefix: new HarmonyMethod(typeof(HudPatchTests), nameof(WorldToScreenPointScaled_Prefix)));
          break;
        }
      }
    }

    _harmony.Patch(AccessTools.PropertyGetter(typeof(EnvMan), nameof(EnvMan.instance)),
      prefix: new HarmonyMethod(typeof(HudPatchTests), nameof(EnvMan_Instance_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(EnvMan), nameof(EnvMan.GetWindDir)),
      prefix: new HarmonyMethod(typeof(HudPatchTests), nameof(EnvMan_GetWindDir_Prefix)));

    var cloneWithParent = AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingleWithParent",
      new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) });
    if (cloneWithParent != null)
    {
      _harmony.Patch(cloneWithParent,
        prefix: new HarmonyMethod(typeof(HudPatchTests), nameof(Object_InternalCloneSingleWithParent_Prefix)));
    }
  }

  [TearDown]
  public void TearDown()
  {
    LoadValheimVehicleAssets.HudAnchor = _prevHudAnchor!;
    Hud_Patch.AnchorHud = _prevAnchorHud!;
    _harmony.UnpatchAll(_harmony.Id);
    _scope.Dispose();
  }

  [Test]
  public void Hud_Awake_And_UpdateShipHud_AttachDockPrompt_AnchorHud_AndUpdateAllSpeedAndRudderStates()
  {
    // 1. Setup Hud hierarchy with ShipHud/PowerIcon + ShipHud/Rudder and HudAnchor prefab
    var hudRoot = new GameObject("HudRoot", typeof(RectTransform));
    var shipHud = new GameObject("ShipHud", typeof(RectTransform));
    shipHud.transform.SetParent(hudRoot.transform, false);
    var powerIcon = new GameObject("PowerIcon", typeof(RectTransform));
    powerIcon.transform.SetParent(shipHud.transform, false);
    var rudderObj = new GameObject("Rudder", typeof(RectTransform));
    rudderObj.transform.SetParent(shipHud.transform, false);
    rudderObj.transform.localPosition = new Vector3(1f, 2f, 0f);

    var anchorTemplate = new GameObject("HudAnchorTemplate", typeof(RectTransform));
    LoadValheimVehicleAssets.HudAnchor = anchorTemplate;

    var hud = (Hud)RuntimeHelpers.GetUninitializedObject(typeof(Hud));
    hud.m_rootObject = hudRoot;
    hud.m_shipHudRoot = shipHud;
    hud.m_rudderSlow = new GameObject("RudderSlow");
    hud.m_rudderForward = new GameObject("RudderForward");
    hud.m_rudderFastForward = new GameObject("RudderFast");
    hud.m_rudderBackward = new GameObject("RudderBack");
    hud.m_rudderLeft = new GameObject("RudderLeft");
    hud.m_rudderRight = new GameObject("RudderRight");
    hud.m_fullSail = new GameObject("FullSail");
    hud.m_halfSail = new GameObject("HalfSail");
    hud.m_rudder = new GameObject("RudderIndicatorRoot");
    hud.m_shipRudderIcon = new GameObject("RudderIcon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
    var rudderIndicatorGo = new GameObject("RudderFillIndicator", typeof(RectTransform), typeof(Image));
    hud.m_shipRudderIndicator = rudderIndicatorGo.GetComponent<Image>();
    hud.m_shipWindIndicatorRoot = new GameObject("WindIndicatorRoot", typeof(RectTransform)).GetComponent<RectTransform>();
    hud.m_shipWindIconRoot = new GameObject("WindIconRoot", typeof(RectTransform)).GetComponent<RectTransform>();
    hud.m_shipWindIcon = new GameObject("WindIcon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
    hud.m_shipControlsRoot = new GameObject("ControlsRoot");
    _scope.Harness.Registry.RegisterComponent(hudRoot, hud);

    // Hud_Awake instantiates AnchorHud & attaches VehicleDockHudPrompt
    Hud_Patch.Hud_Awake(hud);
    Assert.That(Hud_Patch.AnchorHud, Is.Not.Null);
    Assert.That(Hud_Patch.AnchorHud.name, Is.EqualTo(PrefabNames.VehicleHudAnchorIndicator));
    Assert.That(Hud_Patch.AnchorHud.transform.localPosition, Is.EqualTo(new Vector3(1f, 2f, 0f)));
    Assert.That(VehicleDockHudPrompt.Instance, Is.Not.Null);

    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));

    // 2. Null controlled ship & unrecognized object -> returns true (lets vanilla run)
    _fakeControlledShip = null;
    Assert.That(Hud_Patch.UpdateShipHud(hud, player, 0.02f), Is.True);
    _fakeControlledShip = new object();
    Assert.That(Hud_Patch.UpdateShipHud(hud, player, 0.02f), Is.True);

    // 3. Vanilla Ship -> not VehicleShip -> returns true
    var vanillaGo = new GameObject("VanillaShip");
    var vanillaShip = (Ship)RuntimeHelpers.GetUninitializedObject(typeof(Ship));
    _scope.Harness.Registry.RegisterComponent(vanillaGo, vanillaShip);
    _fakeControlledShip = vanillaShip;
    Assert.That(Hud_Patch.UpdateShipHud(hud, player, 0.02f), Is.True);

    // 4. VehicleManager -> updates AnchorHud & UpdateShipHudV2 across all Speed & Rudder branches
    var vehGo = new GameObject("VehicleShip");
    var mv = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    mv.ShipDirection = vehGo.transform;
    mv.isAnchored = true;
    _scope.Harness.Registry.RegisterComponent(vehGo, mv);

    var onboard = (VehicleOnboardController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleOnboardController));
    _scope.Harness.Registry.RegisterComponent(vehGo, onboard);
    mv.OnboardController = onboard;

    var vm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    vm.MovementController = mv;
    vm.OnboardController = onboard;
    vm.m_controlGuiPos = vehGo.transform;
    _scope.Harness.Registry.RegisterComponent(vehGo, vm);
    mv.Manager = vm;

    var camGo = new GameObject("MainCam");
    _fakeMainCamera = (Camera)RuntimeHelpers.GetUninitializedObject(typeof(Camera));
    _scope.Harness.Registry.RegisterComponent(camGo, _fakeMainCamera);

    _fakeControlledShip = vm;

    // Speed Stop + neutral rudder
    VehicleSpeedField.SetValue(mv, Ship.Speed.Stop);
    mv.m_rudder = 0f;
    mv.m_rudderValue = 0f;
    Assert.That(Hud_Patch.UpdateShipHud(hud, player, 0.02f), Is.False);
    Assert.That(Hud_Patch.AnchorHud.activeSelf, Is.True);
    Assert.That(hud.m_rudder.activeSelf, Is.False);
    Assert.That(hud.m_shipRudderIndicator.gameObject.activeSelf, Is.False);

    // Speed Slow + positive rudder
    mv.isAnchored = false;
    VehicleSpeedField.SetValue(mv, Ship.Speed.Slow);
    mv.m_rudder = 0.5f;
    mv.m_rudderValue = 0.4f;
    Assert.That(Hud_Patch.UpdateShipHud(hud, player, 0.02f), Is.False);
    Assert.That(Hud_Patch.AnchorHud.activeSelf, Is.False);
    Assert.That(hud.m_rudderSlow.activeSelf, Is.True);
    Assert.That(hud.m_rudder.activeSelf, Is.True);
    Assert.That(hud.m_shipRudderIndicator.fillClockwise, Is.True);

    // Speed Full + negative rudder
    VehicleSpeedField.SetValue(mv, Ship.Speed.Full);
    mv.m_rudder = -0.5f;
    mv.m_rudderValue = -0.6f;
    Assert.That(Hud_Patch.UpdateShipHud(hud, player, 0.02f), Is.False);
    Assert.That(hud.m_fullSail.activeSelf, Is.True);
    Assert.That(hud.m_shipRudderIndicator.fillClockwise, Is.False);

    // Speed Half & Back & Stop with high rudder
    VehicleSpeedField.SetValue(mv, Ship.Speed.Half);
    Assert.That(Hud_Patch.UpdateShipHud(hud, player, 0.02f), Is.False);
    Assert.That(hud.m_halfSail.activeSelf, Is.True);

    VehicleSpeedField.SetValue(mv, Ship.Speed.Back);
    Assert.That(Hud_Patch.UpdateShipHud(hud, player, 0.02f), Is.False);
    Assert.That(hud.m_rudderBackward.activeSelf, Is.True);

    VehicleSpeedField.SetValue(mv, Ship.Speed.Stop);
    mv.m_rudderValue = 0.5f;
    Assert.That(Hud_Patch.UpdateShipHud(hud, player, 0.02f), Is.False);
    Assert.That(hud.m_rudder.activeSelf, Is.True);
  }

  private static bool HandleGetControlledShip_Prefix(ref object? __result)
  {
    __result = _fakeControlledShip;
    return false;
  }

  private static bool GetMainCamera_Prefix(ref Camera? __result)
  {
    __result = _fakeMainCamera;
    return false;
  }

  private static bool WorldToScreenPointScaled_Prefix(ref Vector3 __result)
  {
    __result = new Vector3(100f, 200f, 0f);
    return false;
  }

  private static bool EnvMan_Instance_Prefix(ref EnvMan __result)
  {
    __result = (EnvMan)RuntimeHelpers.GetUninitializedObject(typeof(EnvMan));
    return false;
  }

  private static bool EnvMan_GetWindDir_Prefix(ref Vector3 __result)
  {
    __result = _fakeWindDir;
    return false;
  }

  private static bool Object_InternalCloneSingleWithParent_Prefix(
    UnityEngine.Object data,
    Transform parent,
    bool worldPositionStays,
    ref UnityEngine.Object __result)
  {
    var clone = new GameObject(data != null ? data.name : "Clone", typeof(RectTransform));
    if (parent != null)
    {
      clone.transform.SetParent(parent, worldPositionStays);
    }
    __result = clone;
    return false;
  }
}
