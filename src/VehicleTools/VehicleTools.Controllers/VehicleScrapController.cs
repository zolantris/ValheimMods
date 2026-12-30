using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Patches;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.Fabrication;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.Serialization.Snapshots;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Controllers;

/// <summary>
/// Server-authoritative vehicle scrapping controller.
/// Computes full refunds + onboard container items, validates nearby container slot capacity,
/// prevents double-scrapping, protects Characters, and destroys vehicle pieces via ZNetScene.
/// </summary>
public static class VehicleScrapController
{
  private static GameObject? _scrapHighlightRoot;
  private static LineRenderer? _scrapHighlightLine;

  [ExcludeFromCodeCoverage(Justification = "Valheim VehicleManager ZDO persistent ID lookup adapter.")]
  public static int GetVehiclePersistentIdForGui(VehicleManager vehicle)
  {
    return ResolveVehiclePersistentId(vehicle);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer GUI highlight VFX glue.")]
  public static void SetGuiScrapHighlight(VehicleManager? vehicle)
  {
    ClearGuiScrapHighlight();
    if (vehicle == null)
    {
      return;
    }

    var radius = 5f;
    var renderers = vehicle.GetComponentsInChildren<Renderer>(true);
    for (var i = 0; i < renderers.Length; i++)
    {
      var renderer = renderers[i];
      if (renderer == null)
      {
        continue;
      }

      var horizontalExtent = Mathf.Max(renderer.bounds.extents.x, renderer.bounds.extents.z);
      var distance = (renderer.bounds.center - vehicle.transform.position).magnitude + horizontalExtent;
      radius = Mathf.Max(radius, distance);
    }

    _scrapHighlightRoot = new GameObject("VehicleScrapHighlight");
    _scrapHighlightRoot.transform.SetParent(vehicle.transform, false);
    _scrapHighlightRoot.transform.localPosition = Vector3.zero;

    _scrapHighlightLine = _scrapHighlightRoot.AddComponent<LineRenderer>();
    _scrapHighlightLine.useWorldSpace = false;
    _scrapHighlightLine.loop = true;
    _scrapHighlightLine.positionCount = 64;
    _scrapHighlightLine.startWidth = 0.18f;
    _scrapHighlightLine.endWidth = 0.18f;
    _scrapHighlightLine.startColor = new Color(1f, 0.25f, 0.15f, 1f);
    _scrapHighlightLine.endColor = new Color(1f, 0.55f, 0.25f, 1f);
    _scrapHighlightLine.material = new Material(Shader.Find("Sprites/Default"));

    var points = new Vector3[64];
    for (var i = 0; i < points.Length; i++)
    {
      var angle = i * Mathf.PI * 2f / points.Length;
      points[i] = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
    }
    _scrapHighlightLine.SetPositions(points);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer GUI highlight cleanup glue.")]
  public static void ClearGuiScrapHighlight()
  {
    if (_scrapHighlightRoot != null)
    {
      UnityEngine.Object.Destroy(_scrapHighlightRoot);
    }

    _scrapHighlightRoot = null;
    _scrapHighlightLine = null;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim scene VehicleManager radius scan adapter.")]
  public static List<VehicleManager> FindVehiclesInStationRadius(VehicleStationComponent station)
  {
    var results = new List<VehicleManager>();
    if (station == null)
    {
      return results;
    }

    var radius = FabricationConfig.ScrapVehicleRadius != null
      ? FabricationConfig.ScrapVehicleRadius.Value
      : 80f;
    var radiusSqr = radius * radius;
    var origin = station.transform.position;

    var allVehicles = UnityEngine.Object.FindObjectsOfType<VehicleManager>();
    for (var i = 0; i < allVehicles.Length; i++)
    {
      var vm = allVehicles[i];
      if (vm == null)
      {
        continue;
      }

      if ((vm.transform.position - origin).sqrMagnitude <= radiusSqr)
      {
        results.Add(vm);
      }
    }

    return results;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Piece/Recipe/Container scrap manifest builder adapter.")]
  public static ScrapManifest BuildScrapManifest(VehicleStationComponent station, VehicleManager vehicle)
  {
    var manifest = new ScrapManifest
    {
      VehicleName = vehicle != null
        ? !string.IsNullOrWhiteSpace(vehicle.VehicleName) ? vehicle.VehicleName : vehicle.name
        : "Vehicle"
    };

    if (station == null || vehicle == null)
    {
      return manifest;
    }

    manifest.VehiclePersistentId = ResolveVehiclePersistentId(vehicle);

    var pieces = CollectAllVehiclePieceNetViews(vehicle);
    if (pieces.Count > 0)
    {
      manifest.PieceCount = pieces.Count;
      for (var i = 0; i < pieces.Count; i++)
      {
        var pieceNv = pieces[i];
        if (pieceNv == null)
        {
          continue;
        }

        var piece = pieceNv.GetComponent<Piece>();
        if (piece != null && piece.m_resources != null)
        {
          for (var r = 0; r < piece.m_resources.Length; r++)
          {
            var req = piece.m_resources[r];
            if (req == null || !req.m_recover || req.m_resItem == null || req.m_amount <= 0)
            {
              continue;
            }

            var resName = req.m_resItem.gameObject != null ? req.m_resItem.gameObject.name : req.m_resItem.name;
            if (string.IsNullOrWhiteSpace(resName))
            {
              continue;
            }

            manifest.RefundResources[resName] = manifest.RefundResources.TryGetValue(resName, out var cur)
              ? cur + req.m_amount
              : req.m_amount;
          }
        }

        var container = pieceNv.GetComponent<Container>();
        if (container != null && container.GetInventory() != null)
        {
          var items = container.GetInventory().GetAllItems();
          if (items != null)
          {
            for (var k = 0; k < items.Count; k++)
            {
              var item = items[k];
              if (item == null || item.m_dropPrefab == null || item.m_stack <= 0)
              {
                continue;
              }

              manifest.OnboardContainerItems.Add(new ScrapItemStack(
                item.m_dropPrefab.name,
                item.m_stack,
                item.m_shared != null ? item.m_shared.m_maxStackSize : 1,
                item.m_shared == null || item.m_shared.m_maxStackSize <= 1));
            }
          }
        }
      }
    }

    var nearbyContainers = VehicleFabricationController.FindNearbyContainers(station);
    var freeSlots = CountFreeSlots(nearbyContainers, vehicle);
    ScrapSlotCalculator.PopulateSlotRequirements(manifest, freeSlots, LookupMaxStackSize);
    manifest.RequiredPowerEitr = StationPowerCore.ComputeScrapPowerCost(
      manifest.PieceCount,
      0,
      FabricationConfig.GetPowerConfig());

    return manifest;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server-authoritative scrap entry point using ZNet/ZNetScene.")]
  public static void Server_StartScrap(string stationId, int vehiclePersistentId)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      return;
    }

    // Dedicated servers (or distant zones) may not have scene MonoBehaviours loaded.
    // If either the station or vehicle component is unavailable, run pure ZDO-level scrapping.
    var hasLoadedStation = VehicleStationComponent.ActiveById.TryGetValue(stationId, out var station) && station != null;
    var loadedVehicle = hasLoadedStation ? FindVehicleByPersistentId(station!, vehiclePersistentId) : null;
    if (!hasLoadedStation || loadedVehicle == null || (ZNet.instance.IsDedicated()))
    {
      Server_StartScrapZdo(stationId, vehiclePersistentId);
      return;
    }

    var manifest = BuildScrapManifest(station!, loadedVehicle);
    if (!manifest.CanSafelyScrap)
    {
      var snap = VehicleFabricationController.StateMachine.GetOrCreateStation(stationId);
      snap.StatusMessage = $"Need {manifest.MissingSlots} more container slots to safely scrap.";
      VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    var backupName = VehicleSnapshotFileNameUtility.BuildTimestampedName(
      $"{manifest.VehicleName}_scrapped",
      DateTime.UtcNow);
    if (!VehicleStorageController.SaveVehicleSnapshot(
          loadedVehicle,
          backupName,
          "Scrap",
          out var backupPath))
    {
      var snap = VehicleFabricationController.StateMachine.GetOrCreateStation(stationId);
      snap.StatusMessage = "Scrap aborted: could not create vehicle backup.";
      VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      LoggerProvider.LogWarning($"[VehicleScrap] Scrap aborted; backup could not be written for vehicle {vehiclePersistentId}");
      return;
    }

    LoggerProvider.LogMessage($"[VehicleScrap] Backup saved before scrapping: {backupPath}");

    var scrapPowerConfig = FabricationConfig.GetPowerConfig();
    if (!VehicleFabricationController.TryAcquireStationPower(
          stationId,
          manifest.RequiredPowerEitr,
          scrapPowerConfig,
          out var powerReservation,
          out var powerError))
    {
      var snap = VehicleFabricationController.StateMachine.GetOrCreateStation(stationId);
      snap.StatusMessage = powerError;
      VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      LoggerProvider.LogWarning($"[VehicleScrap] Scrap aborted for vehicle {vehiclePersistentId}: {powerError}");
      return;
    }

    if (!VehicleFabricationController.StateMachine.TryBeginScrap(
          stationId, vehiclePersistentId, manifest.PieceCount, out var error))
    {
      powerReservation.Refund();
      LoggerProvider.LogWarning($"[VehicleScrap] Scrap rejected for vehicle {vehiclePersistentId}: {error}");
      return;
    }

    VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
    station!.StartCoroutine(ScrapVehicleCoroutine(stationId, station!, loadedVehicle, vehiclePersistentId, manifest));
  }

  /// <summary>
  /// Pure data-level ZDO scrapping path for dedicated servers and unloaded zones.
  /// Reads piece/container ZDOs directly from ZDOMan, updates nearby eligible container ZDOs
  /// via LogisticsZdoInventoryHelper, and destroys vehicle/piece ZDOs without requiring scene components.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan unloaded-vehicle scrap adapter.")]
  private static void Server_StartScrapZdo(string stationId, int vehiclePersistentId)
  {
    if (ZDOMan.instance == null || ZNetScene.instance == null)
    {
      return;
    }

    if (!TryGetStationPosition(stationId, out var stationPos))
    {
      LoggerProvider.LogWarning($"[VehicleScrap] Station {stationId} position not found for ZDO scrap.");
      return;
    }

    var vehicleZdo = ZdoWatchController.Instance?.GetZdo(vehiclePersistentId);
    if (vehicleZdo == null || !vehicleZdo.IsValid())
    {
      LoggerProvider.LogWarning($"[VehicleScrap] Vehicle ZDO {vehiclePersistentId} not found.");
      return;
    }

    var pieceZdos = FindVehiclePieceZdos(vehiclePersistentId);
    var refundResources = new Dictionary<string, int>(StringComparer.Ordinal);
    var onboardStacks = new List<ScrapItemStack>();
    var onboardItems = new List<ItemDrop.ItemData>();

    for (var i = 0; i < pieceZdos.Count; i++)
    {
      var pzdo = pieceZdos[i];
      var prefab = ZNetScene.instance.GetPrefab(pzdo.GetPrefab());
      if (prefab == null)
      {
        continue;
      }

      var piece = prefab.GetComponent<Piece>();
      if (piece != null && piece.m_resources != null)
      {
        for (var r = 0; r < piece.m_resources.Length; r++)
        {
          var req = piece.m_resources[r];
          if (req == null || !req.m_recover || req.m_resItem == null || req.m_amount <= 0)
          {
            continue;
          }

          var resName = req.m_resItem.gameObject != null ? req.m_resItem.gameObject.name : req.m_resItem.name;
          if (!string.IsNullOrWhiteSpace(resName))
          {
            refundResources[resName] = refundResources.TryGetValue(resName, out var cur) ? cur + req.m_amount : req.m_amount;
          }
        }
      }

      var containerPrefab = prefab.GetComponent<Container>();
      if (containerPrefab != null)
      {
        var inv = LogisticsZdoInventoryHelper.DecodeFromZdo(pzdo, containerPrefab.m_width, containerPrefab.m_height);
        var items = inv.GetAllItems();
        for (var k = 0; k < items.Count; k++)
        {
          var item = items[k];
          if (item == null || item.m_dropPrefab == null || item.m_stack <= 0)
          {
            continue;
          }

          onboardItems.Add(item);
          onboardStacks.Add(new ScrapItemStack(
            item.m_dropPrefab.name,
            item.m_stack,
            item.m_shared != null ? item.m_shared.m_maxStackSize : 1,
            item.m_shared == null || item.m_shared.m_maxStackSize <= 1));
        }
      }
    }

    var targetContainerZdos = FindEligibleContainerZdos(stationPos);
    var freeSlots = 0;
    for (var i = 0; i < targetContainerZdos.Count; i++)
    {
      var (czdo, w, h) = targetContainerZdos[i];
      var inv = LogisticsZdoInventoryHelper.DecodeFromZdo(czdo, w, h);
      freeSlots += inv.GetEmptySlots();
    }

    var manifest = new ScrapManifest
    {
      VehiclePersistentId = vehiclePersistentId,
      PieceCount = pieceZdos.Count,
      RefundResources = refundResources,
      OnboardContainerItems = onboardStacks,
      RequiredPowerEitr = StationPowerCore.ComputeScrapPowerCost(pieceZdos.Count, 0, FabricationConfig.GetPowerConfig())
    };
    ScrapSlotCalculator.PopulateSlotRequirements(manifest, freeSlots, LookupMaxStackSize);

    if (!manifest.CanSafelyScrap)
    {
      var snap = VehicleFabricationController.StateMachine.GetOrCreateStation(stationId);
      snap.StatusMessage = $"Need {manifest.MissingSlots} more container slots to safely scrap.";
      VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    var backupName = $"Vehicle_{vehiclePersistentId}_scrapped";
    if (!VehicleStorageController.SaveVehicleZdoSnapshot(
          vehicleZdo,
          pieceZdos,
          backupName,
          out var backupPath))
    {
      var snap = VehicleFabricationController.StateMachine.GetOrCreateStation(stationId);
      snap.StatusMessage = "Scrap aborted: could not create vehicle backup.";
      VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      LoggerProvider.LogWarning($"[VehicleScrap] ZDO scrap aborted; backup could not be written for vehicle {vehiclePersistentId}");
      return;
    }

    LoggerProvider.LogMessage($"[VehicleScrap] ZDO backup saved before scrapping: {backupPath}");

    var zdoScrapPowerConfig = FabricationConfig.GetPowerConfig();
    if (!VehicleFabricationController.TryAcquireStationPower(
          stationId,
          manifest.RequiredPowerEitr,
          zdoScrapPowerConfig,
          out var zdoPowerReservation,
          out var zdoPowerError))
    {
      var snap = VehicleFabricationController.StateMachine.GetOrCreateStation(stationId);
      snap.StatusMessage = zdoPowerError;
      VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      LoggerProvider.LogWarning($"[VehicleScrap] ZDO scrap aborted for vehicle {vehiclePersistentId}: {zdoPowerError}");
      return;
    }

    if (!VehicleFabricationController.StateMachine.TryBeginScrap(
          stationId, vehiclePersistentId, pieceZdos.Count, out var error))
    {
      zdoPowerReservation.Refund();
      LoggerProvider.LogWarning($"[VehicleScrap] ZDO scrap rejected for vehicle {vehiclePersistentId}: {error}");
      return;
    }

    VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);

    var runner = ValheimVehiclesPlugin.Instance;
    if (runner != null)
    {
      runner.StartCoroutine(ScrapVehicleZdoCoroutine(
        stationId, stationPos, vehiclePersistentId, vehicleZdo, pieceZdos, onboardItems, refundResources, targetContainerZdos));
    }
    else
    {
      ExecuteZdoScrapImmediate(
        stationId, vehiclePersistentId, vehicleZdo, pieceZdos, onboardItems, refundResources, targetContainerZdos);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan ownership claim and ZDO sanitization adapter.")]
  private static void ClaimAndSanitizeScrapZdos(ZDO vehicleZdo, List<ZDO> pieceZdos)
  {
    var serverSessionId = ZDOMan.GetSessionID();
    if (vehicleZdo != null && vehicleZdo.IsValid())
    {
      vehicleZdo.SetOwner(serverSessionId);
    }

    for (var i = 0; i < pieceZdos.Count; i++)
    {
      var pzdo = pieceZdos[i];
      if (pzdo == null || !pzdo.IsValid())
      {
        continue;
      }

      // Claim ownership immediately on the server so clients stop running
      // WearNTear.UpdateSupport / DropResources while pieces are dismantled.
      pzdo.SetOwner(serverSessionId);

      // Clear onboard container inventory ZDO data immediately so no client
      // can drop or loot items that are being refunded into station containers.
      if (!string.IsNullOrEmpty(pzdo.GetString(ZDOVars.s_items)))
      {
        pzdo.Set(ZDOVars.s_items, string.Empty);
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan scrap coroutine adapter.")]
  private static IEnumerator ScrapVehicleZdoCoroutine(
    string stationId,
    Vector3 stationPos,
    int vehiclePersistentId,
    ZDO vehicleZdo,
    List<ZDO> pieceZdos,
    List<ItemDrop.ItemData> onboardItems,
    Dictionary<string, int> refundResources,
    List<(ZDO Zdo, int Width, int Height)> targetContainers)
  {
    ClaimAndSanitizeScrapZdos(vehicleZdo, pieceZdos);
    DepositItemsIntoContainerZdos(onboardItems, targetContainers);
    DepositRefundResourcesIntoContainerZdos(refundResources, targetContainers);

    var instant = FabricationConfig.InstantScrap != null && FabricationConfig.InstantScrap.Value;
    var piecesPerSec = FabricationConfig.ScrapPiecesPerSecond != null
      ? Mathf.Max(1f, FabricationConfig.ScrapPiecesPerSecond.Value)
      : 16f;
    var delayPerPiece = instant ? 0f : 1f / piecesPerSec;
    var stationOrigin = stationPos + Vector3.up * 2.5f;
    var vehicleFallbackPos = vehicleZdo.GetPosition();
    var beamDuration = VehicleFabricationZdoCore.ComputeScrapBeamDuration(delayPerPiece);

    var scrapped = 0;
    for (var i = 0; i < pieceZdos.Count; i++)
    {
      var pieceZdo = pieceZdos[i];
      if (!instant && pieceZdo != null)
      {
        var piecePos = pieceZdo.GetPosition();
        if (piecePos == Vector3.zero)
        {
          piecePos = vehicleFallbackPos;
        }

        FabricationRPC.BroadcastPieceLightningVfx(stationOrigin, piecePos, stationOrigin, beamDuration);
      }

      DestroyZdoSafe(pieceZdo);
      scrapped++;
      VehicleFabricationController.StateMachine.UpdateScrapProgress(stationId, scrapped);
      if (scrapped % 5 == 0 || scrapped == pieceZdos.Count)
      {
        VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      }

      if (delayPerPiece > 0f)
      {
        yield return new WaitForSeconds(delayPerPiece);
      }
    }

    DestroyZdoSafe(vehicleZdo);
    VehicleFabricationController.StateMachine.CompleteScrap(stationId, vehiclePersistentId, keepVehicleLocked: true);
    VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan immediate scrap execution adapter.")]
  private static void ExecuteZdoScrapImmediate(
    string stationId,
    int vehiclePersistentId,
    ZDO vehicleZdo,
    List<ZDO> pieceZdos,
    List<ItemDrop.ItemData> onboardItems,
    Dictionary<string, int> refundResources,
    List<(ZDO Zdo, int Width, int Height)> targetContainers)
  {
    ClaimAndSanitizeScrapZdos(vehicleZdo, pieceZdos);
    DepositItemsIntoContainerZdos(onboardItems, targetContainers);
    DepositRefundResourcesIntoContainerZdos(refundResources, targetContainers);
    for (var i = 0; i < pieceZdos.Count; i++)
    {
      DestroyZdoSafe(pieceZdos[i]);
    }

    DestroyZdoSafe(vehicleZdo);
    VehicleFabricationController.StateMachine.CompleteScrap(stationId, vehiclePersistentId, keepVehicleLocked: true);
    VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim RailNetworkController station position lookup adapter.")]
  private static bool TryGetStationPosition(string stationId, out Vector3 position)
  {
    if (VehicleStationComponent.ActiveById.TryGetValue(stationId, out var station) && station != null)
    {
      position = station.transform.position;
      return true;
    }

    if (Zolantris.ModUtils.Interfaces.RailServiceRegistry.Current.TryGetStationPose(stationId, out var railPos, out _))
    {
      position = railPos;
      return true;
    }

    position = Vector3.zero;
    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan vehicle piece ZDO query adapter.")]
  private static List<ZDO> FindVehiclePieceZdos(int vehiclePersistentId)
  {
    var results = new List<ZDO>();
    if (ZDOMan.instance == null || ZDOMan.instance.m_objectsByID == null)
    {
      return results;
    }

    // BFS over MBParentId and SwivelParentId so swivel-parented pieces are also included.
    var parentIds = new HashSet<int> { vehiclePersistentId };
    var seenZdos = new HashSet<ZDOID>();
    var addedAny = true;

    while (addedAny)
    {
      addedAny = false;
      foreach (var zdo in ZDOMan.instance.m_objectsByID.Values)
      {
        if (zdo == null || !zdo.IsValid() || seenZdos.Contains(zdo.m_uid))
        {
          continue;
        }

        var mbParent = zdo.GetInt(VehicleZdoVars.MBParentId, 0);
        var swivelParent = zdo.GetInt(VehicleZdoVars.SwivelParentId, 0);
        if (!parentIds.Contains(mbParent) && !parentIds.Contains(swivelParent))
        {
          continue;
        }

        var prefab = ZNetScene.instance?.GetPrefab(zdo.GetPrefab());
        if (prefab != null && prefab.GetComponent<Character>() != null)
        {
          continue;
        }

        seenZdos.Add(zdo.m_uid);
        results.Add(zdo);

        if (ZdoWatchController.GetPersistentID(zdo, out var childPid) && childPid != 0)
        {
          if (parentIds.Add(childPid))
          {
            addedAny = true;
          }
        }
      }
    }

    // Destroy deepest children (swivel-attached pieces) before their parent swivels.
    results.Reverse();
    return results;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan eligible container ZDO query adapter.")]
  private static List<(ZDO Zdo, int Width, int Height)> FindEligibleContainerZdos(Vector3 stationPos)
  {
    var results = new List<(ZDO, int, int)>();
    if (ZDOMan.instance == null || ZDOMan.instance.m_objectsByID == null || ZNetScene.instance == null)
    {
      return results;
    }

    var radius = FabricationConfig.ScrapVehicleRadius != null
      ? FabricationConfig.ScrapVehicleRadius.Value
      : 80f;
    var radiusSqr = radius * radius;
    var ignoreRegex = FabricationConfig.ScrapIgnoredContainerPrefabRegex != null
      ? FabricationConfig.ScrapIgnoredContainerPrefabRegex.Value
      : string.Empty;

    foreach (var zdo in ZDOMan.instance.m_objectsByID.Values)
    {
      if (zdo == null || !zdo.IsValid())
      {
        continue;
      }

      if ((zdo.GetPosition() - stationPos).sqrMagnitude > radiusSqr)
      {
        continue;
      }

      // Exclude any container attached to ANY vehicle.
      if (zdo.GetInt(VehicleZdoVars.MBParentId, 0) != 0)
      {
        continue;
      }

      var prefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
      if (prefab == null)
      {
        continue;
      }

      var container = prefab.GetComponent<Container>();
      if (container == null)
      {
        continue;
      }

      // Exclude Logistics Supply / Buffer / Demand crates and ignored prefabs.
      if (LogisticsPrefabNames.IsLogisticsPrefab(prefab.name) ||
          ScrapContainerFilter.IsPrefabIgnored(prefab.name, ignoreRegex))
      {
        continue;
      }

      results.Add((zdo, container.m_width, container.m_height));
    }

    return results;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan container item deposit adapter.")]
  private static void DepositItemsIntoContainerZdos(
    List<ItemDrop.ItemData> items,
    List<(ZDO Zdo, int Width, int Height)> containers)
  {
    var remaining = items;
    for (var i = 0; i < containers.Count && remaining.Count > 0; i++)
    {
      var (zdo, w, h) = containers[i];
      if (zdo == null || !zdo.IsValid())
      {
        continue;
      }

      var inv = LogisticsZdoInventoryHelper.DecodeFromZdo(zdo, w, h);
      LogisticsZdoInventoryHelper.TryAddItems(inv, remaining, out remaining);
      zdo.SetOwner(ZDOMan.GetSessionID());
      LogisticsZdoInventoryHelper.SaveToZdo(zdo, inv);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan refund resource deposit adapter.")]
  private static void DepositRefundResourcesIntoContainerZdos(
    Dictionary<string, int> refunds,
    List<(ZDO Zdo, int Width, int Height)> containers)
  {
    if (PrefabManager.Instance == null)
    {
      return;
    }

    var itemsToDeposit = new List<ItemDrop.ItemData>();
    foreach (var kvp in refunds)
    {
      var prefab = PrefabManager.Instance.GetPrefab(kvp.Key);
      var drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
      if (drop == null || drop.m_itemData == null)
      {
        continue;
      }

      var maxStack = Math.Max(1, drop.m_itemData.m_shared?.m_maxStackSize ?? 1);
      var remaining = kvp.Value;
      while (remaining > 0)
      {
        var chunk = Math.Min(remaining, maxStack);
        var clone = drop.m_itemData.Clone();
        clone.m_dropPrefab = prefab;
        clone.m_stack = chunk;
        itemsToDeposit.Add(clone);
        remaining -= chunk;
      }
    }

    DepositItemsIntoContainerZdos(itemsToDeposit, containers);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan safe ZDO destroy adapter.")]
  private static void DestroyZdoSafe(ZDO zdo)
  {
    if (zdo == null || !zdo.IsValid())
    {
      return;
    }

    if (ZNetScene.instance != null &&
        ZNetScene.instance.m_instances != null &&
        ZNetScene.instance.m_instances.TryGetValue(zdo, out var nview) &&
        nview != null && nview.gameObject != null)
    {
      ZNetScene.instance.Destroy(nview.gameObject);
      return;
    }

    zdo.SetOwner(ZDOMan.GetSessionID());
    ZDOMan.instance?.DestroyZDO(zdo);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetScene loaded-vehicle scrap coroutine adapter.")]
  private static IEnumerator ScrapVehicleCoroutine(
    string stationId,
    VehicleStationComponent station,
    VehicleManager vehicle,
    int vehiclePersistentId,
    ScrapManifest manifest)
  {
    // Freeze vehicle physics and eject/protect all characters.
    var rb = vehicle.GetComponent<Rigidbody>();
    if (rb != null)
    {
      rb.isKinematic = true;
    }

    if (vehicle.PiecesController != null)
    {
      vehicle.PiecesController.RemovePlayersFromBoat();
    }

    var targetContainers = FilterEligibleScrapContainers(
      VehicleFabricationController.FindNearbyContainers(station),
      vehicle);

    // 1. Collect ALL vehicle pieces (including swivel-parented pieces & nested ZNetViews)
    // and immediately lock WearNTear on every piece (server + clients via ZDO) so nothing can break/drop loot.
    var pieces = CollectAllVehiclePieceNetViews(vehicle);
    for (var i = 0; i < pieces.Count; i++)
    {
      FabricationWearNTearGuard.MarkProtected(pieces[i]);
    }

    for (var i = 0; i < pieces.Count; i++)
    {
      var pieceNv = pieces[i];
      if (pieceNv == null)
      {
        continue;
      }

      var container = pieceNv.GetComponent<Container>();
      if (container == null || container.GetInventory() == null)
      {
        continue;
      }

      var onboardItems = new List<ItemDrop.ItemData>(container.GetInventory().GetAllItems());
      DepositItemsIntoContainers(onboardItems, targetContainers);
      container.GetInventory().RemoveAll();
    }

    // 2. Deposit generated refund resources into nearby containers.
    DepositRefundResources(manifest.RefundResources, targetContainers);

    // 3. Delete only vehicle pieces via ZNetScene.instance.Destroy (never WearNTear.Destroy, never Characters).
    var instant = FabricationConfig.InstantScrap != null && FabricationConfig.InstantScrap.Value;
    var stationOrigin = station != null ? station.transform.position + Vector3.up * 2.5f : vehicle.transform.position + Vector3.up * 3f;
    const int ConcurrentBatchSize = 3;
    const float FlyDurationSeconds = 0.28f;

    var scrapped = 0;
    for (var i = 0; i < pieces.Count;)
    {
      var batch = new List<ZNetView>(ConcurrentBatchSize);
      while (batch.Count < ConcurrentBatchSize && i < pieces.Count)
      {
        var candidate = pieces[i++];
        if (candidate == null || candidate.gameObject == null || candidate.GetComponent<Character>() != null)
        {
          continue;
        }

        batch.Add(candidate);
      }

      if (batch.Count == 0)
      {
        break;
      }

      if (!instant)
      {
        var animated = new List<(ZNetView Nv, Vector3 StartPos, Vector3 TargetPos, Vector3 StartScale, LineRenderer? Beam)>(batch.Count);

        for (var b = 0; b < batch.Count; b++)
        {
          var pieceNv = batch[b];
          var startPos = pieceNv.transform.position;
          var targetPos = FindClosestContainerPosition(startPos, targetContainers, stationOrigin);

          // Anything with a Rigidbody is zapped briefly and removed immediately without flying.
          if (pieceNv.GetComponent<Rigidbody>() != null || pieceNv.GetComponentInChildren<Rigidbody>() != null)
          {
            SpawnLightningArc(stationOrigin, startPos, 0.2f);
            DestroyPieceNetView(pieceNv);
            scrapped++;
            continue;
          }

          // Disable colliders and detach so the piece can levitate cleanly to its target chest.
          var colliders = pieceNv.GetComponentsInChildren<Collider>(true);
          for (var c = 0; c < colliders.Length; c++)
          {
            if (colliders[c] != null)
            {
              colliders[c].enabled = false;
            }
          }

          pieceNv.transform.SetParent(null, true);
          var beam = CreateLightningBeam(stationOrigin, startPos);
          FabricationRPC.BroadcastPieceLightningVfx(stationOrigin, startPos, targetPos, FlyDurationSeconds);
          animated.Add((pieceNv, startPos, targetPos, pieceNv.transform.localScale, beam));
        }

        if (animated.Count > 0)
        {
          var elapsed = 0f;
          while (elapsed < FlyDurationSeconds)
          {
            elapsed += Time.deltaTime;
            var t = Mathf.Clamp01(elapsed / FlyDurationSeconds);
            var ease = t * t * (3f - 2f * t);
            var arcHeight = Mathf.Sin(t * Mathf.PI) * 1.5f;

            for (var a = 0; a < animated.Count; a++)
            {
              var item = animated[a];
              if (item.Nv == null || item.Nv.gameObject == null)
              {
                continue;
              }

              var pos = Vector3.Lerp(item.StartPos, item.TargetPos, ease);
              pos.y += arcHeight;
              item.Nv.transform.position = pos;
              item.Nv.transform.localScale = Vector3.Lerp(item.StartScale, Vector3.one * 0.05f, ease);

              if (item.Beam != null)
              {
                UpdateLightningArc(item.Beam, stationOrigin, pos);
              }
            }

            yield return null;
          }

          for (var a = 0; a < animated.Count; a++)
          {
            if (animated[a].Beam != null)
            {
              UnityEngine.Object.Destroy(animated[a].Beam!.gameObject);
            }

            DestroyPieceNetView(animated[a].Nv);
            scrapped++;
          }
        }
      }
      else
      {
        for (var b = 0; b < batch.Count; b++)
        {
          DestroyPieceNetView(batch[b]);
          scrapped++;
        }
      }

      VehicleFabricationController.StateMachine.UpdateScrapProgress(stationId, scrapped);
      VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
    }

    if (vehicle != null && vehicle.gameObject != null)
    {
      var rootNv = vehicle.m_nview != null ? vehicle.m_nview : vehicle.GetComponentInParent<ZNetView>();
      var rootZdo = rootNv != null && rootNv.IsValid() ? rootNv.GetZDO() : null;
      if (rootZdo != null && rootZdo.IsValid())
      {
        rootNv!.ClaimOwnership();
        rootZdo.SetOwner(ZDOMan.GetSessionID());
      }

      var rootGo = rootNv != null ? rootNv.gameObject : vehicle.gameObject;
      if (ZNetScene.instance != null && rootGo != null)
      {
        ZNetScene.instance.Destroy(rootGo);
      }

      if (rootZdo != null && rootZdo.IsValid())
      {
        ZDOMan.instance?.DestroyZDO(rootZdo);
      }
    }

    VehicleFabricationController.StateMachine.CompleteScrap(stationId, vehiclePersistentId, keepVehicleLocked: true);
    VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetScene piece destruction adapter.")]
  private static void DestroyPieceNetView(ZNetView? pieceNv)
  {
    if (pieceNv == null || pieceNv.gameObject == null)
    {
      return;
    }

    var pieceZdo = pieceNv.IsValid() ? pieceNv.GetZDO() : null;
    if (pieceZdo != null && pieceZdo.IsValid())
    {
      pieceNv.ClaimOwnership();
      pieceZdo.SetOwner(ZDOMan.GetSessionID());
    }

    if (ZNetScene.instance != null)
    {
      ZNetScene.instance.Destroy(pieceNv.gameObject);
    }

    if (pieceZdo != null && pieceZdo.IsValid())
    {
      ZDOMan.instance?.DestroyZDO(pieceZdo);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Container position lookup adapter.")]
  private static Vector3 FindClosestContainerPosition(
    Vector3 fromPos,
    List<Container> containers,
    Vector3 fallbackPos)
  {
    var bestPos = fallbackPos;
    var bestDistSqr = float.MaxValue;
    for (var i = 0; i < containers.Count; i++)
    {
      var c = containers[i];
      if (c == null)
      {
        continue;
      }

      var pos = c.transform.position + Vector3.up * 0.5f;
      var distSqr = (pos - fromPos).sqrMagnitude;
      if (distSqr < bestDistSqr)
      {
        bestDistSqr = distSqr;
        bestPos = pos;
      }
    }

    return bestPos;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer client lightning beam VFX coroutine.")]
  public static IEnumerator PlayClientLightningBeamCoroutine(
    Vector3 stationOrigin,
    Vector3 startPos,
    Vector3 targetPos,
    float duration)
  {
    var beam = CreateLightningBeam(stationOrigin, startPos);
    var elapsed = 0f;
    while (elapsed < duration)
    {
      elapsed += Time.deltaTime;
      var t = Mathf.Clamp01(elapsed / duration);
      var ease = t * t * (3f - 2f * t);
      var pos = Vector3.Lerp(startPos, targetPos, ease);
      pos.y += Mathf.Sin(t * Mathf.PI) * 1.5f;
      if (beam != null)
      {
        UpdateLightningArc(beam, stationOrigin, pos);
      }

      yield return null;
    }

    if (beam != null)
    {
      UnityEngine.Object.Destroy(beam.gameObject);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity client piece fly-in VFX coroutine.")]
  public static IEnumerator PlayClientPieceFlyInCoroutine(
    ZDOID pieceZdoId,
    Vector3 startPos,
    Vector3 targetPos,
    float duration)
  {
    if (pieceZdoId == ZDOID.None || ZNetScene.instance == null)
    {
      yield break;
    }

    GameObject? pieceGo = null;
    var waitElapsed = 0f;
    const float maxWaitSeconds = 1.5f;
    while (pieceGo == null && waitElapsed < maxWaitSeconds)
    {
      pieceGo = ZNetScene.instance.FindInstance(pieceZdoId);
      if (pieceGo != null)
      {
        break;
      }

      waitElapsed += Time.deltaTime;
      yield return null;
    }

    if (pieceGo == null)
    {
      yield break;
    }

    var targetScale = pieceGo.transform.localScale;
    var finalWorldPos = pieceGo.transform.position;
    var cols = pieceGo.GetComponentsInChildren<Collider>(true);
    var reenableCols = new List<Collider>(cols.Length);
    for (var i = 0; i < cols.Length; i++)
    {
      if (cols[i] != null && cols[i].enabled)
      {
        cols[i].enabled = false;
        reenableCols.Add(cols[i]);
      }
    }

    var elapsed = 0f;
    var safeDuration = Mathf.Max(0.05f, duration);
    while (elapsed < safeDuration)
    {
      if (pieceGo == null)
      {
        yield break;
      }

      elapsed += Time.deltaTime;
      var t = Mathf.Clamp01(elapsed / safeDuration);
      var eased = 1f - (1f - t) * (1f - t);
      pieceGo.transform.position = Vector3.Lerp(startPos, finalWorldPos, eased);
      pieceGo.transform.localScale = Vector3.Lerp(targetScale * 0.05f, targetScale, eased);
      yield return null;
    }

    if (pieceGo != null)
    {
      pieceGo.transform.position = finalWorldPos;
      pieceGo.transform.localScale = targetScale;
      for (var i = 0; i < reenableCols.Count; i++)
      {
        if (reenableCols[i] != null)
        {
          reenableCols[i].enabled = true;
        }
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer creation VFX glue.")]
  private static LineRenderer CreateLightningBeam(Vector3 start, Vector3 end)
  {
    var go = new GameObject("ScrapLightningBeam");
    var controller = go.AddComponent<global::Zolantris.ModUtils.EitrTransferBeamController>();
    var preset = global::Zolantris.ModUtils.EitrTransferBeamConfig.CreateScrapperPreset();
    var widthScale = Mathf.Clamp(LogisticsBridgeRegistry.Current.EitrTransferBeamWidthScale, 0.1f, 3.0f);
    preset.StartWidth *= widthScale;
    preset.EndWidth *= widthScale;
    var mat = global::ValheimVehicles.Prefabs.LoadValheimVehicleAssets.EitrTransferBeamMaterial;
    if (mat == null)
    {
      var shader = Shader.Find("Custom/EitrTransferBeam") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
      if (shader != null) mat = new Material(shader);
    }

    controller.Config = preset;
    controller.Initialize(mat);
    controller.SetPath(start, end, isSegmentBlocked: null, applyJitter: true);
    return controller.Line;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer arc animation VFX glue.")]
  private static void UpdateLightningArc(LineRenderer lr, Vector3 start, Vector3 end)
  {
    if (lr == null) return;
    var controller = lr.GetComponent<global::Zolantris.ModUtils.EitrTransferBeamController>();
    if (controller != null)
    {
      controller.SetPath(start, end, isSegmentBlocked: null, applyJitter: true);
      return;
    }

    var segments = lr.positionCount;
    var delta = end - start;
    var dist = delta.magnitude;
    var dir = dist > 0.001f ? delta / dist : Vector3.forward;
    var refUp = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up;
    var right = Vector3.Cross(dir, refUp).normalized;
    var up = Vector3.Cross(right, dir).normalized;
    var amplitude = Mathf.Clamp(dist * 0.08f, 0.35f, 1.35f);

    for (var i = 0; i < segments; i++)
    {
      var t = i / (float)(segments - 1);
      var pt = Vector3.Lerp(start, end, t);
      if (i > 0 && i < segments - 1)
      {
        var envelope = Mathf.Sin(t * Mathf.PI);
        var zigSign = (i % 2 == 0) ? 1f : -1f;
        var zigOffset = right * (zigSign * amplitude * UnityEngine.Random.Range(0.45f, 1.0f) * envelope);
        var verticalOffset = up * (UnityEngine.Random.Range(-1f, 1f) * amplitude * 0.75f * envelope);
        var frizz = UnityEngine.Random.insideUnitSphere * (amplitude * 0.35f * envelope);
        pt += zigOffset + verticalOffset + frizz;
      }

      lr.SetPosition(i, pt);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer lightning arc spawn VFX glue.")]
  private static void SpawnLightningArc(Vector3 start, Vector3 end, float duration)
  {
    var lr = CreateLightningBeam(start, end);
    UnityEngine.Object.Destroy(lr.gameObject, duration);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim VehicleManager piece ZNetView collection adapter.")]
  private static List<ZNetView> CollectAllVehiclePieceNetViews(VehicleManager vehicle)
  {
    var results = new List<ZNetView>();
    if (vehicle == null)
    {
      return results;
    }

    var rootNv = vehicle.m_nview != null ? vehicle.m_nview : vehicle.GetComponentInParent<ZNetView>();
    var seen = new HashSet<ZNetView>();

    void TryAdd(ZNetView? nv)
    {
      if (nv == null || nv == rootNv || !seen.Add(nv))
      {
        return;
      }

      if (nv.GetComponent<Character>() != null)
      {
        return;
      }

      results.Add(nv);
    }

    if (vehicle.PiecesController != null && vehicle.PiecesController.m_pieces != null)
    {
      for (var i = 0; i < vehicle.PiecesController.m_pieces.Count; i++)
      {
        TryAdd(vehicle.PiecesController.m_pieces[i]);
      }
    }

    var rootTransform = rootNv != null ? rootNv.transform : vehicle.transform;
    var childNetViews = rootTransform.GetComponentsInChildren<ZNetView>(true);
    for (var i = 0; i < childNetViews.Length; i++)
    {
      TryAdd(childNetViews[i]);
    }

    // Destroy deepest children first (e.g. swivel-attached pieces before their parent swivels)
    // so destroying a parent never orphans child ZNetViews in ZNetScene.
    results.Sort((a, b) => GetTransformDepth(b.transform).CompareTo(GetTransformDepth(a.transform)));
    return results;
  }

  internal static int GetTransformDepth(Transform? t)
  {
    var depth = 0;
    while (t != null)
    {
      depth++;
      t = t.parent;
    }

    return depth;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetView/ZDO persistent ID lookup adapter.")]
  private static int ResolveVehiclePersistentId(VehicleManager vehicle)
  {
    if (vehicle == null)
    {
      return 0;
    }

    if (vehicle.PersistentZdoId != 0)
    {
      return vehicle.PersistentZdoId;
    }

    var nv = vehicle.m_nview != null ? vehicle.m_nview : vehicle.GetComponentInParent<ZNetView>();
    if (nv != null && nv.IsValid())
    {
      return ZdoWatchController.Instance.GetOrCreatePersistentID(nv.GetZDO());
    }

    return 0;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim VehicleManager persistent ID search adapter.")]
  private static VehicleManager? FindVehicleByPersistentId(VehicleStationComponent station, int persistentId)
  {
    var vehicles = FindVehiclesInStationRadius(station);
    for (var i = 0; i < vehicles.Count; i++)
    {
      var vm = vehicles[i];
      if (vm == null)
      {
        continue;
      }

      if (ResolveVehiclePersistentId(vm) == persistentId)
      {
        return vm;
      }
    }

    return null;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Container eligibility filter adapter.")]
  private static List<Container> FilterEligibleScrapContainers(List<Container> containers, VehicleManager? excludeVehicle)
  {
    var filtered = new List<Container>(containers.Count);
    for (var i = 0; i < containers.Count; i++)
    {
      var c = containers[i];
      if (c == null)
      {
        continue;
      }

      // Exclude containers on the vehicle being scrapped OR on any other vehicle.
      if (excludeVehicle != null && c.transform.IsChildOf(excludeVehicle.transform))
      {
        continue;
      }

      if (c.GetComponentInParent<VehicleManager>() != null ||
          c.GetComponentInParent<VehiclePiecesController>() != null)
      {
        continue;
      }

      // Exclude Logistics Supply / Buffer / Demand crates so scrapping never pollutes them.
      if (LogisticsPrefabNames.IsLogisticsPrefab(c.gameObject.name) ||
          LogisticsBridgeRegistry.Current.IsLogisticsCrate(c.gameObject))
      {
        continue;
      }

      // Exclude built-in ignored container prefabs and any user-configured regex matches (e.g. 3rd-party mod chests).
      var ignoreRegex = FabricationConfig.ScrapIgnoredContainerPrefabRegex != null
        ? FabricationConfig.ScrapIgnoredContainerPrefabRegex.Value
        : string.Empty;
      if (ScrapContainerFilter.IsPrefabIgnored(c.gameObject.name, ignoreRegex))
      {
        continue;
      }

      filtered.Add(c);
    }

    return filtered;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Container free slot counter adapter.")]
  private static int CountFreeSlots(List<Container> containers, VehicleManager excludeVehicle)
  {
    var filtered = FilterEligibleScrapContainers(containers, excludeVehicle);
    var totalFree = 0;
    for (var i = 0; i < filtered.Count; i++)
    {
      var inv = filtered[i].GetInventory();
      if (inv != null)
      {
        totalFree += inv.GetEmptySlots();
      }
    }

    return totalFree;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ObjectDB item max stack size lookup adapter.")]
  private static int LookupMaxStackSize(string prefabName)
  {
    if (string.IsNullOrWhiteSpace(prefabName) || PrefabManager.Instance == null)
    {
      return 1;
    }

    var prefab = PrefabManager.Instance.GetPrefab(prefabName);
    if (prefab == null)
    {
      return 1;
    }

    var drop = prefab.GetComponent<ItemDrop>();
    if (drop == null || drop.m_itemData == null || drop.m_itemData.m_shared == null)
    {
      return 1;
    }

    return Math.Max(1, drop.m_itemData.m_shared.m_maxStackSize);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Container item deposit adapter.")]
  private static void DepositItemsIntoContainers(List<ItemDrop.ItemData> items, List<Container> containers)
  {
    var remaining = items;
    for (var i = 0; i < containers.Count && remaining.Count > 0; i++)
    {
      var inv = containers[i].GetInventory();
      if (inv == null)
      {
        continue;
      }

      LogisticsZdoInventoryHelper.TryAddItems(inv, remaining, out remaining);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Container refund resource deposit adapter.")]
  private static void DepositRefundResources(Dictionary<string, int> refunds, List<Container> containers)
  {
    if (PrefabManager.Instance == null)
    {
      return;
    }

    var itemsToDeposit = new List<ItemDrop.ItemData>();
    foreach (var kvp in refunds)
    {
      var prefab = PrefabManager.Instance.GetPrefab(kvp.Key);
      var drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
      if (drop == null || drop.m_itemData == null)
      {
        continue;
      }

      var maxStack = Math.Max(1, drop.m_itemData.m_shared?.m_maxStackSize ?? 1);
      var remaining = kvp.Value;
      while (remaining > 0)
      {
        var chunk = Math.Min(remaining, maxStack);
        var clone = drop.m_itemData.Clone();
        clone.m_dropPrefab = prefab;
        clone.m_stack = chunk;
        itemsToDeposit.Add(clone);
        remaining -= chunk;
      }
    }

    DepositItemsIntoContainers(itemsToDeposit, containers);
  }
}
