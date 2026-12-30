using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Prefabs;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;
using Zolantris.ModUtils;

namespace ValheimVehicles.Integrations.Logistics;

/// <summary>
/// Lightweight, pre-allocated visual pool rendering animated Eitr transfer beams
/// (crate-to-crate transfers and Collector item-pull arcs) using the shared
/// <see cref="EitrTransferBeamController"/> and <see cref="EitrTransferBeamConfig"/>.
/// Zero allocations per frame; strictly bounded by MaxConcurrentTransferVisuals.
/// </summary>
public class LogisticsTransferVisualPool : MonoBehaviour
{
  private sealed class ActiveBeam
  {
    public GameObject Root = null!;
    public EitrTransferBeamController Controller = null!;
    public TextMesh? DebugLabel;
    public float Elapsed;
    public float Duration;
    public float JitterTimer;
    public bool Active;
    public bool IsDynamicPull;
    public Vector3 PullOrigin;
    public Vector3 PullStartPos;
    public Vector3 PullEndPos;
  }

  public static LogisticsTransferVisualPool? Instance { get; private set; }

  private readonly List<ActiveBeam> _pool = new(32);
  private readonly RaycastHit[] _raycastHits = new RaycastHit[8];
  private Material? _sharedBeamMaterial;
  private Material? _ownedBeamMaterial;

  private Transform? _currentIgnoredSrcRoot;
  private Transform? _currentIgnoredDstRoot;
  private int _currentObstacleMask;
  private Func<Vector3, Vector3, bool>? _segmentBlockedCallback;

  private void Awake()
  {
    if (Instance != null && Instance != this)
    {
      Destroy(this);
      return;
    }
    Instance = this;
    _segmentBlockedCallback = IsSegmentBlockedByObstacle;
    EitrTransferBeamController.OnBeamRenderQueueChanged += HandleBeamRenderQueueChanged;
  }

  private void HandleBeamRenderQueueChanged(int renderQueue)
  {
    if (_ownedBeamMaterial != null)
    {
      _ownedBeamMaterial.renderQueue = renderQueue;
    }
    else if (_sharedBeamMaterial != null)
    {
      _sharedBeamMaterial.renderQueue = renderQueue;
    }
  }

  private void OnDestroy()
  {
    EitrTransferBeamController.OnBeamRenderQueueChanged -= HandleBeamRenderQueueChanged;
    if (Instance == this)
    {
      Instance = null;
    }
    if (_ownedBeamMaterial != null)
    {
      Destroy(_ownedBeamMaterial);
      _ownedBeamMaterial = null;
    }
    _sharedBeamMaterial = null;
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
    var verticalOffset = LogisticsConfig.EitrTransferBeamVerticalOffset?.Value ?? EitrTransferBeamConfig.DefaultVerticalOffset;
    var beamColor = LogisticsConfig.EitrTransferBeamColor?.Value ?? EitrTransferBeamConfig.CreateDefault().Color;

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

      var cfg = EitrTransferBeamConfig.CreateDefault();
      var widthScale = Mathf.Clamp(LogisticsConfig.EitrTransferBeamWidthScale?.Value ?? 1.0f, 0.1f, 3.0f);
      cfg.StartWidth *= widthScale;
      cfg.EndWidth *= widthScale;
      cfg.CoreOpacity = LogisticsConfig.EitrTransferBeamOpacity?.Value ?? cfg.CoreOpacity;
      cfg.Intensity = LogisticsConfig.EitrTransferBeamIntensity?.Value ?? cfg.Intensity;
      cfg.Color = beamColor;
      cfg.VerticalOffset = verticalOffset;
      slot.Controller.ApplyConfig(cfg);

      _currentIgnoredSrcRoot = srcRoot;
      _currentIgnoredDstRoot = dstRoot;

      slot.Controller.SetPath(startPos, endPos, _segmentBlockedCallback, applyJitter: true);

      _currentIgnoredSrcRoot = null;
      _currentIgnoredDstRoot = null;

      slot.IsDynamicPull = false;
      slot.Elapsed = 0f;
      slot.Duration = slot.Controller.Config.Duration;
      slot.JitterTimer = 0f;
      slot.Active = true;
      slot.Controller.ApplyFade(0f);
      slot.Root.SetActive(true);

      if (slot.DebugLabel != null)
      {
        slot.DebugLabel.gameObject.SetActive(showDebugLabels);
        if (showDebugLabels)
        {
          slot.DebugLabel.transform.position = slot.Controller.GetMidpoint() + Vector3.up * 0.35f;
          slot.DebugLabel.text = $"+{e.Count} {e.ItemPrefabName}";
          slot.DebugLabel.color = beamColor;
        }
      }
    }
  }

  /// <summary>
  /// Spawns a dynamic Collector pull beam from a crate's connection point to a ground item
  /// that arcs into the crate over <paramref name="duration"/> seconds.
  /// </summary>
  public void SpawnCollectorPullBeam(Vector3 crateConnectionPos, Vector3 itemStartPos, string itemLabel = "", float duration = 0.65f)
  {
    if (!(LogisticsConfig.EnableTransferVisuals?.Value ?? true)) return;
    if (!(LogisticsConfig.EnableEitrTransferBeams?.Value ?? true)) return;

    var player = Player.m_localPlayer;
    if (player == null) return;

    var renderRadius = Mathf.Clamp(LogisticsConfig.VisualRenderRadius?.Value ?? 60f, 10f, 150f);
    if ((crateConnectionPos - player.transform.position).sqrMagnitude > renderRadius * renderRadius) return;

    var maxPool = Mathf.Clamp(LogisticsConfig.MaxConcurrentTransferVisuals?.Value ?? 24, 4, 64);
    var slot = AcquireBeam(maxPool);
    if (slot == null) return;

    var cfg = EitrTransferBeamConfig.CreateCollectorPullPreset();
    var widthScale = Mathf.Clamp(LogisticsConfig.EitrTransferBeamWidthScale?.Value ?? 1.0f, 0.1f, 3.0f);
    cfg.StartWidth *= widthScale;
    cfg.EndWidth *= widthScale;
    cfg.CoreOpacity = LogisticsConfig.EitrTransferBeamOpacity?.Value ?? cfg.CoreOpacity;
    cfg.Intensity = LogisticsConfig.EitrTransferBeamIntensity?.Value ?? cfg.Intensity;
    if (LogisticsConfig.EitrTransferBeamColor != null)
    {
      cfg.Color = LogisticsConfig.EitrTransferBeamColor.Value;
    }
    cfg.Duration = Mathf.Clamp(duration, LogisticsVacuumPlanner.MinPullDurationSeconds, LogisticsVacuumPlanner.MaxPullDurationSeconds);
    slot.Controller.ApplyConfig(cfg);
    slot.Controller.SetPath(crateConnectionPos, itemStartPos, isSegmentBlocked: null, applyJitter: true);

    slot.IsDynamicPull = true;
    slot.PullOrigin = crateConnectionPos;
    slot.PullStartPos = itemStartPos;
    slot.PullEndPos = crateConnectionPos;
    slot.Elapsed = 0f;
    slot.Duration = cfg.Duration;
    slot.JitterTimer = 0f;
    slot.Active = true;
    slot.Controller.ApplyFade(0f);
    slot.Root.SetActive(true);

    var showDebugLabels = LogisticsConfig.EnableTransferDebugLabels?.Value ?? false;
    if (slot.DebugLabel != null)
    {
      slot.DebugLabel.gameObject.SetActive(showDebugLabels && !string.IsNullOrEmpty(itemLabel));
      if (showDebugLabels && !string.IsNullOrEmpty(itemLabel))
      {
        slot.DebugLabel.transform.position = (crateConnectionPos + itemStartPos) * 0.5f + Vector3.up * 0.35f;
        slot.DebugLabel.text = itemLabel;
        slot.DebugLabel.color = cfg.Color;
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

    if (_ownedBeamMaterial != null)
    {
      Destroy(_ownedBeamMaterial);
      _ownedBeamMaterial = null;
    }
    _sharedBeamMaterial = null;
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

      if (b.IsDynamicPull)
      {
        var ease = t * t * (3f - 2f * t);
        var currentTarget = Vector3.Lerp(b.PullStartPos, b.PullEndPos, ease);
        currentTarget.y += Mathf.Sin(t * Mathf.PI) * 0.85f;
        b.Controller.SetPath(b.PullOrigin, currentTarget, isSegmentBlocked: null, applyJitter: true);
      }
      else
      {
        b.JitterTimer += dt;
        if (b.JitterTimer >= b.Controller.Config.JitterRefreshInterval)
        {
          b.JitterTimer = 0f;
          b.Controller.RefreshPoints(applyJitter: true);
        }
      }

      b.Controller.ApplyFade(t);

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

  private ActiveBeam? AcquireBeam(int maxPool)
  {
    if (_ownedBeamMaterial != null)
    {
      Destroy(_ownedBeamMaterial);
      _ownedBeamMaterial = null;
    }
    _sharedBeamMaterial = null;
    for (var i = 0; i < _pool.Count; i++)
    {
      if (!_pool[i].Active) return _pool[i];
    }

    if (_pool.Count >= maxPool) return null;

    var root = new GameObject($"LogisticsEitrBeam_{_pool.Count}");
    root.transform.SetParent(transform, false);

    var controller = root.AddComponent<EitrTransferBeamController>();
    controller.Initialize(GetOrCreateBeamMaterial(), rngSeed: 1337 + _pool.Count);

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
      Controller = controller,
      DebugLabel = textMesh,
      Active = false
    };
    _pool.Add(created);
    return created;
  }

  private Material GetOrCreateBeamMaterial()
  {
    var targetQueue = EitrTransferBeamController.RuntimeBeamRenderQueue;
    if (_sharedBeamMaterial != null)
    {
      _sharedBeamMaterial.renderQueue = targetQueue;
      return _sharedBeamMaterial;
    }

    var sourceMat = LoadValheimVehicleAssets.EitrTransferBeamMaterial;
    if (sourceMat != null)
    {
      if (sourceMat.renderQueue == targetQueue)
      {
        _sharedBeamMaterial = sourceMat;
        return _sharedBeamMaterial;
      }

      _ownedBeamMaterial = new Material(sourceMat)
      {
        renderQueue = targetQueue
      };
      _sharedBeamMaterial = _ownedBeamMaterial;
      return _sharedBeamMaterial;
    }

    var shader = Shader.Find("Custom/EitrTransferBeam") ?? Shader.Find("Sprites/Default");
    _ownedBeamMaterial = new Material(shader)
    {
      renderQueue = targetQueue
    };
    _sharedBeamMaterial = _ownedBeamMaterial;
    return _sharedBeamMaterial;
  }
}
