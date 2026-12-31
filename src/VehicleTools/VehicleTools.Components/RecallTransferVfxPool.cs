using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Config;
using VehicleTools.Prefabs;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace VehicleTools.Components;

/// <summary>
/// Lightweight pooled VFX dispatcher for Recall Beacon energy beams and player swirling rings.
/// Reuses <see cref="PowerRuntimeHost.BeamMaterialProvider"/> when PowerSystem is installed.
/// </summary>
public static class RecallTransferVfxPool
{
  internal sealed class BeamRunner : MonoBehaviour
  {
    private void Update()
    {
      StepActiveBeams(Time.deltaTime);
    }
  }

  private sealed class ActiveBeam
  {
    public GameObject Go = null!;
    public LineRenderer Line = null!;
    public LineRenderer? UnderwaterLine;
    public RecallVfxKind Kind;
    public float Elapsed;
    public float Duration;
    public Vector3 Start;
    public Vector3 End;
    public Transform? BeaconTransform;
    public Transform? PlayerTransform;
    public MaterialPropertyBlock? PropBlock;
    public Color BaseColor;
    public bool HasBeamMaterial;
  }

  private static readonly Vector3 BeaconVerticalOffset = Vector3.up * 1.35f;
  private static readonly Vector3 PlayerVerticalOffset = Vector3.up * 1.1f;
  private const int SkyBeamVertexCount = 28;
  public const float SkyTeleportBeamWidth = 0.55f;
  public const float SkyTeleportBeamJitterScale = 1.25f;
  public const int TeleportVfxRenderQueue = EitrTransferBeamController.DefaultBeamRenderQueue;
  public static int ActiveTeleportVfxRenderQueue => EitrTransferBeamController.RuntimeBeamRenderQueue;
  public const int TeleportVfxSortingOrder = 10;

  static RecallTransferVfxPool()
  {
    EitrTransferBeamController.OnBeamRenderQueueChanged += ApplyRuntimeBeamRenderQueue;
  }

  internal static void ApplyRuntimeBeamRenderQueue(int renderQueue)
  {
    try
    {
      if (_cachedOverlayMaterial != null) _cachedOverlayMaterial.renderQueue = renderQueue;
      if (_cachedFallbackMaterial != null) _cachedFallbackMaterial.renderQueue = renderQueue;
      for (var i = 0; i < _activeBeams.Count; i++)
      {
        var lr = _activeBeams[i].Line;
        if (lr != null && lr.sharedMaterial != null)
        {
          lr.sharedMaterial.renderQueue = renderQueue;
        }
      }
    }
    catch
    {
      // Headless test fallback when Material.renderQueue or Renderer.sharedMaterial isn't patched.
    }
  }

  private static readonly List<ActiveBeam> _activeBeams = new();
  private static readonly Stack<ActiveBeam> _beamPool = new();
  private static readonly List<RecallSwirlVfxComponent> _swirlPool = new();
  private static readonly Vector3[] _skyBeamBuffer = new Vector3[SkyBeamVertexCount];
  private static BeamRunner? _runner;
  private static Material? _cachedSourceMaterial;
  private static Material? _cachedOverlayMaterial;
  private static Material? _cachedFallbackMaterial;
  private static bool _loggedMaterialFallbackWarning;

  internal static bool IsMaterialShaderValid(Material? mat)
  {
    if (mat == null) return false;
    try
    {
      var shader = mat.shader;
      if (shader == null) return false;
      if (!shader.isSupported) return false;
      if (shader.name == "Hidden/InternalErrorShader") return false;
      return true;
    }
    catch
    {
      // Headless NUnity test fallback where Material.shader isn't patched.
      return true;
    }
  }

  private static Material? GetFallbackMaterial(string reason)
  {
    if (!_loggedMaterialFallbackWarning)
    {
      _loggedMaterialFallbackWarning = true;
      Zolantris.ModUtils.LoggerProvider.LogWarning(
        $"[RecallTransferVfxPool] Eitr beam material unavailable ({reason}); falling back to Sprites/Default to avoid magenta error shader.");
    }

    if (_cachedFallbackMaterial != null)
    {
      return _cachedFallbackMaterial;
    }

    try
    {
      var shader = Shader.Find("Sprites/Default");
      if (shader == null) return null;
      _cachedFallbackMaterial = new Material(shader)
      {
        renderQueue = ActiveTeleportVfxRenderQueue
      };
      return _cachedFallbackMaterial;
    }
    catch
    {
      return null;
    }
  }

  internal static void EnsureBeamTextureWrapMode(Material? mat)
  {
    if (mat == null) return;
    try
    {
      var tex = mat.mainTexture;
      if (tex == null) return;
      if (tex.wrapModeU != TextureWrapMode.Repeat)
      {
        tex.wrapModeU = TextureWrapMode.Repeat;
      }

      if (tex.wrapModeV != TextureWrapMode.Clamp)
      {
        tex.wrapModeV = TextureWrapMode.Clamp;
      }
    }
    catch
    {
      // Headless NUnity test fallback where Material.mainTexture / Texture wrap modes aren't patched.
    }
  }

  internal static Material? ResolveBeamMaterial(out bool usesEitrBeamShader)
  {
    var sourceMat = PowerRuntimeHost.BeamMaterialProvider != null ? PowerRuntimeHost.BeamMaterialProvider() : null;
    if (sourceMat == null)
    {
      usesEitrBeamShader = false;
      return GetFallbackMaterial("PowerRuntimeHost.BeamMaterialProvider returned null");
    }

    if (!IsMaterialShaderValid(sourceMat))
    {
      usesEitrBeamShader = false;
      var shaderName = "null";
      try { shaderName = sourceMat.shader != null ? sourceMat.shader.name : "null"; } catch { /* ignore */ }
      return GetFallbackMaterial($"material '{sourceMat.name}' has invalid/unsupported shader '{shaderName}'");
    }

    usesEitrBeamShader = true;
    var resolved = GetOverlayMaterial(sourceMat);
    EnsureBeamTextureWrapMode(resolved);
    return resolved;
  }

  internal static Material? GetOverlayMaterial(Material? sourceMaterial)
  {
    if (sourceMaterial == null)
    {
      return null;
    }

    // M_EitrTransferBeam.mat ships with m_CustomRenderQueue = 2889 (DefaultBeamRenderQueue).
    // Reuse it directly when its queue matches ActiveTeleportVfxRenderQueue instead of cloning an AssetBundle material,
    // and clone+clamp materials from older bundles (e.g. 3500) to the active runtime queue.
    var targetQueue = ActiveTeleportVfxRenderQueue;
    try
    {
      if (sourceMaterial.renderQueue == targetQueue)
      {
        return sourceMaterial;
      }
    }
    catch
    {
      // Headless NUnity test fallback where renderQueue isn't patched.
    }

    if (_cachedOverlayMaterial != null && _cachedSourceMaterial == sourceMaterial)
    {
      try
      {
        _cachedOverlayMaterial.renderQueue = targetQueue;
      }
      catch
      {
        // Headless NUnity test fallback where renderQueue isn't patched.
      }
      return _cachedOverlayMaterial;
    }

    ReleaseOverlayMaterial();
    _cachedSourceMaterial = sourceMaterial;
    try
    {
      _cachedOverlayMaterial = new Material(sourceMaterial)
      {
        renderQueue = targetQueue
      };
      return _cachedOverlayMaterial;
    }
    catch
    {
      return sourceMaterial;
    }
  }

  internal static void ReleaseOverlayMaterial()
  {
    if (_cachedOverlayMaterial != null)
    {
      Object.Destroy(_cachedOverlayMaterial);
      _cachedOverlayMaterial = null;
    }

    if (_cachedFallbackMaterial != null)
    {
      Object.Destroy(_cachedFallbackMaterial);
      _cachedFallbackMaterial = null;
    }

    _cachedSourceMaterial = null;
    _loggedMaterialFallbackWarning = false;
  }

  public static int ActiveBeamCount => _activeBeams.Count;

  public static int ActiveSwirlCount
  {
    get
    {
      var count = 0;
      for (var i = 0; i < _swirlPool.Count; i++)
      {
        var swirl = _swirlPool[i];
        if (swirl != null && swirl.IsActive)
        {
          count++;
        }
      }

      return count;
    }
  }

  public static void StopSwirlsForTarget(Transform? primaryTarget, Transform? secondaryTarget = null)
  {
    if (ReferenceEquals(primaryTarget, null) && ReferenceEquals(secondaryTarget, null))
    {
      return;
    }

    for (var i = _swirlPool.Count - 1; i >= 0; i--)
    {
      var swirl = _swirlPool[i];
      if (swirl == null)
      {
        _swirlPool.RemoveAt(i);
        continue;
      }

      if (!swirl.IsActive)
      {
        continue;
      }

      var swirlTarget = swirl.TargetTransform;
      if ((!ReferenceEquals(primaryTarget, null) && ReferenceEquals(swirlTarget, primaryTarget)) ||
          (!ReferenceEquals(secondaryTarget, null) && ReferenceEquals(swirlTarget, secondaryTarget)))
      {
        swirl.StopEffect();
      }
    }
  }

  internal static void ResolvePortSwirlAnchor(
    Transform? beaconTransform,
    Vector3 fallbackBeaconPos,
    out Transform? targetTransform,
    out Vector3 fallbackPosition,
    out Vector3 centerOffset)
  {
    if (beaconTransform != null)
    {
      var beaconComp = beaconTransform.GetComponent<VehicleRecallBeaconComponent>();
      var portTransform = beaconComp != null ? beaconComp.HandheldPoint : null;
      if (portTransform == null)
      {
        portTransform = beaconTransform.Find(VehicleRecallBeaconPrefab.HandheldPointChildName);
      }

      if (portTransform != null)
      {
        targetTransform = portTransform;
        fallbackPosition = portTransform.position;
        centerOffset = Vector3.zero;
        return;
      }

      targetTransform = beaconTransform;
      fallbackPosition = beaconTransform.position + BeaconVerticalOffset;
      centerOffset = BeaconVerticalOffset;
      return;
    }

    targetTransform = null;
    fallbackPosition = fallbackBeaconPos + BeaconVerticalOffset;
    centerOffset = Vector3.zero;
  }

  public static void PlayTransferVfx(
    RecallVfxKind kind,
    Vector3 beaconPosition,
    Vector3 playerPosition,
    Transform? playerTransform = null,
    float durationSeconds = 1.1f,
    Transform? beaconTransform = null,
    Color? colorOverride = null)
  {
    var resolvedBeaconPos = beaconTransform != null ? beaconTransform.position : beaconPosition;
    var mat = ResolveBeamMaterial(out var usesEitrBeamShader);

    if (kind == RecallVfxKind.SkyTeleportBeam)
    {
      var beamCfg = RecallConfig.BuildTeleportBeamConfig();
      var beamColor = colorOverride ?? beamCfg.Color;
      var beaconTop = resolvedBeaconPos + BeaconVerticalOffset;
      var skyDuration = durationSeconds > 0.1f ? durationSeconds : RecallConstants.DefaultSkyTeleportBeamDurationSeconds;
      SpawnOrRefreshBeam(
        kind,
        beaconTop,
        playerPosition,
        beaconTransform,
        playerTransform,
        skyDuration,
        mat,
        usesEitrBeamShader,
        beamColor);

      if (beaconTransform != null)
      {
        var beaconComp = beaconTransform.GetComponent<VehicleRecallBeaconComponent>();
        if (beaconComp != null)
        {
          beaconComp.TriggerTeleportPulse(skyDuration, beamColor);
        }
      }

      return;
    }

    if (kind == RecallVfxKind.BeaconToPlayer)
    {
      ResolvePortSwirlAnchor(
        beaconTransform,
        resolvedBeaconPos,
        out var portTarget,
        out var fallbackPortPos,
        out var centerOffset);
      SpawnOrRefreshSwirl(
        portTarget,
        fallbackPortPos,
        centerOffset,
        durationSeconds,
        mat,
        usesEitrBeamShader,
        colorOverride);
      return;
    }

    var resolvedPlayerPos = playerTransform != null ? playerTransform.position : playerPosition;
    var beamStart = resolvedPlayerPos + PlayerVerticalOffset;
    var beamEnd = resolvedBeaconPos + BeaconVerticalOffset;
    var transferColor = colorOverride ?? new Color(0.95f, 0.55f, 1f, 0.9f);

    SpawnOrRefreshBeam(
      kind,
      beamStart,
      beamEnd,
      beaconTransform,
      playerTransform,
      durationSeconds,
      mat,
      usesEitrBeamShader,
      transferColor);
  }

  public static void StepActiveBeams(float deltaTime)
  {
    var localPlayer = Player.m_localPlayer;
    var maxRadiusSqr = RecallConstants.DefaultVfxBroadcastRadius * RecallConstants.DefaultVfxBroadcastRadius;

    for (var i = _activeBeams.Count - 1; i >= 0; i--)
    {
      var beam = _activeBeams[i];
      beam.Elapsed += deltaTime > 0f ? deltaTime : 0f;
      var outOfArea = false;
      if (localPlayer != null)
      {
        var anchorPos = beam.BeaconTransform != null ? beam.BeaconTransform.position : beam.Start;
        outOfArea = (localPlayer.transform.position - anchorPos).sqrMagnitude > maxRadiusSqr;
      }

      if (beam.Go == null || beam.Line == null || beam.Elapsed >= beam.Duration || outOfArea)
      {
        if (beam.Line != null) beam.Line.enabled = false;
        if (beam.UnderwaterLine != null) beam.UnderwaterLine.enabled = false;
        beam.BeaconTransform = null;
        beam.PlayerTransform = null;
        _activeBeams.RemoveAt(i);
        if (beam.Go != null) _beamPool.Push(beam);
        continue;
      }

      UpdateBeamEndpoints(beam);

      var alpha = beam.Kind == RecallVfxKind.SkyTeleportBeam
        ? RecallSwirlVfxCore.ComputeFadeAlpha(beam.Elapsed, beam.Duration, fadeInSeconds: 0.15f, fadeOutSeconds: 0.65f)
        : RecallSwirlVfxCore.ComputeFadeAlpha(beam.Elapsed, beam.Duration);
      var c = beam.BaseColor;
      c.a = Mathf.Clamp01(beam.BaseColor.a * alpha);
      ApplyBeamColor(beam, c);
    }
  }

  public static void ClearAll()
  {
    for (var i = 0; i < _activeBeams.Count; i++)
    {
      if (_activeBeams[i].Go != null) Object.Destroy(_activeBeams[i].Go);
    }

    _activeBeams.Clear();
    while (_beamPool.Count > 0)
    {
      var b = _beamPool.Pop();
      if (b.Go != null) Object.Destroy(b.Go);
    }

    for (var i = 0; i < _swirlPool.Count; i++)
    {
      if (_swirlPool[i] != null && _swirlPool[i].gameObject != null)
      {
        Object.Destroy(_swirlPool[i].gameObject);
      }
    }

    _swirlPool.Clear();

    if (_runner != null)
    {
      if (_runner.gameObject != null)
      {
        Object.Destroy(_runner.gameObject);
      }

      _runner = null;
    }

    ReleaseOverlayMaterial();
  }

  private static void EnsureRunner()
  {
    if (_runner != null) return;
    var go = new GameObject("ValheimVehicles_RecallTransferVfxRunner");
    Object.DontDestroyOnLoad(go);
    _runner = go.AddComponent<BeamRunner>();
  }

  private static void UpdateBeamEndpoints(ActiveBeam beam)
  {
    if (beam.Kind == RecallVfxKind.SkyTeleportBeam)
    {
      var origin = beam.BeaconTransform != null
        ? beam.BeaconTransform.position + BeaconVerticalOffset
        : beam.Start;
      var count = RecallSwirlVfxCore.FillSkyBeamVertices(
        _skyBeamBuffer,
        origin,
        beam.End,
        beam.Elapsed,
        phaseOffset01: 0f,
        jitterScale: SkyTeleportBeamJitterScale);
      if (count > 0)
      {
        beam.Line.positionCount = count;
        beam.Line.SetPositions(_skyBeamBuffer);
        if (beam.UnderwaterLine != null)
        {
          beam.UnderwaterLine.positionCount = count;
          beam.UnderwaterLine.SetPositions(_skyBeamBuffer);
        }
      }

      return;
    }

    if (beam.PlayerTransform != null) beam.Start = beam.PlayerTransform.position + PlayerVerticalOffset;
    if (beam.BeaconTransform != null) beam.End = beam.BeaconTransform.position + BeaconVerticalOffset;

    beam.Line.positionCount = 2;
    beam.Line.SetPosition(0, beam.Start);
    beam.Line.SetPosition(1, beam.End);
    if (beam.UnderwaterLine != null)
    {
      beam.UnderwaterLine.positionCount = 2;
      beam.UnderwaterLine.SetPosition(0, beam.Start);
      beam.UnderwaterLine.SetPosition(1, beam.End);
    }
  }

  private static void SpawnOrRefreshBeam(
    RecallVfxKind kind,
    Vector3 start,
    Vector3 end,
    Transform? beaconTransform,
    Transform? playerTransform,
    float duration,
    Material? material,
    bool usesEitrBeamShader,
    Color color)
  {
    EnsureRunner();

    var safeDuration = duration > 0.1f ? duration : 0.8f;

    // Refresh an existing beam for the same kind + tracked transforms instead of stacking duplicates.
    if (beaconTransform != null || playerTransform != null)
    {
      for (var i = 0; i < _activeBeams.Count; i++)
      {
        var existing = _activeBeams[i];
        if (existing.Kind == kind &&
            existing.BeaconTransform == beaconTransform &&
            existing.PlayerTransform == playerTransform &&
            existing.Line != null)
        {
          existing.Elapsed = 0f;
          existing.Duration = safeDuration;
          existing.Start = start;
          existing.End = end;
          existing.BaseColor = color;
          existing.HasBeamMaterial = usesEitrBeamShader && material != null;
          if (material != null) existing.Line.sharedMaterial = material;
          existing.Line.sortingOrder = TeleportVfxSortingOrder;
          UpdateBeamEndpoints(existing);
          ApplyBeamColor(existing, color);
          existing.Line.enabled = true;
          EitrTransferBeamController.EnsureUnderwaterPassLine(existing.Line, ref existing.UnderwaterLine);
          EitrTransferBeamController.SyncUnderwaterPass(existing.Line, existing.UnderwaterLine, existing.PropBlock, syncPositions: true);
          return;
        }
      }
    }

    ActiveBeam? beam = null;
    while (_beamPool.Count > 0)
    {
      var candidate = _beamPool.Pop();
      if (candidate.Go != null && candidate.Line != null)
      {
        beam = candidate;
        break;
      }
    }

    if (beam == null)
    {
      var go = new GameObject("ValheimVehicles_RecallTransferBeam");
      var lr = go.AddComponent<LineRenderer>();
      lr.useWorldSpace = true;
      lr.positionCount = 2;
      lr.widthMultiplier = 0.09f;
      beam = new ActiveBeam { Go = go, Line = lr };
    }

    beam.Kind = kind;
    beam.Elapsed = 0f;
    beam.Duration = safeDuration;
    beam.Start = start;
    beam.End = end;
    beam.BeaconTransform = beaconTransform;
    beam.PlayerTransform = playerTransform;
    beam.BaseColor = color;
    beam.HasBeamMaterial = usesEitrBeamShader && material != null;
    if (material != null) beam.Line.sharedMaterial = material;
    beam.Line.loop = false;
    beam.Line.sortingOrder = TeleportVfxSortingOrder;
    beam.Line.widthMultiplier = kind == RecallVfxKind.SkyTeleportBeam ? SkyTeleportBeamWidth : 0.09f;
    UpdateBeamEndpoints(beam);
    ApplyBeamColor(beam, color);
    beam.Line.enabled = true;
    EitrTransferBeamController.EnsureUnderwaterPassLine(beam.Line, ref beam.UnderwaterLine);
    EitrTransferBeamController.SyncUnderwaterPass(beam.Line, beam.UnderwaterLine, beam.PropBlock, syncPositions: true);
    _activeBeams.Add(beam);
  }

  internal static void ApplySkyBeamMaterialProperties(
    LineRenderer line,
    MaterialPropertyBlock pb,
    EitrTransferBeamConfig cfg,
    Color color,
    float pathLength,
    float edgeFade)
  {
    pb.SetColor(EitrTransferBeamController.ColorShaderId, color);
    pb.SetVector(EitrTransferBeamController.ScrollSpeedShaderId, new Vector4(cfg.ScrollSpeed.x, 0f, 0f, 0f));
    pb.SetFloat(EitrTransferBeamController.IntensityShaderId, cfg.Intensity);
    pb.SetFloat(EitrTransferBeamController.ContrastShaderId, cfg.Contrast);
    pb.SetFloat(EitrTransferBeamController.PulseSpeedShaderId, cfg.PulseSpeed);
    pb.SetFloat(EitrTransferBeamController.PulseWidthShaderId, cfg.PulseWidth);
    pb.SetFloat(EitrTransferBeamController.PulseIntensityShaderId, cfg.PulseIntensity);
    pb.SetFloat(EitrTransferBeamController.EdgeFadeShaderId, edgeFade);
    pb.SetFloat(EitrTransferBeamController.RadialSoftnessShaderId, cfg.RadialSoftness);
    pb.SetFloat(EitrTransferBeamController.CoreOpacityShaderId, cfg.CoreOpacity);
    pb.SetVector(
      EitrTransferBeamController.MainTexStShaderId,
      new Vector4(Mathf.Max(0.5f, pathLength * cfg.TextureTilingPerMeter), 1f, 0f, 0f));
    line.SetPropertyBlock(pb);
    line.startColor = Color.white;
    line.endColor = Color.white;
  }

  private static void ApplyBeamColor(ActiveBeam beam, Color color)
  {
    if (beam.HasBeamMaterial && beam.Line != null)
    {
      try
      {
        var pb = beam.PropBlock ??= new MaterialPropertyBlock();
        var cfg = RecallConfig.BuildTeleportBeamConfig();
        var pathLen = beam.Kind == RecallVfxKind.SkyTeleportBeam
          ? RecallSwirlVfxCore.DefaultSkyBeamHeight
          : Mathf.Max(0.5f, Vector3.Distance(beam.Start, beam.End));
        ApplySkyBeamMaterialProperties(
          beam.Line,
          pb,
          cfg,
          color,
          pathLen,
          beam.Kind == RecallVfxKind.SkyTeleportBeam ? 0.08f : 0.04f);
        if (beam.UnderwaterLine != null)
        {
          EitrTransferBeamController.SyncUnderwaterPass(beam.Line, beam.UnderwaterLine, pb, syncPositions: false);
        }
        return;
      }
      catch
      {
        // Fall back to vertex color if MaterialPropertyBlock is unavailable.
      }
    }

    if (beam.Line != null)
    {
      beam.Line.startColor = color;
      beam.Line.endColor = color;
      if (beam.UnderwaterLine != null)
      {
        EitrTransferBeamController.SyncUnderwaterPass(beam.Line, beam.UnderwaterLine, null, syncPositions: false);
      }
    }
  }

  private static void SpawnOrRefreshSwirl(
    Transform? target,
    Vector3 fallbackPos,
    Vector3 centerOffset,
    float duration,
    Material? material,
    bool usesEitrBeamShader,
    Color? colorOverride)
  {
    RecallSwirlVfxComponent? inactiveSwirl = null;
    for (var i = _swirlPool.Count - 1; i >= 0; i--)
    {
      var candidate = _swirlPool[i];
      if (candidate == null)
      {
        _swirlPool.RemoveAt(i);
        continue;
      }

      if (candidate.IsActive && target != null && candidate.TargetTransform == target)
      {
        candidate.Refresh(duration, material, usesEitrBeamShader, colorOverride);
        return;
      }

      if (!candidate.IsActive && inactiveSwirl == null)
      {
        inactiveSwirl = candidate;
      }
    }

    if (inactiveSwirl == null)
    {
      var go = new GameObject("ValheimVehicles_RecallSwirlVfx");
      inactiveSwirl = go.AddComponent<RecallSwirlVfxComponent>();
      _swirlPool.Add(inactiveSwirl);
    }

    inactiveSwirl.transform.position = fallbackPos;
    inactiveSwirl.Begin(
      target,
      duration,
      RecallSwirlVfxCore.DefaultPortRadius,
      material,
      usesEitrBeamShader,
      centerOffset: centerOffset,
      baseHeight: RecallSwirlVfxCore.DefaultPortBaseHeight,
      maxHeight: RecallSwirlVfxCore.DefaultPortMaxHeight,
      waveAmplitude: RecallSwirlVfxCore.DefaultPortWaveAmplitude,
      lineWidth: RecallSwirlVfxCore.DefaultPortLineWidth,
      colorOverride: colorOverride);
  }
}
