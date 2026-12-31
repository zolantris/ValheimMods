using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zolantris.ModUtils
{
  /// <summary>
  /// Shared MonoBehaviour renderer for EitrTransferBeam.
  /// Works identically in the Unity Editor demo scene and in Valheim runtime
  /// (LogisticsTransferVisualPool, Collector vacuum pulls, and scrapper beams).
  /// </summary>
  [RequireComponent(typeof(LineRenderer))]
  public class EitrTransferBeamController : MonoBehaviour
  {
    public const int DefaultBeamRenderQueue = 3001;
    public const int BeamRenderQueue = DefaultBeamRenderQueue;
    public const int UnderwaterBeamRenderQueue = 2499;
    public const int MinBeamRenderQueue = 2000;
    public const int MaxBeamRenderQueue = 4000;
    public const int BeamSortingOrder = 10;

    private static int _runtimeBeamRenderQueue = DefaultBeamRenderQueue;
    private static readonly Dictionary<int, Material> UnderwaterMaterialCache = new();

    public static int RuntimeBeamRenderQueue => _runtimeBeamRenderQueue;

    public static event Action<int>? OnBeamRenderQueueChanged;

    public static int SetRuntimeBeamRenderQueue(int renderQueue)
    {
      var clamped = Mathf.Clamp(renderQueue, MinBeamRenderQueue, MaxBeamRenderQueue);
      if (_runtimeBeamRenderQueue == clamped)
      {
        return _runtimeBeamRenderQueue;
      }

      _runtimeBeamRenderQueue = clamped;
      OnBeamRenderQueueChanged?.Invoke(clamped);
      return _runtimeBeamRenderQueue;
    }

    public static void ResetRuntimeBeamRenderQueue()
    {
      SetRuntimeBeamRenderQueue(DefaultBeamRenderQueue);
    }

    /// <summary>
    /// Clears cached cloned underwater-pass materials (primarily for tests / teardown).
    /// </summary>
    public static void ClearUnderwaterMaterialCache()
    {
      foreach (var kv in UnderwaterMaterialCache)
      {
        if (kv.Value != null)
        {
          Destroy(kv.Value);
        }
      }

      UnderwaterMaterialCache.Clear();
    }

    /// <summary>
    /// Returns a cached clone of <paramref name="sourceMaterial"/> pinned to
    /// <see cref="UnderwaterBeamRenderQueue"/> (2499) so submerged beam segments
    /// enter Unity's opaque/refraction buffer before water (2900) without x-raying
    /// through solid walls (ZTest LEqual, ZWrite Off).
    /// </summary>
    public static Material? GetOrCreateUnderwaterMaterial(Material? sourceMaterial)
    {
      if (sourceMaterial == null)
      {
        return null;
      }

      var key = sourceMaterial.GetInstanceID();
      if (UnderwaterMaterialCache.TryGetValue(key, out var cached) && cached != null)
      {
        if (cached.renderQueue != UnderwaterBeamRenderQueue)
        {
          cached.renderQueue = UnderwaterBeamRenderQueue;
        }
        return cached;
      }

      var clone = new Material(sourceMaterial)
      {
        renderQueue = UnderwaterBeamRenderQueue
      };
      if (clone.HasProperty(BlendOpShaderId))
      {
        clone.SetFloat(BlendOpShaderId, (float)UnityEngine.Rendering.BlendOp.Max);
      }

      UnderwaterMaterialCache[key] = clone;
      return clone;
    }

    /// <summary>
    /// Ensures a companion child <see cref="LineRenderer"/> exists for the
    /// <see cref="UnderwaterBeamRenderQueue"/> (2499) pass.
    /// </summary>
    public static LineRenderer EnsureUnderwaterPassLine(LineRenderer source, ref LineRenderer? target)
    {
      if (target == null)
      {
        var go = new GameObject("UnderwaterPass");
        go.transform.SetParent(source.transform, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
        target = go.AddComponent<LineRenderer>();
        target.useWorldSpace = source.useWorldSpace;
        target.alignment = source.alignment;
        target.numCornerVertices = source.numCornerVertices;
        target.numCapVertices = source.numCapVertices;
        target.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        target.receiveShadows = false;
        target.sortingOrder = source.sortingOrder;
        target.startColor = Color.white;
        target.endColor = Color.white;
      }

      var underwaterMat = GetOrCreateUnderwaterMaterial(source.sharedMaterial);
      if (underwaterMat != null && target.sharedMaterial != underwaterMat)
      {
        target.sharedMaterial = underwaterMat;
      }

      target.enabled = source.enabled;
      return target;
    }

    /// <summary>
    /// Mirrors visual properties (and optionally positions) from <paramref name="source"/>
    /// onto its companion underwater-pass <see cref="LineRenderer"/>.
    /// </summary>
    public static void SyncUnderwaterPass(
      LineRenderer? source,
      LineRenderer? target,
      MaterialPropertyBlock? propBlock = null,
      bool syncPositions = false)
    {
      if (source == null || target == null)
      {
        return;
      }

      target.enabled = source.enabled;
      target.loop = source.loop;
      target.textureMode = source.textureMode;
      target.widthMultiplier = source.widthMultiplier;
      target.widthCurve = source.widthCurve;
      target.sortingOrder = source.sortingOrder;
      target.startColor = source.startColor;
      target.endColor = source.endColor;

      var underwaterMat = GetOrCreateUnderwaterMaterial(source.sharedMaterial);
      if (underwaterMat != null && target.sharedMaterial != underwaterMat)
      {
        target.sharedMaterial = underwaterMat;
      }

      if (propBlock != null)
      {
        target.SetPropertyBlock(propBlock);
      }

      if (syncPositions)
      {
        var count = source.positionCount;
        target.positionCount = count;
        for (var i = 0; i < count; i++)
        {
          target.SetPosition(i, source.GetPosition(i));
        }
      }
    }

    public static readonly int ColorShaderId = Shader.PropertyToID("_Color");
    public static readonly int ScrollSpeedShaderId = Shader.PropertyToID("_ScrollSpeed");
    public static readonly int IntensityShaderId = Shader.PropertyToID("_Intensity");
    public static readonly int ContrastShaderId = Shader.PropertyToID("_Contrast");
    public static readonly int PulseSpeedShaderId = Shader.PropertyToID("_PulseSpeed");
    public static readonly int PulseWidthShaderId = Shader.PropertyToID("_PulseWidth");
    public static readonly int PulseIntensityShaderId = Shader.PropertyToID("_PulseIntensity");
    public static readonly int EdgeFadeShaderId = Shader.PropertyToID("_EdgeFade");
    public static readonly int RadialSoftnessShaderId = Shader.PropertyToID("_RadialSoftness");
    public static readonly int CoreOpacityShaderId = Shader.PropertyToID("_CoreOpacity");
    public static readonly int MainTexStShaderId = Shader.PropertyToID("_MainTex_ST");
    public static readonly int BlendOpShaderId = Shader.PropertyToID("_BlendOp");

    public EitrTransferBeamConfig Config = EitrTransferBeamConfig.CreateDefault();

    private LineRenderer? _line;
    private LineRenderer? _underwaterLine;
    private MaterialPropertyBlock? _propBlock;
    private readonly List<Vector3> _basePoints = new(32);
    private readonly List<Vector3> _renderPoints = new(32);
    private System.Random _jitterRng = new(1337);

    public LineRenderer Line
    {
      get
      {
        if (_line == null) _line = GetComponent<LineRenderer>();
        return _line;
      }
    }

    public LineRenderer? UnderwaterLine => _underwaterLine;

    public IReadOnlyList<Vector3> BasePoints => _basePoints;

    private MaterialPropertyBlock PropBlock => _propBlock ??= new MaterialPropertyBlock();

    public void Initialize(Material? sharedMaterial, int rngSeed = 1337)
    {
      _jitterRng = new System.Random(rngSeed);
      var lr = Line;
      lr.useWorldSpace = true;
      lr.alignment = LineAlignment.View;
      lr.numCornerVertices = 2;
      lr.numCapVertices = 2;
      lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      lr.receiveShadows = false;
      lr.sortingOrder = BeamSortingOrder;
      if (sharedMaterial != null)
      {
        lr.sharedMaterial = sharedMaterial;
      }

      EnsureUnderwaterPassLine(lr, ref _underwaterLine);
      ApplyConfig(Config);
    }

    public void ApplyConfig(EitrTransferBeamConfig? config)
    {
      Config = config != null ? config.Clone() : EitrTransferBeamConfig.CreateDefault();
      Config.Sanitize();

      var lr = Line;
      lr.textureMode = LineTextureMode.Stretch;
      lr.widthMultiplier = 1f;
      Config.GetWidthProfile(out var startW, out var midW, out var endW);
      lr.widthCurve = new AnimationCurve(
        new Keyframe(0f, startW),
        new Keyframe(0.5f, midW),
        new Keyframe(1f, endW));
      if (_underwaterLine != null)
      {
        SyncUnderwaterPass(lr, _underwaterLine, null, false);
      }
      ApplyShaderProperties(Config.Color);
    }

    public void SetPath(
      Vector3 start,
      Vector3 end,
      Func<Vector3, Vector3, bool>? isSegmentBlocked = null,
      bool applyJitter = true,
      Vector3? startDirection = null,
      Vector3? endDirection = null)
    {
      var dist = Mathf.Max(0.25f, Vector3.Distance(start, end));
      var segments = Mathf.Clamp(Mathf.CeilToInt(dist * 1.5f), Config.CurveSegments, 64);

      EitrTransferBeamPathBuilder.BuildPath(
        start,
        end,
        _basePoints,
        isSegmentBlocked,
        Config.VerticalOffset,
        segments,
        startDirection,
        endDirection);

      // Always use Stretch on the LineRenderer so rawUv.x stays 0..1 across the full beam
      // (required for endpoint fade & travelling pulse), while _MainTex_ST.x tiles the lightning per meter.
      var tilesX = Mathf.Max(0.5f, dist * Config.TextureTilingPerMeter);
      PropBlock.SetVector(MainTexStShaderId, new Vector4(tilesX, 1f, 0f, 0f));
      Line.SetPropertyBlock(PropBlock);
      if (_underwaterLine != null)
      {
        _underwaterLine.SetPropertyBlock(PropBlock);
      }

      RefreshPoints(applyJitter);
    }

    public void RefreshPoints(bool applyJitter)
    {
      _renderPoints.Clear();
      for (var i = 0; i < _basePoints.Count; i++)
      {
        _renderPoints.Add(_basePoints[i]);
      }

      if (applyJitter && Config.JitterAmplitude > 0.0001f)
      {
        EitrTransferBeamPathBuilder.ApplyLightningJitter(_renderPoints, Config.JitterAmplitude, _jitterRng);
      }

      var lr = Line;
      var count = _renderPoints.Count;
      lr.positionCount = count;
      for (var i = 0; i < count; i++)
      {
        lr.SetPosition(i, _renderPoints[i]);
      }

      if (_underwaterLine != null)
      {
        _underwaterLine.enabled = lr.enabled;
        _underwaterLine.positionCount = count;
        for (var i = 0; i < count; i++)
        {
          _underwaterLine.SetPosition(i, _renderPoints[i]);
        }
      }
    }

    public void ApplyFade(float normalizedTime)
    {
      var fade = Config.EvaluateFade(normalizedTime);
      var c = Config.Color;
      c.a *= fade;
      ApplyShaderProperties(c);
    }

    public void ApplyShaderProperties(Color color)
    {
      var pb = PropBlock;
      pb.SetColor(ColorShaderId, color);
      pb.SetVector(ScrollSpeedShaderId, new Vector4(Config.ScrollSpeed.x, Config.ScrollSpeed.y, 0f, 0f));
      pb.SetFloat(IntensityShaderId, Config.Intensity);
      pb.SetFloat(ContrastShaderId, Config.Contrast);
      pb.SetFloat(PulseSpeedShaderId, Config.PulseSpeed);
      pb.SetFloat(PulseWidthShaderId, Config.PulseWidth);
      pb.SetFloat(PulseIntensityShaderId, Config.PulseIntensity);
      pb.SetFloat(EdgeFadeShaderId, Config.EdgeFade);
      pb.SetFloat(RadialSoftnessShaderId, Config.RadialSoftness);
      pb.SetFloat(CoreOpacityShaderId, Config.CoreOpacity);

      var lr = Line;
      lr.SetPropertyBlock(pb);
      // Keep vertex color white so _Color in MaterialPropertyBlock isn't squared by i.color
      lr.startColor = Color.white;
      lr.endColor = Color.white;

      if (_underwaterLine != null)
      {
        _underwaterLine.SetPropertyBlock(pb);
        _underwaterLine.startColor = Color.white;
        _underwaterLine.endColor = Color.white;
      }
    }

    public Vector3 GetMidpoint()
    {
      if (_basePoints.Count == 0) return transform.position;
      return _basePoints[_basePoints.Count / 2];
    }
  }
}
