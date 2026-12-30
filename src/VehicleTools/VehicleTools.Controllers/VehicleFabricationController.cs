using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using Newtonsoft.Json;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using static ValheimVehicles.Controllers.VehicleStorageController;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Fabrication;
using ValheimVehicles.SharedScripts.RailSystem;
using ZdoWatcher;
using Zolantris.ModUtils;

namespace ValheimVehicles.Controllers;

/// <summary>
/// Server-authoritative controller for Rail Station Vehicle Fabrication.
/// Manages pinned blueprints, cached cost computation, resource/power validation,
/// and phased animated vehicle construction with physics freeze and RopeAnchor restoration.
/// </summary>
public static class VehicleFabricationController
{
  public static readonly FabricationStateMachine StateMachine = new();
  public static readonly FabricationBlueprintCache BlueprintCache = new(64);

  private static readonly int BuildZoneOffsetZdoHash = FabricationZdoVars.BuildZoneOffset.GetStableHashCode();
  private static readonly int BuildZoneYawZdoHash = FabricationZdoVars.BuildZoneYaw.GetStableHashCode();
  private static readonly int BuildZoneConfiguredZdoHash = FabricationZdoVars.BuildZoneSet.GetStableHashCode();
  private static readonly int PinnedBlueprintZdoHash = FabricationZdoVars.PinnedBlueprint.GetStableHashCode();
  private static readonly int SpawnVehicleTypeZdoHash = FabricationZdoVars.SpawnVehicleType.GetStableHashCode();
  private static readonly int StationCoreChargeZdoHash = FabricationZdoVars.StationCoreCharge.GetStableHashCode();

  private static readonly Dictionary<string, StoredVehicleData> _stationPinnedBlueprints = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, byte[]> _stationCompressedPayloads = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, StationFabricationSnapshot> _clientSnapshots = new(StringComparer.Ordinal);
  private static readonly HashSet<int> _fabricatingVehicleIds = new();
  private static readonly HashSet<string> _hydratedStations = new(StringComparer.Ordinal);

  public static event Action<string, StationFabricationSnapshot>? OnStationStateChanged;

  public static bool IsVehicleFabricating(int vehiclePersistentId)
  {
    return vehiclePersistentId > 0 && _fabricatingVehicleIds.Contains(vehiclePersistentId);
  }

  public static StationFabricationSnapshot GetStationSnapshot(string stationId)
  {
    if (string.IsNullOrWhiteSpace(stationId))
    {
      return new StationFabricationSnapshot();
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      EnsureStationHydratedFromZdo(stationId);
      return StateMachine.GetOrCreateStation(stationId);
    }

    return _clientSnapshots.TryGetValue(stationId, out var snap)
      ? snap
      : new StationFabricationSnapshot { StationId = stationId };
  }

  public static StoredVehicleData? GetPinnedBlueprintData(string stationId)
  {
    if (string.IsNullOrWhiteSpace(stationId))
    {
      return null;
    }

    return _stationPinnedBlueprints.TryGetValue(stationId, out var data) ? data : null;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetScene/Jotunn PrefabManager recipe lookup; pure cost accumulation is tested in FabricationCostCalculatorTests.")]
  public static IReadOnlyList<FabricationRecipeRequirement> LookupPrefabRequirements(string prefabName)
  {
    if (string.IsNullOrWhiteSpace(prefabName) || PrefabManager.Instance == null)
    {
      return Array.Empty<FabricationRecipeRequirement>();
    }

    var prefab = PrefabManager.Instance.GetPrefab(prefabName);
    if (prefab == null)
    {
      return Array.Empty<FabricationRecipeRequirement>();
    }

    var piece = prefab.GetComponent<Piece>();
    if (piece == null || piece.m_resources == null || piece.m_resources.Length == 0)
    {
      return Array.Empty<FabricationRecipeRequirement>();
    }

    var list = new List<FabricationRecipeRequirement>(piece.m_resources.Length);
    for (var i = 0; i < piece.m_resources.Length; i++)
    {
      var req = piece.m_resources[i];
      if (req == null || req.m_resItem == null || req.m_amount <= 0)
      {
        continue;
      }

      var resName = req.m_resItem.gameObject != null ? req.m_resItem.gameObject.name : req.m_resItem.name;
      if (string.IsNullOrWhiteSpace(resName))
      {
        continue;
      }

      list.Add(new FabricationRecipeRequirement(resName, req.m_amount, req.m_recover));
    }

    return list;
  }

  public static List<FabricationPieceDescriptor> BuildPieceDescriptors(StoredVehicleData vehicleData)
  {
    var list = new List<FabricationPieceDescriptor>();
    if (vehicleData?.Pieces == null)
    {
      return list;
    }

    for (var i = 0; i < vehicleData.Pieces.Count; i++)
    {
      var p = vehicleData.Pieces[i];
      if (p == null)
      {
        continue;
      }

      list.Add(new FabricationPieceDescriptor
      {
        OriginalIndex = i,
        PrefabName = p.PrefabName ?? string.Empty,
        PersistentId = p.PersistentId ?? 0,
        SwivelParentId = p.PrefabSwivelParentId ?? 0,
        HasSwivel = p.SwivelConfigData != null,
        HasRope = p.RopeData != null,
        HasSail = p.SailData != null
      });
    }

    return list;
  }

  public static FabricationPlanSummary ComputeOrGetCachedPlan(string rawJson, StoredVehicleData vehicleData)
  {
    var hash = FabricationPayloadCodec.ComputeContentHash(rawJson);
    if (BlueprintCache.TryGet(hash, out var cached))
    {
      return cached;
    }

    var descriptors = BuildPieceDescriptors(vehicleData);
    var summary = FabricationCostCalculator.ComputePlanSummary(
      hash,
      vehicleData.VehicleName,
      string.Empty,
      descriptors,
      LookupPrefabRequirements,
      FabricationConfig.GetPowerConfig());

    BlueprintCache.Set(hash, summary);
    return summary;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server RPC/ZDO blueprint pinning adapter; payload compression and state machine transitions are tested in FabricationPayloadCodecTests and FabricationStateMachineTests.")]
  public static void Server_PinBlueprint(string stationId, string rawBlueprintJson)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      return;
    }

    try
    {
      var vehicleData = JsonConvert.DeserializeObject<StoredVehicleData>(rawBlueprintJson);
      if (vehicleData == null || vehicleData.Pieces == null || vehicleData.Pieces.Count == 0)
      {
        LoggerProvider.LogWarning($"[VehicleFabrication] Rejected empty or invalid blueprint for station {stationId}.");
        return;
      }

      var summary = ComputeOrGetCachedPlan(rawBlueprintJson, vehicleData);
      if (!StateMachine.TryPinBlueprint(stationId, summary, out var error))
      {
        LoggerProvider.LogWarning($"[VehicleFabrication] Pin rejected for station {stationId}: {error}");
        return;
      }

      _stationPinnedBlueprints[stationId] = vehicleData;
      var compressed = FabricationPayloadCodec.CompressJson(rawBlueprintJson);
      _stationCompressedPayloads[stationId] = compressed;
      SavePinnedBlueprintToStationZdo(stationId, compressed);
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
    }
    catch (Exception ex)
    {
      LoggerProvider.LogError($"[VehicleFabrication] Error pinning blueprint on station {stationId}: {ex.Message}");
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server RPC/ZDO build zone adapter; state machine logic is tested in FabricationStateMachineTests.")]
  public static void Server_SetBuildZone(string stationId, float offsetX, float offsetY, float offsetZ, float yawDegrees)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    var maxDist = FabricationConfig.MaxBuildZoneDistance != null
      ? FabricationConfig.MaxBuildZoneDistance.Value
      : 60f;
    StateMachine.SetBuildZone(stationId, offsetX, offsetY, offsetZ, yawDegrees, maxDist);
    _hydratedStations.Add(stationId);

    var snap = StateMachine.GetOrCreateStation(stationId);
    SaveBuildZoneToStationZdo(
      stationId,
      new Vector3(snap.BuildZoneOffsetX, snap.BuildZoneOffsetY, snap.BuildZoneOffsetZ),
      snap.BuildZoneYaw);

    Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server RPC/ZDO spawn type adapter; state machine logic is tested in FabricationStateMachineTests.")]
  public static void Server_SetSpawnVehicleType(string stationId, SpawnVehicleTypeOverride vehicleType)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    StateMachine.SetSpawnVehicleType(stationId, vehicleType);
    SaveSpawnVehicleTypeToStationZdo(stationId, vehicleType);
    Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan station ZDO hydration adapter.")]
  private static void EnsureStationHydratedFromZdo(string stationId)
  {
    if (string.IsNullOrWhiteSpace(stationId) || _hydratedStations.Contains(stationId))
    {
      return;
    }

    var zdo = TryGetStationZdo(stationId);
    if (zdo == null || !zdo.IsValid())
    {
      return;
    }

    _hydratedStations.Add(stationId);
    LegacyZdoKeyMapper.MigrateFabricationKeys(global::ValheimVehicles.Helpers.ValheimZdoKeyStoreAdapter.Create(zdo));

    if (zdo.GetBool(BuildZoneConfiguredZdoHash, false))
    {
      var offset = zdo.GetVec3(BuildZoneOffsetZdoHash, new Vector3(0f, 2f, 12f));
      var yaw = zdo.GetFloat(BuildZoneYawZdoHash, 0f);
      var maxDist = FabricationConfig.MaxBuildZoneDistance != null
        ? FabricationConfig.MaxBuildZoneDistance.Value
        : 60f;
      StateMachine.SetBuildZone(stationId, offset.x, offset.y, offset.z, yaw, maxDist);
    }

    StateMachine.SetSpawnVehicleType(
      stationId,
      (SpawnVehicleTypeOverride)zdo.GetInt(SpawnVehicleTypeZdoHash, (int)SpawnVehicleTypeOverride.Inherit));

    var persistedCharge = StationPowerCore.SanitizeNonNegative(zdo.GetFloat(StationCoreChargeZdoHash, 0f));
    var snapshot = StateMachine.GetOrCreateStation(stationId);
    snapshot.StationCoreCharge = persistedCharge;
    SyncStationPowerFieldsToSnapshot(stationId, snapshot);

    var compressed = zdo.GetByteArray(PinnedBlueprintZdoHash);
    if (compressed == null || compressed.Length == 0) return;
    try
    {
      var json = FabricationPayloadCodec.DecompressJson(compressed);
      var vehicleData = JsonConvert.DeserializeObject<StoredVehicleData>(json);
      if (vehicleData == null) return;
      var summary = ComputeOrGetCachedPlan(json, vehicleData);
      if (!StateMachine.TryPinBlueprint(stationId, summary, out var error))
      {
        LoggerProvider.LogWarning($"[VehicleFabrication] Could not restore pinned blueprint for station {stationId}: {error}");
        return;
      }

      _stationPinnedBlueprints[stationId] = vehicleData;
      _stationCompressedPayloads[stationId] = compressed;
    }
    catch (Exception ex)
    {
      LoggerProvider.LogWarning($"[VehicleFabrication] Failed to restore pinned blueprint for station {stationId}: {ex.Message}");
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan station ZDO persistence adapter.")]
  private static void SaveBuildZoneToStationZdo(string stationId, Vector3 offset, float yaw)
  {
    var zdo = TryGetStationZdo(stationId);
    if (zdo == null || !zdo.IsValid())
    {
      return;
    }

    zdo.SetOwner(ZDOMan.GetSessionID());
    zdo.Set(BuildZoneConfiguredZdoHash, true);
    zdo.Set(BuildZoneOffsetZdoHash, offset);
    zdo.Set(BuildZoneYawZdoHash, yaw);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan station ZDO persistence adapter.")]
  private static void SavePinnedBlueprintToStationZdo(string stationId, byte[]? compressed)
  {
    var zdo = TryGetStationZdo(stationId);
    if (zdo == null || !zdo.IsValid()) return;
    zdo.SetOwner(ZDOMan.GetSessionID());
    zdo.Set(PinnedBlueprintZdoHash, compressed ?? Array.Empty<byte>());
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan station ZDO persistence adapter.")]
  private static void SaveSpawnVehicleTypeToStationZdo(string stationId, SpawnVehicleTypeOverride vehicleType)
  {
    var zdo = TryGetStationZdo(stationId);
    if (zdo == null || !zdo.IsValid()) return;
    zdo.SetOwner(ZDOMan.GetSessionID());
    zdo.Set(SpawnVehicleTypeZdoHash, (int)vehicleType);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan station ZDO lookup adapter.")]
  private static ZDO? TryGetStationZdo(string stationId)
  {
    if (VehicleStationComponent.ActiveById.TryGetValue(stationId, out var station) && station != null)
    {
      var nv = station.GetComponent<ZNetView>() ?? station.GetComponentInParent<ZNetView>();
      if (nv != null && nv.IsValid())
      {
        return nv.GetZDO();
      }
    }

    if (ZDOMan.instance == null || ZDOMan.instance.m_objectsByID == null) return null;
    var stationPrefabHash = PrefabNames.VehicleStation.GetStableHashCode();
    foreach (var zdo in ZDOMan.instance.m_objectsByID.Values)
    {
      if (zdo == null || !zdo.IsValid() || zdo.GetPrefab() != stationPrefabHash) continue;
      if (string.Equals(
            zdo.GetString(RailZdoVars.RailStationId, string.Empty),
            stationId,
            StringComparison.Ordinal))
        return zdo;
    }

    return null;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server RPC/ZDO unpin adapter.")]
  public static void Server_UnpinBlueprint(string stationId)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      return;
    }

    if (!StateMachine.TryUnpinBlueprint(stationId, out var error))
    {
      LoggerProvider.LogWarning($"[VehicleFabrication] Unpin rejected for station {stationId}: {error}");
      return;
    }

    _stationPinnedBlueprints.Remove(stationId);
    _stationCompressedPayloads.Remove(stationId);
    SavePinnedBlueprintToStationZdo(stationId, null);
    Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZRoutedRpc broadcast adapter.")]
  public static void Server_BroadcastStationState(string stationId, long targetPeer)
  {
    EnsureStationHydratedFromZdo(stationId);
    var snapshot = StateMachine.GetOrCreateStation(stationId);
    SyncStationPowerFieldsToSnapshot(stationId, snapshot);
    _stationCompressedPayloads.TryGetValue(stationId, out var compressed);
    FabricationRPC.BroadcastStationState(targetPeer, snapshot, compressed);

    if (targetPeer == ZRoutedRpc.Everybody)
    {
      OnStationStateChanged?.Invoke(stationId, snapshot);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim client RPC receiver adapter.")]
  public static void Client_ApplyBroadcastState(StationFabricationSnapshot snapshot, byte[] compressedBlueprint)
  {
    if (snapshot == null || string.IsNullOrWhiteSpace(snapshot.StationId))
    {
      return;
    }

    _clientSnapshots[snapshot.StationId] = snapshot;

    if (compressedBlueprint != null && compressedBlueprint.Length > 0)
    {
      try
      {
        var json = FabricationPayloadCodec.DecompressJson(compressedBlueprint);
        var vehicleData = JsonConvert.DeserializeObject<StoredVehicleData>(json);
        if (vehicleData != null)
        {
          _stationPinnedBlueprints[snapshot.StationId] = vehicleData;
        }
      }
      catch (Exception ex)
      {
        LoggerProvider.LogWarning($"[VehicleFabrication] Failed to decode broadcast blueprint: {ex.Message}");
      }
    }
    else if (snapshot.PinnedPlan == null)
    {
      _stationPinnedBlueprints.Remove(snapshot.StationId);
    }

    OnStationStateChanged?.Invoke(snapshot.StationId, snapshot);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim scene Container/Player inventory scanner.")]
  public static Dictionary<string, int> ScanAvailableResources(
    VehicleStationComponent station,
    Player? player,
    out List<Container> nearbyContainers)
  {
    nearbyContainers = FindNearbyContainers(station);
    var totals = new Dictionary<string, int>(StringComparer.Ordinal);

    if (player != null)
    {
      var inv = player.GetInventory();
      if (inv != null)
      {
        AccumulateInventory(inv, totals);
      }
    }

    for (var i = 0; i < nearbyContainers.Count; i++)
    {
      var container = nearbyContainers[i];
      if (container == null)
      {
        continue;
      }

      var inv = container.GetInventory();
      if (inv != null)
      {
        AccumulateInventory(inv, totals);
      }
    }

    return totals;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim scene Container discovery via FindObjectsOfType.")]
  public static List<Container> FindNearbyContainers(VehicleStationComponent station)
  {
    var results = new List<Container>();
    if (station == null)
    {
      return results;
    }

    var radius = FabricationConfig.StationContainerScanRadius != null
      ? FabricationConfig.StationContainerScanRadius.Value
      : 30f;
    var radiusSqr = radius * radius;
    var origin = station.transform.position;

    var allContainers = UnityEngine.Object.FindObjectsOfType<Container>();
    for (var i = 0; i < allContainers.Length; i++)
    {
      var c = allContainers[i];
      if (c == null || c.GetInventory() == null)
      {
        continue;
      }

      if ((c.transform.position - origin).sqrMagnitude <= radiusSqr)
      {
        results.Add(c);
      }
    }

    return results;
  }

  public static float GetStationAvailableEitr(VehicleStationComponent station)
  {
    if (station == null)
    {
      return 0f;
    }

    return GetStationAvailableEitrZdo(station.StationId);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server RPC fabrication startup adapter.")]
  public static void Server_StartFabrication(string stationId, long requestingPeer)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      return;
    }

    EnsureStationHydratedFromZdo(stationId);
    var snapshot = StateMachine.GetOrCreateStation(stationId);

    if (!_stationPinnedBlueprints.TryGetValue(stationId, out var vehicleData) || vehicleData == null)
    {
      snapshot.StatusMessage = "No pinned blueprint found on server for this station.";
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      LoggerProvider.LogWarning($"[VehicleFabrication] No pinned blueprint on station {stationId}.");
      return;
    }

    if (snapshot.PinnedPlan == null)
    {
      snapshot.StatusMessage = "Pinned blueprint plan is not initialized on server.";
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      LoggerProvider.LogWarning($"[VehicleFabrication] PinnedPlan is null on station {stationId}.");
      return;
    }

    // Guard state BEFORE consuming any resources so mid-scrap or mid-build can NEVER eat items.
    if (snapshot.State != FabricationState.Pinned)
    {
      snapshot.StatusMessage = snapshot.State == FabricationState.Scrapping
        ? "Cannot build while scrapping is in progress."
        : "Station is currently busy.";
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    var hasLoadedStation = VehicleStationComponent.ActiveById.TryGetValue(stationId, out var station) && station != null;
    if (!hasLoadedStation || ZNet.instance.IsDedicated())
    {
      Server_StartFabricationZdo(stationId, vehicleData, snapshot);
      return;
    }

    var localPlayer = Player.m_localPlayer;
    var available = ScanAvailableResources(station!, localPlayer, out var nearbyContainers);
    if (!FabricationCostCalculator.HasAllResources(snapshot.PinnedPlan.ResourceCosts, available))
    {
      snapshot.StatusMessage = "Missing required fabrication resources.";
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    var powerConfig = FabricationConfig.GetPowerConfig();
    if (!TryAcquireStationPower(
          stationId,
          snapshot.PinnedPlan.RequiredPowerEitr,
          powerConfig,
          out var powerReservation,
          out var powerError))
    {
      snapshot.StatusMessage = powerError;
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    var totalCosts = VehicleFabricationZdoCore.ComputeTotalResourceCosts(
      snapshot.PinnedPlan.ResourceCosts,
      0f,
      0f,
      0,
      false);

    if (!TryConsumeResourcesAtomic(totalCosts, localPlayer, nearbyContainers))
    {
      powerReservation.Refund();
      snapshot.StatusMessage = "Failed to consume resources cleanly (rolled back).";
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    if (!StateMachine.TryBeginFabrication(stationId, out var error))
    {
      powerReservation.Refund();
      LoggerProvider.LogWarning($"[VehicleFabrication] Could not start fabrication: {error}");
      return;
    }

    Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
    station!.StartCoroutine(FabricateVehicleCoroutine(stationId, station!, vehicleData));
  }

  /// <summary>
  /// Pure data-level ZDO fabrication path for dedicated servers and unloaded zones.
  /// Consumes resources from nearby container ZDOs and spawns the vehicle hull + piece ZDOs
  /// directly in ZDOMan while broadcasting Eitr Transfer beam VFX to connected clients.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Valheim dedicated-server ZDOMan/ZNetScene fabrication orchestration; pose and cost math are tested via VehicleFabricationZdoCoreTests.")]
  private static void Server_StartFabricationZdo(
    string stationId,
    StoredVehicleData vehicleData,
    StationFabricationSnapshot snapshot)
  {
    if (ZDOMan.instance == null || ZNetScene.instance == null)
    {
      snapshot.StatusMessage = "Fabrication failed: server ZDO manager unavailable.";
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    if (!TryGetStationPose(stationId, out var stationPos, out var stationRot))
    {
      snapshot.StatusMessage = "Fabrication failed: station position not found on server.";
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      LoggerProvider.LogWarning($"[VehicleFabrication] Station {stationId} position not found for ZDO fabrication.");
      return;
    }

    var containerZdos = FindEligibleContainerZdos(stationPos);
    var available = ScanAvailableResourcesFromContainerZdos(containerZdos);
    if (!FabricationCostCalculator.HasAllResources(snapshot.PinnedPlan!.ResourceCosts, available))
    {
      snapshot.StatusMessage = "Missing required fabrication resources in nearby containers.";
      LoggerProvider.LogWarning($"[VehicleFabrication] ZDO fabrication rejected on {stationId}: missing resources ({containerZdos.Count} nearby containers scanned).");
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    var powerConfig = FabricationConfig.GetPowerConfig();
    if (!TryAcquireStationPower(
          stationId,
          snapshot.PinnedPlan!.RequiredPowerEitr,
          powerConfig,
          out var powerReservation,
          out var powerError))
    {
      snapshot.StatusMessage = powerError;
      LoggerProvider.LogWarning($"[VehicleFabrication] ZDO fabrication rejected on {stationId}: {powerError}");
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    var totalCosts = VehicleFabricationZdoCore.ComputeTotalResourceCosts(
      snapshot.PinnedPlan.ResourceCosts,
      0f,
      0f,
      0,
      false);

    if (!TryConsumeResourcesFromContainerZdos(totalCosts, containerZdos))
    {
      powerReservation.Refund();
      snapshot.StatusMessage = "Failed to consume resources from nearby containers.";
      LoggerProvider.LogWarning($"[VehicleFabrication] ZDO fabrication rejected on {stationId}: failed to consume resources from {containerZdos.Count} containers.");
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    if (!StateMachine.TryBeginFabrication(stationId, out var error))
    {
      powerReservation.Refund();
      snapshot.StatusMessage = $"Could not start fabrication: {error}";
      LoggerProvider.LogWarning($"[VehicleFabrication] ZDO fabrication rejected on {stationId}: {error}");
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    LoggerProvider.LogMessage($"[VehicleFabrication] Starting ZDO fabrication on station {stationId} at {stationPos} ({vehicleData.Pieces?.Count ?? 0} pieces).");
    Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);

    var runner = ValheimVehiclesPlugin.Instance;
    if (runner != null)
    {
      runner.StartCoroutine(FabricateVehicleZdoCoroutine(stationId, stationPos, stationRot, vehicleData));
    }
    else
    {
      ExecuteFabricateVehicleZdoImmediate(stationId, stationPos, stationRot, vehicleData);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim dedicated-server ZDO lookup adapter.")]
  private static bool TryGetStationPose(string stationId, out Vector3 position, out Quaternion rotation)
  {
    if (VehicleStationComponent.ActiveById.TryGetValue(stationId, out var station) && station != null)
    {
      position = station.transform.position;
      rotation = station.transform.rotation;
      return true;
    }

    var stationZdo = TryGetStationZdo(stationId);
    if (stationZdo != null && stationZdo.IsValid())
    {
      position = stationZdo.GetPosition();
      rotation = stationZdo.GetRotation();
      return true;
    }

    if (Zolantris.ModUtils.Interfaces.RailServiceRegistry.Current.TryGetStationPose(stationId, out var railPos, out var railYaw))
    {
      position = railPos;
      rotation = Quaternion.Euler(0f, railYaw, 0f);
      return true;
    }

    position = Vector3.zero;
    rotation = Quaternion.identity;
    return false;
  }

  public sealed class StationPowerReservation
  {
    private readonly string _stationId;
    private readonly List<Zolantris.ModUtils.Power.PowerEnergyReservation> _networkReservations;
    private readonly float _deductedStationCharge;
    private bool _refunded;

    public StationPowerSource Source { get; }

    internal StationPowerReservation(
      string stationId,
      StationPowerSource source,
      List<Zolantris.ModUtils.Power.PowerEnergyReservation>? networkReservations = null,
      float deductedStationCharge = 0f)
    {
      _stationId = stationId;
      Source = source;
      _networkReservations = networkReservations ?? new List<Zolantris.ModUtils.Power.PowerEnergyReservation>();
      _deductedStationCharge = deductedStationCharge;
    }

    public void Refund()
    {
      if (_refunded)
      {
        return;
      }

      _refunded = true;

      if (_networkReservations.Count > 0)
      {
        var powerService = Zolantris.ModUtils.Power.PowerServiceRegistry.Current;
        for (var i = 0; i < _networkReservations.Count; i++)
        {
          powerService.RefundReservation(_networkReservations[i]);
        }
        _networkReservations.Clear();
      }

      if (_deductedStationCharge > 0f && !string.IsNullOrWhiteSpace(_stationId))
      {
        var current = GetStationCoreCharge(_stationId);
        var config = FabricationConfig.GetPowerConfig();
        var restored = Mathf.Min(Mathf.Max(0f, config.MaxStationCharge), current + _deductedStationCharge);
        SetStationCoreCharge(_stationId, restored);
      }
    }
  }

  internal static List<string> GetStationPowerNetworkIds(string stationId)
  {
    var result = new List<string>();
    if (string.IsNullOrWhiteSpace(stationId))
    {
      return result;
    }

    var railNetworks = Zolantris.ModUtils.Interfaces.RailServiceRegistry.Current.GetStationConnectedPowerNetworkIds(stationId);
    if (railNetworks != null && railNetworks.Count > 0)
    {
      for (var i = 0; i < railNetworks.Count; i++)
      {
        var netId = railNetworks[i];
        if (!string.IsNullOrWhiteSpace(netId) && !result.Contains(netId))
        {
          result.Add(netId);
        }
      }
    }

    if (result.Count == 0 &&
        Zolantris.ModUtils.Power.PowerServiceRegistry.IsPowerSystemActive &&
        TryGetStationPose(stationId, out var stationPos, out _))
    {
      var powerService = Zolantris.ModUtils.Power.PowerServiceRegistry.Current;
      if (powerService.TryFindNearestNetwork(stationPos, powerService.PylonConnectionRange, out var nearestNetId) &&
          !string.IsNullOrWhiteSpace(nearestNetId))
      {
        result.Add(nearestNetId);
      }
    }

    return result;
  }

  public static float GetStationCoreCharge(string stationId)
  {
    if (string.IsNullOrWhiteSpace(stationId))
    {
      return 0f;
    }

    var zdo = TryGetStationZdo(stationId);
    if (zdo != null && zdo.IsValid())
    {
      return StationPowerCore.SanitizeNonNegative(zdo.GetFloat(StationCoreChargeZdoHash, 0f));
    }

    if (_clientSnapshots.TryGetValue(stationId, out var clientSnap) && clientSnap != null)
    {
      return StationPowerCore.SanitizeNonNegative(clientSnap.StationCoreCharge);
    }

    var snap = StateMachine.GetOrCreateStation(stationId);
    return StationPowerCore.SanitizeNonNegative(snap.StationCoreCharge);
  }

  public static void SetStationCoreCharge(string stationId, float newCharge)
  {
    if (string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    var sanitized = StationPowerCore.SanitizeNonNegative(newCharge);
    var snapshot = StateMachine.GetOrCreateStation(stationId);
    snapshot.StationCoreCharge = sanitized;

    var zdo = TryGetStationZdo(stationId);
    if (zdo != null && zdo.IsValid())
    {
      zdo.SetOwner(ZDOMan.GetSessionID());
      zdo.Set(StationCoreChargeZdoHash, sanitized);
    }
  }

  private static void SyncStationPowerFieldsToSnapshot(string stationId, StationFabricationSnapshot snapshot)
  {
    var config = FabricationConfig.GetPowerConfig();
    var powerService = Zolantris.ModUtils.Power.PowerServiceRegistry.Current;
    snapshot.StationCoreCharge = GetStationCoreCharge(stationId);
    snapshot.MaxStationCoreCharge = StationPowerCore.SanitizeNonNegative(config.MaxStationCharge);
    snapshot.ChargePerSurtlingCore = StationPowerCore.SanitizeNonNegative(config.ChargePerSurtlingCore);
    snapshot.IsSurtlingCorePowerEnabled = config.EnableSurtlingCorePower;
    snapshot.RequirePowerWithoutPowerSystem = config.RequirePowerWithoutPowerSystem;
    snapshot.IsPowerSystemActive = powerService.IsPowerSystemActive;
    snapshot.AvailableNetworkEitr = powerService.IsPowerSystemActive ? GetStationAvailableEitrZdo(stationId) : 0f;
  }

  internal static bool TryAcquireStationPower(
    string stationId,
    float requiredEnergy,
    FabricationPowerConfig config,
    out StationPowerReservation reservation,
    out string errorMessage)
  {
    var powerService = Zolantris.ModUtils.Power.PowerServiceRegistry.Current;
    var isPowerSystemActive = powerService.IsPowerSystemActive;
    var availableNetworkEitr = isPowerSystemActive ? GetStationAvailableEitrZdo(stationId) : 0f;
    var currentCharge = GetStationCoreCharge(stationId);

    var eval = StationPowerCore.EvaluatePower(
      requiredEnergy,
      isPowerSystemActive,
      availableNetworkEitr,
      currentCharge,
      config);

    if (!eval.HasSufficientPower)
    {
      reservation = new StationPowerReservation(stationId, StationPowerSource.None);
      errorMessage = config.EnableSurtlingCorePower && eval.CoresNeededToMeetRequirement > 0
        ? $"Insufficient power: need {eval.CoresNeededToMeetRequirement} more {config.ChargeItemPrefabName}(s) (or Eitr network power)."
        : "Insufficient Eitr network power or station charge.";
      return false;
    }

    switch (eval.SelectedSource)
    {
      case StationPowerSource.FreePower:
        reservation = new StationPowerReservation(stationId, StationPowerSource.FreePower);
        errorMessage = string.Empty;
        return true;

      case StationPowerSource.PowerNetworkEitr:
      {
        var netIds = GetStationPowerNetworkIds(stationId);
        var remaining = eval.RequiredEnergy;
        var reservedList = new List<Zolantris.ModUtils.Power.PowerEnergyReservation>();

        for (var i = 0; i < netIds.Count && remaining > 0.001f; i++)
        {
          var avail = powerService.GetAvailableNetworkEnergy(netIds[i]);
          if (avail <= 0f) continue;
          var toReserve = Mathf.Min(avail, remaining);
          if (powerService.TryReserveNetworkEnergy(netIds[i], toReserve, out var netRes) && netRes != null)
          {
            reservedList.Add(netRes);
            remaining -= toReserve;
          }
        }

        if (remaining > 0.001f)
        {
          for (var i = 0; i < reservedList.Count; i++)
          {
            powerService.RefundReservation(reservedList[i]);
          }
          reservation = new StationPowerReservation(stationId, StationPowerSource.None);
          errorMessage = "Insufficient Eitr network power to reserve required energy.";
          return false;
        }

        reservation = new StationPowerReservation(stationId, StationPowerSource.PowerNetworkEitr, reservedList);
        errorMessage = string.Empty;
        return true;
      }

      case StationPowerSource.StationCoreCharge:
      {
        if (!StationPowerCore.TryDeductStationCharge(currentCharge, eval.RequiredEnergy, out var newCharge))
        {
          reservation = new StationPowerReservation(stationId, StationPowerSource.None);
          errorMessage = "Insufficient station core charge.";
          return false;
        }

        SetStationCoreCharge(stationId, newCharge);
        reservation = new StationPowerReservation(
          stationId,
          StationPowerSource.StationCoreCharge,
          null,
          eval.RequiredEnergy);
        errorMessage = string.Empty;
        return true;
      }

      default:
        reservation = new StationPowerReservation(stationId, StationPowerSource.None);
        errorMessage = "No valid power source available.";
        return false;
    }
  }

  public static void Server_ChargeStationFromContainers(string stationId, int requestedCores)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    EnsureStationHydratedFromZdo(stationId);
    var snapshot = StateMachine.GetOrCreateStation(stationId);
    var config = FabricationConfig.GetPowerConfig();
    var currentCharge = GetStationCoreCharge(stationId);
    var chargeCheck = StationPowerCore.TryAddCores(currentCharge, requestedCores, config);
    if (!chargeCheck.Accepted)
    {
      snapshot.StatusMessage = chargeCheck.RejectionReason == StationChargeRejectionReason.StationFull
        ? "Vehicle Station charge is already full."
        : "Cannot charge Vehicle Station right now.";
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    var cost = new Dictionary<string, int>(StringComparer.Ordinal)
    {
      [config.ChargeItemPrefabName] = chargeCheck.CoresConsumed
    };

    var consumed = false;
    if (VehicleStationComponent.ActiveById.TryGetValue(stationId, out var station) && station != null && !ZNet.instance.IsDedicated())
    {
      var available = ScanAvailableResources(station, Player.m_localPlayer, out var nearbyContainers);
      if (available.TryGetValue(config.ChargeItemPrefabName, out var have) && have >= 1)
      {
        var consumeCount = Math.Min(have, chargeCheck.CoresConsumed);
        cost[config.ChargeItemPrefabName] = consumeCount;
        chargeCheck = StationPowerCore.TryAddCores(currentCharge, consumeCount, config);
        if (chargeCheck.Accepted && TryConsumeResourcesAtomic(cost, Player.m_localPlayer, nearbyContainers))
        {
          consumed = true;
        }
      }
    }
    else if (TryGetStationPose(stationId, out var stationPos, out _))
    {
      var containerZdos = FindEligibleContainerZdos(stationPos);
      var available = ScanAvailableResourcesFromContainerZdos(containerZdos);
      if (available.TryGetValue(config.ChargeItemPrefabName, out var have) && have >= 1)
      {
        var consumeCount = Math.Min(have, chargeCheck.CoresConsumed);
        cost[config.ChargeItemPrefabName] = consumeCount;
        chargeCheck = StationPowerCore.TryAddCores(currentCharge, consumeCount, config);
        if (chargeCheck.Accepted && TryConsumeResourcesFromContainerZdos(cost, containerZdos))
        {
          consumed = true;
        }
      }
    }

    if (!consumed)
    {
      snapshot.StatusMessage = $"No {config.ChargeItemPrefabName} found in nearby containers.";
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    SetStationCoreCharge(stationId, chargeCheck.NewStationCharge);
    snapshot.StatusMessage = $"Charged +{chargeCheck.ChargeAdded:0} power ({chargeCheck.NewStationCharge:0}/{chargeCheck.MaxStationCharge:0}).";
    Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
  }

  public static void Server_ChargeStationFromPlayerItem(string stationId, int requestedCores, long senderPeer)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    EnsureStationHydratedFromZdo(stationId);
    var snapshot = StateMachine.GetOrCreateStation(stationId);
    var config = FabricationConfig.GetPowerConfig();
    var currentCharge = GetStationCoreCharge(stationId);
    var chargeResult = StationPowerCore.TryAddCores(currentCharge, requestedCores, config);

    if (!chargeResult.Accepted)
    {
      FabricationRPC.SendRefundChargeItem(senderPeer, config.ChargeItemPrefabName, Math.Max(1, requestedCores));
      snapshot.StatusMessage = chargeResult.RejectionReason == StationChargeRejectionReason.StationFull
        ? "Vehicle Station charge is already full (item refunded)."
        : "Station charge rejected (item refunded).";
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    var unaccepted = requestedCores - chargeResult.CoresConsumed;
    if (unaccepted > 0)
    {
      FabricationRPC.SendRefundChargeItem(senderPeer, config.ChargeItemPrefabName, unaccepted);
    }

    SetStationCoreCharge(stationId, chargeResult.NewStationCharge);
    snapshot.StatusMessage = $"Charged +{chargeResult.ChargeAdded:0} power ({chargeResult.NewStationCharge:0}/{chargeResult.MaxStationCharge:0}).";
    Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
  }

  public static void Client_RefundChargeItem(string itemPrefabName, int count)
  {
    if (count <= 0 || string.IsNullOrWhiteSpace(itemPrefabName))
    {
      return;
    }

    var player = Player.m_localPlayer;
    if (player == null || ZNetScene.instance == null)
    {
      return;
    }

    var prefab = ZNetScene.instance.GetPrefab(itemPrefabName);
    if (prefab == null)
    {
      return;
    }

    var inv = player.GetInventory();
    if (inv != null && inv.AddItem(prefab, count))
    {
      player.Message(MessageHud.MessageType.Center, $"Refunded {count}x {itemPrefabName}.");
      return;
    }

    var dropPos = player.transform.position + Vector3.up * 1f;
    for (var i = 0; i < count; i++)
    {
      UnityEngine.Object.Instantiate(prefab, dropPos, Quaternion.identity);
    }
  }

  public static void Server_OnStationDestroyed(string stationId, Vector3 worldPosition, bool isServer)
  {
    if (!isServer || string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    var config = FabricationConfig.GetPowerConfig();
    if (!config.RefundUnspentCoresOnDestroy || ZNetScene.instance == null)
    {
      return;
    }

    var currentCharge = GetStationCoreCharge(stationId);
    var refundCount = StationPowerCore.ComputeRefundableWholeCores(currentCharge, config.ChargePerSurtlingCore);
    if (refundCount <= 0)
    {
      return;
    }

    SetStationCoreCharge(stationId, 0f);
    var prefab = ZNetScene.instance.GetPrefab(config.ChargeItemPrefabName);
    if (prefab == null)
    {
      return;
    }

    var dropPos = worldPosition + Vector3.up * 1.25f;
    for (var i = 0; i < refundCount; i++)
    {
      UnityEngine.Object.Instantiate(prefab, dropPos, Quaternion.identity);
    }
  }

  internal static float GetStationAvailableEitrZdo(string stationId)
  {
    var powerService = Zolantris.ModUtils.Power.PowerServiceRegistry.Current;
    if (!powerService.IsPowerSystemActive)
    {
      return 0f;
    }

    if (string.IsNullOrWhiteSpace(stationId))
    {
      return 0f;
    }

    var networkIds = GetStationPowerNetworkIds(stationId);
    if (networkIds.Count == 0)
    {
      return 0f;
    }

    var total = 0f;
    for (var i = 0; i < networkIds.Count; i++)
    {
      total += powerService.GetAvailableNetworkEnergy(networkIds[i]);
    }

    return total;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim dedicated-server ZDOMan container scanner.")]
  private static List<(ZDO Zdo, int Width, int Height)> FindEligibleContainerZdos(Vector3 stationPos)
  {
    var results = new List<(ZDO, int, int)>();
    if (ZDOMan.instance == null || ZDOMan.instance.m_objectsByID == null || ZNetScene.instance == null)
    {
      return results;
    }

    var radius = FabricationConfig.StationContainerScanRadius != null
      ? FabricationConfig.StationContainerScanRadius.Value
      : 40f;
    var radiusSqr = radius * radius;

    foreach (var kvp in ZDOMan.instance.m_objectsByID)
    {
      var zdo = kvp.Value;
      if (zdo == null || !zdo.IsValid())
      {
        continue;
      }

      if ((zdo.GetPosition() - stationPos).sqrMagnitude > radiusSqr)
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

      results.Add((zdo, container.m_width, container.m_height));
    }

    return results;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO inventory decoder for dedicated server fabrication.")]
  private static Dictionary<string, int> ScanAvailableResourcesFromContainerZdos(
    List<(ZDO Zdo, int Width, int Height)> containerZdos)
  {
    var available = new Dictionary<string, int>(StringComparer.Ordinal);
    for (var i = 0; i < containerZdos.Count; i++)
    {
      var (czdo, w, h) = containerZdos[i];
      var inv = LogisticsZdoInventoryHelper.DecodeFromZdo(czdo, w, h);
      var items = inv.GetAllItems();
      for (var k = 0; k < items.Count; k++)
      {
        var item = items[k];
        if (item == null || item.m_dropPrefab == null || item.m_stack <= 0)
        {
          continue;
        }

        var name = item.m_dropPrefab.name;
        if (string.IsNullOrWhiteSpace(name))
        {
          continue;
        }

        available[name] = available.TryGetValue(name, out var cur) ? cur + item.m_stack : item.m_stack;
      }
    }

    return available;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO inventory consumer with rollback for dedicated server fabrication.")]
  private static bool TryConsumeResourcesFromContainerZdos(
    Dictionary<string, int> totalCosts,
    List<(ZDO Zdo, int Width, int Height)> containerZdos)
  {
    var decoded = new List<(ZDO Zdo, Inventory Inv, string OriginalData)>(containerZdos.Count);
    for (var i = 0; i < containerZdos.Count; i++)
    {
      var (czdo, w, h) = containerZdos[i];
      var originalData = czdo.GetString(ZDOVars.s_items);
      var inv = LogisticsZdoInventoryHelper.DecodeFromZdo(czdo, w, h);
      decoded.Add((czdo, inv, originalData));
    }

    var modified = new HashSet<int>();
    foreach (var kvp in totalCosts)
    {
      var remaining = kvp.Value;
      if (remaining <= 0)
      {
        continue;
      }

      for (var i = 0; i < decoded.Count && remaining > 0; i++)
      {
        var inv = decoded[i].Inv;
        var items = inv.GetAllItems();
        for (var k = items.Count - 1; k >= 0 && remaining > 0; k--)
        {
          var item = items[k];
          if (item == null || item.m_dropPrefab == null ||
              !string.Equals(item.m_dropPrefab.name, kvp.Key, StringComparison.Ordinal))
          {
            continue;
          }

          var take = Math.Min(remaining, item.m_stack);
          item.m_stack -= take;
          remaining -= take;
          if (item.m_stack <= 0)
          {
            inv.RemoveItem(item);
          }

          modified.Add(i);
        }
      }

      if (remaining > 0)
      {
        // Roll back: nothing has been written to ZDOs yet.
        return false;
      }
    }

    foreach (var idx in modified)
    {
      var (czdo, inv, _) = decoded[idx];
      LogisticsZdoInventoryHelper.SaveToZdo(czdo, inv);
    }

    return true;
  }

  internal static void ConfigureFabricatedZdo(
    ZDO zdo,
    GameObject? prefab,
    int prefabHash,
    Quaternion rotation)
  {
    if (zdo == null)
    {
      return;
    }

    var znetView = prefab != null ? prefab.GetComponent<ZNetView>() : null;
    zdo.Persistent = znetView != null ? znetView.m_persistent : true;
    if (znetView != null)
    {
      zdo.Type = znetView.m_type;
      zdo.Distant = znetView.m_distant;
    }

    zdo.SetPrefab(prefabHash);
    zdo.SetRotation(rotation);
  }

  internal static void InitializeFabricatedHullZdo(
    ZDO hullZdo,
    GameObject? hullPrefab,
    int hullHash,
    Quaternion rotation)
  {
    ConfigureFabricatedZdo(hullZdo, hullPrefab, hullHash, rotation);
    if (hullZdo != null)
    {
      hullZdo.Set(VehicleZdoVars.ZdoKeyBaseVehicleInitState, true);
    }
  }

  internal static void InitializeFabricatedPieceZdo(
    ZDO pieceZdo,
    GameObject? piecePrefab,
    int prefabHash,
    Quaternion worldRotation,
    int vehiclePersistentId,
    Vector3 localPos,
    Quaternion localRot)
  {
    ConfigureFabricatedZdo(pieceZdo, piecePrefab, prefabHash, worldRotation);
    if (pieceZdo == null)
    {
      return;
    }

    pieceZdo.Set(VehicleZdoVars.MBParentId, vehiclePersistentId);
    pieceZdo.Set(VehicleZdoVars.MBPositionHash, localPos);
    pieceZdo.Set(VehicleZdoVars.MBRotationHash, localRot);
    pieceZdo.Set(VehicleZdoVars.MBRotationVecHash, localRot.eulerAngles);
    VehiclePiecesController.InitZdo(pieceZdo);
  }

  internal static IEnumerator FabricateVehicleZdoCoroutine(
    string stationId,
    Vector3 stationPos,
    Quaternion stationRot,
    StoredVehicleData vehicleData)
  {
    var descriptors = BuildPieceDescriptors(vehicleData);
    var sorted = FabricationPieceSorter.SortForFabrication(descriptors);
    var snap = StateMachine.GetOrCreateStation(stationId);
    var spawnPose = VehicleFabricationZdoCore.ComputeSpawnPose(
      stationPos,
      stationRot,
      snap.BuildZoneOffsetX,
      snap.BuildZoneOffsetY,
      snap.BuildZoneOffsetZ,
      snap.BuildZoneYaw);

    var effectiveVehicleData = VehicleStorageController.ApplySpawnVehicleTypeOverride(
      vehicleData,
      snap.SpawnVehicleType);
    var hullPrefab = VehicleStorageController.GetVehicleTypeFromVehicleData(effectiveVehicleData);
    if (hullPrefab == null)
    {
      StateMachine.AbortFabrication(stationId, "Vehicle hull prefab not found.");
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      yield break;
    }

    var hullHash = hullPrefab.name.GetStableHashCode();
    var hullZdo = ZDOMan.instance.CreateNewZDO(spawnPose.Position, hullHash);
    InitializeFabricatedHullZdo(hullZdo, hullPrefab, hullHash, spawnPose.Rotation);
    var vehiclePersistentId = ZdoWatchController.Instance.GetOrCreatePersistentID(hullZdo);
    if (vehiclePersistentId > 0)
    {
      _fabricatingVehicleIds.Add(vehiclePersistentId);
    }

    var instant = FabricationConfig.InstantFabrication != null && FabricationConfig.InstantFabrication.Value;
    var piecesPerSec = FabricationConfig.FabricationPiecesPerSecond != null
      ? Mathf.Max(1f, FabricationConfig.FabricationPiecesPerSecond.Value)
      : 12f;
    var delayPerPiece = instant ? 0f : 1f / piecesPerSec;
    var stationOrigin = stationPos + Vector3.up * 2.5f;

    try
    {
      var builtCount = 0;
      for (var i = 0; i < sorted.Count; i++)
      {
        var pieceData = vehicleData.Pieces[sorted[i].OriginalIndex];
        var localPos = pieceData.Position.ToVector3();
        var localRot = pieceData.Rotation.ToQuaternion();
        var piecePose = VehicleFabricationZdoCore.ComputePieceWorldPose(
          spawnPose.Position,
          spawnPose.Rotation,
          localPos,
          localRot);

        var prefabHash = pieceData.PrefabName.GetStableHashCode();
        var piecePrefab = ZNetScene.instance != null
          ? ZNetScene.instance.GetPrefab(prefabHash)
          : PrefabManager.Instance?.GetPrefab(pieceData.PrefabName);
        var pieceZdo = ZDOMan.instance.CreateNewZDO(piecePose.Position, prefabHash);
        InitializeFabricatedPieceZdo(
          pieceZdo,
          piecePrefab,
          prefabHash,
          piecePose.Rotation,
          vehiclePersistentId,
          localPos,
          localRot);

        if (!instant)
        {
          FabricationRPC.BroadcastPieceLightningVfx(
            stationOrigin,
            stationOrigin,
            piecePose.Position,
            VehicleFabricationZdoCore.ComputeScrapBeamDuration(delayPerPiece),
            pieceZdo.m_uid);
        }

        builtCount++;
        StateMachine.UpdateFabricationProgress(stationId, builtCount);
        if (builtCount % 5 == 0 || builtCount == sorted.Count)
        {
          Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
        }

        if (delayPerPiece > 0f)
        {
          yield return new WaitForSeconds(delayPerPiece);
        }
      }

      hullZdo.Set(VehicleZdoVars.MBPieceCount, builtCount);
      VehiclePiecesController.SavePieceManifestToVehicleZdo(vehiclePersistentId, hullZdo);
    }
    finally
    {
      if (vehiclePersistentId > 0)
      {
        _fabricatingVehicleIds.Remove(vehiclePersistentId);
      }
    }

    StateMachine.CompleteFabrication(stationId);
    Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim dedicated-server synchronous ZDO fabrication fallback.")]
  private static void ExecuteFabricateVehicleZdoImmediate(
    string stationId,
    Vector3 stationPos,
    Quaternion stationRot,
    StoredVehicleData vehicleData)
  {
    var coroutine = FabricateVehicleZdoCoroutine(stationId, stationPos, stationRot, vehicleData);
    while (coroutine.MoveNext())
    {
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim animated ZNetScene instantiation coroutine; sorting, rope remapping, and swivel/switch restoration are tested via FabricationPieceSorterTests, StoredRopeDataTests, and StoredMechanismSwitchDataTests.")]
  private static IEnumerator FabricateVehicleCoroutine(
    string stationId,
    VehicleStationComponent station,
    StoredVehicleData vehicleData)
  {
    var descriptors = BuildPieceDescriptors(vehicleData);
    var sorted = FabricationPieceSorter.SortForFabrication(descriptors);

    var instant = FabricationConfig.InstantFabrication != null && FabricationConfig.InstantFabrication.Value;
    var snap = StateMachine.GetOrCreateStation(stationId);
    var buildOffset = new Vector3(snap.BuildZoneOffsetX, snap.BuildZoneOffsetY, snap.BuildZoneOffsetZ);
    var spawnPos = station.transform.TransformPoint(buildOffset);
    var spawnRot = station.transform.rotation * Quaternion.Euler(0f, snap.BuildZoneYaw, 0f);
    var stationOrigin = station.transform.position + Vector3.up * 2.5f;

    var prevCanInitHull = VehicleManager.CanInitHullPiece;
    VehicleManager.CanInitHullPiece = false;

    VehicleManager? vehicleManager = null;
    ZNetView? hullNview = null;
    var vehiclePersistentId = 0;
    var savedBodyConstraints = RigidbodyConstraints.None;

    try
    {
      var effectiveVehicleData = VehicleStorageController.ApplySpawnVehicleTypeOverride(
        vehicleData,
        snap.SpawnVehicleType);
      var hullPrefab = VehicleStorageController.GetVehicleTypeFromVehicleData(effectiveVehicleData);
      if (hullPrefab == null)
      {
        StateMachine.AbortFabrication(stationId, "Vehicle hull prefab not found.");
        Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
        yield break;
      }

      var hullGo = UnityEngine.Object.Instantiate(hullPrefab, spawnPos, spawnRot);
      vehicleManager = hullGo.GetComponent<VehicleManager>();
      if (vehicleManager == null)
      {
        ZNetScene.instance?.Destroy(hullGo);
        StateMachine.AbortFabrication(stationId, "Spawned hull missing VehicleManager.");
        Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
        yield break;
      }

      hullNview = hullGo.GetComponent<ZNetView>();
      if (hullNview != null && hullNview.IsValid())
      {
        hullNview.ClaimOwnership();
        vehiclePersistentId = ZdoWatchController.Instance.GetOrCreatePersistentID(hullNview.GetZDO());
        _fabricatingVehicleIds.Add(vehiclePersistentId);
      }

      var movementBody = GetVehicleMovementRigidbody(vehicleManager);
      if (movementBody != null)
      {
        savedBodyConstraints = movementBody.constraints;
      }

      SetVehicleFrozen(vehicleManager, spawnPos, spawnRot, frozen: true);
    }
    finally
    {
      VehicleManager.CanInitHullPiece = prevCanInitHull;
    }

    var oldToNewPersistentIdMap = new Dictionary<int, int>();
    var instantiatedSwivelPieces = new Dictionary<int, SwivelComponentBridge>();
    var pendingRopeAnchors = new List<(RopeAnchorComponent Anchor, StoredRopeData RopeData)>();
    var pendingMechanismSwitches = new List<(MechanismSwitch Switch, StoredMechanismSwitchData? SwitchData, int OldPersistentId)>();
    var switchToSwivelReverseIndex = StoredMechanismSwitchDataSerializer.BuildSwitchToSwivelReverseIndex(vehicleData.Pieces);
    var protectedPieceNetViews = new List<ZNetView>();
    var builtCount = 0;

    void AttachPieceToVehicle(
      StoredPieceData pieceData,
      GameObject pieceGo,
      SwivelComponentBridge? swivelParent)
    {
      if (pieceData.PrefabName == PrefabNames.SwivelPrefabName &&
          pieceData.PersistentId.HasValue &&
          pieceData.SwivelConfigData != null)
      {
        var swivel = pieceGo.GetComponent<SwivelComponentBridge>();
        if (swivel != null)
        {
          swivel.Config.DeserializeFromJson(pieceData.SwivelConfigData);
          swivel.Config.ApplyTo(swivel);
          if (swivel.m_nview == null)
          {
            swivel.WaitForZNetView(nv =>
            {
              swivel.prefabConfigSync.Save(nv.GetZDO());
              swivel.prefabConfigSync.Load();
            });
          }
          else
          {
            swivel.prefabConfigSync.Save(swivel.m_nview.GetZDO());
            swivel.prefabConfigSync.Load();
          }

          instantiatedSwivelPieces[pieceData.PersistentId.Value] = swivel;
        }
      }

      var nview = pieceGo.GetComponent<ZNetView>();
      if (nview != null && nview.IsValid())
      {
        nview.ClaimOwnership();
        var zdo = nview.GetZDO();
        if (zdo != null && pieceData.PersistentId.HasValue && pieceData.PersistentId.Value != 0)
        {
          var newPid = ZdoWatchController.Instance.GetOrCreatePersistentID(zdo);
          if (newPid != 0)
          {
            oldToNewPersistentIdMap[pieceData.PersistentId.Value] = newPid;
          }
        }
      }

      if (pieceData.RopeData != null &&
          pieceData.RopeData.Connections != null &&
          pieceData.RopeData.Connections.Count > 0)
      {
        var ropeAnchor = pieceGo.GetComponent<RopeAnchorComponent>();
        if (ropeAnchor != null)
        {
          pendingRopeAnchors.Add((ropeAnchor, pieceData.RopeData));
        }
      }

      var fabSwitch = pieceGo.GetComponent<MechanismSwitch>();
      if (fabSwitch != null &&
          (pieceData.MechanismSwitchData != null ||
           (pieceData.PersistentId.HasValue && switchToSwivelReverseIndex.ContainsKey(pieceData.PersistentId.Value))))
      {
        pendingMechanismSwitches.Add((fabSwitch, pieceData.MechanismSwitchData, pieceData.PersistentId ?? 0));
      }

      VehicleStorageController.InitPieceCustomData(pieceData, pieceGo);

      if (pieceData.PrefabSwivelParentId.HasValue && swivelParent != null)
      {
        swivelParent.AddNewPiece(pieceGo);
      }
      else if (vehicleManager != null && vehicleManager.PiecesController != null)
      {
        vehicleManager.PiecesController.AddNewPiece(pieceGo);
      }
    }

    const int ConcurrentBatchSize = 3;
    const float FlyDurationSeconds = 0.25f;

    // Spawn and attach the first piece synchronously on the same frame as the hull
    // so the vehicle never has 0 pieces and cannot self-delete before animation begins.
    var startIndex = 0;
    if (sorted.Count > 0 && vehicleManager != null)
    {
      var firstPieceData = vehicleData.Pieces[sorted[0].OriginalIndex];
      var firstPrefab = PrefabManager.Instance?.GetPrefab(firstPieceData.PrefabName);
      if (firstPrefab != null)
      {
        var firstPos = vehicleManager.transform.TransformPoint(firstPieceData.Position.ToVector3());
        var firstRot = vehicleManager.transform.rotation * firstPieceData.Rotation.ToQuaternion();
        var firstGo = UnityEngine.Object.Instantiate(firstPrefab, firstPos, firstRot, vehicleManager.transform);
        AttachPieceToVehicle(firstPieceData, firstGo, null);
      }

      builtCount = 1;
      startIndex = 1;
      StateMachine.UpdateFabricationProgress(stationId, builtCount);
    }

    for (var i = startIndex; i < sorted.Count;)
    {
      if (vehicleManager == null || station == null)
      {
        break;
      }

      var animated = new List<(
        StoredPieceData PieceData,
        GameObject Go,
        SwivelComponentBridge? SwivelParent,
        Vector3 StartPos,
        Vector3 TargetPos,
        Vector3 TargetScale,
        Collider[] DisabledColliders,
        LineRenderer? Beam)>(ConcurrentBatchSize);

      // Keep the vehicle pinned at the exact build zone transform so every piece aligns perfectly.
      SetVehicleFrozen(vehicleManager, spawnPos, spawnRot, frozen: true);

      for (var b = 0; b < ConcurrentBatchSize && i < sorted.Count; b++, i++)
      {
        var desc = sorted[i];
        var pieceData = vehicleData.Pieces[desc.OriginalIndex];

        // If this piece depends on a swivel that is still flying in the current batch,
        // stop adding to this batch so the parent swivel finishes attaching first.
        if (pieceData.PrefabSwivelParentId.HasValue &&
            pieceData.PrefabSwivelParentId.Value != 0 &&
            !instantiatedSwivelPieces.ContainsKey(pieceData.PrefabSwivelParentId.Value) &&
            animated.Count > 0)
        {
          break;
        }

        var prefab = PrefabManager.Instance?.GetPrefab(pieceData.PrefabName);
        if (prefab != null)
        {
          var parentTransform = vehicleManager.transform;
          SwivelComponentBridge? swivelParent = null;
          if (pieceData.PrefabSwivelParentId.HasValue &&
              pieceData.PrefabSwivelParentId.Value != 0 &&
              instantiatedSwivelPieces.TryGetValue(pieceData.PrefabSwivelParentId.Value, out swivelParent) &&
              swivelParent != null)
          {
            parentTransform = swivelParent.transform;
          }

          var targetWorldPos = parentTransform.TransformPoint(pieceData.Position.ToVector3());
          var targetWorldRot = parentTransform.rotation * pieceData.Rotation.ToQuaternion();
          var isSwivelPiece = pieceData.PrefabName == PrefabNames.SwivelPrefabName;
          var initialPos = (instant || isSwivelPiece) ? targetWorldPos : stationOrigin;
          var pieceGo = UnityEngine.Object.Instantiate(prefab, initialPos, targetWorldRot, parentTransform);
          var pieceNv = pieceGo.GetComponent<ZNetView>();
          if (pieceNv != null)
          {
            FabricationWearNTearGuard.MarkProtected(pieceNv);
            protectedPieceNetViews.Add(pieceNv);
          }

          if (!instant &&
              !isSwivelPiece &&
              pieceGo.GetComponent<Rigidbody>() == null &&
              pieceGo.GetComponentInChildren<Rigidbody>() == null)
          {
            // Disable colliders while flying so pieces never collide with or damage the vehicle.
            var cols = pieceGo.GetComponentsInChildren<Collider>(true);
            for (var c = 0; c < cols.Length; c++)
            {
              if (cols[c] != null)
              {
                cols[c].enabled = false;
              }
            }

            var targetScale = pieceGo.transform.localScale;
            pieceGo.transform.localScale = targetScale * 0.05f;
            var beam = CreateFabricationLightningBeam(stationOrigin, initialPos);
            FabricationRPC.BroadcastPieceLightningVfx(stationOrigin, initialPos, targetWorldPos, FlyDurationSeconds);
            animated.Add((pieceData, pieceGo, swivelParent, initialPos, targetWorldPos, targetScale, cols, beam));
          }
          else
          {
            pieceGo.transform.position = targetWorldPos;
            AttachPieceToVehicle(pieceData, pieceGo, swivelParent);
          }
        }

        builtCount++;
      }

      if (animated.Count > 0)
      {
        var elapsed = 0f;
        while (elapsed < FlyDurationSeconds)
        {
          if (vehicleManager != null)
          {
            SetVehicleFrozen(vehicleManager, spawnPos, spawnRot, frozen: true);
          }

          elapsed += Time.deltaTime;
          var t = Mathf.Clamp01(elapsed / FlyDurationSeconds);
          var ease = t * t * (3f - 2f * t);
          var arcHeight = Mathf.Sin(t * Mathf.PI) * 1.5f;

          for (var a = 0; a < animated.Count; a++)
          {
            var item = animated[a];
            if (item.Go == null)
            {
              continue;
            }

            var pos = Vector3.Lerp(item.StartPos, item.TargetPos, ease);
            pos.y += arcHeight;
            item.Go.transform.position = pos;
            item.Go.transform.localScale = Vector3.Lerp(item.TargetScale * 0.05f, item.TargetScale, ease);

            if (item.Beam != null)
            {
              UpdateFabricationLightningArc(item.Beam, stationOrigin, pos);
            }
          }

          yield return null;
        }

        for (var a = 0; a < animated.Count; a++)
        {
          var item = animated[a];
          if (item.Beam != null)
          {
            UnityEngine.Object.Destroy(item.Beam.gameObject);
          }

          if (item.Go != null)
          {
            item.Go.transform.position = item.TargetPos;
            item.Go.transform.localScale = item.TargetScale;

            for (var c = 0; c < item.DisabledColliders.Length; c++)
            {
              if (item.DisabledColliders[c] != null)
              {
                item.DisabledColliders[c].enabled = true;
              }
            }

            AttachPieceToVehicle(item.PieceData, item.Go, item.SwivelParent);
          }
        }
      }

      StateMachine.UpdateFabricationProgress(stationId, builtCount);
      Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
    }

    // Restore complex post-fabrication connections (e.g. RopeAnchors).
    for (var i = 0; i < pendingRopeAnchors.Count; i++)
    {
      var (anchor, ropeData) = pendingRopeAnchors[i];
      if (anchor == null)
      {
        continue;
      }

      var remapped = StoredRopeDataExtensions.RemapTargets(ropeData, oldToNewPersistentIdMap);
      anchor.ApplyLoadedRopes(remapped);
    }

    StoredMechanismSwitchDataSerializer.RestorePendingMechanismSwitches(
      pendingMechanismSwitches,
      oldToNewPersistentIdMap,
      instantiatedSwivelPieces,
      switchToSwivelReverseIndex);

    // Re-enable WearNTear on all fabricated pieces once the vehicle is fully assembled.
    for (var i = 0; i < protectedPieceNetViews.Count; i++)
    {
      FabricationWearNTearGuard.UnmarkProtected(protectedPieceNetViews[i]);
    }

    if (vehiclePersistentId > 0)
    {
      _fabricatingVehicleIds.Remove(vehiclePersistentId);
    }

    if (vehicleManager != null)
    {
      if (hullNview != null && hullNview.IsValid() && vehiclePersistentId > 0)
      {
        VehiclePiecesController.SavePieceManifestToVehicleZdo(vehiclePersistentId, hullNview.GetZDO());
      }

      if (vehicleManager.PiecesController != null)
      {
        if (vehicleManager.PiecesController.BaseVehicleInitState != global::ValheimVehicles.Enums.InitializationState.Complete)
        {
          vehicleManager.PiecesController.SetInitComplete();
        }

        vehicleManager.PiecesController.StartActivatePendingPieces();
        vehicleManager.PiecesController.ForceRebuildBounds();
      }

      SetVehicleFrozen(vehicleManager, spawnPos, spawnRot, frozen: false, savedBodyConstraints);
    }

    StateMachine.CompleteFabrication(stationId);
    Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
  }

  internal static Rigidbody? GetVehicleMovementRigidbody(VehicleManager? vehicleManager)
  {
    if (vehicleManager == null)
    {
      return null;
    }

    if (vehicleManager.MovementController != null && vehicleManager.MovementController.m_body != null)
    {
      return vehicleManager.MovementController.m_body;
    }

    return vehicleManager.GetComponent<Rigidbody>();
  }

  internal static void SetVehicleFrozen(
    VehicleManager vehicleManager,
    Vector3 pos,
    Quaternion rot,
    bool frozen,
    RigidbodyConstraints restoredConstraints = RigidbodyConstraints.None)
  {
    if (vehicleManager == null)
    {
      return;
    }

    // Do NOT toggle MovementController.enabled here: disabling MovementController runs
    // OnDisable() -> UnregisterRPCListeners(), permanently breaking wheel control RPCs
    // (RPC_RequestControl / RPC_SpeedChange / RPC_SetAnchor) once Start() has already run.
    var rb = GetVehicleMovementRigidbody(vehicleManager);
    if (rb != null)
    {
      if (frozen)
      {
        if (!rb.isKinematic)
        {
          rb.linearVelocity = Vector3.zero;
          rb.angularVelocity = Vector3.zero;
        }

        rb.isKinematic = true;
        rb.constraints = RigidbodyConstraints.FreezeAll;
      }
      else
      {
        rb.constraints = restoredConstraints;
        var keepKinematic = vehicleManager.IsRailVehicle ||
                            (ZNet.instance != null && ZNet.instance.IsDedicated());
        rb.isKinematic = keepKinematic;
      }
    }

    if (frozen)
    {
      vehicleManager.transform.SetPositionAndRotation(pos, rot);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer visual beam effect adapter.")]
  private static LineRenderer CreateFabricationLightningBeam(Vector3 start, Vector3 end)
  {
    var go = new GameObject("FabricationLightningBeam");
    var lr = go.AddComponent<LineRenderer>();
    lr.positionCount = 18;
    lr.startWidth = 0.16f;
    lr.endWidth = 0.05f;
    lr.useWorldSpace = true;

    var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
    if (shader != null)
    {
      lr.material = new Material(shader);
    }

    lr.startColor = new Color(0.45f, 0.90f, 1f, 1f);
    lr.endColor = new Color(1f, 1f, 1f, 0.95f);
    UpdateFabricationLightningArc(lr, start, end);
    return lr;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer visual beam animation adapter.")]
  private static void UpdateFabricationLightningArc(LineRenderer lr, Vector3 start, Vector3 end)
  {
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

  [ExcludeFromCodeCoverage(Justification = "Valheim Inventory item accumulation adapter.")]
  private static void AccumulateInventory(Inventory inv, Dictionary<string, int> totals)
  {
    var items = inv.GetAllItems();
    if (items == null)
    {
      return;
    }

    for (var i = 0; i < items.Count; i++)
    {
      var item = items[i];
      if (item == null || item.m_dropPrefab == null || item.m_stack <= 0)
      {
        continue;
      }

      var key = item.m_dropPrefab.name;
      totals[key] = totals.TryGetValue(key, out var cur) ? cur + item.m_stack : item.m_stack;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Container/Player atomic resource consumption adapter.")]
  private static bool TryConsumeResourcesAtomic(
    Dictionary<string, int> costs,
    Player? player,
    List<Container> containers)
  {
    var taken = new List<(Inventory Source, List<ItemDrop.ItemData> Items)>();

    foreach (var kvp in costs)
    {
      var remaining = kvp.Value;
      if (remaining <= 0)
      {
        continue;
      }

      if (player != null && player.GetInventory() != null)
      {
        var inv = player.GetInventory();
        var takenCount = LogisticsZdoInventoryHelper.TryTakeMatchingItems(inv, kvp.Key, remaining, false, 0, out var removed);
        if (takenCount > 0)
        {
          taken.Add((inv, removed));
          remaining -= takenCount;
        }
      }

      for (var c = 0; c < containers.Count && remaining > 0; c++)
      {
        var container = containers[c];
        if (container == null || container.GetInventory() == null)
        {
          continue;
        }

        var inv = container.GetInventory();
        var takenCount = LogisticsZdoInventoryHelper.TryTakeMatchingItems(inv, kvp.Key, remaining, false, 0, out var removed);
        if (takenCount > 0)
        {
          taken.Add((inv, removed));
          remaining -= takenCount;
        }
      }

      if (remaining > 0)
      {
        // Rollback all taken items to guarantee zero item loss.
        for (var t = 0; t < taken.Count; t++)
        {
          LogisticsZdoInventoryHelper.TryAddItems(taken[t].Source, taken[t].Items, out _);
        }

        return false;
      }
    }

    return true;
  }
}
