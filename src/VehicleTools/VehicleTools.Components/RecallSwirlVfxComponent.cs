using System;
using UnityEngine;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Config;
using Zolantris.ModUtils;

namespace VehicleTools.Components;

/// <summary>
/// Renders a zero-allocation animated swirling orbital circle around a target
/// (such as the handheld beacon inside a Recall Beacon's charging port)
/// while transferring Eitr power into a Recall Tool.
/// Driven by pure C# <see cref="RecallSwirlVfxCore"/>.
/// </summary>
public class RecallSwirlVfxComponent : MonoBehaviour
{
  public const int DefaultVertexCount = 40;
  private static readonly Color DefaultSwirlColor = new Color(0.35f, 0.92f, 1f, 1f);

  private LineRenderer? _lineRenderer;
  private LineRenderer? _underwaterLineRenderer;
  private MaterialPropertyBlock? _propBlock;
  private bool _hasBeamMaterial;
  private Vector3[] _vertices = new Vector3[DefaultVertexCount];
  private Transform? _targetTransform;
  private bool _hadTargetTransform;
  private Vector3 _centerOffset;
  private float _elapsed;
  private float _duration = 1.2f;
  private float _cycleDuration = 1.1f;
  private float _radius = RecallSwirlVfxCore.DefaultRadius;
  private float _baseHeight = RecallSwirlVfxCore.DefaultBaseHeight;
  private float _maxHeight = RecallSwirlVfxCore.DefaultMaxHeight;
  private float _waveAmplitude = RecallSwirlVfxCore.DefaultWaveAmplitude;
  private Color _baseColor = DefaultSwirlColor;
  private bool _active;

  public bool IsActive => _active;
  public float Elapsed => _elapsed;
  public float Duration => _duration;
  public Transform? TargetTransform => _targetTransform;
  public float Radius => _radius;
  public Vector3 CenterOffset => _centerOffset;

  private void Awake()
  {
    EnsureLineRenderer();
  }

  public void Begin(
    Transform? target,
    float durationSeconds,
    float radius = RecallSwirlVfxCore.DefaultRadius,
    Material? material = null,
    bool usesEitrBeamShader = true,
    Vector3 centerOffset = default,
    float baseHeight = RecallSwirlVfxCore.DefaultBaseHeight,
    float maxHeight = RecallSwirlVfxCore.DefaultMaxHeight,
    float waveAmplitude = RecallSwirlVfxCore.DefaultWaveAmplitude,
    float lineWidth = RecallSwirlVfxCore.DefaultPlayerLineWidth,
    Color? colorOverride = null)
  {
    EnsureLineRenderer();
    _targetTransform = target;
    _hadTargetTransform = target != null;
    _centerOffset = centerOffset;
    _duration = durationSeconds > 0.1f ? durationSeconds : 1.0f;
    _cycleDuration = _duration;
    _radius = radius > 0.01f ? radius : RecallSwirlVfxCore.DefaultRadius;
    _baseHeight = baseHeight;
    _maxHeight = maxHeight;
    _waveAmplitude = waveAmplitude;
    _baseColor = colorOverride ?? DefaultSwirlColor;
    _elapsed = 0f;
    _active = true;

    if (_lineRenderer != null)
    {
      ApplyMaterial(material, usesEitrBeamShader);
      _lineRenderer.widthMultiplier = lineWidth > 0.005f ? lineWidth : RecallSwirlVfxCore.DefaultPlayerLineWidth;
      _lineRenderer.sortingOrder = RecallTransferVfxPool.TeleportVfxSortingOrder;
      _lineRenderer.positionCount = _vertices.Length;
      _lineRenderer.enabled = true;
    }

    UpdateVertices(0f);
  }

  public void Refresh(
    float remainingDurationSeconds,
    Material? material = null,
    bool usesEitrBeamShader = true,
    Color? colorOverride = null)
  {
    if (!_active) return;

    var safeRemaining = remainingDurationSeconds > 0.1f ? remainingDurationSeconds : 1.0f;
    _duration = Math.Max(_duration, _elapsed + safeRemaining);
    if (colorOverride.HasValue)
    {
      _baseColor = colorOverride.Value;
    }

    if (_lineRenderer != null)
    {
      ApplyMaterial(material, usesEitrBeamShader);
      _lineRenderer.sortingOrder = RecallTransferVfxPool.TeleportVfxSortingOrder;
      _lineRenderer.enabled = true;
    }

    UpdateVertices(_elapsed);
  }

  private void ApplyMaterial(Material? material, bool usesEitrBeamShader)
  {
    _hasBeamMaterial = usesEitrBeamShader && material != null;
    if (material != null && _lineRenderer != null)
    {
      _lineRenderer.sharedMaterial = RecallTransferVfxPool.GetOverlayMaterial(material);
    }
  }

  public void StopEffect()
  {
    _active = false;
    _targetTransform = null;
    _hadTargetTransform = false;
    if (_lineRenderer != null)
    {
      _lineRenderer.enabled = false;
    }

    if (_underwaterLineRenderer != null)
    {
      _underwaterLineRenderer.enabled = false;
    }
  }

  internal void Step(float deltaTime)
  {
    if (!_active) return;

    if (_hadTargetTransform && _targetTransform == null)
    {
      StopEffect();
      return;
    }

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
    var center = _targetTransform != null ? _targetTransform.position + _centerOffset : transform.position;
    var progress = _cycleDuration > 0.01f ? Mathf.PingPong(elapsed / _cycleDuration, 1f) : 1f;
    var count = RecallSwirlVfxCore.FillSwirlVertices(
      _vertices,
      center,
      _radius,
      elapsed,
      progress,
      baseHeight: _baseHeight,
      maxHeight: _maxHeight,
      waveAmplitude: _waveAmplitude);
    var alpha = RecallSwirlVfxCore.ComputeFadeAlpha(elapsed, _duration);

    if (_lineRenderer != null && count > 0)
    {
      _lineRenderer.SetPositions(_vertices);
      var color = new Color(_baseColor.r, _baseColor.g, _baseColor.b, Mathf.Clamp01(_baseColor.a * alpha));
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
          if (_underwaterLineRenderer != null)
          {
            EitrTransferBeamController.SyncUnderwaterPass(_lineRenderer, _underwaterLineRenderer, pb, syncPositions: true);
          }
          return;
        }
        catch
        {
          // Fall back to vertex color if MaterialPropertyBlock is unavailable.
        }
      }

      _lineRenderer.startColor = color;
      _lineRenderer.endColor = color;
      if (_underwaterLineRenderer != null)
      {
        EitrTransferBeamController.SyncUnderwaterPass(_lineRenderer, _underwaterLineRenderer, null, syncPositions: true);
      }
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
    _lineRenderer.widthMultiplier = RecallSwirlVfxCore.DefaultPlayerLineWidth;
    _lineRenderer.positionCount = _vertices.Length;
    _lineRenderer.enabled = false;
    EitrTransferBeamController.EnsureUnderwaterPassLine(_lineRenderer, ref _underwaterLineRenderer);
  }
}
