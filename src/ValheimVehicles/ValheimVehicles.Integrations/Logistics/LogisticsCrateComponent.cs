using System;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Integrations.Logistics;

public static class LogisticsUIEvents
{
  public static event Action<LogisticsCrateComponent>? OpenCrateRequested;

  [ExcludeFromCodeCoverage(Justification = "UnityEngine.Object fake-null check (crate != null) cannot evaluate true outside the Unity runtime.")]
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
  private uint _lastObservedRevision;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour constructor.")]
  protected LogisticsCrateComponent() { }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour ZNetView accessor.")]
  public ZNetView? NetView => _nview;
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour Container accessor.")]
  public Container? NativeContainer => _container;
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour Transform accessor.")]
  public Transform? ConnectionPoint => _connectionPoint;
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour crate ID accessor.")]
  public string CrateId => _crateId;

  [ExcludeFromCodeCoverage(Justification = "Unity Transform world-position lookup.")]
  public Vector3 GetConnectionPointWorldPosition()
  {
    if (_connectionPoint != null)
    {
      return _connectionPoint.position;
    }
    return transform.position + Vector3.up * 0.9f;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetView ZDO ID accessor.")]
  public ZDOID ZdoId => _nview != null && _nview.IsValid() && _nview.GetZDO() != null
    ? _nview.GetZDO().m_uid
    : ZDOID.None;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and ZNetView/ZDO initialization.")]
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
    _lastObservedRevision = zdo.DataRevision;
    RefreshStatusIndicator();
    InvokeRepeating(nameof(PollZdoRevisionForVisuals), 1f, 1f);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle.")]
  private void OnDestroy()
  {
    CancelInvoke(nameof(PollZdoRevisionForVisuals));
    LogisticsManager.Instance?.UnregisterLoadedCrate(this);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetView/ZDO revision polling for Unity renderer tint.")]
  private void PollZdoRevisionForVisuals()
  {
    if (_nview == null || !_nview.IsValid()) return;
    var zdo = _nview.GetZDO();
    if (zdo == null) return;
    if (zdo.DataRevision != _lastObservedRevision)
    {
      _lastObservedRevision = zdo.DataRevision;
      RefreshStatusIndicator();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Container dimension wiring.")]
  private void ApplyConfiguredDimensions()
  {
    if (_container == null) return;
    var (w, h) = LogisticsConfig.GetContainerDimensions(DefaultRole);
    _container.m_width = Mathf.Clamp(w, 2, 8);
    _container.m_height = Mathf.Clamp(h, 2, 8);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetView/ZDO read adapter.")]
  public LogisticsCrateSettings GetCurrentSettings()
  {
    if (_nview == null || !_nview.IsValid()) return new LogisticsCrateSettings { Role = DefaultRole };
    var zdo = _nview.GetZDO();
    if (zdo == null) return new LogisticsCrateSettings { Role = DefaultRole };
    return LogisticsCrateZdoCodec.ReadSettings(zdo, DefaultRole);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetView/ZDO read adapter.")]
  public LogisticsLoopStatus GetCurrentLoopStatus()
  {
    if (_nview == null || !_nview.IsValid()) return default;
    var zdo = _nview.GetZDO();
    if (zdo == null) return default;
    return LogisticsCrateZdoCodec.ReadLoopStatus(zdo);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetView/ZDO read adapter.")]
  public bool IsInsufficientPower()
  {
    if (!(LogisticsConfig.RequireEitrPower?.Value ?? true)) return false;
    if (_nview == null || !_nview.IsValid()) return false;
    var zdo = _nview.GetZDO();
    if (zdo == null) return false;
    return LogisticsCrateZdoCodec.ReadInsufficientPower(zdo);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNet/LogisticsRPC settings commit adapter.")]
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

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNet/LogisticsRPC loop-flag clear adapter.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer visibility toggle.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer visibility state accessor.")]
  public bool IsRadiusRingVisible => _showRadiusRing;

  [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer geometry builder.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity Renderer material tint updater.")]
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

  [ExcludeFromCodeCoverage(Justification = "Valheim Interactable/Container interaction adapter; claim rules are tested in LogisticsMultiplayerSyncHelper.")]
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
      if (_nview != null && _nview.IsValid())
      {
        var zdo = _nview.GetZDO();
        if (zdo != null && LogisticsMultiplayerSyncHelper.ShouldClaimOwnershipBeforeOpen(
              ZNet.instance != null && ZNet.instance.IsServer(),
              _nview.IsOwner(),
              zdo.GetOwner(),
              ZRoutedRpc.instance != null ? ZRoutedRpc.instance.GetServerPeerID() : 0L))
        {
          _nview.ClaimOwnership();
        }
      }
      return _container.Interact(user, hold, false);
    }

    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Container item-use delegation.")]
  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    if (_container != null)
    {
      return _container.UseItem(user, item);
    }
    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization/Hoverable adapter; status formatting is tested via FormatStatusLabel.")]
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
    var stateLabel = FormatStatusLabel(DefaultRole, settings, defaults, loop, insufficientPower, isOpen, hasSupplyInRange, hasDemandInRange);

    var radius = settings.ResolveTransferRadius(defaults);
    var header = $"Logistics {roleLabel} Crate [{settings.NormalizedChannelId}]";
    var isImplicitSupplyAll = settings.SupplyAllItems &&
                              (DefaultRole == LogisticsCrateRole.Supply ||
                               (DefaultRole == LogisticsCrateRole.Collector && settings.ActAsSupplyCrate));
    var rulesDisplay = isImplicitSupplyAll ? "All (Default)" : settings.ItemRules.Count.ToString();
    var summary = $"{stateLabel} | Rules: {rulesDisplay} | Radius: {radius:0.#}m";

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

  public static string FormatStatusLabel(
    LogisticsCrateRole role,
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

    return role switch
    {
      LogisticsCrateRole.Demand => settings.ItemRules.Count == 0
        ? "<color=#FFCC44>No Demand Rules (Shift+E)</color>"
        : hasSupplyInRange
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

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour Hoverable name accessor.")]
  public string GetHoverName()
  {
    return $"Logistics {DefaultRole} Crate";
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour Hoverable offset accessor.")]
  public float GetHoverOffset() => 0f;
}
