using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;

namespace ValheimVehicles.Components;

/// <summary>
/// Full-screen camera post-process that applies the UnderwaterShell look whenever the
/// camera is underwater and outside all dry WaterZones (e.g. swimming or 3rd-person camera
/// clipping outside a dry zone wall).
/// </summary>
public class UnderwaterCameraEffectComponent : MonoBehaviour
{
  private Camera? _camera;
  private Material? _material;

  private static readonly int InvViewProjPropId = Shader.PropertyToID("_InvViewProj");
  private static readonly int WaterLevelPropId = Shader.PropertyToID("_WaterLevel");
  private static readonly int DensityPropId = Shader.PropertyToID("_Density");
  private static readonly int DeepStartDistancePropId = Shader.PropertyToID("_DeepStartDistance");
  private static readonly int DistortionPropId = Shader.PropertyToID("_Distortion");
  private static readonly int BlurStrengthPropId = Shader.PropertyToID("_BlurStrength");
  private static readonly int RippleSpeedPropId = Shader.PropertyToID("_RippleSpeed");
  private static readonly int ShallowColorPropId = Shader.PropertyToID("_ShallowColor");
  private static readonly int DeepColorPropId = Shader.PropertyToID("_DeepColor");
  private static readonly int FresnelColorPropId = Shader.PropertyToID("_FresnelColor");

  private void Awake()
  {
    _camera = GetComponent<Camera>();
  }

  private Material? GetMaterial()
  {
    if (_material == null)
    {
      if (LoadValheimVehicleAssets.UnderwaterCameraEffectMaterial != null)
      {
        _material = LoadValheimVehicleAssets.UnderwaterCameraEffectMaterial;
      }
      else
      {
        var shader = Shader.Find("ValheimVehicles/UnderwaterCameraEffect");
        if (shader != null) _material = new Material(shader);
      }
    }

    return _material;
  }

  private void OnRenderImage(RenderTexture src, RenderTexture dest)
  {
    if (_camera == null) _camera = GetComponent<Camera>();
    var mat = GetMaterial();
    if (_camera == null || mat == null)
    {
      Graphics.Blit(src, dest);
      return;
    }

    var cameraEffectEnabled = WaterConfig.UnderwaterCameraEffectEnabled != null &&
                              WaterConfig.UnderwaterCameraEffectEnabled.Value;
    var waterLevel = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;
    var camY = _camera.transform.position.y;

    if (!UnderwaterShellCore.ShouldApplyUnderwaterCameraEffect(
          cameraEffectEnabled,
          WaterZoneController.IsCameraInAnyDryZone,
          camY,
          waterLevel))
    {
      Graphics.Blit(src, dest);
      return;
    }

    var proj = GL.GetGPUProjectionMatrix(_camera.projectionMatrix, false);
    var viewProj = proj * _camera.worldToCameraMatrix;
    mat.SetMatrix(InvViewProjPropId, viewProj.inverse);

    mat.SetFloat(WaterLevelPropId, waterLevel);
    mat.SetFloat(DensityPropId, WaterConfig.UnderwaterShellDensity != null ? WaterConfig.UnderwaterShellDensity.Value : 0.065f);
    mat.SetFloat(DeepStartDistancePropId, WaterConfig.UnderwaterShellDeepStartDistance != null ? WaterConfig.UnderwaterShellDeepStartDistance.Value : 18f);
    mat.SetFloat(DistortionPropId, WaterConfig.UnderwaterShellDistortion != null ? WaterConfig.UnderwaterShellDistortion.Value : 0.001f);
    mat.SetFloat(BlurStrengthPropId, WaterConfig.UnderwaterShellBlur != null ? WaterConfig.UnderwaterShellBlur.Value : 1.5f);

    var motionEnabled = WaterConfig.UnderwaterShellMotionEnabled == null || WaterConfig.UnderwaterShellMotionEnabled.Value;
    var motionSpeed = motionEnabled
      ? WaterConfig.UnderwaterShellMotionSpeed != null ? WaterConfig.UnderwaterShellMotionSpeed.Value : 0.374f
      : 0f;
    mat.SetFloat(RippleSpeedPropId, motionSpeed);

    if (WaterConfig.UnderwaterShellShallowColor != null)
      mat.SetColor(ShallowColorPropId, WaterConfig.UnderwaterShellShallowColor.Value);
    if (WaterConfig.UnderwaterShellDeepColor != null)
      mat.SetColor(DeepColorPropId, WaterConfig.UnderwaterShellDeepColor.Value);
    if (WaterConfig.UnderwaterShellFresnelColor != null)
      mat.SetColor(FresnelColorPropId, WaterConfig.UnderwaterShellFresnelColor.Value);

    Graphics.Blit(src, dest, mat);
  }
}
