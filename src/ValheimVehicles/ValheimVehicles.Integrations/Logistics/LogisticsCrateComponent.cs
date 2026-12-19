using System;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Integrations.Logistics;

[ExcludeFromCodeCoverage]
public static class LogisticsUIEvents
{
  public static event Action<LogisticsCrateComponent>? OpenCrateRequested;

  public static void RequestOpenCrate(LogisticsCrateComponent crate)
  {
    if (crate != null)
    {
      OpenCrateRequested?.Invoke(crate);
    }
  }
}

/// <summary>
/// Attached to Supply / Demand / Buffer Logistics Crate prefabs alongside a native Valheim Container.
/// Normal Interact (E) delegates to Container; Alt-Interact (Shift+E) opens the Logistics Config & Preset GUI.
/// Also renders an optional radius preview ring and status indicator light.
/// </summary>
[ExcludeFromCodeCoverage]
public class LogisticsCrateComponent : MonoBehaviour, Interactable, Hoverable
{
  public const string ConnectionPointChildName = "eitr-pylon-connection-point";

  public LogisticsCrateRole DefaultRole = LogisticsCrateRole.Supply;

  private ZNetView? _nview;
  private Container? _container;
  private LineRenderer? _radiusRing;
  private Renderer? _indicatorRenderer;
  private Transform? _connectionPoint;
  private bool _showRadiusRing;
  private float _lastRenderedRadius = -1f;
  private string _crateId = string.Empty;

  public ZNetView? NetView => _nview;
  public Container? NativeContainer => _container;
  public Transform? ConnectionPoint => _connectionPoint;
  public string CrateId => _crateId;

  public Vector3 GetConnectionPointWorldPosition()
  {
    if (_connectionPoint != null)
    {
      return _connectionPoint.position;
    }
    return transform.position + Vector3.up * 0.9f;
  }

  public ZDOID ZdoId => _nview != null && _nview.IsValid() && _nview.GetZDO() != null
    ? _nview.GetZDO().m_uid
    : ZDOID.None;

  private void Awake()
  {
    _nview = GetComponent<ZNetView>();
    _container = GetComponent<Container>();
    var indicator = transform.Find("StatusIndicator");
    if (indicator != null)
    {
      _indicatorRenderer = indicator.GetComponent<Renderer>();
    }
    _connectionPoint = transform.Find(ConnectionPointChildName);
  }

  private void Start()
  {
    if (_nview == null || !_nview.IsValid()) return;
    var zdo = _nview.GetZDO();
    if (zdo == null) return;

    _crateId = LogisticsCrateZdoCodec.GetOrCreateCrateId(zdo, writeIfMissing: _nview.IsOwner());

    // Ensure initial settings exist on newly placed crates owned by placer
    if (_nview.IsOwner() && string.IsNullOrEmpty(zdo.GetString(LogisticsCrateZdoCodec.ZdoKeySettingsJson, string.Empty)))
    {
      var initial = new LogisticsCrateSettings
      {
        Role = DefaultRole,
        Enabled = true
      };
      LogisticsCrateZdoCodec.WriteSettings(zdo, initial);
    }

    ApplyConfiguredDimensions();
    LogisticsManager.EnsureInstance()?.RegisterLoadedCrate(this);
    RefreshStatusIndicator();
  }

  private void OnDestroy()
  {
    LogisticsManager.Instance?.UnregisterLoadedCrate(this);
  }

  private void ApplyConfiguredDimensions()
  {
    if (_container == null) return;
    var (w, h) = LogisticsConfig.GetContainerDimensions(DefaultRole);
    _container.m_width = Mathf.Clamp(w, 2, 8);
    _container.m_height = Mathf.Clamp(h, 2, 8);
  }

  public LogisticsCrateSettings GetCurrentSettings()
  {
    if (_nview == null || !_nview.IsValid()) return new LogisticsCrateSettings { Role = DefaultRole };
    var zdo = _nview.GetZDO();
    if (zdo == null) return new LogisticsCrateSettings { Role = DefaultRole };
    return LogisticsCrateZdoCodec.ReadSettings(zdo, DefaultRole);
  }

  public LogisticsLoopStatus GetCurrentLoopStatus()
  {
    if (_nview == null || !_nview.IsValid()) return default;
    var zdo = _nview.GetZDO();
    if (zdo == null) return default;
    return LogisticsCrateZdoCodec.ReadLoopStatus(zdo);
  }

  public bool IsInsufficientPower()
  {
    if (!(LogisticsConfig.RequireEitrPower?.Value ?? true)) return false;
    if (_nview == null || !_nview.IsValid()) return false;
    var zdo = _nview.GetZDO();
    if (zdo == null) return false;
    return LogisticsCrateZdoCodec.ReadInsufficientPower(zdo);
  }

  public void CommitSettingsChange(LogisticsCrateSettings updated)
  {
    if (updated == null || _nview == null || !_nview.IsValid()) return;
    var zdo = _nview.GetZDO();
    if (zdo == null) return;

    updated.Role = DefaultRole;

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      LogisticsManager.EnsureInstance()?.Server_ApplyCrateSettings(zdo.m_uid, updated);
    }
    else
    {
      LogisticsRPC.RequestUpdateCrateConfig(zdo.m_uid, updated);
    }

    RefreshStatusIndicator();
    if (_showRadiusRing)
    {
      UpdateRadiusRingGeometry(updated.ResolveTransferRadius(LogisticsConfig.BuildGlobalDefaults()));
    }
  }

  public void RequestClearLoopFlag()
  {
    if (_nview == null || !_nview.IsValid()) return;
    var zdo = _nview.GetZDO();
    if (zdo == null) return;

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      LogisticsManager.EnsureInstance()?.Server_ClearLoopFlag(zdo.m_uid);
    }
    else
    {
      LogisticsRPC.RequestClearLoopFlag(zdo.m_uid);
    }

    RefreshStatusIndicator();
  }

  public void SetRadiusRingVisible(bool visible)
  {
    _showRadiusRing = visible;
    if (!visible)
    {
      if (_radiusRing != null) _radiusRing.enabled = false;
      return;
    }

    var radius = GetCurrentSettings().ResolveTransferRadius(LogisticsConfig.BuildGlobalDefaults());
    UpdateRadiusRingGeometry(radius);
  }

  public bool IsRadiusRingVisible => _showRadiusRing;

  private void UpdateRadiusRingGeometry(float radius)
  {
    if (_radiusRing == null)
    {
      var ringGo = new GameObject("LogisticsRadiusRing");
      ringGo.transform.SetParent(transform, false);
      ringGo.transform.localPosition = new Vector3(0f, 0.2f, 0f);
      _radiusRing = ringGo.AddComponent<LineRenderer>();
      _radiusRing.useWorldSpace = false;
      _radiusRing.loop = true;
      _radiusRing.startWidth = 0.08f;
      _radiusRing.endWidth = 0.08f;
      _radiusRing.material = new Material(Shader.Find("Sprites/Default"));
      var color = DefaultRole switch
      {
        LogisticsCrateRole.Supply => new Color(0.95f, 0.62f, 0.15f, 0.75f),
        LogisticsCrateRole.Demand => new Color(0.18f, 0.78f, 0.95f, 0.75f),
        LogisticsCrateRole.Buffer => new Color(0.20f, 0.85f, 0.45f, 0.75f),
        _ => Color.white
      };
      _radiusRing.startColor = color;
      _radiusRing.endColor = color;
    }

    if (Mathf.Abs(_lastRenderedRadius - radius) > 0.05f)
    {
      const int segments = 48;
      _radiusRing.positionCount = segments;
      for (var i = 0; i < segments; i++)
      {
        var angle = i / (float)segments * Mathf.PI * 2f;
        _radiusRing.SetPosition(i, new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius));
      }
      _lastRenderedRadius = radius;
    }

    _radiusRing.enabled = true;
  }

  public void RefreshStatusIndicator()
  {
    if (_indicatorRenderer == null) return;
    var settings = GetCurrentSettings();
    var loop = GetCurrentLoopStatus();
    var insufficientPower = IsInsufficientPower();

    Color tint;
    if (loop.IsLoopFlagged)
    {
      tint = new Color(0.95f, 0.18f, 0.18f); // Red alert for loop
    }
    else if (!settings.Enabled)
    {
      tint = new Color(0.35f, 0.35f, 0.38f); // Dim gray when disabled
    }
    else if (insufficientPower)
    {
      tint = new Color(0.72f, 0.25f, 0.95f); // Purple warning when lacking Eitr power
    }
    else
    {
      tint = DefaultRole switch
      {
        LogisticsCrateRole.Supply => new Color(0.95f, 0.62f, 0.15f),
        LogisticsCrateRole.Demand => new Color(0.18f, 0.78f, 0.95f),
        LogisticsCrateRole.Buffer => new Color(0.20f, 0.85f, 0.45f),
        _ => Color.white
      };
    }

    if (_indicatorRenderer.material != null)
    {
      _indicatorRenderer.material.color = tint;
    }
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold) return false;
    var openConfig = alt || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
    if (openConfig)
    {
      LogisticsUIEvents.RequestOpenCrate(this);
      return true;
    }

    if (_container != null)
    {
      return _container.Interact(user, hold, false);
    }

    return false;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    if (_container != null)
    {
      return _container.UseItem(user, item);
    }
    return false;
  }

  public string GetHoverText()
  {
    var settings = GetCurrentSettings();
    var defaults = LogisticsConfig.BuildGlobalDefaults();
    var loop = GetCurrentLoopStatus();
    var insufficientPower = IsInsufficientPower();
    var isOpen = _container != null && _container.IsInUse();

    var hasSupplyInRange = false;
    var hasDemandInRange = false;
    if (settings.Enabled && !loop.IsLoopFlagged && !isOpen && LogisticsManager.Instance != null)
    {
      LogisticsManager.Instance.QueryNearbyLinks(this, settings, defaults, out hasSupplyInRange, out hasDemandInRange);
    }

    var roleLabel = DefaultRole.ToString();
    var stateLabel = FormatStatusLabel(settings, defaults, loop, insufficientPower, isOpen, hasSupplyInRange, hasDemandInRange);

    var radius = settings.ResolveTransferRadius(defaults);
    var header = $"Logistics {roleLabel} Crate [{settings.NormalizedChannelId}]";
    var summary = $"{stateLabel} | Rules: {settings.ItemRules.Count} | Radius: {radius:0.#}m";

    var extraLine = string.Empty;
    if (loop.IsLoopFlagged && !string.IsNullOrEmpty(loop.Reason))
    {
      extraLine = $"\n<color=#FF6666>{loop.Reason}</color>";
    }
    else if (insufficientPower)
    {
      var cost = DefaultRole == LogisticsCrateRole.Collector
        ? LogisticsPowerCostHelper.GetEffectiveCollectorStackCost(defaults)
        : LogisticsPowerCostHelper.GetEffectiveTransferCost(defaults);
      var unit = DefaultRole == LogisticsCrateRole.Collector ? "stack" : "transfer";
      extraLine = $"\n<color=#CC88FF>Requires Eitr Power ({cost:0.##} Eitr / {unit})</color>";
    }
    else if (isOpen)
    {
      extraLine = "\n<color=#FFCC44>Transfers paused while chest is open</color>";
    }

    return Localization.instance.Localize(
      $"{header}\n{summary}{extraLine}\n[<color=yellow><b>$KEY_Use</b></color>] Open Storage\n[<color=yellow><b>Shift + $KEY_Use</b></color>] Configure Logistics");
  }

  private string FormatStatusLabel(
    LogisticsCrateSettings settings,
    LogisticsGlobalDefaults defaults,
    LogisticsLoopStatus loop,
    bool insufficientPower,
    bool isOpen,
    bool hasSupplyInRange,
    bool hasDemandInRange)
  {
    if (!settings.Enabled)
    {
      return "<color=#AAAAAA>Disabled</color>";
    }
    if (loop.IsLoopFlagged)
    {
      return "<color=#FF4444>LOOP DETECTED (Paused)</color>";
    }
    if (insufficientPower)
    {
      return "<color=#CC88FF>No Eitr Power</color>";
    }
    if (isOpen)
    {
      return "<color=#FFCC44>Paused (Chest Open)</color>";
    }
    if (settings.ResolveRequireDockedAtStation(defaults))
    {
      return "<color=#66DDFF>Docked-Only</color>";
    }

    return DefaultRole switch
    {
      LogisticsCrateRole.Demand => hasSupplyInRange
        ? "<color=#66FF88>Demanding (Supply Connected)</color>"
        : "<color=#CCCCCC>Idle (No Supply in Range)</color>",
      LogisticsCrateRole.Supply => hasDemandInRange
        ? "<color=#66FF88>Supplying (Demand Connected)</color>"
        : "<color=#CCCCCC>Idle (No Demand in Range)</color>",
      LogisticsCrateRole.Buffer => (hasSupplyInRange, hasDemandInRange) switch
      {
        (true, true) => "<color=#66FF88>Supply & Demand Connected</color>",
        (true, false) => "<color=#66DDFF>Receiving (Supply Connected)</color>",
        (false, true) => "<color=#66FF88>Supplying (Demand Connected)</color>",
        _ => "<color=#CCCCCC>Idle (No Links in Range)</color>"
      },
      _ => "<color=#66FF88>Active</color>"
    };
  }

  public string GetHoverName()
  {
    return $"Logistics {DefaultRole} Crate";
  }

  public float GetHoverOffset() => 0f;
}
