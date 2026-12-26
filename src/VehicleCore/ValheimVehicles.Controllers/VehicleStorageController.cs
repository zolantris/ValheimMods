#region

  using System;
  using System.Collections.Generic;
  using System.IO;
  using System.Linq;
  using BepInEx;
  using Jotunn.Managers;
  using Newtonsoft.Json;
  using TMPro;
  using UnityEngine;
  using UnityEngine.Serialization;
  using ValheimVehicles.Compat;
  using ValheimVehicles.Components;
  using ValheimVehicles.ConsoleCommands;
  using ValheimVehicles.Enums;
  using ValheimVehicles.Helpers;
  using ValheimVehicles.Integrations;
  using ValheimVehicles.UI;
  using ValheimVehicles.Prefabs;
  using ValheimVehicles.Services;
  using ValheimVehicles.Shared.Constants;
  using ValheimVehicles.SharedScripts;
  using ValheimVehicles.SharedScripts.Fabrication;
  using ValheimVehicles.Serialization;
  using ValheimVehicles.Serialization.Snapshots;
  using ZdoWatcher;
  using Zolantris.ModUtils;
  // Assume you want the shared scripts style.
  using Object = UnityEngine.Object;

#endregion

  namespace ValheimVehicles.Controllers;

  public static class VehicleStorageController
  {
    private static readonly string BaseFolderPath = Path.Combine(
      string.IsNullOrEmpty(Paths.ConfigPath) ? Path.GetTempPath() : Paths.ConfigPath,
      $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}");
    internal static string SavedVehiclesFolderPath = Path.Combine(BaseFolderPath, "SavedVehicles");

    static VehicleStorageController()
    {
      EnsureStorageFolderExists();
    }

    private static void EnsureStorageFolderExists()
    {
      if (!Directory.Exists(SavedVehiclesFolderPath))
      {
        Directory.CreateDirectory(SavedVehiclesFolderPath);
      }
    }

    // Data structure for stored vehicle
    [Serializable]
    public class StoredVehicleData
    {
      [JsonProperty("$schema")]
      public string SchemaUrl = VehicleSnapshotSchema.GetSchemaUrl(
        ValheimRAFT_API.GetPluginVersion(),
        global::ValheimVehicles.SharedScripts.BuildInfo.IsRelease,
        global::ValheimVehicles.SharedScripts.BuildInfo.ReleaseChannel);
      public string SchemaVersion = global::ValheimVehicles.Serialization.Snapshots.VehicleSnapshotSchema.CurrentVersion;
      public string ModVersion;
      public string VehicleName;
      public VehicleSettings Settings;
      public List<StoredPieceData> Pieces;
    }

    [Serializable]
    public struct VehicleSettings
    {
      public VehicleVariant vehicleVariant;
    }


    [Serializable]
    public class StoredPieceData
    {
      public SerializableVector3 Position;
      public SerializableQuaternion Rotation;
      public string PrefabName;
      public int PrefabId;

      // optionals that might not exist
      public int? PrefabSwivelParentId;
      public int? PersistentId;
      public StoredSwivelCustomConfig? SwivelConfigData;
      public StoredMechanismSwitchData? MechanismSwitchData;
      public StoredSailData? SailData; // Optional component data
      public StoredRopeData? RopeData; // Optional rope anchor connections
    }

    private static string GetVehicleFilePath(string vehicleName)
    {
      return Path.Combine(SavedVehiclesFolderPath, $"{vehicleName}.json");
    }

    public static string SelectedVehicle = "";

    public static SpawnVehicleTypeOverride SelectedSpawnVehicleType { get; private set; } =
      SpawnVehicleTypeOverride.Inherit;

    public static void SetSpawnVehicleTypeOverride(int dropdownIndex)
    {
      SelectedSpawnVehicleType = dropdownIndex switch
      {
        1 => SpawnVehicleTypeOverride.Water,
        2 => SpawnVehicleTypeOverride.Land,
        3 => SpawnVehicleTypeOverride.Rail,
        _ => SpawnVehicleTypeOverride.Inherit
      };
    }

    public static void SetSelectedVehicle(string vehicleName)
    {
      if (!File.Exists(GetVehicleFilePath(vehicleName)))
      {
        SelectedVehicle = "";
        return;
      }

      SelectedVehicle = vehicleName;
    }

    public static VehicleVariant GetVehicleType(VehicleManager vehicle)
    {
      return vehicle.vehicleVariant;
    }

    public static void SaveClosestVehicle()
    {
      if (!Player.m_localPlayer) return;
      var closestShip = VehicleCommands.GetNearestVehicleManager();
      if (closestShip == null || closestShip.PiecesController == null) return;
      var vehicleType = GetVehicleType(closestShip);
      var localDate = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
      var vehicleName = string.Join("_", Player.m_localPlayer.GetPlayerName(), vehicleType.ToString(), localDate);
      SaveVehicleSnapshot(closestShip, vehicleName, null, out _);
    }

    public static bool SaveVehicleSnapshot(
      VehicleManager vehicle,
      string? preferredName,
      string? subfolder,
      out string savedPath)
    {
      savedPath = string.Empty;
      if (vehicle == null || vehicle.PiecesController == null)
      {
        return false;
      }

      try
      {
        var pieces = new List<StoredPieceData>();
        foreach (var piece in vehicle.PiecesController.m_pieces)
        {
          if (piece == null) continue;

          var netView = piece.GetComponent<ZNetView>();
          if (!netView || netView.GetZDO() == null) continue;

          var pieceTransform = piece.transform;
          var relativeRotation = Quaternion.Euler(
            netView.GetZDO().GetVec3(VehicleZdoVars.MBRotationVecHash, pieceTransform.localRotation.eulerAngles));

          var storedPieceData = new StoredPieceData
          {
            PrefabId = piece.GetInstanceID(),
            PrefabName = piece.GetPrefabName(),
            Position = new SerializableVector3(
              netView.GetZDO().GetVec3(VehicleZdoVars.MBPositionHash, pieceTransform.localPosition)),
            Rotation = new SerializableQuaternion(relativeRotation)
          };

          AddCustomPieceData(storedPieceData, piece.gameObject);
          pieces.Add(storedPieceData);
        }

        StoredMechanismSwitchDataSerializer.PopulateSwivelConnectionLinks(pieces);

        var vehicleType = GetVehicleType(vehicle);
        var data = new StoredVehicleData
        {
          VehicleName = "",
          ModVersion = ValheimRAFT_API.GetPluginVersion(),
          Pieces = pieces,
          Settings = new VehicleSettings
          {
            vehicleVariant = vehicleType
          }
        };

        EnsureStorageFolderExists();
        var folder = SavedVehiclesFolderPath;
        if (!string.IsNullOrWhiteSpace(subfolder))
        {
          var safeSubfolder = VehicleSnapshotFileNameUtility.SanitizeName(subfolder, "Scrap");
          folder = Path.Combine(folder, safeSubfolder);
          if (!Directory.Exists(folder))
          {
            Directory.CreateDirectory(folder);
          }
        }

        var safeName = VehicleSnapshotFileNameUtility.SanitizeName(
          preferredName,
          $"{vehicleType}_{DateTime.UtcNow:yyyy-MM-dd_HH-mm-ss}");
        savedPath = Path.Combine(folder, $"{safeName}.json");
        var json = JsonConvert.SerializeObject(data, Formatting.Indented);
        File.WriteAllText(savedPath, json);
        RefreshVehicleSelectionGui(VehicleGui.VehicleSelectDropdown);
        return true;
      }
      catch (Exception ex)
      {
        LoggerProvider.LogError($"Failed to save vehicle snapshot: {ex}");
        return false;
      }
    }

    public static bool SaveVehicleZdoSnapshot(
      ZDO vehicleZdo,
      List<ZDO> pieceZdos,
      string? preferredName,
      out string savedPath)
    {
      savedPath = string.Empty;
      if (vehicleZdo == null || pieceZdos == null)
      {
        return false;
      }

      try
      {
        var pieces = new List<StoredPieceData>();
        foreach (var pieceZdo in pieceZdos)
        {
          if (pieceZdo == null || !pieceZdo.IsValid())
          {
            continue;
          }

          var prefab = ZNetScene.instance?.GetPrefab(pieceZdo.GetPrefab());
          var prefabName = prefab != null ? prefab.name : string.Empty;
          if (string.IsNullOrWhiteSpace(prefabName))
          {
            continue;
          }

          var storedPieceData = new StoredPieceData
          {
            PrefabId = pieceZdo.GetPrefab(),
            PrefabName = prefabName,
            Position = new SerializableVector3(
              pieceZdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero)),
            Rotation = new SerializableQuaternion(
              Quaternion.Euler(pieceZdo.GetVec3(VehicleZdoVars.MBRotationVecHash, Vector3.zero)))
          };

          StoredMechanismSwitchDataSerializer.PopulateCustomPieceDataFromZdo(storedPieceData, pieceZdo, prefabName);
          pieces.Add(storedPieceData);
        }

        StoredMechanismSwitchDataSerializer.PopulateSwivelConnectionLinks(pieces);

        var timestampName = VehicleSnapshotFileNameUtility.BuildTimestampedName(
          preferredName,
          DateTime.UtcNow);
        var data = new StoredVehicleData
        {
          VehicleName = "",
          ModVersion = ValheimRAFT_API.GetPluginVersion(),
          Pieces = pieces,
          Settings = new VehicleSettings
          {
            vehicleVariant = VehicleVariant.All
          }
        };

        EnsureStorageFolderExists();
        var folder = Path.Combine(SavedVehiclesFolderPath, "Scrap");
        if (!Directory.Exists(folder))
        {
          Directory.CreateDirectory(folder);
        }

        var safeName = VehicleSnapshotFileNameUtility.SanitizeName(timestampName);
        savedPath = Path.Combine(folder, $"{safeName}.json");
        File.WriteAllText(savedPath, JsonConvert.SerializeObject(data, Formatting.Indented));
        return true;
      }
      catch (Exception ex)
      {
        LoggerProvider.LogError($"Failed to save ZDO vehicle scrap backup: {ex}");
        return false;
      }
    }

    public static void LogAllVehicles(List<StoredVehicleData> allVehicles)
    {
      LoggerProvider.LogDebug($"Found ({allVehicles.Count} total vehicles. Vehicle Names: {allVehicles.Select(x => x.VehicleName).ToList()}) ");
    }

    public static void SpawnSelectedVehicle()
    {
      if (!VehicleCommands.CanRunCheatCommand()) return;
      var allVehicles = GetAllVehicles();
      if (allVehicles.Count <= 0)
      {
        LoggerProvider.LogDebug("No saved vehicles found");
        return;
      }

      var matchingVehicle = allVehicles.Find(x => x.VehicleName == SelectedVehicle);

      if (matchingVehicle == null)
      {
#if DEBUG
        LogAllVehicles(allVehicles);
#endif
        // we log all vehicle names here if the user allows debug logging
        if (SelectedVehicle != "")
        {
          LogAllVehicles(allVehicles);
        }

        LoggerProvider.LogMessage($"No saved vehicles found for {SelectedVehicle}");
        return;
      }

      SpawnVehicleFromData(matchingVehicle);
    }

    public static void AddCustomPieceData(StoredPieceData storedPieceData, GameObject piecePrefabInstance)
    {
      var netView = piecePrefabInstance.GetComponent<ZNetView>();
      if (netView == null || netView.GetZDO() == null)
      {
        return;
      }

      var zdo = netView.GetZDO();

      if (global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current.TryCaptureSailZdoData(piecePrefabInstance, out var sailData) &&
          sailData is StoredSailData storedSailData)
      {
        storedPieceData.SailData = storedSailData;
      }

      var swivel = piecePrefabInstance.GetComponent<SwivelComponentBridge>();
      if (swivel != null)
      {
        storedPieceData.SwivelConfigData = swivel.Config.SerializeToJson();
        storedPieceData.PersistentId = swivel.GetPersistentId();
      }
      var swivelParentId = zdo.GetInt(VehicleZdoVars.SwivelParentId);
      if (swivelParentId != 0)
      {
        storedPieceData.PrefabSwivelParentId = swivelParentId;
      }

      if (Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Current.TryCapturePieceRopeTargets(piecePrefabInstance, out var ropeTargets) &&
          ropeTargets != null &&
          ropeTargets.Count > 0)
      {
        var converted = new List<global::ValheimVehicles.Services.RopeAttachmentTarget>(ropeTargets.Count);
        for (var r = 0; r < ropeTargets.Count; r++)
        {
          converted.Add(new global::ValheimVehicles.Services.RopeAttachmentTarget(ropeTargets[r].TargetId, ropeTargets[r].AttachmentIndex));
        }
        storedPieceData.RopeData = StoredRopeDataSerializer.FromTargets(converted);
      }

      var mechanismSwitch = piecePrefabInstance.GetComponent<MechanismSwitch>();
      if (mechanismSwitch != null)
      {
        storedPieceData.MechanismSwitchData = StoredMechanismSwitchDataSerializer.FromMechanismSwitch(mechanismSwitch, zdo);
      }

      if (!storedPieceData.PersistentId.HasValue && ZdoWatchController.GetPersistentID(zdo, out var persistentId))
      {
        storedPieceData.PersistentId = persistentId;
      }
    }

    public static void InitPieceCustomData(StoredPieceData vehicleDataPiece, GameObject piecePrefabInstance)
    {
      if (vehicleDataPiece.SailData != null)
      {
        global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current.TryApplySailZdoData(
          piecePrefabInstance, vehicleDataPiece.SailData);
      }
    }

    private static List<StoredPieceData> SortSwivelPiecesInDependencyOrder(List<StoredPieceData> pieces)
    {
      var result = new List<StoredPieceData>();

      // 1. Group pieces into three categories
      var rootSwivels = new List<StoredPieceData>();
      var childSwivels = new List<StoredPieceData>();
      var otherPieces = new List<StoredPieceData>();

      // Dictionary to map swivel persistent IDs to their piece data
      var swivelIdToData = new Dictionary<int, StoredPieceData>();

      // First pass: categorize pieces and build the ID map
      foreach (var piece in pieces)
      {
        var isSwivel = piece.PrefabName == PrefabNames.SwivelPrefabName &&
                       piece.PersistentId.HasValue &&
                       piece.PersistentId.Value != 0;

        if (isSwivel)
        {
          swivelIdToData[piece.PersistentId.Value] = piece;

          if (!piece.PrefabSwivelParentId.HasValue || piece.PrefabSwivelParentId.Value == 0)
          {
            rootSwivels.Add(piece); // Root swivel (no parent)
          }
          else
          {
            childSwivels.Add(piece); // Child swivel (has a parent)
          }
        }
        else
        {
          otherPieces.Add(piece); // Non-swivel piece
        }
      }

      // 2. Add all root swivels first
      var processed = new HashSet<int>();
      foreach (var root in rootSwivels)
      {
        result.Add(root);
        if (root.PersistentId.HasValue)
        {
          processed.Add(root.PersistentId.Value);
        }
      }

      // 3. Build a dependency graph for child swivels
      var graph = new Dictionary<int, List<int>>();
      var visiting = new HashSet<int>();

      // Initialize graph with all child swivel IDs
      foreach (var swivel in childSwivels)
      {
        if (swivel.PersistentId.HasValue)
        {
          graph[swivel.PersistentId.Value] = new List<int>();
        }
      }

      // Build the dependency relationships
      foreach (var swivel in childSwivels)
      {
        if (swivel.PersistentId.HasValue && swivel.PrefabSwivelParentId.HasValue)
        {
          var childId = swivel.PersistentId.Value;
          var parentId = swivel.PrefabSwivelParentId.Value;

          // Add parent as dependency for the child
          if (graph.ContainsKey(childId))
          {
            graph[childId].Add(parentId);
          }
        }
      }

      // 4. Topological sort for child swivels
      bool AddSwivel(int swivelId)
      {
        // If already processed, skip
        if (processed.Contains(swivelId)) return true;

        // Detect circular reference before recursing infinitely
        if (!visiting.Add(swivelId)) return false;

        // Process dependencies first (parents)
        if (graph.TryGetValue(swivelId, out var dependencies))
        {
          foreach (var depId in dependencies)
          {
            if (!AddSwivel(depId))
            {
              visiting.Remove(swivelId);
              return false;
            }
          }
        }

        visiting.Remove(swivelId);

        // Add this swivel if not already processed
        if (!processed.Contains(swivelId) && swivelIdToData.TryGetValue(swivelId, out var swivelData))
        {
          result.Add(swivelData);
          processed.Add(swivelId);
        }

        return true;
      }

      // Process all child swivels
      foreach (var swivel in childSwivels)
      {
        if (swivel.PersistentId.HasValue)
        {
          AddSwivel(swivel.PersistentId.Value);
        }
      }

      // 5. Add any remaining child swivels that weren't added due to circular references
      foreach (var swivel in childSwivels)
      {
        if (swivel.PersistentId.HasValue && !processed.Contains(swivel.PersistentId.Value))
        {
          result.Add(swivel);
          LoggerProvider.LogWarning($"Possible circular reference in swivel hierarchy for {swivel.PrefabName} with ID {swivel.PersistentId.Value}");
        }
      }

      // 6. Add all other non-swivel pieces last
      result.AddRange(otherPieces);

      return result;
    }


    /// <summary>
    /// Todo take a position so we can spawn this further from player.
    /// </summary>
    public static void SpawnVehicleFromData(StoredVehicleData vehicleData)
    {
      if (!Player.m_localPlayer || PrefabManager.Instance == null) return;
      vehicleData = ApplySpawnVehicleTypeOverride(vehicleData, SelectedSpawnVehicleType);
      var playerTransform = Player.m_localPlayer.transform;
      var position = playerTransform.position + playerTransform.forward * 3f;
      if (!TryResolveSafeSpawnPosition(position, out position))
      {
        LoggerProvider.LogWarning($"Unable to safely spawn vehicle: no valid terrain ground was found near {position}");
        return;
      }

      var vehiclePrefab = GetVehicleTypeFromVehicleData(vehicleData);

      GameObject vehiclePrefabInstance;
      try
      {
        VehicleManager.CanInitHullPiece = false;
        vehiclePrefabInstance = Object.Instantiate(vehiclePrefab, position, Quaternion.identity);
      }
      catch (Exception)
      {
        return;
      }
      finally
      {
        VehicleManager.CanInitHullPiece = true;
      }

      if (vehiclePrefabInstance == null) return;


      var vehicleShip = vehiclePrefabInstance.GetComponent<VehicleManager>();
      if (vehicleShip == null) return;
      if (vehicleShip.PiecesController == null)
      {
        LoggerProvider.LogError("Somehow have a null piece controller on a valid vehicle");

        // destroy this component if it's unhealthy.
        var nv = vehicleShip.GetComponent<ZNetView>();
        if (nv != null) nv.Destroy();
        return;
      }

      // prevents accidents where a swivel could not be initialized yet it must be parenting an item or even a nested swivel.
      vehicleData.Pieces = SortSwivelPiecesInDependencyOrder(vehicleData.Pieces);

      var piecesWithoutSwivelParents = vehicleData.Pieces.Where(x => x.PrefabSwivelParentId == null).ToList();
      var piecesWithSwivelParents = vehicleData.Pieces.Where(x => x.PrefabSwivelParentId != null).ToList();
      var swivelPieces = vehicleData.Pieces.Select(x => x.PersistentId != null && x.PersistentId != 0 && PrefabNames.SwivelPrefabName == x.PrefabName).ToList();

      var piecesToSwivelParentIds = new Dictionary<int, List<StoredPieceData>>();

      // old persistentId to new swivelPiece.
      var instantiatedSwivelPieces = new Dictionary<int, SwivelComponentBridge>();
      // old persistentId to new persistentId for remapping intra-vehicle references (e.g. ropes).
      var oldToNewPersistentIdMap = new Dictionary<int, int>();
      var pendingRopeRestores = new List<(Component Anchor, StoredRopeData RopeData, int SelfNewPersistentId)>();
      var pendingSwitchRestores = new List<(MechanismSwitch Switch, StoredMechanismSwitchData? SwitchData, int OldPersistentId)>();
      var switchToSwivelReverseIndex = StoredMechanismSwitchDataSerializer.BuildSwitchToSwivelReverseIndex(vehicleData.Pieces);

      foreach (var pieceWithSwivelParent in piecesWithSwivelParents)
      {
        if (!pieceWithSwivelParent.PrefabSwivelParentId.HasValue) continue;
        if (piecesToSwivelParentIds.TryGetValue(pieceWithSwivelParent.PrefabSwivelParentId.Value, out var swivelChildren))
        {
          swivelChildren.Add(pieceWithSwivelParent);
        }
        else
        {
          piecesToSwivelParentIds[pieceWithSwivelParent.PrefabSwivelParentId.Value] = new List<StoredPieceData>
          {
            pieceWithSwivelParent
          };
        }
      }


      foreach (var vehicleDataPiece in vehicleData.Pieces)
      {
        var piecePrefab = PrefabManager.Instance.GetPrefab(vehicleDataPiece.PrefabName);
        if (piecePrefab == null)
        {
          LoggerProvider.LogMessage($"Could not find prefab piece by name. {vehicleDataPiece.PrefabName}. Skipping piece.");
          continue;
        }
        try
        {
          var parentTransform = vehicleShip.transform;
          SwivelComponentBridge? swivelComponentInstance = null;
          if (vehicleDataPiece.PrefabSwivelParentId.HasValue && instantiatedSwivelPieces.TryGetValue(vehicleDataPiece.PrefabSwivelParentId.Value, out swivelComponentInstance))
          {
            parentTransform = swivelComponentInstance.transform;
          }

          // todo parent might need to be dynamic. But setting to vehicle should align with swivels which first modify the position based on the top level parent. Then reparent into the nested one.
          var piecePrefabInstance = Object.Instantiate(piecePrefab, parentTransform.position + vehicleDataPiece.Position.ToVector3(), parentTransform.rotation * vehicleDataPiece.Rotation.ToQuaternion(), parentTransform);

          if (vehicleDataPiece.PrefabName == PrefabNames.SwivelPrefabName && vehicleDataPiece.PersistentId.HasValue && vehicleDataPiece.SwivelConfigData != null)
          {
            var swivel = piecePrefabInstance.GetComponent<SwivelComponentBridge>();
            if (!swivel)
            {
              LoggerProvider.LogError($"Error finding swivel component on piece {piecePrefab.name}. This piece should have been instantiated before this child however it was not found.");
              continue;
            }
            // todo might have to deserialize async/after a couple frames. See below for coroutine.
            swivel.Config.DeserializeFromJson(vehicleDataPiece.SwivelConfigData);
            swivel.Config.ApplyTo(swivel);

            if (swivel.m_nview == null)
            {
              swivel.WaitForZNetView((nv) =>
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
            instantiatedSwivelPieces.Add(vehicleDataPiece.PersistentId.Value, swivel);
          }

          var netView = piecePrefabInstance.GetComponent<ZNetView>();
          var newPersistentId = 0;
          if (netView != null)
          {
            netView.ClaimOwnership();
            var pieceZdo = netView.GetZDO();
            if (pieceZdo != null && vehicleDataPiece.PersistentId.HasValue && vehicleDataPiece.PersistentId.Value != 0)
            {
              newPersistentId = ZdoWatchController.Instance.GetOrCreatePersistentID(pieceZdo);
              if (newPersistentId != 0)
              {
                oldToNewPersistentIdMap[vehicleDataPiece.PersistentId.Value] = newPersistentId;
              }
            }
          }

          // all custom checks done here.
          InitPieceCustomData(vehicleDataPiece, piecePrefabInstance);

          if (vehicleDataPiece.RopeData != null &&
              Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Current.TryCaptureRopeAnchor(piecePrefabInstance, out var ropeAnchor) &&
              ropeAnchor != null)
          {
            pendingRopeRestores.Add((ropeAnchor, vehicleDataPiece.RopeData, newPersistentId));
          }

          var spawnedSwitch = piecePrefabInstance.GetComponent<MechanismSwitch>();
          if (spawnedSwitch != null &&
              (vehicleDataPiece.MechanismSwitchData != null ||
               (vehicleDataPiece.PersistentId.HasValue && switchToSwivelReverseIndex.ContainsKey(vehicleDataPiece.PersistentId.Value))))
          {
            pendingSwitchRestores.Add((spawnedSwitch, vehicleDataPiece.MechanismSwitchData, vehicleDataPiece.PersistentId ?? 0));
          }

          if (vehicleDataPiece.PrefabSwivelParentId.HasValue && swivelComponentInstance != null)
          {
            // if (!instantiatedSwivelPieces.TryGetValue(vehicleDataPiece.PrefabSwivelParentId.Value, out var swivelComponentInstance))
            // {
            //   LoggerProvider.LogError($"Error finding nested swivelComponent. This component should have been instantiated before this child however it was not found. prefab: {vehicleDataPiece.PrefabName} swivelId: {vehicleDataPiece.PrefabSwivelParentId}");
            // }
            // else
            // {
            swivelComponentInstance.AddNewPiece(piecePrefabInstance);
            // }
          }
          else
          {
            vehicleShip.PiecesController.AddNewPiece(piecePrefabInstance);
          }
        }
        catch (Exception e)
        {
          LoggerProvider.LogError($"Failed to add piece {piecePrefab.name} to vehicle {vehiclePrefabInstance.name} \n {e}");
        }
      }

      for (var i = 0; i < pendingRopeRestores.Count; i++)
      {
        var (anchor, ropeData, selfNewPersistentId) = pendingRopeRestores[i];
        if (anchor == null) continue;

        var remappedTargets = StoredRopeDataSerializer.RemapConnections(
          ropeData,
          oldToNewPersistentIdMap,
          selfNewPersistentId);
        if (remappedTargets.Count > 0)
        {
          var converted = new List<(int TargetId, byte AttachmentIndex)>(remappedTargets.Count);
          for (var r = 0; r < remappedTargets.Count; r++)
          {
            converted.Add((remappedTargets[r].Id, remappedTargets[r].Index));
          }
          Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Current.ApplySerializedRopes(anchor, converted);
        }
      }

      StoredMechanismSwitchDataSerializer.RestorePendingMechanismSwitches(
        pendingSwitchRestores,
        oldToNewPersistentIdMap,
        instantiatedSwivelPieces,
        switchToSwivelReverseIndex);

      vehicleShip.PiecesController.StartActivatePendingPieces();
    }

    private const float SpawnGroundRaycastOriginHeight = 2000f;
    private const float SpawnGroundRaycastMargin = 2000f;
    private const float SpawnGroundClearance = 0.25f;

    private static bool TryResolveSafeSpawnPosition(Vector3 desiredPosition, out Vector3 safePosition)
    {
      safePosition = desiredPosition;

      var originHeight = Mathf.Max(SpawnGroundRaycastOriginHeight, desiredPosition.y + SpawnGroundRaycastMargin);
      var terrainMask = LayerMask.GetMask("terrain");
      if (terrainMask == 0 ||
          !Physics.Raycast(
            new Vector3(desiredPosition.x, originHeight, desiredPosition.z),
            Vector3.down,
            out var groundHit,
            originHeight + SpawnGroundRaycastMargin,
            terrainMask,
            QueryTriggerInteraction.Ignore))
      {
        return false;
      }

      if (!VehicleSpawnPositionCore.TryResolveSafeY(
            desiredPosition.y,
            groundHit.point.y,
            SpawnGroundClearance,
            out var safeY))
      {
        return false;
      }

      safePosition.y = safeY;
      return true;
    }

    /// <summary>
    /// Saves or updates a vehicle entry.
    /// </summary>
    public static void SaveOrUpdateVehicle(string vehicleName, StoredVehicleData vehicleData)
    {
      try
      {
        var path = GetVehicleFilePath(vehicleName);
        var json = JsonConvert.SerializeObject(vehicleData, Formatting.Indented);
        File.WriteAllText(path, json);
        LoggerProvider.LogMessage($"Saved {vehicleName} to {path}");
      }
      catch (Exception ex)
      {
        LoggerProvider.LogError($"Failed to save vehicle '{vehicleName}': {ex}");
      }

      RefreshVehicleSelectionGui(VehicleGui.VehicleSelectDropdown);
    }

    public static void RefreshVehicleSelectionGui(TMP_Dropdown dropdown)
    {
      if (dropdown == null) return;

      dropdown.ClearOptions();

      List<TMP_Dropdown.OptionData> options = new();

      var vehicleOptions = GetAllVehicles()
        .Select(x => new TMP_Dropdown.OptionData(x.VehicleName))
        .ToList();

      if (vehicleOptions.Count > 0)
      {
        options.Add(new TMP_Dropdown.OptionData("None"));
        options.AddRange(vehicleOptions);
      }

      if (options.Count == 0)
      {
        options.Add(new TMP_Dropdown.OptionData("No Vehicles"));
      }

      DropdownHelpers.SetupOptionsAndSelectFirst(dropdown, options);
    }

    /// <summary>
    /// Deletes a saved vehicle entry.
    /// </summary>
    public static void DeleteVehicle(string vehicleName)
    {
      try
      {
        var path = GetVehicleFilePath(vehicleName);
        if (File.Exists(path))
        {
          File.Delete(path);
        }
      }
      catch (Exception ex)
      {
        Debug.LogError($"Failed to delete vehicle '{vehicleName}': {ex}");
      }
    }

    public static GameObject GetVehicleTypeFromVehicleData(StoredVehicleData vehicleData)
    {
      var prefabName = GetVehiclePrefabName(vehicleData.Settings.vehicleVariant);
      return PrefabManager.Instance.GetPrefab(prefabName);
    }

    public static string GetVehiclePrefabName(VehicleVariant vehicleVariant)
    {
      return VehicleSpawnPositionCore.ResolveVehiclePrefabName(vehicleVariant);
    }

    public static StoredVehicleData ApplySpawnVehicleTypeOverride(
      StoredVehicleData vehicleData,
      SpawnVehicleTypeOverride spawnVehicleType)
    {
      if (vehicleData == null || spawnVehicleType == SpawnVehicleTypeOverride.Inherit)
      {
        return vehicleData;
      }

      var inheritedVariant = vehicleData.Settings.vehicleVariant;
      var effectiveVariant = VehicleSpawnPositionCore.ResolveVehicleVariant(
        inheritedVariant,
        spawnVehicleType);

      return new StoredVehicleData
      {
        SchemaVersion = vehicleData.SchemaVersion,
        ModVersion = vehicleData.ModVersion,
        VehicleName = vehicleData.VehicleName,
        Pieces = vehicleData.Pieces,
        Settings = new VehicleSettings
        {
          vehicleVariant = effectiveVariant
        }
      };
    }

    /// <summary>
    /// Loads a single saved vehicle.
    /// </summary>
    public static StoredVehicleData? GetVehicle(string vehicleName)
    {
      try
      {
        var path = GetVehicleFilePath(vehicleName);
        if (!File.Exists(path)) return null;

        var json = File.ReadAllText(path);
        return JsonConvert.DeserializeObject<StoredVehicleData>(json);
      }
      catch (Exception ex)
      {
        LoggerProvider.LogError($"Failed to load vehicle '{vehicleName}': {ex}");
        return null;
      }
    }

    public static void RenderAvailableVehicles()
    {
      var allVehicles = GetAllVehicles();
      LoggerProvider.LogDebug(allVehicles.ToString());
    }

    private static readonly List<StoredVehicleData> _allVehicles = new();

    /// <summary>
    /// Loads all saved vehicles.
    /// </summary>
    public static List<StoredVehicleData> GetAllVehicles()
    {
      _allVehicles.Clear();

      try
      {
        if (!Directory.Exists(SavedVehiclesFolderPath))
          return _allVehicles;

        var files = Directory.GetFiles(SavedVehiclesFolderPath, "*.json");
        foreach (var file in files)
        {
          var json = File.ReadAllText(file);
          var vehicle = JsonConvert.DeserializeObject<StoredVehicleData>(json);
          if (vehicle != null)
          {
            // The vehicle name should match the file name. This will prevent problems.
            var fileTextName = file.Replace(SavedVehiclesFolderPath, "").Replace("\\", "").Replace(".json", "");

            // always use the filename as vehicle name.
            // todo might want to sanitize strings to prevent issues.
            vehicle.VehicleName = fileTextName;

            _allVehicles.Add(vehicle);
          }
        }
      }
      catch (Exception ex)
      {
        Debug.LogError($"Failed to load vehicles: {ex}");
      }

      return _allVehicles;
    }
  }