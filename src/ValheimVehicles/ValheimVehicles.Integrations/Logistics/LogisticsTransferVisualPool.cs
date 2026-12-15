using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Prefabs;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;
using Zolantris.Shared;

namespace ValheimVehicles.Integrations.Logistics;

/// <summary>
/// Lightweight, pre-allocated visual pool rendering animated Eitr transfer beams
/// (and optional floating debug transfer text) between nearby logistics crates.
/// Zero allocations per frame; strictly bounded by MaxConcurrentTransferVisuals.
/// </summary>
public class LogisticsTransferVisualPool : MonoBehaviour
{
  private sealed class ActiveBeam
  {
    public GameObject Root = null!;
    public LineRenderer Line = null!;
    public MaterialPropertyBlock PropBlock = null!;
    public TextMesh? DebugLabel;
    public readonly List<Vector3> BasePoints = new(24);
    public readonly List<Vector3> RenderPoints = new(24);
    public Color BaseColor;
    public float Elapsed;
    public float Duration;
    public float JitterTimer;
    public bool Active;
  }

  public static LogisticsTransferVisualPool? Instance { get; private set; }

  private static readonly int ColorShaderId = Shader.PropertyToID("_Color");

  private readonly List<ActiveBeam> _pool = new(32);
  private readonly RaycastHit[] _raycastHits = new RaycastHit[8];
  private readonly System.Random _jitterRng = new(1337);
  private Material? _sharedBeamMaterial;

  private Transform? _currentIgnoredSrcRoot;
  private Transform? _currentIgnoredDstRoot;
  private int _currentObstacleMask;
  private Func<Vector3, Vector3, bool>? _segmentBlockedCallback;

  private const float DefaultBeamDuration = 0.75f;
  private const float BeamWidth = 0.14f;
  private const float JitterRefreshInterval = 0.06f;
  private const float JitterAmplitude = 0.08f;

  private void Awake()
  {
    if (Instance != null && Instance != this)
    {
      Destroy(this);
      return;
    }
    Instance = this;
    _segmentBlockedCallback = IsSegmentBlockedByObstacle;
  }

  private void OnDestroy()
  {
    if (Instance == this)
    {
      Instance = null;
    }
    for (var i = 0; i < _pool.Count; i++)
    {
      if (_pool[i].Root != null) Destroy(_pool[i].Root);
    }
    _pool.Clear();
  }

  public void EnqueueVisualEvents(IReadOnlyList<LogisticsTransferVisualEvent> events)
  {
    if (events == null || events.Count == 0) return;
    if (!(LogisticsConfig.EnableTransferVisuals?.Value ?? true)) return;
    if (!(LogisticsConfig.EnableEitrTransferBeams?.Value ?? true)) return;

    var player = Player.m_localPlayer;
    if (player == null) return;

    var renderRadius = Mathf.Clamp(LogisticsConfig.VisualRenderRadius?.Value ?? 60f, 10f, 150f);
    var radiusSqr = renderRadius * renderRadius;
    var playerPos = player.transform.position;
    var maxPool = Mathf.Clamp(LogisticsConfig.MaxConcurrentTransferVisuals?.Value ?? 24, 4, 64);
    var showDebugLabels = LogisticsConfig.EnableTransferDebugLabels?.Value ?? false;
    var verticalOffset = LogisticsConfig.EitrTransferBeamVerticalOffset?.Value ?? EitrTransferBeamPathBuilder.DefaultVerticalOffset;
    var beamColor = LogisticsConfig.EitrTransferBeamColor?.Value ?? new Color(0.68f, 0.28f, 1.0f, 1.0f);

    _currentObstacleMask = LayerHelpers.PhysicalLayerMask & ~LayerHelpers.CustomRaftLayerMask;

    for (var i = 0; i < events.Count; i++)
    {
      var e = events[i];
      var mid = (e.FromPos + e.ToPos) * 0.5f;
      if ((mid - playerPos).sqrMagnitude > radiusSqr) continue;

      var slot = AcquireBeam(maxPool);
      if (slot == null) break;

      Vector3 startPos;
      Vector3 endPos;
      Transform? srcRoot = null;
      Transform? dstRoot = null;

      if (LogisticsManager.Instance != null)
      {
        LogisticsManager.Instance.TryResolveConnectionPoint(e.FromPos, out startPos, out srcRoot);
        LogisticsManager.Instance.TryResolveConnectionPoint(e.ToPos, out endPos, out dstRoot);
      }
      else
      {
        startPos = e.FromPos + Vector3.up * 0.9f;
        endPos = e.ToPos + Vector3.up * 0.9f;
      }

      _currentIgnoredSrcRoot = srcRoot;
      _currentIgnoredDstRoot = dstRoot;

      EitrTransferBeamPathBuilder.BuildPath(
        startPos,
        endPos,
        slot.BasePoints,
        _segmentBlockedCallback,
        verticalOffset);

      _currentIgnoredSrcRoot = null;
      _currentIgnoredDstRoot = null;

      slot.BaseColor = beamColor;
      slot.Elapsed = 0f;
      slot.Duration = DefaultBeamDuration;
      slot.JitterTimer = 0f;
      slot.Active = true;

      ApplyBeamPoints(slot, withJitter: true);
      ApplyBeamColor(slot, beamColor);
      slot.Root.SetActive(true);

      if (slot.DebugLabel != null)
      {
        slot.DebugLabel.gameObject.SetActive(showDebugLabels);
        if (showDebugLabels && slot.BasePoints.Count > 0)
        {
          slot.DebugLabel.transform.position = slot.BasePoints[slot.BasePoints.Count / 2] + Vector3.up * 0.35f;
          slot.DebugLabel.text = $"+{e.Count} {e.ItemPrefabName}";
          slot.DebugLabel.color = beamColor;
        }
      }
    }
  }

  private void Update()
  {
    if (_pool.Count == 0) return;

    var beamsEnabled = (LogisticsConfig.EnableTransferVisuals?.Value ?? true) &&
                       (LogisticsConfig.EnableEitrTransferBeams?.Value ?? true);
    var dt = Time.deltaTime;
    var cam = Camera.main;

    for (var i = 0; i < _pool.Count; i++)
    {
      var b = _pool[i];
      if (!b.Active) continue;

      if (!beamsEnabled)
      {
        b.Active = false;
        b.Root.SetActive(false);
        continue;
      }

      b.Elapsed += dt;
      var t = Mathf.Clamp01(b.Elapsed / b.Duration);

      if (t >= 1f)
      {
        b.Active = false;
        b.Root.SetActive(false);
        continue;
      }

      // Refresh subtle electric jitter at a fixed cadence
      b.JitterTimer += dt;
      if (b.JitterTimer >= JitterRefreshInterval)
      {
        b.JitterTimer = 0f;
        ApplyBeamPoints(b, withJitter: true);
      }

      // Smooth fade-in and fade-out envelope
      var fade = t < 0.15f
        ? t / 0.15f
        : (t > 0.75f ? (1f - t) / 0.25f : 1f);
      var c = b.BaseColor;
      c.a *= Mathf.Clamp01(fade);
      ApplyBeamColor(b, c);

      if (b.DebugLabel != null && b.DebugLabel.gameObject.activeSelf && cam != null)
      {
        b.DebugLabel.transform.rotation = cam.transform.rotation;
      }
    }
  }

  private bool IsSegmentBlockedByObstacle(Vector3 a, Vector3 b)
  {
    if (_currentObstacleMask == 0) return false;

    var delta = b - a;
    var dist = delta.magnitude;
    if (dist < 0.01f) return false;

    var hitCount = Physics.RaycastNonAlloc(
      a,
      delta / dist,
      _raycastHits,
      dist,
      _currentObstacleMask,
      QueryTriggerInteraction.Ignore);

    for (var i = 0; i < hitCount; i++)
    {
      var col = _raycastHits[i].collider;
      if (col == null) continue;

      var hitTransform = col.transform;
      if (_currentIgnoredSrcRoot != null && hitTransform.IsChildOf(_currentIgnoredSrcRoot)) continue;
      if (_currentIgnoredDstRoot != null && hitTransform.IsChildOf(_currentIgnoredDstRoot)) continue;

      return true;
    }

    return false;
  }

  private void ApplyBeamPoints(ActiveBeam beam, bool withJitter)
  {
    beam.RenderPoints.Clear();
    for (var i = 0; i < beam.BasePoints.Count; i++)
    {
      beam.RenderPoints.Add(beam.BasePoints[i]);
    }

    if (withJitter)
    {
      EitrTransferBeamPathBuilder.ApplyLightningJitter(beam.RenderPoints, JitterAmplitude, _jitterRng);
    }

    var count = beam.RenderPoints.Count;
    beam.Line.positionCount = count;
    for (var i = 0; i < count; i++)
    {
      beam.Line.SetPosition(i, beam.RenderPoints[i]);
    }
  }

  private static void ApplyBeamColor(ActiveBeam beam, Color color)
  {
    beam.PropBlock.SetColor(ColorShaderId, color);
    beam.Line.SetPropertyBlock(beam.PropBlock);
    beam.Line.startColor = color;
    beam.Line.endColor = color;
  }

  private ActiveBeam? AcquireBeam(int maxPool)
  {
    for (var i = 0; i < _pool.Count; i++)
    {
      if (!_pool[i].Active) return _pool[i];
    }

    if (_pool.Count >= maxPool) return null;

    var root = new GameObject($"LogisticsEitrBeam_{_pool.Count}");
    root.transform.SetParent(transform, false);

    var line = root.AddComponent<LineRenderer>();
    line.useWorldSpace = true;
    line.textureMode = LineTextureMode.Stretch;
    line.alignment = LineAlignment.View;
    line.startWidth = BeamWidth;
    line.endWidth = BeamWidth;
    line.numCornerVertices = 2;
    line.numCapVertices = 2;
    line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    line.receiveShadows = false;
    line.sharedMaterial = GetOrCreateBeamMaterial();

    var labelGo = new GameObject("DebugLabel");
    labelGo.transform.SetParent(root.transform, false);
    var textMesh = labelGo.AddComponent<TextMesh>();
    textMesh.fontSize = 28;
    textMesh.characterSize = 0.08f;
    textMesh.anchor = TextAnchor.MiddleCenter;
    textMesh.alignment = TextAlignment.Center;
    labelGo.SetActive(false);

    root.SetActive(false);

    var created = new ActiveBeam
    {
      Root = root,
      Line = line,
      PropBlock = new MaterialPropertyBlock(),
      DebugLabel = textMesh,
      Active = false
    };
    _pool.Add(created);
    return created;
  }

  private Material GetOrCreateBeamMaterial()
  {
    if (_sharedBeamMaterial != null) return _sharedBeamMaterial;

    if (LoadValheimVehicleAssets.EitrTransferBeamMaterial != null)
    {
      _sharedBeamMaterial = LoadValheimVehicleAssets.EitrTransferBeamMaterial;
      return _sharedBeamMaterial;
    }

    var shader = Shader.Find("Custom/EitrTransferBeam") ?? Shader.Find("Sprites/Default");
    _sharedBeamMaterial = new Material(shader);
    return _sharedBeamMaterial;
  }
}
