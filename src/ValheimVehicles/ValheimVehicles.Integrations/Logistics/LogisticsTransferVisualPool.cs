using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Integrations.Logistics;

/// <summary>
/// Lightweight, pre-allocated visual pool rendering parabolic item-transfer orbs
/// (and optional floating debug transfer text) between nearby logistics crates.
/// Zero allocations per frame; strictly bounded by MaxConcurrentTransferVisuals.
/// </summary>
public class LogisticsTransferVisualPool : MonoBehaviour
{
  private sealed class ActiveVisual
  {
    public GameObject Orb = null!;
    public Renderer OrbRenderer = null!;
    public TextMesh? DebugLabel;
    public Vector3 StartPos;
    public Vector3 EndPos;
    public float Elapsed;
    public float Duration;
    public bool Active;
  }

  public static LogisticsTransferVisualPool? Instance { get; private set; }

  private readonly List<ActiveVisual> _pool = new(32);
  private Material? _sharedOrbMaterial;
  private const float DefaultArcDuration = 0.65f;
  private const float ArcPeakHeight = 1.6f;

  private void Awake()
  {
    if (Instance != null && Instance != this)
    {
      Destroy(this);
      return;
    }
    Instance = this;
  }

  private void OnDestroy()
  {
    if (Instance == this)
    {
      Instance = null;
    }
    for (var i = 0; i < _pool.Count; i++)
    {
      if (_pool[i].Orb != null) Destroy(_pool[i].Orb);
    }
    _pool.Clear();
  }

  public void EnqueueVisualEvents(IReadOnlyList<LogisticsTransferVisualEvent> events)
  {
    if (events == null || events.Count == 0) return;
    if (!(LogisticsConfig.EnableTransferVisuals?.Value ?? true)) return;

    var player = Player.m_localPlayer;
    if (player == null) return;

    var renderRadius = Mathf.Clamp(LogisticsConfig.VisualRenderRadius?.Value ?? 60f, 10f, 150f);
    var radiusSqr = renderRadius * renderRadius;
    var playerPos = player.transform.position;
    var maxPool = Mathf.Clamp(LogisticsConfig.MaxConcurrentTransferVisuals?.Value ?? 24, 4, 64);
    var showDebugLabels = LogisticsConfig.EnableTransferDebugLabels?.Value ?? false;

    for (var i = 0; i < events.Count; i++)
    {
      var e = events[i];
      var mid = (e.FromPos + e.ToPos) * 0.5f;
      if ((mid - playerPos).sqrMagnitude > radiusSqr) continue;

      var slot = AcquireVisual(maxPool);
      if (slot == null) break;

      slot.StartPos = e.FromPos + Vector3.up * 0.9f;
      slot.EndPos = e.ToPos + Vector3.up * 0.9f;
      slot.Elapsed = 0f;
      slot.Duration = DefaultArcDuration;
      slot.Active = true;
      slot.Orb.transform.position = slot.StartPos;
      slot.Orb.SetActive(true);

      var color = GetTransferColor(e.SourceRole, e.DestRole);
      if (slot.OrbRenderer != null && slot.OrbRenderer.material != null)
      {
        slot.OrbRenderer.material.color = color;
      }

      if (slot.DebugLabel != null)
      {
        slot.DebugLabel.gameObject.SetActive(showDebugLabels);
        if (showDebugLabels)
        {
          slot.DebugLabel.text = $"+{e.Count} {e.ItemPrefabName}";
          slot.DebugLabel.color = color;
        }
      }
    }
  }

  private void Update()
  {
    if (_pool.Count == 0) return;
    var dt = Time.deltaTime;
    var cam = Camera.main;

    for (var i = 0; i < _pool.Count; i++)
    {
      var v = _pool[i];
      if (!v.Active) continue;

      v.Elapsed += dt;
      var t = Mathf.Clamp01(v.Elapsed / v.Duration);
      var pos = Vector3.Lerp(v.StartPos, v.EndPos, t);
      pos.y += Mathf.Sin(t * Mathf.PI) * ArcPeakHeight;
      v.Orb.transform.position = pos;

      if (v.DebugLabel != null && v.DebugLabel.gameObject.activeSelf && cam != null)
      {
        v.DebugLabel.transform.rotation = cam.transform.rotation;
      }

      if (t >= 1f)
      {
        v.Active = false;
        v.Orb.SetActive(false);
      }
    }
  }

  private ActiveVisual? AcquireVisual(int maxPool)
  {
    for (var i = 0; i < _pool.Count; i++)
    {
      if (!_pool[i].Active) return _pool[i];
    }

    if (_pool.Count >= maxPool) return null;

    var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    orb.name = $"LogisticsTransferOrb_{_pool.Count}";
    orb.transform.SetParent(transform, false);
    orb.transform.localScale = Vector3.one * 0.26f;
    var col = orb.GetComponent<Collider>();
    if (col != null) Destroy(col);

    var renderer = orb.GetComponent<Renderer>();
    if (_sharedOrbMaterial == null)
    {
      _sharedOrbMaterial = new Material(Shader.Find("Sprites/Default"));
    }
    if (renderer != null)
    {
      renderer.material = new Material(_sharedOrbMaterial);
    }

    var labelGo = new GameObject("DebugLabel");
    labelGo.transform.SetParent(orb.transform, false);
    labelGo.transform.localPosition = new Vector3(0f, 1.4f, 0f);
    var textMesh = labelGo.AddComponent<TextMesh>();
    textMesh.fontSize = 28;
    textMesh.characterSize = 0.08f;
    textMesh.anchor = TextAnchor.MiddleCenter;
    textMesh.alignment = TextAlignment.Center;
    labelGo.SetActive(false);

    orb.SetActive(false);

    var created = new ActiveVisual
    {
      Orb = orb,
      OrbRenderer = renderer!,
      DebugLabel = textMesh,
      Active = false
    };
    _pool.Add(created);
    return created;
  }

  private static Color GetTransferColor(LogisticsCrateRole src, LogisticsCrateRole dst)
  {
    if (src == LogisticsCrateRole.Supply && dst == LogisticsCrateRole.Buffer)
    {
      return new Color(0.95f, 0.72f, 0.20f); // Amber-gold (loading vehicle buffer)
    }
    if (src == LogisticsCrateRole.Buffer && dst == LogisticsCrateRole.Demand)
    {
      return new Color(0.22f, 0.90f, 0.55f); // Emerald (unloading vehicle buffer)
    }
    return new Color(0.25f, 0.80f, 0.98f); // Cyan (direct supply -> demand)
  }
}
