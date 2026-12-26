using System;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Patches;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using Object = UnityEngine.Object;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class HumanoidEquipPatchTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  private Player? _prevLocalPlayer;
  private bool _prevEditMode;
  private bool _prevManualEditMode;
  private static bool _throwInOnHammerEquipped;

  private static readonly MethodInfo EquipItemPatchMethod =
    typeof(Humanoid_EquipPatch).GetMethod("EquipItemPatch", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly MethodInfo UnequipItemPatchMethod =
    typeof(Humanoid_EquipPatch).GetMethod("UnequipItemPatch", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo LastHoldingHammerField =
    typeof(VehicleHammerInputListener).GetField("_lastHoldingHammer", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo LastSelectedPieceNameField =
    typeof(VehicleHammerInputListener).GetField("_lastSelectedPieceName", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo LastWaterMeshEditVisibleField =
    typeof(VehicleHammerInputListener).GetField("_lastWaterMeshEditVisible", BindingFlags.Instance | BindingFlags.NonPublic)!;

  [SetUp]
  public void SetUp()
  {
    Assert.That(EquipItemPatchMethod, Is.Not.Null, "Expected EquipItemPatch method on Humanoid_EquipPatch.");
    Assert.That(UnequipItemPatchMethod, Is.Not.Null, "Expected UnequipItemPatch method on Humanoid_EquipPatch.");

    _unity = new UnityTestHarness();
    _harmony = new Harmony($"com.valheimvehicles.tests.humanoidequippatch.{Guid.NewGuid():N}");

    _prevLocalPlayer = Player.m_localPlayer;
    _prevEditMode = CreativeModeColliderComponent.IsEditMode;
    _prevManualEditMode = CreativeModeColliderComponent.IsManualEditMode;

    _throwInOnHammerEquipped = false;
    CreativeModeColliderComponent.IsEditMode = false;
    CreativeModeColliderComponent.IsManualEditMode = false;
  }

  [TearDown]
  public void TearDown()
  {
    _throwInOnHammerEquipped = false;
    _harmony.UnpatchAll(_harmony.Id);

    Player.m_localPlayer = _prevLocalPlayer;
    CreativeModeColliderComponent.IsEditMode = _prevEditMode;
    CreativeModeColliderComponent.IsManualEditMode = _prevManualEditMode;

    _unity.Dispose();
  }

  private Player CreatePlayer(string name = "TestPlayer")
  {
    var go = new GameObject(name);
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);
    Player.m_localPlayer = player;
    return player;
  }

  private static ItemDrop.ItemData CreateItem(string? sharedName, string? dropPrefabName = null)
  {
    var item = new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = sharedName!
      }
    };

    if (dropPrefabName != null)
    {
      item.m_dropPrefab = new GameObject(dropPrefabName);
    }

    return item;
  }

  private static bool ThrowOnHammerEquippedPrefix()
  {
    if (_throwInOnHammerEquipped)
    {
      throw new InvalidOperationException("Simulated error inside OnHammerEquipped");
    }

    return true;
  }

  [Test]
  public void EquipItemPatch_NullOrDestroyedInstance_ReturnsWithoutThrowing()
  {
    var hammerItem = CreateItem(WaterZoneEditModeCore.VehicleHammerSharedName);

    Assert.DoesNotThrow(() => EquipItemPatchMethod.Invoke(null, new object?[] { null, hammerItem, true }));

    var player = CreatePlayer();
    Object.DestroyImmediate(player.gameObject);
    Assert.That(player == null, Is.True);

    Assert.DoesNotThrow(() => EquipItemPatchMethod.Invoke(null, new object?[] { player, hammerItem, true }));
  }

  [Test]
  public void EquipItemPatch_NullItemOrNullShared_DoesNotAttachListener()
  {
    var player = CreatePlayer();

    EquipItemPatchMethod.Invoke(null, new object?[] { player, null, true });
    Assert.That(player.GetComponent<VehicleHammerInputListener>() == null, Is.True);

    var itemWithoutShared = new ItemDrop.ItemData { m_shared = null };
    EquipItemPatchMethod.Invoke(null, new object?[] { player, itemWithoutShared, false });
    Assert.That(player.GetComponent<VehicleHammerInputListener>() == null, Is.True);
  }

  [Test]
  public void EquipItemPatch_NonHammerItem_DoesNotAttachListener()
  {
    var player = CreatePlayer();
    var item = CreateItem("$item_hammer", "Hammer");

    EquipItemPatchMethod.Invoke(null, new object?[] { player, item, true });

    Assert.That(player.GetComponent<VehicleHammerInputListener>() == null, Is.True);
  }

  [Test]
  public void EquipItemPatch_CustomHammerBySharedName_AttachesAndEnablesListener()
  {
    var player = CreatePlayer();
    var hammerItem = CreateItem(WaterZoneEditModeCore.VehicleHammerSharedName);

    EquipItemPatchMethod.Invoke(null, new object?[] { player, hammerItem, true });

    var listener = player.GetComponent<VehicleHammerInputListener>();
    Assert.That(listener != null, Is.True);
    Assert.That(listener.enabled, Is.True);
  }

  [Test]
  public void EquipItemPatch_CustomHammerByDropPrefab_ReenablesExistingListener()
  {
    var player = CreatePlayer();
    var existing = player.gameObject.AddComponent<VehicleHammerInputListener>();
    existing.enabled = false;
    var hammerItem = CreateItem("$custom_localized_name", PrefabNames.VehicleHammer);

    EquipItemPatchMethod.Invoke(null, new object?[] { player, hammerItem, false });

    var listener = player.GetComponent<VehicleHammerInputListener>();
    Assert.That(listener != null, Is.True);
    Assert.That(ReferenceEquals(listener, existing), Is.True);
    Assert.That(listener.enabled, Is.True);
  }

  [Test]
  public void EquipItemPatch_WhenOnHammerEquippedThrows_CatchesException()
  {
    var player = CreatePlayer();
    var hammerItem = CreateItem(WaterZoneEditModeCore.VehicleHammerSharedName);
    var target = AccessTools.Method(typeof(VehicleHammerInputListener), nameof(VehicleHammerInputListener.OnHammerEquipped));
    Assert.That(target, Is.Not.Null);

    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(HumanoidEquipPatchTests), nameof(ThrowOnHammerEquippedPrefix)));
    _throwInOnHammerEquipped = true;

    try
    {
      Assert.DoesNotThrow(() => EquipItemPatchMethod.Invoke(null, new object?[] { player, hammerItem, true }));
      Assert.That(player.GetComponent<VehicleHammerInputListener>() == null, Is.True);
    }
    finally
    {
      _throwInOnHammerEquipped = false;
      _harmony.Unpatch(target, HarmonyPatchType.Prefix, _harmony.Id);
    }
  }

  [Test]
  public void UnequipItemPatch_NullOrDestroyedInstanceOrNullItemOrShared_ReturnsSafely()
  {
    var hammerItem = CreateItem(WaterZoneEditModeCore.VehicleHammerSharedName);

    Assert.DoesNotThrow(() => UnequipItemPatchMethod.Invoke(null, new object?[] { null, hammerItem, true }));
    Assert.DoesNotThrow(() => UnequipItemPatchMethod.Invoke(null, new object?[] { null, null, false }));

    var player = CreatePlayer();
    Assert.DoesNotThrow(() => UnequipItemPatchMethod.Invoke(null, new object?[] { player, null, true }));

    var itemWithoutShared = new ItemDrop.ItemData { m_shared = null };
    Assert.DoesNotThrow(() => UnequipItemPatchMethod.Invoke(null, new object?[] { player, itemWithoutShared, true }));

    Object.DestroyImmediate(player.gameObject);
    Assert.That(player == null, Is.True);
    Assert.DoesNotThrow(() => UnequipItemPatchMethod.Invoke(null, new object?[] { player, hammerItem, true }));
  }

  [Test]
  public void UnequipItemPatch_NonHammerItem_LeavesListenerStateUnchanged()
  {
    var player = CreatePlayer();
    var listener = player.gameObject.AddComponent<VehicleHammerInputListener>();
    LastHoldingHammerField.SetValue(listener, true);
    LastSelectedPieceNameField.SetValue(listener, "test_piece");
    LastWaterMeshEditVisibleField.SetValue(listener, false);

    var item = CreateItem("$item_axe", "AxeWood");

    UnequipItemPatchMethod.Invoke(null, new object?[] { player, item, true });

    Assert.That((bool)LastHoldingHammerField.GetValue(listener)!, Is.True);
    Assert.That((string?)LastSelectedPieceNameField.GetValue(listener), Is.EqualTo("test_piece"));
  }

  [Test]
  public void UnequipItemPatch_CustomHammerItem_ResetsListenerHammerState()
  {
    var player = CreatePlayer();
    var listener = player.gameObject.AddComponent<VehicleHammerInputListener>();
    LastHoldingHammerField.SetValue(listener, true);
    LastSelectedPieceNameField.SetValue(listener, "test_piece");
    LastWaterMeshEditVisibleField.SetValue(listener, false);

    var hammerItem = CreateItem(WaterZoneEditModeCore.VehicleHammerSharedName);

    UnequipItemPatchMethod.Invoke(null, new object?[] { player, hammerItem, true });

    Assert.That((bool)LastHoldingHammerField.GetValue(listener)!, Is.False);
    Assert.That((string?)LastSelectedPieceNameField.GetValue(listener), Is.Null);
  }
}
