using UnityEngine;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Config;
using Zolantris.ModUtils;

namespace VehicleTools.Components;

/// <summary>
/// Renders a zero-allocation animated swirling orbital circle around a player
/// while a Vehicle Recall Beacon transfers Eitr power into their Recall Tool.
/// Driven by pure C# <see cref="RecallSwirlVfxCore"/>.
/// </summary>
public class RecallSwirlVfxComponent : MonoBehaviour
{
  public const int DefaultVertexCount = 40;

  private LineRenderer? _lineRenderer;
  private MaterialPropertyBlock? _propBlock;
  private bool _hasBeamMaterial;
  private Vector3[] _vertices = new Vector3[DefaultVertexCount];
  private Transform? _targetTransform;
  private float _elapsed;
  private float _duration = 1.2f;
  private float _radius = RecallSwirlVfxCore.DefaultRadius;
  private bool _active;

  public bool IsActive => _active;
  public float Elapsed => _elapsed;
  public float Duration => _duration;

  private void Awake()
  {
    EnsureLineRenderer();
  }

  public void Begin(
    Transform? target,
    float durationSeconds,
    float radius = RecallSwirlVfxCore.DefaultRadius,
    Material? material = null,
    bool usesEitrBeamShader = true)
  {
    EnsureLineRenderer();
    _targetTransform = target;
    _duration = durationSeconds > 0.1f ? durationSeconds : 1.0f;
    _radius = radius > 0.1f ? radius : RecallSwirlVfxCore.DefaultRadius;
    _elapsed = 0f;
    _active = true;

    if (_lineRenderer != null)
    {
      _hasBeamMaterial = usesEitrBeamShader && material != null;
      if (material != null)
      {
        _lineRenderer.sharedMaterial = RecallTransferVfxPool.GetOverlayMaterial(material);
      }

      _lineRenderer.sortingOrder = RecallTransferVfxPool.TeleportVfxSortingOrder;
      _lineRenderer.positionCount = _vertices.Length;
      _lineRenderer.enabled = true;
    }

    UpdateVertices(0f);
  }

  public void StopEffect()
  {
    _active = false;
    _targetTransform = null;
    if (_lineRenderer != null)
    {
      _lineRenderer.enabled = false;
    }
  }

  internal void Step(float deltaTime)
  {
    if (!_active) return;

    _elapsed += deltaTime > 0f ? deltaTime : 0f;
    if (_elapsed >= _duration)
    {
      StopEffect();
      return;
    }

    UpdateVertices(_elapsed);
  }

  private void Update()
  {
    Step(Time.deltaTime);
  }

  private void UpdateVertices(float elapsed)
  {
    var center = _targetTransform != null ? _targetTransform.position : transform.position;
    var progress = _duration > 0f ? elapsed / _duration : 1f;
    var count = RecallSwirlVfxCore.FillSwirlVertices(_vertices, center, _radius, elapsed, progress);
    var alpha = RecallSwirlVfxCore.ComputeFadeAlpha(elapsed, _duration);

    if (_lineRenderer != null && count > 0)
    {
      _lineRenderer.SetPositions(_vertices);
      var color = new Color(0.35f, 0.92f, 1f, alpha);
      if (_hasBeamMaterial)
      {
        try
        {
          var pb = _propBlock ??= new MaterialPropertyBlock();
          var cfg = RecallConfig.BuildTeleportBeamConfig();
          pb.SetColor(EitrTransferBeamController.ColorShaderId, color);
          pb.SetVector(EitrTransferBeamController.ScrollSpeedShaderId, new Vector4(cfg.ScrollSpeed.x, 0f, 0f, 0f));
          pb.SetFloat(EitrTransferBeamController.IntensityShaderId, cfg.Intensity);
          pb.SetFloat(EitrTransferBeamController.ContrastShaderId, cfg.Contrast);
          pb.SetFloat(EitrTransferBeamController.PulseSpeedShaderId, cfg.PulseSpeed);
          pb.SetFloat(EitrTransferBeamController.PulseWidthShaderId, cfg.PulseWidth);
          pb.SetFloat(EitrTransferBeamController.PulseIntensityShaderId, cfg.PulseIntensity);
          pb.SetFloat(EitrTransferBeamController.EdgeFadeShaderId, 0f);
          pb.SetFloat(EitrTransferBeamController.RadialSoftnessShaderId, cfg.RadialSoftness);
          pb.SetFloat(EitrTransferBeamController.CoreOpacityShaderId, cfg.CoreOpacity);
          _lineRenderer.SetPropertyBlock(pb);
          _lineRenderer.startColor = Color.white;
          _lineRenderer.endColor = Color.white;
          return;
        }
        catch
        {
          // Fall back to vertex color if MaterialPropertyBlock is unavailable.
        }
      }

      _lineRenderer.startColor = color;
      _lineRenderer.endColor = color;
    }
  }

  private void EnsureLineRenderer()
  {
    if (_lineRenderer != null) return;
    _lineRenderer = GetComponent<LineRenderer>();
    if (_lineRenderer == null)
    {
      _lineRenderer = gameObject.AddComponent<LineRenderer>();
    }

    _lineRenderer.useWorldSpace = true;
    _lineRenderer.loop = true;
    _lineRenderer.sortingOrder = RecallTransferVfxPool.TeleportVfxSortingOrder;
    _lineRenderer.widthMultiplier = 0.08f;
    _lineRenderer.positionCount = _vertices.Length;
    _lineRenderer.enabled = false;
  }
}
