using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.UI;
using ZdoWatcher;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Integrations.RailSystem;

public static class RailUIEvents
{
  public static event Action<string>? OpenStationRequested;
  public static event Action<string>? OpenCarRequested;
  public static event Action<string>? OpenPoleRequested;

  public static void RequestOpenStation(string stationId)
  {
    OpenStationRequested?.Invoke(stationId);
  }

  public static void RequestOpenCar(string carId)
  {
    OpenCarRequested?.Invoke(carId);
  }

  public static void RequestOpenPole(string poleId)
  {
    OpenPoleRequested?.Invoke(poleId);
  }
}

/// <summary>
/// Placed Vehicle Station terminal. Supports fabrication, scrapping, docking, and
/// delegates rail network registration / UI opening through <see cref="RailServiceRegistry"/>
/// so stations continue functioning even when <c>zolantris.VehicleRails</c> is not installed.
/// </summary>
public class VehicleStationComponent : MonoBehaviour, IEmbeddedSwitchHandler
{
  public static readonly Dictionary<string, VehicleStationComponent> ActiveById = new();

  private ZNetView? _nview;
  private string _stationId = string.Empty;
  private string _stationName = "Vehicle Station";
  private Vector3 _dockOffset = new(0f, 0.5f, 8f);
  private float _dockYawOffset;
  private float _minDockClearance = StationDockConstants.DefaultMinDockClearanceMeters;
  private Vector3 _entryExitOffset = StationDockConstants.DefaultEntryExitOffset;
  private float _exitYawOffset;
  private bool _autoDockEnabled;
  private float _autoDockRadius = StationDockConstants.DefaultAutoDockRadiusMeters;
  private float _safeDockRadius = StationDockConstants.DefaultSafeDockRadiusMeters;
  private float _maxDockDistance = StationDockConstants.DefaultDockRangeMeters;
  private bool _hasCustomMaxDockDistance;
  private bool _keepOutBoxEnabled = StationDockConstants.DefaultKeepOutBoxEnabled;
  private Vector3 _keepOutBoxOffset = StationDockConstants.DefaultKeepOutBoxOffset;
  private Vector3 _keepOutBoxSize = StationDockConstants.DefaultKeepOutBoxSize;
  private float _keepOutBoxYawOffset = StationDockConstants.DefaultKeepOutBoxYawOffset;
  private bool _visualizeDockPoints;
  private string _dockChannels = StationDockConstants.DefaultDockChannel;
  private Component? _pylonForwarder;

  internal static Action<string>? StandaloneStationPanelOpener;

  public string StationId => _stationId;
  public string StationName => _stationName;
  public Vector3 DockOffset => _dockOffset;
  public float DockYawOffset => _dockYawOffset;
  public float MinDockClearance => _minDockClearance;
  public Vector3 EntryExitOffset => _entryExitOffset;
  public float ExitYawOffset => _exitYawOffset;
  public bool AutoDockEnabled => GetEffectiveAutoDockEnabled();
  public float AutoDockRadius => GetEffectiveAutoDockRadius();
  public float SafeDockRadius => GetEffectiveSafeDockRadius();
  public float MaxDockDistance => GetEffectiveMaxDockDistance();
  public bool KeepOutBoxEnabled => _keepOutBoxEnabled;
  public Vector3 KeepOutBoxOffset => _keepOutBoxOffset;
  public Vector3 KeepOutBoxSize => _keepOutBoxSize;
  public float KeepOutBoxYawOffset => _keepOutBoxYawOffset;
  public bool VisualizeDockPoints => _visualizeDockPoints;
  public string DockChannels => GetEffectiveDockChannels();
  public Component? PylonForwarder => _pylonForwarder;

  private bool GetEffectiveAutoDockEnabled()
  {
    if (_nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        _autoDockEnabled = zdo.GetBool(RailZdoVars.StationAutoDockEnabled, _autoDockEnabled);
      }
    }

    return _autoDockEnabled;
  }

  private float GetEffectiveAutoDockRadius()
  {
    if (_nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        _autoDockRadius = DockingConfiguratorCore.ClampAutoDockRadiusMeters(
          zdo.GetFloat(RailZdoVars.StationAutoDockRadius, _autoDockRadius));
      }
    }

    return _autoDockRadius;
  }

  private float GetEffectiveSafeDockRadius()
  {
    if (_nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        _safeDockRadius = DockingConfiguratorCore.ClampSafeDockRadiusMeters(
          zdo.GetFloat(RailZdoVars.StationSafeDockRadius, _safeDockRadius));
      }
    }

    return DockingConfiguratorCore.ClampSafeDockRadiusMeters(_safeDockRadius);
  }

  public float GetEffectiveMaxDockDistance(float? fallbackRangeMeters = null)
  {
    if (_nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        var persisted = zdo.GetFloat(RailZdoVars.StationMaxDockDistance, -1f);
        if (persisted > 0f)
        {
          _hasCustomMaxDockDistance = true;
          _maxDockDistance = DockingConfiguratorCore.ClampMaxDockDistanceMeters(persisted);
          return _maxDockDistance;
        }
      }
    }

    if (_hasCustomMaxDockDistance)
    {
      return DockingConfiguratorCore.ClampMaxDockDistanceMeters(_maxDockDistance);
    }

    var fallback = fallbackRangeMeters.HasValue &&
                   StationDockAlignmentCore.IsFinite(fallbackRangeMeters.Value) &&
                   fallbackRangeMeters.Value > 0f
      ? fallbackRangeMeters.Value
      : BepInExConfig.DockingConfig.DockRangeMeters;
    return DockingConfiguratorCore.ClampMaxDockDistanceMeters(fallback);
  }

  public List<string> GetDockChannels()
  {
    return DockingChannelCore.ParseChannels(DockChannels);
  }

  private string GetEffectiveDockChannels()
  {
    if (_nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        var persisted = zdo.GetString(RailZdoVars.StationDockChannels, string.Empty);
        if (!string.IsNullOrWhiteSpace(persisted))
        {
          _dockChannels = DockingChannelCore.NormalizeChannelsString(persisted);
        }
      }
    }

    return string.IsNullOrWhiteSpace(_dockChannels)
      ? StationDockConstants.DefaultDockChannel
      : _dockChannels;
  }

  public void ApplyDockChannels(string? rawChannels, bool persistToZdo = true)
  {
    _dockChannels = DockingChannelCore.NormalizeChannelsString(rawChannels);
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationDockChannels, _dockChannels);
      }
    }
  }

  public DockingProfileConfig GetDockingProfile()
  {
    SyncDockingProfileFromZdo();
    return new DockingProfileConfig
    {
      DockOffset = _dockOffset,
      DockYawOffset = _dockYawOffset,
      EntryExitOffset = _entryExitOffset,
      ExitYawOffset = _exitYawOffset,
      MinClearanceMeters = _minDockClearance,
      VisualizeDockPoints = _visualizeDockPoints,
      AutoDockEnabled = _autoDockEnabled,
      AutoDockRadiusMeters = _autoDockRadius,
      SafeDockRadiusMeters = DockingConfiguratorCore.ClampSafeDockRadiusMeters(_safeDockRadius),
      MaxDockDistanceMeters = GetEffectiveMaxDockDistance(),
      KeepOutBoxEnabled = _keepOutBoxEnabled,
      KeepOutBoxOffset = _keepOutBoxOffset,
      KeepOutBoxSize = _keepOutBoxSize,
      KeepOutBoxYawOffset = _keepOutBoxYawOffset
    };
  }

  public DockKeepOutBoxPose GetWorldKeepOutBoxPose()
  {
    return StationDockAlignmentCore.ComputeStationKeepOutBoxPose(
      transform.position,
      transform.rotation,
      _keepOutBoxEnabled,
      _keepOutBoxOffset,
      _keepOutBoxSize,
      _keepOutBoxYawOffset);
  }

  /// <summary>
  /// Refreshes dock offsets, min clearance, and Entry/Exit settings from the station's ZDO so edits
  /// made by other peers on dedicated servers or LAN hosts are picked up immediately before docking or UI open.
  /// </summary>
  public void SyncDockingProfileFromZdo()
  {
    if (_nview == null || !_nview.IsValid()) return;
    var zdo = _nview.GetZDO();
    if (zdo == null || !zdo.IsValid()) return;

    _dockOffset = DockingConfiguratorCore.ClampOffset(zdo.GetVec3(RailZdoVars.RailDockOffset, _dockOffset));
    _dockYawOffset = NormalizeYawDegrees(zdo.GetFloat(RailZdoVars.RailDockYawOffset, _dockYawOffset));
    _minDockClearance = DockingConfiguratorCore.ClampClearanceMeters(
      zdo.GetFloat(RailZdoVars.StationMinDockClearance, _minDockClearance));
    _entryExitOffset = DockingConfiguratorCore.ClampOffset(
      zdo.GetVec3(RailZdoVars.StationEntryExitOffset, _entryExitOffset));
    _exitYawOffset = NormalizeYawDegrees(zdo.GetFloat(RailZdoVars.StationExitYawOffset, _exitYawOffset));
    _autoDockEnabled = zdo.GetBool(RailZdoVars.StationAutoDockEnabled, _autoDockEnabled);
    _autoDockRadius = DockingConfiguratorCore.ClampAutoDockRadiusMeters(
      zdo.GetFloat(RailZdoVars.StationAutoDockRadius, _autoDockRadius));
    _safeDockRadius = DockingConfiguratorCore.ClampSafeDockRadiusMeters(
      zdo.GetFloat(RailZdoVars.StationSafeDockRadius, _safeDockRadius));
    var persistedMaxDockDistance = zdo.GetFloat(RailZdoVars.StationMaxDockDistance, -1f);
    if (persistedMaxDockDistance > 0f)
    {
      _hasCustomMaxDockDistance = true;
      _maxDockDistance = DockingConfiguratorCore.ClampMaxDockDistanceMeters(persistedMaxDockDistance);
    }
    _keepOutBoxEnabled = zdo.GetBool(RailZdoVars.StationKeepOutBoxEnabled, _keepOutBoxEnabled);
    _keepOutBoxOffset = DockingConfiguratorCore.ClampOffset(
      zdo.GetVec3(RailZdoVars.StationKeepOutBoxOffset, _keepOutBoxOffset));
    _keepOutBoxSize = DockingConfiguratorCore.ClampKeepOutBoxSize(
      zdo.GetVec3(RailZdoVars.StationKeepOutBoxSize, _keepOutBoxSize));
    _keepOutBoxYawOffset = NormalizeYawDegrees(
      zdo.GetFloat(RailZdoVars.StationKeepOutBoxYawOffset, _keepOutBoxYawOffset));
  }

  public static float NormalizeYawDegrees(float yawDegrees)
  {
    if (float.IsNaN(yawDegrees) || float.IsInfinity(yawDegrees)) return 0f;
    var normalized = yawDegrees % 360f;
    if (normalized > 180f) normalized -= 360f;
    if (normalized <= -180f) normalized += 360f;
    return Math.Abs(normalized) < 0.0001f ? 0f : normalized;
  }

  public void ApplyStationName(string newName, bool persistToZdo = true)
  {
    if (string.IsNullOrWhiteSpace(newName)) return;
    _stationName = newName.Trim();
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.RailStationName, _stationName);
      }
    }
  }

  public void ApplyDockOffset(Vector3 newOffset, bool persistToZdo = true)
  {
    if (float.IsNaN(newOffset.x) || float.IsInfinity(newOffset.x) ||
        float.IsNaN(newOffset.y) || float.IsInfinity(newOffset.y) ||
        float.IsNaN(newOffset.z) || float.IsInfinity(newOffset.z))
    {
      return;
    }

    _dockOffset = newOffset;
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.RailDockOffset, _dockOffset);
      }
    }
  }

  public void ApplyDockYawOffset(float yawDegrees, bool persistToZdo = true)
  {
    _dockYawOffset = NormalizeYawDegrees(yawDegrees);
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.RailDockYawOffset, _dockYawOffset);
      }
    }
  }

  public void ApplyMinDockClearance(float clearanceMeters, bool persistToZdo = true)
  {
    _minDockClearance = DockingConfiguratorCore.ClampClearanceMeters(clearanceMeters);
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationMinDockClearance, _minDockClearance);
      }
    }
  }

  public void ApplyEntryExitOffset(Vector3 offset, bool persistToZdo = true)
  {
    _entryExitOffset = DockingConfiguratorCore.ClampOffset(offset);
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationEntryExitOffset, _entryExitOffset);
      }
    }
  }

  public void ApplyExitYawOffset(float yawDegrees, bool persistToZdo = true)
  {
    _exitYawOffset = NormalizeYawDegrees(yawDegrees);
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationExitYawOffset, _exitYawOffset);
      }
    }
  }

  public void ApplyAutoDockEnabled(bool enabled, bool persistToZdo = true)
  {
    _autoDockEnabled = enabled;
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationAutoDockEnabled, _autoDockEnabled);
      }
    }
  }

  public void ApplyAutoDockRadius(float radiusMeters, bool persistToZdo = true)
  {
    _autoDockRadius = DockingConfiguratorCore.ClampAutoDockRadiusMeters(radiusMeters);
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationAutoDockRadius, _autoDockRadius);
      }
    }
  }

  public void ApplySafeDockRadius(float radiusMeters, bool persistToZdo = true)
  {
    _safeDockRadius = DockingConfiguratorCore.ClampSafeDockRadiusMeters(radiusMeters);
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationSafeDockRadius, _safeDockRadius);
      }
    }
  }

  public void ApplyMaxDockDistance(float distanceMeters, bool persistToZdo = true)
  {
    _maxDockDistance = DockingConfiguratorCore.ClampMaxDockDistanceMeters(distanceMeters);
    _hasCustomMaxDockDistance = true;
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationMaxDockDistance, _maxDockDistance);
      }
    }
  }

  public void ApplyKeepOutBoxEnabled(bool enabled, bool persistToZdo = true)
  {
    _keepOutBoxEnabled = enabled;
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationKeepOutBoxEnabled, _keepOutBoxEnabled);
      }
    }
  }

  public void ApplyKeepOutBoxOffset(Vector3 offset, bool persistToZdo = true)
  {
    _keepOutBoxOffset = DockingConfiguratorCore.ClampOffset(offset);
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationKeepOutBoxOffset, _keepOutBoxOffset);
      }
    }
  }

  public void ApplyKeepOutBoxSize(Vector3 size, bool persistToZdo = true)
  {
    _keepOutBoxSize = DockingConfiguratorCore.ClampKeepOutBoxSize(size);
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationKeepOutBoxSize, _keepOutBoxSize);
      }
    }
  }

  public void ApplyKeepOutBoxYawOffset(float yawDegrees, bool persistToZdo = true)
  {
    _keepOutBoxYawOffset = NormalizeYawDegrees(yawDegrees);
    if (persistToZdo && _nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.StationKeepOutBoxYawOffset, _keepOutBoxYawOffset);
      }
    }
  }

  public void SetVisualizeDockPoints(bool visible)
  {
    _visualizeDockPoints = visible;
    var visualizer = VehicleDockPointVisualizer.EnsureForStation(this);
    visualizer.SetVisible(visible);
  }

  private void Awake()
  {
    _nview = GetComponent<ZNetView>();
    _pylonForwarder = transform.Find("pylon_tower") ?? transform.Find("StationPylonForwarder");
    var embeddedSwitch = GetComponentInChildren<EmbeddedMechanismSwitch>(true);
    if (embeddedSwitch != null) embeddedSwitch.BindHandler(this);
  }

  private void Start()
  {
    if (_nview == null || !_nview.IsValid()) return;
    var zdo = _nview.GetZDO();
    if (zdo == null) return;

    ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo);
    LegacyZdoKeyMapper.MigrateRailKeys(global::ValheimVehicles.Helpers.ValheimZdoKeyStoreAdapter.Create(zdo));

    _stationId = zdo.GetString(RailZdoVars.RailStationId, string.Empty);
    if (string.IsNullOrEmpty(_stationId))
    {
      _stationId = $"station_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
      if (_nview.IsOwner()) zdo.Set(RailZdoVars.RailStationId, _stationId);
    }

    ActiveById[_stationId] = this;

    FabricationServiceRegistry.Current.OnVehicleStationStarted(
      this,
      _stationId,
      ZNet.instance != null && ZNet.instance.IsServer());

    var wnt = GetComponent<WearNTear>();
    if (wnt != null) wnt.m_onDestroyed += HandleStationDestroyed;

    var railService = RailServiceRegistry.Current;
    railService.RegisterStationZdo(_stationId, zdo.m_uid.UserID, zdo.m_uid.ID);

    var persistedStationName = zdo.GetString(RailZdoVars.RailStationName, string.Empty);
    if (!string.IsNullOrWhiteSpace(persistedStationName))
    {
      _stationName = persistedStationName.Trim();
    }
    else if (railService.TryGetStationName(_stationId, out var loadedName) &&
             !string.IsNullOrWhiteSpace(loadedName))
    {
      _stationName = loadedName;
    }
    else
    {
      _stationName = railService.PickUniqueDockStationName(railService.GetAllStationNames(), _stationId);
      if (_nview.IsOwner()) zdo.Set(RailZdoVars.RailStationName, _stationName);
    }

    var defaultOffset = railService.DefaultStationDockOffset;
    _dockOffset = zdo.GetVec3(RailZdoVars.RailDockOffset, defaultOffset);
    _dockYawOffset = NormalizeYawDegrees(zdo.GetFloat(RailZdoVars.RailDockYawOffset, 0f));
    _minDockClearance = DockingConfiguratorCore.ClampClearanceMeters(
      zdo.GetFloat(RailZdoVars.StationMinDockClearance, StationDockConstants.DefaultMinDockClearanceMeters));
    _entryExitOffset = DockingConfiguratorCore.ClampOffset(
      zdo.GetVec3(RailZdoVars.StationEntryExitOffset, StationDockConstants.DefaultEntryExitOffset));
    _exitYawOffset = NormalizeYawDegrees(zdo.GetFloat(RailZdoVars.StationExitYawOffset, 0f));
    _autoDockEnabled = zdo.GetBool(RailZdoVars.StationAutoDockEnabled, false);
    _autoDockRadius = DockingConfiguratorCore.ClampAutoDockRadiusMeters(
      zdo.GetFloat(RailZdoVars.StationAutoDockRadius, StationDockConstants.DefaultAutoDockRadiusMeters));
    _safeDockRadius = DockingConfiguratorCore.ClampSafeDockRadiusMeters(
      zdo.GetFloat(RailZdoVars.StationSafeDockRadius, StationDockConstants.DefaultSafeDockRadiusMeters));
    var initialMaxDockDistance = zdo.GetFloat(RailZdoVars.StationMaxDockDistance, -1f);
    if (initialMaxDockDistance > 0f)
    {
      _hasCustomMaxDockDistance = true;
      _maxDockDistance = DockingConfiguratorCore.ClampMaxDockDistanceMeters(initialMaxDockDistance);
    }
    _keepOutBoxEnabled = zdo.GetBool(
      RailZdoVars.StationKeepOutBoxEnabled,
      StationDockConstants.DefaultKeepOutBoxEnabled);
    _keepOutBoxOffset = DockingConfiguratorCore.ClampOffset(
      zdo.GetVec3(RailZdoVars.StationKeepOutBoxOffset, StationDockConstants.DefaultKeepOutBoxOffset));
    _keepOutBoxSize = DockingConfiguratorCore.ClampKeepOutBoxSize(
      zdo.GetVec3(RailZdoVars.StationKeepOutBoxSize, StationDockConstants.DefaultKeepOutBoxSize));
    _keepOutBoxYawOffset = NormalizeYawDegrees(
      zdo.GetFloat(RailZdoVars.StationKeepOutBoxYawOffset, StationDockConstants.DefaultKeepOutBoxYawOffset));
    _dockChannels = DockingChannelCore.NormalizeChannelsString(
      zdo.GetString(RailZdoVars.StationDockChannels, StationDockConstants.DefaultDockChannel));

    if (ZNet.instance != null)
    {
      var powerNetworkId = FindNearbyPowerNetworkId();
      railService.RegisterStationFromScene(
        _stationId,
        _stationName,
        transform.position,
        transform.eulerAngles.y,
        powerNetworkId,
        _dockOffset,
        _dockYawOffset,
        ZNet.instance.IsServer());
    }
  }

  private void OnDestroy()
  {
    if (!string.IsNullOrEmpty(_stationId))
    {
      global::ValheimVehicles.Services.VehicleStationDockRegistry.UnregisterAllAtStation(_stationId);
      if (ActiveById.TryGetValue(_stationId, out var existing) && existing == this)
      {
        ActiveById.Remove(_stationId);
      }
    }

    var wnt = GetComponent<WearNTear>();
    if (wnt != null) wnt.m_onDestroyed -= HandleStationDestroyed;
  }

  private void HandleStationDestroyed()
  {
    if (string.IsNullOrEmpty(_stationId)) return;
    var isServer = ZNet.instance != null && ZNet.instance.IsServer();
    FabricationServiceRegistry.Current.OnVehicleStationDestroyed(_stationId, transform.position, isServer);
    global::ValheimVehicles.Services.VehicleStationDockRegistry.UnregisterAllAtStation(_stationId);
    RailServiceRegistry.Current.RemoveStation(_stationId, isServer);
  }

  public GameObject? SpawnRailPlatformAtDock()
  {
    var railService = RailServiceRegistry.Current;
    return railService.SpawnRailPlatformAtDock(
      _stationId,
      transform.position,
      transform.eulerAngles.y,
      railService.DefaultStationDockOffset);
  }

  public bool OnSwitchInteract(Humanoid user, bool hold, bool alt)
  {
    if (hold || string.IsNullOrEmpty(_stationId)) return false;
    var railService = RailServiceRegistry.Current;
    if (ZNet.instance != null && !ZNet.instance.IsServer())
    {
      ZdoWatchController.Instance?.RequestAllPersistentZdosFromServer();
      railService.RequestFullSyncIfClient();
    }

    if (railService.IsRailSystemActive)
    {
      railService.RequestOpenStation(_stationId);
    }
    else if (StandaloneStationPanelOpener != null)
    {
      StandaloneStationPanelOpener(_stationId);
    }
    else
    {
      VehicleStationUIPanel.EnsureInstance().OpenForStation(_stationId);
    }

    return true;
  }

  public bool OnSwitchUseItem(Humanoid user, ItemDrop.ItemData item)
  {
    if (string.IsNullOrEmpty(_stationId) || user == null || item == null) return false;
    var prefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : item.m_shared?.m_name ?? string.Empty;
    return FabricationServiceRegistry.Current.TryUseChargeItemOnStation(
      _stationId,
      prefabName,
      () =>
      {
        var inv = user.GetInventory();
        return inv != null && inv.RemoveOneItem(item);
      },
      msg =>
      {
        if (user is Player player && !string.IsNullOrWhiteSpace(msg))
        {
          player.Message(MessageHud.MessageType.Center, msg);
        }
      });
  }

  private static string ResolveText(string? localized, string fallback) =>
    string.IsNullOrWhiteSpace(localized) ? fallback : localized!;

  public string GetSwitchHoverText()
  {
    var railService = RailServiceRegistry.Current;
    var displayName = railService.TryGetStationName(_stationId, out var name) && !string.IsNullOrWhiteSpace(name)
      ? name
      : _stationName;

    var powerLine = FabricationServiceRegistry.Current.GetStationPowerHoverLine(_stationId);
    var powerSuffix = string.IsNullOrWhiteSpace(powerLine) ? string.Empty : $"\n{powerLine}";

    if (railService.IsRailSystemActive)
    {
      var lineCount = railService.GetStationConnectedLineCount(_stationId);
      var linesText = string.Format(
        ResolveText(ModTranslations.StationUI_ConnectedLinesFormat, "Connected Lines: {0}"),
        lineCount);
      var openRailText = ResolveText(ModTranslations.StationUI_OpenRailNetworkHover, "Open Rail Network");
      return $"{displayName}\n{linesText}{powerSuffix}\n[<color=yellow><b>E</b></color>] {openRailText}";
    }

    var openStationText = ResolveText(ModTranslations.StationUI_OpenVehicleStationHover, "Open Vehicle Station");
    return $"{displayName}{powerSuffix}\n[<color=yellow><b>E</b></color>] {openStationText}";
  }

  public string GetSwitchHoverName()
  {
    return _stationName;
  }

  public string FindNearbyPowerNetworkId()
  {
    return PowerServiceRegistry.Current.TryFindNearestNetwork(transform.position, 60f, out var bestNetId)
      ? bestNetId
      : string.Empty;
  }
}
