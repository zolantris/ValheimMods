using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnity;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class VehicleDockHudPromptTests
{
  private DockingTestScope _scope = null!;
  private UnityTestHarness _harness => _scope.Harness;

  private static readonly FieldInfo VmPersistentIdField =
    typeof(VehicleManager).GetField("_persistentZdoId", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo StationIdField =
    typeof(VehicleStationComponent).GetField("_stationId", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo StationNameField =
    typeof(VehicleStationComponent).GetField("_stationName", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo VpcDockClampsField =
    typeof(VehiclePiecesController).GetField("m_dockClamps", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo VpcAllCollidersField =
    typeof(VehiclePiecesController).GetField("allVehicleColliders", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  [SetUp]
  public void SetUp()
  {
    _scope = new DockingTestScope(enableRigidbody: true, enableUi: true, seedGameGlobals: true);
    DockingTestScope.EnsureDockingConfigBoundAndReset();
    VehicleStationComponent.ActiveById.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleStationDockRegistry.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleStationComponent.ActiveById.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleStationDockRegistry.Reset();
    _scope.Dispose();
  }

  [Test]
  public void HudPrompt_ShowsKeyboardAndGamepadBadges_MissingClamp_AndTriggersDockAndUndockHotkey()
  {
    // Create station
    var stGo = new GameObject("HudStation");
    stGo.transform.position = new Vector3(10f, 0f, 0f);
    var station = stGo.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, "st_hud");
    StationNameField.SetValue(station, "Meadows Pier");
    station.ApplyDockOffset(Vector3.zero, persistToZdo: false);
    VehicleStationComponent.ActiveById["st_hud"] = station;

    // Create vehicle initially WITHOUT clamp
    var vehGo = new GameObject("HudBoat");
    var body = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
    _harness.Registry.RegisterComponent(vehGo, body);
    body.position = Vector3.zero;
    body.rotation = Quaternion.identity;

    var mv = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _harness.Registry.RegisterComponent(vehGo, mv);
    mv.m_body = body;

    var vpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    VpcDockClampsField.SetValue(vpc, new List<VehicleDockClampComponent>());
    VpcAllCollidersField.SetValue(vpc, new List<Collider>());
    _harness.Registry.RegisterComponent(vehGo, vpc);

    var vm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    VmPersistentIdField.SetValue(vm, 801);
    vm.vehicleVariant = VehicleVariant.Water;
    vm.MovementController = mv;
    vm.PiecesController = vpc;
    _harness.Registry.RegisterComponent(vehGo, vm);
    mv.Manager = vm;
    vpc.Manager = vm;
    VehicleManager.VehicleInstances[801] = vm;

    // Attach HUD prompt
    var hudGo = new GameObject("MockHud");
    var hud = (Hud)RuntimeHelpers.GetUninitializedObject(typeof(Hud));
    hud.m_rootObject = hudGo;
    _harness.Registry.RegisterComponent(hudGo, hud);

    var prompt = VehicleDockHudPrompt.AttachToHud(hud);
    Assert.That(prompt, Is.Not.Null);
    Assert.That(prompt!.gameObject.name, Is.EqualTo(VehicleDockHudPrompt.PromptObjectName));

    var now = 1f;
    var gamepadActive = false;
    var spacePressed = false;
    var joyYPressed = false;

    prompt.TimeProvider = () => now;
    prompt.LocalPlayerVehicleProvider = () => vm;
    prompt.IsPilotingProvider = () => true;
    prompt.IsUiBlockingProvider = () => false;
    prompt.IsGamepadActiveProvider = () => gamepadActive;
    prompt.KeyDownProvider = k => k == KeyCode.Space && spacePressed;
    prompt.KeyHeldProvider = _ => false;
    prompt.ButtonDownProvider = b => b == "JoyButtonY" && joyYPressed;
    prompt.ButtonHeldProvider = _ => false;
    prompt.ValheimJumpKeyLabelProvider = () => "Space";

    // Without clamp -> shows MissingClamp warning
    prompt.Tick(forcePoll: true);
    Assert.That(prompt.IsPromptVisible, Is.True);
    Assert.That(prompt.DisplayedText, Does.Contain("Place a Dock Clamp"));

    // Add clamp -> shows keyboard [Space] Dock prompt
    var clampGo = new GameObject("BoatClamp");
    clampGo.transform.SetParent(vehGo.transform, false);
    clampGo.AddComponent<VehicleDockClampComponent>().BindToVehicle(vpc);

    now += 0.3f;
    prompt.Tick();
    Assert.That(prompt.DisplayedText, Is.EqualTo("[Space] Dock at Meadows Pier (10m)"));

    // Switch to gamepad -> shows [Y] badge
    gamepadActive = true;
    now += 0.3f;
    prompt.Tick();
    Assert.That(prompt.DisplayedText, Is.EqualTo("[Y] Dock at Meadows Pier (10m)"));

    // Press JoyButtonY -> starts docking & suppresses Jump on this frame
    joyYPressed = true;
    prompt.Tick();
    joyYPressed = false;
    var dockCtrl = vm.GetOrAddDockController();
    Assert.That(dockCtrl.IsDockingOrDocked, Is.True);
    Assert.That(dockCtrl.ShouldSuppressJumpInputThisFrame, Is.True);

    // Switch back to keyboard and press Space -> cancels/undocks in place
    gamepadActive = false;
    spacePressed = true;
    now += 0.3f;
    prompt.Tick();
    spacePressed = false;
    Assert.That(dockCtrl.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));

    // When off vehicle -> prompt hidden
    prompt.LocalPlayerVehicleProvider = () => null;
    now += 0.3f;
    prompt.Tick();
    Assert.That(prompt.IsPromptVisible, Is.False);

    // Duplicate AttachToHud returns existing prompt instance & null hud returns null
    Assert.That(VehicleDockHudPrompt.AttachToHud(null), Is.Null);
    Assert.That(VehicleDockHudPrompt.AttachToHud(hud), Is.SameAs(prompt));
    Assert.That(VehicleDockHudPrompt.Instance, Is.SameAs(prompt));

    // ShowStationDockHudPrompt = false hides prompt even when in range
    prompt.LocalPlayerVehicleProvider = () => vm;
    for (var i = 0; i < 80 && dockCtrl.CurrentPhase != StationDockPhase.Undocked; i++)
    {
      dockCtrl.TickFixedUpdate(0.25f);
      _scope.RigidbodyModule!.SimulateStep();
    }
    DockingConfig.ShowStationDockHudPrompt.Value = false;
    prompt.Tick(forcePoll: true);
    Assert.That(prompt.IsPromptVisible, Is.False);
    DockingConfig.ShowStationDockHudPrompt.Value = true;

    // Non-piloting onboard hides prompt when AllowDockHotkeyWhileOnboardNotPiloting is false
    prompt.IsPilotingProvider = () => false;
    DockingConfig.AllowDockHotkeyWhileOnboardNotPiloting.Value = false;
    prompt.Tick(forcePoll: true);
    Assert.That(prompt.IsPromptVisible, Is.False);
    prompt.IsPilotingProvider = () => true;

    // Occupied station shows Occupied warning prompt
    VehicleStationDockRegistry.RegisterStationDock("st_hud", 9999);
    prompt.Tick(forcePoll: true);
    Assert.That(prompt.IsPromptVisible, Is.True);
    Assert.That(prompt.DisplayedText, Does.Contain("Occupied"));
    VehicleStationDockRegistry.UnregisterStationDock(9999);

    // Nearby vehicle candidate triggers vehicle-tether dock via hotkey when station removed
    VehicleStationComponent.ActiveById.Remove("st_hud");
    var parentGo = new GameObject("ParentBoat");
    parentGo.transform.position = new Vector3(8f, 0f, 0f);
    var pBody = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
    _harness.Registry.RegisterComponent(parentGo, pBody);
    pBody.position = new Vector3(8f, 0f, 0f);
    pBody.rotation = Quaternion.identity;
    var pMv = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _harness.Registry.RegisterComponent(parentGo, pMv);
    pMv.m_body = pBody;
    var pVpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    VpcDockClampsField.SetValue(pVpc, new List<VehicleDockClampComponent>());
    VpcAllCollidersField.SetValue(pVpc, new List<Collider>());
    _harness.Registry.RegisterComponent(parentGo, pVpc);
    var pVm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    VmPersistentIdField.SetValue(pVm, 802);
    pVm.vehicleVariant = VehicleVariant.Water;
    pVm.MovementController = pMv;
    pVm.PiecesController = pVpc;
    _harness.Registry.RegisterComponent(parentGo, pVm);
    pMv.Manager = pVm;
    pVpc.Manager = pVm;
    VehicleManager.VehicleInstances[802] = pVm;
    var pClampGo = new GameObject("ParentClamp");
    pClampGo.transform.SetParent(parentGo.transform, false);
    pClampGo.AddComponent<VehicleDockClampComponent>().BindToVehicle(pVpc);

    spacePressed = true;
    prompt.Tick(forcePoll: true);
    spacePressed = false;
    Assert.That(dockCtrl.IsDockingOrDocked, Is.True);
    Assert.That(dockCtrl.DockedParentVehicleId, Is.EqualTo(802));
    Assert.That(prompt.LastQuery, Is.Not.Null);

    // Exercise default providers & MonoBehaviour Update() cleanly
    prompt.LocalPlayerVehicleProvider = null;
    prompt.IsPilotingProvider = null;
    prompt.IsUiBlockingProvider = null;
    prompt.IsGamepadActiveProvider = null;
    prompt.ValheimJumpKeyLabelProvider = null;
    var prevLocalPlayer = Player.m_localPlayer;
    var hudHarmony = new HarmonyLib.Harmony($"com.valheimvehicles.tests.dockhud.{System.Guid.NewGuid():N}");
    try
    {
      hudHarmony.Patch(HarmonyLib.AccessTools.Method(typeof(Player), nameof(Player.GetControlledShip)),
        prefix: new HarmonyLib.HarmonyMethod(typeof(VehicleDockHudPromptTests), nameof(ReturnNullShip_Prefix)));
      hudHarmony.Patch(HarmonyLib.AccessTools.Method(typeof(Character), nameof(Character.IsAttached)),
        prefix: new HarmonyLib.HarmonyMethod(typeof(VehicleDockHudPromptTests), nameof(ReturnTrue_Prefix)));
      hudHarmony.Patch(HarmonyLib.AccessTools.Method(typeof(Character), nameof(Character.IsAttachedToShip)),
        prefix: new HarmonyLib.HarmonyMethod(typeof(VehicleDockHudPromptTests), nameof(ReturnTrue_Prefix)));
      hudHarmony.Patch(HarmonyLib.AccessTools.Method(typeof(Console), nameof(Console.IsVisible)),
        prefix: new HarmonyLib.HarmonyMethod(typeof(VehicleDockHudPromptTests), nameof(ReturnFalse_Prefix)));
      hudHarmony.Patch(HarmonyLib.AccessTools.Method(typeof(TextInput), nameof(TextInput.IsVisible)),
        prefix: new HarmonyLib.HarmonyMethod(typeof(VehicleDockHudPromptTests), nameof(ReturnFalse_Prefix)));
      hudHarmony.Patch(HarmonyLib.AccessTools.Method(typeof(Menu), nameof(Menu.IsVisible)),
        prefix: new HarmonyLib.HarmonyMethod(typeof(VehicleDockHudPromptTests), nameof(ReturnFalse_Prefix)));
      hudHarmony.Patch(HarmonyLib.AccessTools.Method(typeof(InventoryGui), nameof(InventoryGui.IsVisible)),
        prefix: new HarmonyLib.HarmonyMethod(typeof(VehicleDockHudPromptTests), nameof(ReturnFalse_Prefix)));

      // Null local player -> hidden
      typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(null, null);
      _harness.Lifecycle.StepUpdate(0.016f);
      Assert.That(prompt.IsPromptVisible, Is.False);
      Assert.That(prompt.BuildActiveKeyBadge(), Is.Not.Empty);

      // Local player parented under vehGo resolves vehicle & runs default UI-blocking checks
      var playerGo = new GameObject("MockLocalPlayer");
      playerGo.transform.SetParent(vehGo.transform, false);
      var mockPlayer = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
      _harness.Registry.RegisterComponent(playerGo, mockPlayer);
      typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(null, mockPlayer);

      now += 1f;
      prompt.Tick(forcePoll: true);
      Assert.That(prompt.IsPromptVisible, Is.True);
    }
    finally
    {
      hudHarmony.UnpatchAll(hudHarmony.Id);
      typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(null, prevLocalPlayer);
    }

    // Destroy cleans singleton
    UnityEngine.Object.DestroyImmediate(prompt.gameObject);
    Assert.That(VehicleDockHudPrompt.Instance, Is.Null);
  }

  private static bool ReturnNullShip_Prefix(ref Ship? __result) { __result = null; return false; }
  private static bool ReturnTrue_Prefix(ref bool __result) { __result = true; return false; }
  private static bool ReturnFalse_Prefix(ref bool __result) { __result = false; return false; }
}
