using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Patches;
using ValheimVehicles.Propulsion.Rudder;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class TeleportAndOnboardSafetyTests
{
  private UnityTestHarness _unity = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
  }

  [TearDown]
  public void TearDown()
  {
    Teleport_Patch.m_teleportTarget.Clear();
    _unity.Dispose();
  }

  private Player CreateTestPlayer(GameObject go)
  {
    // Keep inactive while mounting so Valheim's Player.Awake() doesn't require prefab child rigs.
    go.SetActive(false);
    return go.AddComponent<Player>();
  }

  private static VehiclePiecesController CreateUninitializedPiecesController(GameObject go)
  {
    var pieces = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    pieces.m_pieces = new System.Collections.Generic.List<ZNetView>();
    pieces.m_tempPieces = new System.Collections.Generic.List<ZNetView>();
    UnityHarmonyPatchesRegistryHelper.RegisterComponent(go, pieces);
    return pieces;
  }

  private static class UnityHarmonyPatchesRegistryHelper
  {
    public static void RegisterComponent(GameObject go, Component comp)
    {
      UnityTestHarness.Current!.Registry.RegisterComponent(go, comp);
    }
  }

  [Test]
  public void OnDisable_UnparentsLocalPlayers_SoDestroyingVehicleDoesNotDestroyPlayer()
  {
    // Arrange: vehicle root with PiecesContainer and an onboard controller
    var vehicleGo = new GameObject("ValheimVehicles_Ship");
    var piecesGo = new GameObject("ValheimVehicles_PiecesContainer");
    piecesGo.transform.SetParent(vehicleGo.transform, worldPositionStays: false);

    var onboard = vehicleGo.AddComponent<VehicleOnboardController>();
    var pieces = CreateUninitializedPiecesController(piecesGo);
    onboard.PiecesController = pieces;

    // Player is parented to the vehicle's pieces container
    var playerGo = new GameObject("Player_MpA");
    var player = CreateTestPlayer(playerGo);
    player.transform.SetParent(piecesGo.transform, worldPositionStays: false);
    onboard.m_localPlayers.Add(player);

    // Act: disable then destroy the vehicle (simulating zone unload after SetReferencePosition)
    vehicleGo.SetActive(false);
    UnityEngine.Object.Destroy(vehicleGo);

    // Assert: player was detached before destroy and survives (no "Local player destroyed" black screen)
    Assert.That(onboard.m_localPlayers, Is.Empty);
    Assert.That(playerGo != null, Is.True);
    Assert.That(player != null, Is.True);
    Assert.That(player.transform.parent == null, Is.True);
  }

  [Test]
  public void AddPlayerToLocalShip_IgnoresTeleportingPlayer()
  {
    // Arrange
    var vehicleGo = new GameObject("ValheimVehicles_Ship");
    var piecesGo = new GameObject("ValheimVehicles_PiecesContainer");
    piecesGo.transform.SetParent(vehicleGo.transform, worldPositionStays: false);

    var onboard = vehicleGo.AddComponent<VehicleOnboardController>();
    var pieces = CreateUninitializedPiecesController(piecesGo);
    onboard.PiecesController = pieces;

    var playerGo = new GameObject("Player_MpA");
    var player = CreateTestPlayer(playerGo);
    typeof(Player).GetField("m_teleporting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(player, true);

    // Act
    onboard.AddPlayerToLocalShip(player);

    // Assert: teleporting player must never be re-parented onto a departing vehicle
    Assert.That(player.transform.parent == null, Is.True);
    Assert.That(onboard.m_localPlayers, Does.Not.Contain(player));
  }

  private static bool _sawNullParentInTeleportTo;
  private static bool TeleportToSpyPrefix(Player __instance, ref bool __result)
  {
    _sawNullParentInTeleportTo = __instance.transform.parent == null;
    __result = true;
    return false;
  }

  [Test]
  public void TeleportToObject_UnparentsPlayerBeforeCallingTeleportTo()
  {
    // Arrange
    var vehicleGo = new GameObject("ValheimVehicles_Ship");
    var playerGo = new GameObject("Player_MpA");
    var player = CreateTestPlayer(playerGo);
    player.transform.SetParent(vehicleGo.transform, worldPositionStays: false);

    _sawNullParentInTeleportTo = false;
    var harmony = new Harmony("com.valheimvehicles.tests.teleportspy");
    harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.TeleportTo)),
      prefix: new HarmonyMethod(typeof(TeleportAndOnboardSafetyTests), nameof(TeleportToSpyPrefix)));

    try
    {
      // Act
      Teleport_Patch.TeleportToObject(
        player,
        new Vector3(100f, 10f, 200f),
        Quaternion.identity,
        new ZDOID(1, 2),
        parentVehicleId: 0);

      // Assert: player is detached even for non-vehicle portal targets BEFORE TeleportTo runs
      Assert.That(_sawNullParentInTeleportTo, Is.True);
      Assert.That(player.transform.parent == null, Is.True);
    }
    finally
    {
      harmony.UnpatchAll("com.valheimvehicles.tests.teleportspy");
    }
  }

  [Test]
  public void SetControlling_False_ClearsMatchingPlayerId_AndPreservesDifferentPlayer()
  {
    var vehicleGo = new GameObject("ValheimVehicles_Ship");
    var onboard = vehicleGo.AddComponent<VehicleOnboardController>();

    onboard.SetControlling(1234L, true);
    Assert.That(onboard.playerControllingVehicle, Is.EqualTo(1234L));

    // Releasing a different player must not clear the current controller
    onboard.SetControlling(9999L, false);
    Assert.That(onboard.playerControllingVehicle, Is.EqualTo(1234L));

    // Releasing the controlling player clears it to 0L
    onboard.SetControlling(1234L, false);
    Assert.That(onboard.playerControllingVehicle, Is.EqualTo(0L));

    // Releasing with 0L clears any active controller
    onboard.SetControlling(5678L, true);
    onboard.SetControlling(0L, false);
    Assert.That(onboard.playerControllingVehicle, Is.EqualTo(0L));
  }

  [Test]
  public void ReleasePlayerVehicleControl_ClearsControlAndPreservesVehicle()
  {
    var vehicleGo = new GameObject("ValheimVehicles_Ship");
    var onboard = vehicleGo.AddComponent<VehicleOnboardController>();

    const long playerId = 42L;
    onboard.SetControlling(playerId, true);

    onboard.SetControlling(playerId, false);

    Assert.That(onboard.playerControllingVehicle, Is.EqualTo(0L));
    Assert.That(vehicleGo != null, Is.True);
  }
}
