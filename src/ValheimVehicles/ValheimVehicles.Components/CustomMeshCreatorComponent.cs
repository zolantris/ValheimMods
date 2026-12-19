using System;
using System.Collections.Generic;
using System.Linq;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.Serialization;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;
using Logger = Jotunn.Logger;

namespace ValheimVehicles.Components;

public class CustomMeshCreatorComponent : MonoBehaviour, Interactable, Hoverable
{
  private static string GetUseKeyText()
  {
    return Localization.instance != null
      ? Localization.instance.Localize("[<color=yellow><b>$KEY_Use</b></color>]")
      : "[E]";
  }

  public string GetHoverText()
  {
    var useKey = GetUseKeyText();
    var count = GetActivePointCount(selectedCreatorType);
    var required = GetRequiredNumber();
    var accept = count >= required
      ? $"{useKey} Create water mesh ({count}/{required})"
      : $"{useKey} Create water mesh (need {required}, have {count})";
    return $"{accept}\n[<color=yellow><b>Shift</b></color>]+{useKey} Delete all water mesh points";
  }

  public string GetHoverName()
  {
    return "Water mesh point";
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold) return false;
    // The hammer listener handles accept/delete while the hammer is held.
    if (Player.m_localPlayer != null && VehicleHammerInputListener.IsHoldingCustomHammer(Player.m_localPlayer)) return false;
    if (alt || ZInput.GetButton("Run") || ZInput.GetButton("JoyRun"))
    {
      DestroyAll(selectedCreatorType);
      return true;
    }

    TryAcceptWaterMesh();
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }
  private bool canRunInit = false;

  public enum MeshCreatorTypeEnum
  {
    WaterMask
  }

  private MeshRenderer meshRenderer;

  private static readonly Dictionary<MeshCreatorTypeEnum,
      List<CustomMeshCreatorComponent>>
    Instances = [];

  [FormerlySerializedAs("meshCreatorType")]
  public MeshCreatorTypeEnum
    selectedCreatorType = MeshCreatorTypeEnum.WaterMask;

  public void SetCreatorType(MeshCreatorTypeEnum mCreatorType)
  {
    selectedCreatorType = mCreatorType;
  }

  public GameObject GetMeshPrefab()
  {
    return selectedCreatorType switch
    {
      MeshCreatorTypeEnum.WaterMask => PrefabManager.Instance.GetPrefab(
        PrefabNames.CustomWaterMask),
      _ => throw new ArgumentOutOfRangeException(nameof(selectedCreatorType),
        selectedCreatorType, null)
    };
  }

  public int GetRequiredNumber()
  {
    return CustomMeshCreatorCore.GetRequiredPointCount(selectedCreatorType);
  }

  public static void DestroyAll(MeshCreatorTypeEnum cType)
  {
    if (!Instances.TryGetValue(cType, out var instance)) return;

    foreach (var customMeshCreatorComponent in instance.ToList())
    {
      customMeshCreatorComponent.DestroySelf();
    }

    instance.Clear();
  }

  public void DestroySelf()
  {
    if (Instances.TryGetValue(selectedCreatorType, out var instance))
    {
      instance.Remove(this);
    }

    Destroy(gameObject);
  }


  public bool IsReadyToCreateMesh(List<CustomMeshCreatorComponent> list)
  {
    var expectedCount = GetRequiredNumber();
    var hasNull = list.ToList().Any(sailCreator => sailCreator == null);
    var readiness = CustomMeshCreatorCore.EvaluateReadiness(list.Count, expectedCount, hasNull);
    if (readiness == MeshCreationReadiness.ResetRequired)
    {
      DestroyAll(selectedCreatorType);
      return false;
    }

    return readiness == MeshCreationReadiness.Ready;
  }

  private void Awake()
  {
    if (ZNetView.m_forceDisableInit)
    {
      canRunInit = false;
      return;
    }

    transform.rotation = Quaternion.identity;

    meshRenderer = GetComponent<MeshRenderer>();

    canRunInit = true;
  }

  /// <summary>
  /// Must call in start, as value assignment will not work in Awake
  /// </summary>
  public void Start()
  {
    transform.rotation = Quaternion.identity;
    if (ZNetView.m_forceDisableInit || !canRunInit)
    {
      return;
    }

    if (!Instances.TryGetValue(selectedCreatorType, out var activeMeshList))
    {
      activeMeshList = [this];
      Instances.Add(selectedCreatorType, activeMeshList);
    }
    else
    {
      activeMeshList.Add(this);
    }

    var requiredCount = GetRequiredNumber();
    if (Player.m_localPlayer != null)
    {
      var count = activeMeshList.Count;
      var msg = count >= requiredCount
        ? $"Water mesh points: {count}/{requiredCount} - look at a point and press Use to create"
        : $"Water mesh points: {count}/{requiredCount} (minimum {requiredCount} required)";
      Player.m_localPlayer.Message(MessageHud.MessageType.TopLeft, msg);
    }
  }

  public static int GetActivePointCount(MeshCreatorTypeEnum cType)
  {
    if (!Instances.TryGetValue(cType, out var list)) return 0;
    list.RemoveAll(item => item == null);
    return list.Count;
  }

  /// <summary>
  /// Accepts the currently placed water mesh points (>= 8) to create a new convex hull water mesh,
  /// or regenerates an existing <paramref name="targetToRegenerate"/> water mesh.
  /// </summary>
  public static bool TryAcceptWaterMesh(WaterZoneController? targetToRegenerate = null)
  {
    var requiredCount = CustomMeshCreatorCore.GetRequiredPointCount(MeshCreatorTypeEnum.WaterMask);
    Instances.TryGetValue(MeshCreatorTypeEnum.WaterMask, out var activeMeshList);
    activeMeshList?.RemoveAll(item => item == null);

    var hasEnoughPoints = activeMeshList != null && activeMeshList.Count >= requiredCount;

    if (targetToRegenerate != null)
    {
      if (hasEnoughPoints)
      {
        var anchor = activeMeshList![0];
        var localPositions = new List<Vector3>(activeMeshList.Count);
        var targetParent = targetToRegenerate.transform.parent;
        for (var i = 0; i < activeMeshList.Count; i++)
        {
          var pos = targetParent != null
            ? targetParent.InverseTransformPoint(activeMeshList[i].transform.position)
            : activeMeshList[i].transform.position;
          localPositions.Add(pos);
        }

        if (!CustomMeshCreatorCore.TryBuildConvexHull(localPositions, requiredCount, out var hullData) || hullData == null)
        {
          Player.m_localPlayer?.Message(MessageHud.MessageType.Center,
            "Failed to generate convex hull from points (ensure points form a 3D volume).");
          return false;
        }

        var ok = targetToRegenerate.RegenerateConvexHull(hullData);
        if (ok)
        {
          DestroyAll(MeshCreatorTypeEnum.WaterMask);
          Player.m_localPlayer?.Message(MessageHud.MessageType.Center, "Water mesh regenerated.");
        }
        return ok;
      }

      var regenerated = targetToRegenerate.RegenerateFromExistingData();
      if (regenerated)
      {
        Player.m_localPlayer?.Message(MessageHud.MessageType.Center, "Water mesh regenerated.");
      }
      return regenerated;
    }

    if (!hasEnoughPoints)
    {
      var currentCount = activeMeshList?.Count ?? 0;
      Player.m_localPlayer?.Message(MessageHud.MessageType.Center,
        $"Place at least {requiredCount} points to create a water mesh ({currentCount}/{requiredCount}).");
      return false;
    }

    return activeMeshList![0].CreateCustomWaterMask();
  }


  public void OnDestroy()
  {
    DestroySelf();
  }

  private void CreateMeshComponent()
  {
    switch (selectedCreatorType)
    {
      case MeshCreatorTypeEnum.WaterMask:
        CreateCustomWaterMask();
        break;
      default:
        throw new ArgumentOutOfRangeException();
    }
  }

  public Quaternion GetRotationFromBounds(Bounds bounds)
  {
    var center = bounds.center;
    var extents = bounds.extents;

    var corners = new Vector3[8];
    corners[0] = center + new Vector3(-extents.x, -extents.y, -extents.z);
    corners[1] = center + new Vector3(extents.x, -extents.y, -extents.z);
    corners[2] = center + new Vector3(-extents.x, extents.y, -extents.z);
    corners[3] = center + new Vector3(extents.x, extents.y, -extents.z);
    corners[4] = center + new Vector3(-extents.x, -extents.y, extents.z);
    corners[5] = center + new Vector3(extents.x, -extents.y, extents.z);
    corners[6] = center + new Vector3(-extents.x, extents.y, extents.z);
    corners[7] = center + new Vector3(extents.x, extents.y, extents.z);

    // You can then determine the rotation based on the corner points
    // For example, to find the rotation from a reference axis
    var forward = (corners[1] - corners[0]).normalized; // Forward direction
    var right = (corners[2] - corners[0]).normalized; // Right direction
    var up = Vector3.Cross(forward, right).normalized; // Up direction

    // Create the rotation from these vectors
    var rotation = QuaternionExtensions.LookRotationSafe(forward, up);

    return rotation;
  }

  public Quaternion RotationOffset = Quaternion.Euler(0, 0, 0);

  /// <summary>
  /// Generates a convex-hull WaterDisplacementPrefab from 8 or more placed points.
  /// </summary>
  public bool CreateCustomWaterMask()
  {
    if (!Instances.TryGetValue(selectedCreatorType, out var activeMeshList))
      return false;

    activeMeshList.RemoveAll(item => item == null);
    var requiredCount = GetRequiredNumber();
    if (activeMeshList.Count < requiredCount)
      return false;

    // must be from the first coordinate otherwise bounds would start from zero and be off
    transform.rotation = Quaternion.identity;
    var localPositions = new List<Vector3>(activeMeshList.Count);
    foreach (var item in activeMeshList)
    {
      localPositions.Add(item.transform.localPosition);
    }

    if (!CustomMeshCreatorCore.TryBuildConvexHull(localPositions, requiredCount, out var hullData) || hullData == null)
    {
      Logger.LogWarning("CreateCustomWaterMask: Failed to build convex hull from placed points.");
      Player.m_localPlayer?.Message(MessageHud.MessageType.Center,
        "Failed to generate convex hull from points (ensure points form a 3D volume).");
      return false;
    }

    var prefabToCreate = GetMeshPrefab();
    if (prefabToCreate == null) return false;

    // If on the vehicle it will need to have the parent's rotation, defaults to zero rotation.
    var rotation = transform.parent != null
      ? transform.parent.rotation
      : Quaternion.identity;

    var meshPosition = CustomMeshCreatorCore.ComputeMeshWorldPosition(
      transform.position, transform.localPosition, hullData.LocalCenter);

    Logger.LogDebug(
      $"Creating convex hull water mask at {hullData.LocalCenter} size: {hullData.LocalSize} verts: {hullData.Vertices.Length}");
    var meshComponent = Instantiate(prefabToCreate, meshPosition, rotation);

    if (transform.parent != null)
    {
      meshComponent.transform.SetParent(transform.parent);
      meshComponent.transform.localPosition = hullData.LocalCenter;
    }

    Logger.LogDebug(
      $"Created: water mask position: {meshComponent.transform.position} rotation: {meshComponent.transform.rotation}");

    try
    {
      var netView = meshComponent.GetComponent<ZNetView>();
      if (netView != null && netView.IsValid())
      {
        var zdo = netView.GetZDO();
        if (zdo != null)
        {
          var hullBytes = CustomMeshCreatorCore.SerializeHullData(hullData.Vertices, hullData.Triangles);
          zdo.SetPosition(meshComponent.transform.position);
          zdo.SetRotation(meshComponent.transform.rotation);
          zdo.Set(VehicleZdoVars.CustomMeshId, (int)selectedCreatorType);
          zdo.Set(VehicleZdoVars.CustomMeshScale, hullData.LocalSize);
          zdo.Set(VehicleZdoVars.CustomMeshHullData, hullBytes);
          zdo.Set(VehicleZdoVars.CustomMeshPrimitiveType,
            (int)WaterConfig.DEBUG_WaterDisplacementMeshPrimitive.Value);
        }

        AddToVehicle(netView);
      }

      var waterZoneController = meshComponent.GetComponent<WaterZoneController>();
      if (waterZoneController != null)
      {
        waterZoneController.ApplyConvexHullMesh(hullData.Vertices, hullData.Triangles);
      }
    }
    catch (Exception ex)
    {
      Logger.LogError($"Error creating convex hull water mask: {ex}");
      return false;
    }

    DestroyAll(selectedCreatorType);
    Player.m_localPlayer?.Message(MessageHud.MessageType.Center, "Water mesh created.");
    return true;
  }

  /**
   * <description/> Delegates to the VehicleController that it is placed within.
   * - This avoids the additional check if possible.
   */
  public bool AddToVehicle(ZNetView netView)
  {
    var baseVehicle = GetComponentInParent<VehiclePiecesController>();
    if ((bool)baseVehicle)
    {
      baseVehicle.AddNewPiece(netView);
      return true;
    }

    return false;
  }
}