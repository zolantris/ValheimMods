using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Components;
using ValheimVehicles.RPC;
using Zolantris.ModUtils;

namespace ValheimVehicles.Controllers;

/// <summary>
/// Handles rapid, frame-batched vehicle self-destruction:
/// refunds all onboard piece materials and container items into one or more
/// spawned <see cref="PrefabNames.VehicleDeletionChest"/> containers, then
/// destroys the vehicle root.
/// </summary>
public sealed class VehicleSelfDestructController : MonoBehaviour
{
  private const int PiecesPerFrameBatch = 20;
  private bool _isRunning;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour coroutine launcher adapter; self-destruct policy and chest packing are covered by RailSelfDestructPolicyTests and DeletionChestPackerTests.")]
  public static bool StartSelfDestruct(VehicleManager? vehicleManager)
  {
    if (vehicleManager == null || vehicleManager.PiecesController == null)
    {
      LoggerProvider.LogWarning("[VehicleSelfDestruct] No valid vehicle found to self-destruct.");
      return false;
    }

    if (!vehicleManager.IsRailVehicle)
    {
      LoggerProvider.LogWarning("[VehicleSelfDestruct] Self-destruct is only supported for Rail Vehicles.");
      return false;
    }

    var controller = vehicleManager.GetComponent<VehicleSelfDestructController>();
    if (controller == null)
    {
      controller = vehicleManager.gameObject.AddComponent<VehicleSelfDestructController>();
    }

    if (controller._isRunning)
    {
      return false;
    }

    controller.StartCoroutine(controller.SelfDestructRoutine(vehicleManager));
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity coroutine iterating live ZNetView/Piece/Container instances and spawning deletion chests; packing and deletion logic are covered by DeletionChestPacker and VehicleDeletionCore.")]
  private IEnumerator SelfDestructRoutine(VehicleManager vehicleManager)
  {
    _isRunning = true;

    var piecesController = vehicleManager.PiecesController;
    if (piecesController == null)
    {
      _isRunning = false;
      yield break;
    }

    piecesController.RemovePlayersFromBoat();

    var framePiece = vehicleManager.GetComponent<Piece>();
    if (framePiece != null)
    {
      framePiece.DropResources();
    }

    var originPos = vehicleManager.transform.position;
    var piecesSnapshot = new List<ZNetView>(piecesController.m_pieces);
    var refundItems = new List<RefundItemEntry>();

    // 1. Collect piece recipes & onboard container contents before destroying
    foreach (var pieceNv in piecesSnapshot)
    {
      if (pieceNv == null || !pieceNv.IsValid()) continue;

      var piece = pieceNv.GetComponent<Piece>();
      if (piece != null && piece.m_resources != null)
      {
        foreach (var req in piece.m_resources)
        {
          if (req == null || !req.m_recover || req.m_resItem == null || req.m_amount <= 0) continue;
          var itemPrefabName = req.m_resItem.name;
          var maxStack = req.m_resItem.m_itemData != null && req.m_resItem.m_itemData.m_shared != null
            ? Math.Max(1, req.m_resItem.m_itemData.m_shared.m_maxStackSize)
            : 1;

          refundItems.Add(new RefundItemEntry
          {
            ItemPrefabName = itemPrefabName,
            Stack = req.m_amount,
            MaxStackSize = maxStack,
            Quality = 1,
            Variant = 0
          });
        }
      }

      var container = pieceNv.GetComponent<Container>();
      if (container != null)
      {
        var inv = container.GetInventory();
        if (inv != null)
        {
          foreach (var item in inv.GetAllItems())
          {
            if (item == null || item.m_dropPrefab == null || item.m_stack <= 0) continue;
            var maxStack = item.m_shared != null ? Math.Max(1, item.m_shared.m_maxStackSize) : 1;
            refundItems.Add(new RefundItemEntry
            {
              ItemPrefabName = item.m_dropPrefab.name,
              Stack = item.m_stack,
              MaxStackSize = maxStack,
              Quality = Math.Max(1, item.m_quality),
              Variant = Math.Max(0, item.m_variant)
            });
          }
          inv.RemoveAll();
        }
      }
    }

    // 2. Rapidly destroy onboard pieces in frame batches
    var destroyedInBatch = 0;
    foreach (var pieceNv in piecesSnapshot)
    {
      if (pieceNv == null || !pieceNv.IsValid()) continue;
      pieceNv.ClaimOwnership();
      pieceNv.Destroy();
      destroyedInBatch++;

      if (destroyedInBatch >= PiecesPerFrameBatch)
      {
        destroyedInBatch = 0;
        yield return null;
      }
    }

    // 3. Pack refunded items and spawn deletion chests
    var manifests = DeletionChestPacker.Pack(refundItems);
    SpawnDeletionChests(originPos, manifests);

    // 4. Destroy the vehicle root (authoritatively via server on dedicated/multiplayer servers)
    if (vehicleManager != null)
    {
      if (!VehicleDeletionRPC.RequestSelfDestructVehicle(vehicleManager))
      {
        if (vehicleManager.m_nview != null && vehicleManager.m_nview.IsValid())
        {
          VehicleDeletionRPC.ClaimAndDestroyNetView(vehicleManager.m_nview);
        }
        else
        {
          Destroy(vehicleManager.gameObject);
        }
      }
    }

    LoggerProvider.LogMessage(
      $"[VehicleSelfDestruct] Destroyed {piecesSnapshot.Count} pieces and spawned {manifests.Count} deletion chest(s).");

    _isRunning = false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity prefab instantiation and Container/Inventory population adapter; packing manifests are covered by DeletionChestPacker.")]
  private static void SpawnDeletionChests(Vector3 originPos, List<DeletionChestManifest> manifests)
  {
    if (manifests.Count == 0 || ZNetScene.instance == null) return;

    var chestPrefab = ZNetScene.instance.GetPrefab(PrefabNames.VehicleDeletionChest) ??
                      ZNetScene.instance.GetPrefab("piece_chest_blackmetal") ??
                      ZNetScene.instance.GetPrefab("piece_chest");

    if (chestPrefab == null)
    {
      LoggerProvider.LogWarning("[VehicleSelfDestruct] Could not find deletion chest prefab; refunded items could not be stored.");
      return;
    }

    foreach (var manifest in manifests)
    {
      var spawnPos = originPos + manifest.LocalOffset;
      if (ZoneSystem.instance != null)
      {
        var groundY = ZoneSystem.instance.GetGroundHeight(spawnPos);
        spawnPos.y = Mathf.Max(spawnPos.y, groundY + 0.1f);
      }

      var chestObj = Instantiate(chestPrefab, spawnPos, Quaternion.identity);
      var container = chestObj.GetComponent<Container>();
      if (container == null) continue;

      var inv = container.GetInventory();
      if (inv == null) continue;

      foreach (var entry in manifest.Stacks)
      {
        var itemPrefab = ObjectDB.instance != null
          ? ObjectDB.instance.GetItemPrefab(entry.ItemPrefabName)
          : null;
        if (itemPrefab == null) continue;

        inv.AddItem(itemPrefab, entry.Stack);
      }

      container.Save();
    }
  }
}
