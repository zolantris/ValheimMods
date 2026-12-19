using System;
using System.Linq;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Components;

public class ConvexHullComponent : ConvexHullAPI
{
  // How deep underwater before showing this value to prevent it showing through water.
  // todo make this configuration
  public static float WaterOffset = 5f;

  private static readonly int WaterLevelPropId = Shader.PropertyToID("_WaterLevel");
  private static readonly int DensityPropId = Shader.PropertyToID("_Density");
  private static readonly int DeepStartDistancePropId = Shader.PropertyToID("_DeepStartDistance");
  private static readonly int DistortionPropId = Shader.PropertyToID("_Distortion");
  private static readonly int BlurStrengthPropId = Shader.PropertyToID("_BlurStrength");
  private static readonly int RippleSpeedPropId = Shader.PropertyToID("_RippleSpeed");
  private static readonly int SelfDryZoneIndexPropId = Shader.PropertyToID("_SelfDryZoneIndex");
  private static readonly int ShallowColorPropId = Shader.PropertyToID("_ShallowColor");
  private static readonly int DeepColorPropId = Shader.PropertyToID("_DeepColor");
  private static readonly int FresnelColorPropId = Shader.PropertyToID("_FresnelColor");

  private MaterialPropertyBlock? _shellPropertyBlock;

  private static Material GetBubbleMaterial()
  {
    if (LoadValheimVehicleAssets.UnderwaterShellMaterial != null)
    {
      return LoadValheimVehicleAssets.UnderwaterShellMaterial;
    }

    var shader = Shader.Find("ValheimVehicles/UnderwaterShell");
    if (shader != null)
    {
      LoadValheimVehicleAssets.UnderwaterShellMaterial = new Material(shader)
      {
        enableInstancing = true
      };
      return LoadValheimVehicleAssets.UnderwaterShellMaterial;
    }

    return LoadValheimVehicleAssets.DoubleSidedTransparentMat;
  }

  public override void Awake()
  {
    IsAllowedAsHullOverride = IsAllowedForConvexHullFn;
    BubbleMaterial = GetBubbleMaterial();
    base.Awake();
  }

  public VehicleMovementController? MovementController;

  public void FixedUpdate()
  {
    if (MovementController == null ||
        convexHullPreviewMeshRendererItems.Count == 0) return;

    var waterLevel = ZoneSystem.instance != null
      ? ZoneSystem.instance.m_waterLevel
      : MovementController.ShipFloatationObj.LowestWaterHeight;
    var maxHeight = MovementController.ShipFloatationObj.LowestWaterHeight - WaterOffset;

    var density = WaterConfig.UnderwaterShellDensity != null ? WaterConfig.UnderwaterShellDensity.Value : 0.065f;
    var deepStart = WaterConfig.UnderwaterShellDeepStartDistance != null ? WaterConfig.UnderwaterShellDeepStartDistance.Value : 18f;
    var distortion = WaterConfig.UnderwaterShellDistortion != null ? WaterConfig.UnderwaterShellDistortion.Value : 0.001f;
    var blur = WaterConfig.UnderwaterShellBlur != null ? WaterConfig.UnderwaterShellBlur.Value : 1.5f;
    var motionEnabled = WaterConfig.UnderwaterShellMotionEnabled == null || WaterConfig.UnderwaterShellMotionEnabled.Value;
    var motionSpeed = motionEnabled
      ? WaterConfig.UnderwaterShellMotionSpeed != null ? WaterConfig.UnderwaterShellMotionSpeed.Value : 0.374f
      : 0f;

    _shellPropertyBlock ??= new MaterialPropertyBlock();
    _shellPropertyBlock.SetFloat(MaxHeightShaderId, maxHeight);
    _shellPropertyBlock.SetFloat(WaterLevelPropId, waterLevel);
    _shellPropertyBlock.SetFloat(DensityPropId, density);
    _shellPropertyBlock.SetFloat(DeepStartDistancePropId, deepStart);
    _shellPropertyBlock.SetFloat(DistortionPropId, distortion);
    _shellPropertyBlock.SetFloat(BlurStrengthPropId, blur);
    _shellPropertyBlock.SetFloat(RippleSpeedPropId, motionSpeed);
    _shellPropertyBlock.SetFloat(SelfDryZoneIndexPropId, -1f);
    if (WaterConfig.UnderwaterShellShallowColor != null)
      _shellPropertyBlock.SetColor(ShallowColorPropId, WaterConfig.UnderwaterShellShallowColor.Value);
    if (WaterConfig.UnderwaterShellDeepColor != null)
      _shellPropertyBlock.SetColor(DeepColorPropId, WaterConfig.UnderwaterShellDeepColor.Value);
    if (WaterConfig.UnderwaterShellFresnelColor != null)
      _shellPropertyBlock.SetColor(FresnelColorPropId, WaterConfig.UnderwaterShellFresnelColor.Value);

    var targetQueue = WaterConfig.UnderwaterShellRenderQueue != null
      ? WaterConfig.UnderwaterShellRenderQueue.Value
      : 3001;

    for (var i = 0; i < convexHullPreviewMeshRendererItems.Count; i++)
    {
      var meshRenderer = convexHullPreviewMeshRendererItems[i];
      if (meshRenderer == null) continue;
      if (meshRenderer.sharedMaterial != null && meshRenderer.sharedMaterial.renderQueue != targetQueue)
        meshRenderer.sharedMaterial.renderQueue = targetQueue;
      meshRenderer.SetPropertyBlock(_shellPropertyBlock);
    }
  }

  public static void UpdatePropertiesForAllComponents()
  {
    foreach (var convexHullComponent in Instances.ToList())
      convexHullComponent.UpdatePropertiesForConvexHulls(
        PhysicsConfig.convexHullPreviewOffset.Value,
        GetConvexHullModeFromFlags(), PhysicsConfig.convexHullDebuggerColor
          .Value, WaterConfig.UnderwaterBubbleEffectColor.Value);
  }

  public static PreviewModes GetConvexHullModeFromFlags()
  {
    return PhysicsConfig.convexHullDebuggerForceEnabled.Value
      ? PreviewModes.Debug
      : WaterConfig.HasUnderwaterHullBubbleEffect.Value
        ? PreviewModes.Bubble
        : PreviewModes.None;
  }

  public bool IsAllowedForConvexHullFn(string val)
  {
    return PrefabNames.IsHull(val);
  }
}