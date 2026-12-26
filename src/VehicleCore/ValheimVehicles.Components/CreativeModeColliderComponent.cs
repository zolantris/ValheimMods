using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Components;

public class CreativeModeColliderComponent : MonoBehaviour
{
  public Collider? collider;
  private static List<CreativeModeColliderComponent> Instances = new();
  public static bool IsEditMode = false;
  public static bool IsManualEditMode = false;
  private static Material? _cubeMaskMaterial;

  public Material CubeMaskMaterial => GetCubeMaskMaterial();

  public Material GetCubeMaskMaterial()
  {
    if (_cubeMaskMaterial == null)
    {
      _cubeMaskMaterial = LoadValheimVehicleAssets.TransparentDepthMaskMaterial;
    }

    return _cubeMaskMaterial;
  }

  protected virtual void Awake()
  {
    if (ZNetView.m_forceDisableInit)
    {
      return;
    }

    Instances.Add(this);
    collider = GetComponent<MeshCollider>() as Collider ?? GetComponent<BoxCollider>();
    SetMode(IsEditMode);
  }

  protected virtual void OnDestroy()
  {
    Instances.Remove(this);
  }

  /// <summary>
  /// Enables the collider which allows for editing the watermask, otherwise the user will not be able to interact with/delete it.
  /// </summary>
  /// <param name="val"></param>
  public virtual void SetMode(bool val)
  {
    if (collider == null) return;
    collider.excludeLayers = LayerHelpers.PhysicalLayerMask;
  }

  public virtual void OnToggleEditMode()
  {
  }

  public static void SetEditMode(bool enabled)
  {
    if (IsEditMode == enabled) return;
    IsEditMode = enabled;
    Instances.RemoveAll(item => item == null);
    foreach (var creativeModeColliderComponent in Instances)
    {
      if (creativeModeColliderComponent == null) continue;
      creativeModeColliderComponent.SetMode(IsEditMode);
      creativeModeColliderComponent.OnToggleEditMode();
    }
  }

  public static void ToggleEditMode()
  {
    SetEditMode(!IsEditMode);
  }
}