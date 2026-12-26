using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ZdoWatcher;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// World-placed Rail Pylon Tower marker. Players can place poles along a biome path
/// and register them into a line from any Rail Station GUI.
/// </summary>
public class RailPylonTowerComponent : MonoBehaviour, Interactable, Hoverable
{
  public static readonly List<RailPylonTowerComponent> ActivePoles = new();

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
      if (_nview.IsOwner()) zdo.Set(RailZdoVars.RailPoleId, _poleId);
    }

    var controller = RailNetworkController.EnsureInstance();
    if (controller == null) return;
    if (controller.Simulation.PylonTowers.ContainsKey(_poleId)) return;

    var savedLineId = zdo.GetString(RailZdoVars.RailPoleLineId, string.Empty);
    var poleData = new RailPylonTowerData(_poleId, transform.position, savedLineId);
    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      controller.Server_RegisterPylonTower(poleData);
    }
    else
    {
      // Optimistically register locally so opening the UI immediately succeeds, then sync to server.
      controller.Simulation.RegisterOrUpdatePylonTower(poleData);
      RailSystemRPC.RequestRegisterPylonTower(poleData);
    }
  }

  private void OnEnable()
  {
    if (!ActivePoles.Contains(this)) ActivePoles.Add(this);

    var wnt = GetComponent<WearNTear>();
    if (wnt != null) wnt.m_onDestroyed += HandlePoleDestroyed;
  }

  private void OnDisable()
  {
    ActivePoles.Remove(this);

    var wnt = GetComponent<WearNTear>();
    if (wnt != null) wnt.m_onDestroyed -= HandlePoleDestroyed;
  }

  private void HandlePoleDestroyed()
  {
    var pos = transform.position;
    if (ZNet.instance != null && ZNet.instance.IsServer())
      RailNetworkController.Instance?.Server_RemovePylonTowerAt(pos);
    else
      RailSystemRPC.RequestRemovePylonTower(pos);
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold) return false;
    EnsureRegistered();
    if (string.IsNullOrEmpty(_poleId)) return false;
    RailUIEvents.RequestOpenPole(_poleId);
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

  public string GetHoverText()
  {
    var p = transform.position;
    var assigned = "Unassigned";
    var controller = RailNetworkController.Instance;
    if (controller != null && !string.IsNullOrEmpty(_poleId) &&
        controller.Simulation.PylonTowers.TryGetValue(_poleId, out var pole) &&
        !string.IsNullOrEmpty(pole.AssignedLineId))
      assigned = controller.Simulation.GetLineDisplayName(pole.AssignedLineId);
    return
      $"Rail Pylon Tower\nRoute: {assigned}\nPosition: ({p.x:F0}, {p.y:F0}, {p.z:F0})\n[<color=yellow><b>E</b></color>] Assign Route";
  }

  public string GetHoverName()
  {
    return "Rail Pylon Tower";
  }

  public float GetHoverOffset()
  {
    return 0f;
  }
}

/// <summary>
/// On-train Rail Controller console. Usable while riding:
/// - E: Open Rail Controller GUI (Start/Stop/Continue/Destination)
/// - Shift+E: Quick Stop / Continue toggle
/// - Use Wood/Coal item: Refuel local firebox
/// </summary>
public class RailControllerComponent : MonoBehaviour, IEmbeddedSwitchHandler
{
  private RailCarMovementDriver? _driver;

  private void Awake()
  {
    var embeddedSwitch = GetComponentInChildren<EmbeddedMechanismSwitch>(true);
    if (embeddedSwitch != null) embeddedSwitch.BindHandler(this);
  }

  private RailCarMovementDriver? ResolveDriver()
  {
    if (_driver != null) return _driver;
    _driver = GetComponentInParent<RailCarMovementDriver>();
    if (_driver != null) return _driver;

    var piecesController = GetComponentInParent<VehiclePiecesController>();
    if (piecesController != null && piecesController.Manager != null)
      _driver = piecesController.Manager.GetComponent<RailCarMovementDriver>();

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
        action = car.Status == RailCarStatus.Moving ? RailControlAction.Stop : RailControlAction.ContinueNext;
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
    if (RailPowerAndFuelModel.GetWoodItemFuelMultiplier(prefabName) <= 0f) return false;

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
    if (driver == null || string.IsNullOrEmpty(driver.CarId)) return "Rail Controller (Not linked to a Rail Platform)";

    var statusLine = "Status: Unknown";
    var fuelLine = string.Empty;
    var controller = RailNetworkController.Instance;
    if (controller != null && controller.Simulation.TryGetCar(driver.CarId, out var car) && car != null)
    {
      statusLine = $"Status: {car.Status}";
      fuelLine =
        $"\nWood Fuel: {car.LocalWoodFuel:F0}/{car.LocalWoodCapacity:F0} | Eitr: {car.OnboardEitr:F0}/{car.OnboardEitrCapacity:F0}";
    }

    return
      $"Rail Controller\n{statusLine}{fuelLine}\n[<color=yellow><b>E</b></color>] Open Rail Controls\n[<color=yellow><b>Shift+E</b></color>] Quick Stop / Continue\n[<color=yellow><b>1-8</b></color>] Add Wood Fuel";
  }

  public string GetSwitchHoverName()
  {
    return "Rail Controller";
  }
}