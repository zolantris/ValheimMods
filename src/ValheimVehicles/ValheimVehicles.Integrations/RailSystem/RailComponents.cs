using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.RailSystem;
using ZdoWatcher;

namespace ValheimVehicles.Integrations.RailSystem;

[ExcludeFromCodeCoverage]
public static class RailUIEvents
{
  public static event Action<string>? OpenStationRequested;
  public static event Action<string>? OpenCarRequested;
  public static event Action<string>? OpenPoleRequested;

  public static void RequestOpenStation(string stationId) => OpenStationRequested?.Invoke(stationId);
  public static void RequestOpenCar(string carId) => OpenCarRequested?.Invoke(carId);
  public static void RequestOpenPole(string poleId) => OpenPoleRequested?.Invoke(poleId);
}

/// <summary>
/// Placed Rail Station terminal. Registers itself with RailNetworkController,
/// bridges nearby Eitr Power Networks for docked rail car charging, spawns buildable
/// Rail Platforms, and opens the Rail Station GUI.
/// </summary>
[ExcludeFromCodeCoverage]
public class RailStationComponent : MonoBehaviour, IEmbeddedSwitchHandler
{
  public static readonly Dictionary<string, RailStationComponent> ActiveById = new();

  private ZNetView? _nview;
  private string _stationId = string.Empty;
  private string _stationName = "Rail Station";
  private RailPylonTowerController? _pylonForwarder;

  public string StationId => _stationId;
  public string StationName => _stationName;
  public RailPylonTowerController? PylonForwarder => _pylonForwarder;

  public void ApplyStationName(string newName)
  {
    if (string.IsNullOrWhiteSpace(newName)) return;
    _stationName = newName.Trim();
    if (_nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null)
      {
        zdo.Set(RailZdoVars.RailStationName, _stationName);
      }
    }
  }

  private void Awake()
  {
    _nview = GetComponent<ZNetView>();
    _pylonForwarder = GetComponentInChildren<RailPylonTowerController>(true);
    var embeddedSwitch = GetComponentInChildren<EmbeddedMechanismSwitch>(true);
    if (embeddedSwitch != null)
    {
      embeddedSwitch.BindHandler(this);
    }
  }

  private void Start()
  {
    if (_nview == null || !_nview.IsValid()) return;
    var zdo = _nview.GetZDO();
    if (zdo == null) return;

    ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo);
    RailZdoMigration.MigrateIfNeeded(zdo);

    _stationId = zdo.GetString(RailZdoVars.RailStationId, string.Empty);
    if (string.IsNullOrEmpty(_stationId))
    {
      _stationId = $"station_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
      if (_nview.IsOwner())
      {
        zdo.Set(RailZdoVars.RailStationId, _stationId);
      }
    }

    ActiveById[_stationId] = this;

    var wnt = GetComponent<WearNTear>();
    if (wnt != null)
    {
      wnt.m_onDestroyed += HandleStationDestroyed;
    }

    var controller = RailNetworkController.EnsureInstance();
    var persistedStationName = zdo.GetString(RailZdoVars.RailStationName, string.Empty);
    if (!string.IsNullOrWhiteSpace(persistedStationName))
    {
      _stationName = persistedStationName.Trim();
    }
    else if (controller != null && controller.Simulation.Graph.TryGetStation(_stationId, out var loadedStation) && loadedStation != null && !string.IsNullOrWhiteSpace(loadedStation.Name))
    {
      _stationName = loadedStation.Name;
    }
    else
    {
      var existingStationNames = new List<string>();
      if (controller != null)
      {
        foreach (var st in controller.Simulation.Graph.Stations.Values)
        {
          if (st != null && !string.IsNullOrWhiteSpace(st.Name))
          {
            existingStationNames.Add(st.Name);
          }
        }
      }

      _stationName = RailNameCatalog.PickUniqueDockStationName(existingStationNames, _stationId);
      if (_nview.IsOwner())
      {
        zdo.Set(RailZdoVars.RailStationName, _stationName);
      }
    }

    if (controller != null && ZNet.instance != null && ZNet.instance.IsServer())
    {
      // Preserve existing station name/network if already loaded from world persistence.
      if (!controller.Simulation.Graph.TryGetStation(_stationId, out _))
      {
        var powerNetworkId = FindNearbyPowerNetworkId();
        var dockOffset = zdo.GetVec3(RailZdoVars.RailDockOffset, RailConfig.GetDefaultStationDockOffset());
        var dockYawOffset = zdo.GetFloat(RailZdoVars.RailDockYawOffset, 0f);
        var stationData = new RailStationData(
          _stationId,
          _stationName,
          transform.position,
          transform.eulerAngles.y,
          powerNetworkId,
          "default",
          dockOffset,
          dockYawOffset);
        controller.Server_RegisterStation(stationData, out _);
      }
    }
  }

  private void OnDestroy()
  {
    if (!string.IsNullOrEmpty(_stationId) &&
        ActiveById.TryGetValue(_stationId, out var existing) &&
        existing == this)
    {
      ActiveById.Remove(_stationId);
    }

    var wnt = GetComponent<WearNTear>();
    if (wnt != null)
    {
      wnt.m_onDestroyed -= HandleStationDestroyed;
    }
  }

  private void HandleStationDestroyed()
  {
    if (string.IsNullOrEmpty(_stationId)) return;
    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      RailNetworkController.Instance?.Server_RemoveStation(_stationId);
    }
    else
    {
      RailSystemRPC.RequestRemoveStation(_stationId);
    }
  }

  public GameObject? SpawnRailPlatformAtDock()
  {
    if (ZNetScene.instance == null) return null;
    var prefab = ZNetScene.instance.GetPrefab(RailPrefabNames.RailPlatform);
    if (prefab == null) return null;

    var dockWorldPos = transform.position + Quaternion.Euler(0f, transform.eulerAngles.y, 0f) * RailConfig.GetDefaultStationDockOffset();
    var spawnYaw = transform.eulerAngles.y;
    var controller = RailNetworkController.EnsureInstance();
    if (controller != null && controller.Simulation.Graph.TryGetStation(_stationId, out var stationData) && stationData != null)
    {
      dockWorldPos = stationData.GetDockWorldPosition();
      spawnYaw = stationData.GetEffectiveDockYawDegrees();
    }

    // Spawn cleanly above any already-docked rail vehicles at this station (never downward into dock/terrain/water)
    if (controller != null)
    {
      var stackOffset = RailPassingResolver.ComputeDockStackVerticalOffset(
        string.Empty,
        1f,
        _stationId,
        controller.Simulation.Cars.Values,
        RailPassingResolver.DefaultDockStackPadding);
      if (stackOffset > 0f)
      {
        dockWorldPos += Vector3.up * stackOffset;
      }
    }

    var spawnRot = Quaternion.Euler(0f, spawnYaw, 0f);
    var instance = Instantiate(prefab, dockWorldPos, spawnRot);
    var driver = instance.GetComponent<RailCarMovementDriver>();
    if (driver == null)
    {
      driver = instance.AddComponent<RailCarMovementDriver>();
    }

    var carId = $"railcar_{Guid.NewGuid():N}".Substring(0, 16);
    driver.InitializeCarId(carId);

    var nview = instance.GetComponent<ZNetView>();
    var zdo = nview != null && nview.IsValid() ? nview.GetZDO() : null;
    if (controller != null && zdo != null)
    {
      controller.RegisterCarZdo(carId, zdo.m_uid);
    }

    var existingVehicleName = zdo != null ? zdo.GetString(VehicleCustomConfig.Key_VehicleName, string.Empty) : string.Empty;
    string initialCarName;
    if (!string.IsNullOrWhiteSpace(existingVehicleName))
    {
      initialCarName = RailCarNaming.ResolveCarName(existingVehicleName, carId);
    }
    else
    {
      var existingCarNames = new List<string>();
      if (controller != null)
      {
        foreach (var existing in controller.Simulation.Cars.Values)
        {
          if (existing != null && !string.IsNullOrWhiteSpace(existing.Name))
          {
            existingCarNames.Add(existing.Name);
          }
        }
      }

      initialCarName = RailNameCatalog.PickUniqueVehicleName(existingCarNames, carId);
      if (zdo != null)
      {
        zdo.Set(VehicleCustomConfig.Key_VehicleName, initialCarName);
      }
    }

    if (controller != null)
    {
      var carState = new RailCarState
      {
        CarId = carId,
        Name = initialCarName,
        CurrentStationId = _stationId,
        Status = RailCarStatus.Docked,
        Speed = RailConfig.DefaultRailSpeed?.Value ?? 12f,
        LocalWoodCapacity = RailConfig.LocalWoodCapacity?.Value ?? 200f,
        OnboardEitrCapacity = RailConfig.OnboardEitrCapacity?.Value ?? 500f,
        HeightOffset = RailConfig.DefaultHeightOffset?.Value ?? 0f,
        DisableDamageColliders = RailConfig.DisableDamageCollidersByDefault?.Value ?? true,
        YawSmoothingSeconds = RailConfig.YawSmoothingSeconds?.Value ?? 0.5f,
        VerticalAlignMode = RailConfig.VerticalAlignMode?.Value ?? RailVerticalAlignMode.Bottom,
        ZdoUserId = zdo != null ? zdo.m_uid.UserID : 0L,
        ZdoId = zdo != null ? zdo.m_uid.ID : 0u
      };

      if (ZNet.instance != null && ZNet.instance.IsServer())
      {
        controller.Server_RegisterCar(carState);
      }
      else
      {
        RailSystemRPC.RequestRegisterCar(carState);
      }
    }

    return instance;
  }

  public bool OnSwitchInteract(Humanoid user, bool hold, bool alt)
  {
    if (hold || string.IsNullOrEmpty(_stationId)) return false;
    RailUIEvents.RequestOpenStation(_stationId);
    return true;
  }

  public bool OnSwitchUseItem(Humanoid user, ItemDrop.ItemData item) => false;

  public string GetSwitchHoverText()
  {
    var controller = RailNetworkController.Instance;
    var displayName = _stationName;
    var lineCount = 0;
    if (controller != null && controller.Simulation.Graph.TryGetStation(_stationId, out var data) && data != null)
    {
      displayName = data.Name;
      lineCount = controller.Simulation.Graph.GetLinesForStation(_stationId).Count;
    }

    return $"{displayName}\nConnected Lines: {lineCount}\n[<color=yellow><b>E</b></color>] Open Rail Network";
  }

  public string GetSwitchHoverName() => _stationName;

  private string FindNearbyPowerNetworkId()
  {
    var pylons = FindObjectsByType<PowerPylonComponentIntegration>(FindObjectsSortMode.None);
    var maxRangeSq = 60f * 60f;
    var bestDistSq = maxRangeSq;
    var bestNetId = string.Empty;

    for (var i = 0; i < pylons.Length; i++)
    {
      var pylon = pylons[i];
      if (pylon == null || string.IsNullOrEmpty(pylon.NetworkId)) continue;
      var dSq = (pylon.transform.position - transform.position).sqrMagnitude;
      if (dSq < bestDistSq)
      {
        bestDistSq = dSq;
        bestNetId = pylon.NetworkId;
      }
    }

    return bestNetId;
  }
}

/// <summary>
/// World-placed Rail Guide Pole marker. Players can place poles along a biome path
/// and register them into a line from any Rail Station GUI.
/// </summary>
[ExcludeFromCodeCoverage]
public class RailGuidePoleComponent : MonoBehaviour, Interactable, Hoverable
{
  public static readonly List<RailGuidePoleComponent> ActivePoles = new();

  private ZNetView? _nview;
  private string _poleId = string.Empty;

  public string PoleId => _poleId;

  public void SaveAssignedLineIdToZdo(string assignedLineId)
  {
    if (_nview == null) _nview = GetComponent<ZNetView>();
    if (_nview == null || !_nview.IsValid()) return;
    var zdo = _nview.GetZDO();
    if (zdo == null) return;
    if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
    zdo.Set(RailZdoVars.RailPoleLineId, assignedLineId ?? string.Empty);
  }

  private void Awake()
  {
    _nview = GetComponent<ZNetView>();
  }

  private void Start()
  {
    EnsureRegistered();
  }

  public void EnsureRegistered()
  {
    if (_nview == null) _nview = GetComponent<ZNetView>();
    if (_nview == null || !_nview.IsValid()) return;
    var zdo = _nview.GetZDO();
    if (zdo == null) return;

    ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo);
    RailZdoMigration.MigrateIfNeeded(zdo);

    _poleId = zdo.GetString(RailZdoVars.RailPoleId, string.Empty);
    if (string.IsNullOrEmpty(_poleId))
    {
      _poleId = $"pole_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
      if (_nview.IsOwner())
      {
        zdo.Set(RailZdoVars.RailPoleId, _poleId);
      }
    }

    var controller = RailNetworkController.EnsureInstance();
    if (controller == null) return;
    if (controller.Simulation.GuidePoles.ContainsKey(_poleId)) return;

    var savedLineId = zdo.GetString(RailZdoVars.RailPoleLineId, string.Empty);
    var poleData = new RailGuidePoleData(_poleId, transform.position, savedLineId);
    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      controller.Server_RegisterGuidePole(poleData);
    }
    else
    {
      // Optimistically register locally so opening the UI immediately succeeds, then sync to server.
      controller.Simulation.RegisterOrUpdateGuidePole(poleData);
      RailSystemRPC.RequestRegisterGuidePole(poleData);
    }
  }

  private void OnEnable()
  {
    if (!ActivePoles.Contains(this))
    {
      ActivePoles.Add(this);
    }

    var wnt = GetComponent<WearNTear>();
    if (wnt != null)
    {
      wnt.m_onDestroyed += HandlePoleDestroyed;
    }
  }

  private void OnDisable()
  {
    ActivePoles.Remove(this);

    var wnt = GetComponent<WearNTear>();
    if (wnt != null)
    {
      wnt.m_onDestroyed -= HandlePoleDestroyed;
    }
  }

  private void HandlePoleDestroyed()
  {
    var pos = transform.position;
    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      RailNetworkController.Instance?.Server_RemoveGuidePoleAt(pos);
    }
    else
    {
      RailSystemRPC.RequestRemoveGuidePole(pos);
    }
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold) return false;
    EnsureRegistered();
    if (string.IsNullOrEmpty(_poleId)) return false;
    RailUIEvents.RequestOpenPole(_poleId);
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

  public string GetHoverText()
  {
    var p = transform.position;
    var assigned = "Unassigned";
    var controller = RailNetworkController.Instance;
    if (controller != null && !string.IsNullOrEmpty(_poleId) &&
        controller.Simulation.GuidePoles.TryGetValue(_poleId, out var pole) &&
        !string.IsNullOrEmpty(pole.AssignedLineId))
    {
      assigned = controller.Simulation.GetLineDisplayName(pole.AssignedLineId);
    }
    return $"Rail Guide Pole\nRoute: {assigned}\nPosition: ({p.x:F0}, {p.y:F0}, {p.z:F0})\n[<color=yellow><b>E</b></color>] Assign Route";
  }

  public string GetHoverName() => "Rail Guide Pole";
  public float GetHoverOffset() => 0f;
}

/// <summary>
/// On-train Rail Controller console. Usable while riding:
/// - E: Open Rail Controller GUI (Start/Stop/Continue/Destination)
/// - Shift+E: Quick Stop / Continue toggle
/// - Use Wood/Coal item: Refuel local firebox
/// </summary>
[ExcludeFromCodeCoverage]
public class RailControllerComponent : MonoBehaviour, IEmbeddedSwitchHandler
{
  private RailCarMovementDriver? _driver;

  private void Awake()
  {
    var embeddedSwitch = GetComponentInChildren<EmbeddedMechanismSwitch>(true);
    if (embeddedSwitch != null)
    {
      embeddedSwitch.BindHandler(this);
    }
  }

  private RailCarMovementDriver? ResolveDriver()
  {
    if (_driver != null) return _driver;
    _driver = GetComponentInParent<RailCarMovementDriver>();
    if (_driver != null) return _driver;

    var piecesController = GetComponentInParent<VehiclePiecesController>();
    if (piecesController != null && piecesController.Manager != null)
    {
      _driver = piecesController.Manager.GetComponent<RailCarMovementDriver>();
    }

    return _driver;
  }

  public bool OnSwitchInteract(Humanoid user, bool hold, bool alt)
  {
    if (hold) return false;
    var driver = ResolveDriver();
    if (driver == null || string.IsNullOrEmpty(driver.CarId)) return false;

    if (alt)
    {
      var controller = RailNetworkController.Instance;
      var action = RailControlAction.ContinueNext;
      if (controller != null && controller.Simulation.TryGetCar(driver.CarId, out var car) && car != null)
      {
        action = car.Status == RailCarStatus.Moving ? RailControlAction.Stop : RailControlAction.ContinueNext;
      }
      RailSystemRPC.RequestControl(driver.CarId, action);
      return true;
    }

    RailUIEvents.RequestOpenCar(driver.CarId);
    return true;
  }

  public bool OnSwitchUseItem(Humanoid user, ItemDrop.ItemData item)
  {
    if (user == null || item == null || item.m_dropPrefab == null) return false;
    var driver = ResolveDriver();
    if (driver == null || string.IsNullOrEmpty(driver.CarId)) return false;

    var prefabName = item.m_dropPrefab.name;
    if (RailPowerAndFuelModel.GetWoodItemFuelMultiplier(prefabName) <= 0f)
    {
      return false;
    }

    var inventory = user.GetInventory();
    if (inventory == null) return false;

    var consumeCount = Mathf.Min(item.m_stack, 5);
    inventory.RemoveItem(item, consumeCount);
    RailSystemRPC.RequestAddWoodFuel(driver.CarId, prefabName, consumeCount);
    return true;
  }

  public string GetSwitchHoverText()
  {
    var driver = ResolveDriver();
    if (driver == null || string.IsNullOrEmpty(driver.CarId))
    {
      return "Rail Controller (Not linked to a Rail Platform)";
    }

    var statusLine = "Status: Unknown";
    var fuelLine = string.Empty;
    var controller = RailNetworkController.Instance;
    if (controller != null && controller.Simulation.TryGetCar(driver.CarId, out var car) && car != null)
    {
      statusLine = $"Status: {car.Status}";
      fuelLine = $"\nWood Fuel: {car.LocalWoodFuel:F0}/{car.LocalWoodCapacity:F0} | Eitr: {car.OnboardEitr:F0}/{car.OnboardEitrCapacity:F0}";
    }

    return $"Rail Controller\n{statusLine}{fuelLine}\n[<color=yellow><b>E</b></color>] Open Rail Controls\n[<color=yellow><b>Shift+E</b></color>] Quick Stop / Continue\n[<color=yellow><b>1-8</b></color>] Add Wood Fuel";
  }

  public string GetSwitchHoverName() => "Rail Controller";
}
