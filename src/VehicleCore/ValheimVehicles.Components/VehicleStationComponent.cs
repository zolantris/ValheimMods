using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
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
  private Component? _pylonForwarder;

  internal static Action<string>? StandaloneStationPanelOpener;

  public string StationId => _stationId;
  public string StationName => _stationName;
  public Vector3 DockOffset => _dockOffset;
  public float DockYawOffset => _dockYawOffset;
  public Component? PylonForwarder => _pylonForwarder;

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
    if (!string.IsNullOrEmpty(_stationId) &&
        ActiveById.TryGetValue(_stationId, out var existing) &&
        existing == this)
      ActiveById.Remove(_stationId);

    var wnt = GetComponent<WearNTear>();
    if (wnt != null) wnt.m_onDestroyed -= HandleStationDestroyed;
  }

  private void HandleStationDestroyed()
  {
    if (string.IsNullOrEmpty(_stationId)) return;
    RailServiceRegistry.Current.RemoveStation(_stationId, ZNet.instance != null && ZNet.instance.IsServer());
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
    return false;
  }

  private static string ResolveText(string? localized, string fallback) =>
    string.IsNullOrWhiteSpace(localized) ? fallback : localized!;

  public string GetSwitchHoverText()
  {
    var railService = RailServiceRegistry.Current;
    var displayName = railService.TryGetStationName(_stationId, out var name) && !string.IsNullOrWhiteSpace(name)
      ? name
      : _stationName;

    if (railService.IsRailSystemActive)
    {
      var lineCount = railService.GetStationConnectedLineCount(_stationId);
      var linesText = string.Format(
        ResolveText(ModTranslations.StationUI_ConnectedLinesFormat, "Connected Lines: {0}"),
        lineCount);
      var openRailText = ResolveText(ModTranslations.StationUI_OpenRailNetworkHover, "Open Rail Network");
      return $"{displayName}\n{linesText}\n[<color=yellow><b>E</b></color>] {openRailText}";
    }

    var openStationText = ResolveText(ModTranslations.StationUI_OpenVehicleStationHover, "Open Vehicle Station");
    return $"{displayName}\n[<color=yellow><b>E</b></color>] {openStationText}";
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
