using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.ModSupport;
using ValheimVehicles.RPC;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;
using ValheimVehicles.UI;
using Zolantris.Shared;
using Zolantris.Shared.Debug;
namespace ValheimVehicles.Integrations;

public class PowerHoverComponent : MonoBehaviour, Hoverable, Interactable
{
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour constructor cannot run outside Unity Player/Editor.")]
  public PowerHoverComponent() {}

  private PowerSourceBridge _powerSourceComponent;
  private PowerStorageBridge _powerStorageComponent;
  private bool HasPowerStorage = false;
  private bool HasPowerSource = false;
  public static int AddManyCount = 10;
  public static int AddOneCount = 1;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour Start lifecycle adapter.")]
  public void Start()
  {
    _powerSourceComponent = GetComponent<PowerSourceBridge>();
    _powerStorageComponent = GetComponent<PowerStorageBridge>();

    HasPowerStorage = _powerStorageComponent != null;
    HasPowerSource = _powerSourceComponent != null;
  }

  public string EitrInventoryItem_TokenId = "$item_eitr";

  public List<Container> _NearByContainers = new();

  private static float _NearbyChestSearchRadius = 5f;
  private static float _NearbyChestSearchDebounce = 10f;
  private float _lastSearchTime;

  [ExcludeFromCodeCoverage(Justification = "Unity Physics.OverlapSphere and Valheim Container search adapter.")]
  public void UpdateNearbyChests()
  {
    _NearByContainers.Clear();
    var colliders = Physics.OverlapSphere(transform.position, _NearbyChestSearchRadius, LayerMask.GetMask("piece"));
    foreach (var collider in colliders)
    {
      var container = collider.GetComponentInParent<Container>();
      if (container)
      {
        _NearByContainers.Add(container);
      }
    }

    var eitrNearby = 0;
    foreach (var nearByContainer in _NearByContainers)
    {
      eitrNearby += nearByContainer.GetInventory().CountItems(EitrInventoryItem_TokenId);
    }
    LoggerProvider.LogDebug($"Found {eitrNearby} items in {_NearByContainers.Count} containers");
  }

  public struct FuelToCommit
  {
    public Container? container;
    public Player? player;
    public int pendingPlayerAmount;
    public int pendingContainerAmount;
  }

  public static readonly Dictionary<string, Coroutine> PendingFuelPromises = new();
  public static readonly Dictionary<string, bool> PendingFuelPromisesResolutions = new();


  [ExcludeFromCodeCoverage(Justification = "Unity Coroutine fuel-commit promise cleanup adapter.")]
  public void ClearPendingFuelPromises(string pendingPromiseId)
  {
    PendingFuelPromisesResolutions.Remove(pendingPromiseId);
    PendingFuelPromisesResolutions.Remove(pendingPromiseId);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity Coroutine and Valheim Container/Player fuel-commit adapter.")]
  public IEnumerator WaitForFuelToCommit(List<FuelToCommit> fuelPromise, string pendingPromiseId, string addedMessage, PowerSourceData sourceData)
  {
    var timer = DebugSafeTimer.StartNew();
    while (timer.ElapsedMilliseconds < 10000f && PendingFuelPromisesResolutions.TryGetValue(pendingPromiseId, out var isPending) && isPending)
      yield return null;
    if (timer.ElapsedMilliseconds >= 10000f && PendingFuelPromisesResolutions[pendingPromiseId])
    {
      ClearPendingFuelPromises(pendingPromiseId);

      Player.m_localPlayer.Message(MessageHud.MessageType.TopLeft, ModTranslations.PowerSource_Message_FailedToAdd);
      yield break;
    }

    foreach (var fuelToCommit in fuelPromise)
    {
      var container = fuelToCommit.container;
      var player = fuelToCommit.player;
      var pendingContainerAmount = fuelToCommit.pendingContainerAmount;
      var pendingPlayerAmount = fuelToCommit.pendingPlayerAmount;
      if (container != null)
      {
        ValheimContainerTracker.RemoveItemsByName(container.m_inventory, EitrInventoryItem_TokenId, pendingContainerAmount);
      }
      if (player != null && player.GetInventory() != null)
      {
        ValheimContainerTracker.RemoveItemsByName(player.m_inventory, EitrInventoryItem_TokenId, pendingPlayerAmount);
      }
    }

    Player.m_localPlayer.Message(MessageHud.MessageType.TopLeft, addedMessage);
    ClearPendingFuelPromises(pendingPromiseId);

    sourceData?.Load();
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Container inventory adapter.")]
  public bool GetFuelFromContainers(int playerFuelItems, ref int amountToAdd, out List<FuelToCommit> fuelCommits)
  {
    fuelCommits = new List<FuelToCommit>();

    if (playerFuelItems >= amountToAdd || !PowerSystemConfig.PowerSource_AllowNearbyFuelingWithEitr.Value || _NearByContainers.Count <= 0) return false;

    foreach (var nearByContainer in _NearByContainers)
    {
      if (amountToAdd <= 0) break;
      var inventory = nearByContainer.GetInventory();
      if (inventory == null) continue;
      var quantity = inventory.CountItems(EitrInventoryItem_TokenId);
      if (quantity > 0)
      {
        var itemsToUse = Mathf.Min(quantity, amountToAdd);
        amountToAdd -= itemsToUse;

        fuelCommits.Add(new FuelToCommit
        {
          pendingContainerAmount = itemsToUse,
          container = nearByContainer
        });
      }
    }

    if (amountToAdd > 0)
    {
      fuelCommits.Clear();
      return false;
    }

    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim fuel-addition HUD message formatter.")]
  public string GetMessageAboutFuel(int addedFromPlayer, int addedFromContainer)
  {
    var message = "";
    if (addedFromContainer > 0)
    {
      message += $"{ModTranslations.PowerSource_Message_AddedFromContainer} ({addedFromContainer}) ({ModTranslations.PowerSource_FuelNameEitr})";
    }

    if (addedFromPlayer > 0)
    {
      message += $"{ModTranslations.PowerSource_Message_AddedFromPlayer} ({addedFromPlayer}) \n({ModTranslations.PowerSource_FuelNameEitr})";
    }

    return message;
  }

  /// <summary>
  /// We have to sync with server in order to not get a mismatch in data. This ensures the removal can happen after the server returns a response.
  /// </summary>
  /// <param name="user"></param>
  /// <param name="amountToAdd"></param>
  /// <param name="canRemove"></param>
  /// <returns></returns>
  [ExcludeFromCodeCoverage(Justification = "Valheim Humanoid/Player/Container fuel-addition adapter.")]
  public bool TryAddFuel(Humanoid user, int amountToAdd, bool canRemove = false)
  {
    if (PowerSystemConfig.PowerSource_AllowNearbyFuelingWithEitr.Value && Time.fixedTime > _lastSearchTime + _NearbyChestSearchDebounce)
    {
      _lastSearchTime = Time.fixedTime;
      UpdateNearbyChests();
    }
    var message = "";
    var originalAmountToAddForPlayer = amountToAdd;
    if (!user.IsPlayer()) return false;
    var player = user.GetComponent<Player>();

    List<FuelToCommit> fuelCommits = new();
    var fuelCommitId = Guid.NewGuid().ToString();

    var playerInventory = player.GetInventory();
    var playerFuelItems = playerInventory.CountItemsByName([EitrInventoryItem_TokenId]);

    var currentRemainingAmount = amountToAdd - playerFuelItems;
    var containerCommitAmount = currentRemainingAmount;

    var containerFuelItems = GetFuelFromContainers(playerFuelItems, ref currentRemainingAmount, out var containerFuelToCommit);

    if (!containerFuelItems && currentRemainingAmount > 0)
    {
      return false;
    }

    var addedMessage = GetMessageAboutFuel(Mathf.Min(playerFuelItems, originalAmountToAddForPlayer), containerCommitAmount);
    // todo translate this.

    fuelCommits.AddRange(containerFuelToCommit);
    fuelCommits.Add(new FuelToCommit
    {
      pendingPlayerAmount = Mathf.Min(playerFuelItems, amountToAdd),
      player = player
    });

    var netView = GetComponent<ZNetView>();
    if (!netView) return false;

    // fuel promise in-order to update fuel without causing upstream desync which deletes the fuel.
    PendingFuelPromisesResolutions[fuelCommitId] = true;
    PendingFuelPromises[fuelCommitId] = StartCoroutine(WaitForFuelToCommit(fuelCommits, fuelCommitId, addedMessage, _powerSourceComponent.Data));
    PowerSystemRPC.Request_AddFuelToSource(netView.GetZDO().m_uid, amountToAdd, fuelCommitId);

    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Humanoid interaction adapter.")]
  public bool PowerSourceInteract(Humanoid user, bool hold, bool alt)
  {
    if (!HasPowerSource) return false;
    if (!alt)
    {
      TryAddFuel(user, AddOneCount);
      return true;
    }

    if (alt)
    {
      TryAddFuel(user, AddManyCount);
      return true;
    }

    return false;
  }

  private bool _showPowerFlowDebug;
  private float _lastDebugToggleTime;

  [ExcludeFromCodeCoverage(Justification = "Valheim Interactable adapter.")]
  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    // hold toggles the power flow debugger (debounced since hold repeats).
    if (hold)
    {
      if (Time.unscaledTime - _lastDebugToggleTime < 0.75f) return true;
      _lastDebugToggleTime = Time.unscaledTime;
      var nview = GetComponent<ZNetView>();
      var zdo = nview != null && nview.IsValid() ? nview.GetZDO() : null;
      var label = HasPowerSource ? "Eitr Generator" : HasPowerStorage ? "Eitr Storage" : "Power Piece";
      PowerUIEvents.RequestOpenPowerPiece(zdo, label);
      return true;
    }
    if (PowerSourceInteract(user, hold, alt))
      return true;

    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Interactable UseItem adapter.")]
  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Hoverable hold text stub.")]
  public void GetHoldText()
  {

  }

  /// <summary>
  /// Todo consider moving this to a static helper elsewhere.
  /// </summary>
  /// <param name="PowerConduit"></param>
  /// <returns></returns>
  public static string GetPowerConduitHoverText(PowerConduitData PowerConduit)
  {
    var baseString = PowerConduit.Mode == PowerConduitMode.Charge ? ModTranslations.PowerConduit_ChargePlate_Name : ModTranslations.PowerConduit_DrainPlate_Name;

    var isNetworkStorageFull = PowerConduit.Mode == PowerConduitMode.Drain &&
                               PowerNetworkController.IsNetworkStorageFull(PowerConduit.NetworkId);
    var stateText = PowerNetworkController.GetDrainMechanismActivationStatus(
      PowerConduit.IsActive,
      PowerConduit.HasPlayersWithEitr,
      isNetworkStorageFull);
    baseString += "\n";
    baseString += $"[{stateText}]";

    return baseString;
  }


  [ExcludeFromCodeCoverage(Justification = "Valheim Hoverable GetHoverText MonoBehaviour adapter.")]
  public string GetHoverText()
  {
    var outString = "";
    if (HasPowerSource)
    {
      outString += $"{ModTranslations.PowerSource_Interact_AddOne}\n{ModTranslations.PowerSource_Interact_AddMany}\n";
      outString += $"{ModTranslations.Power_NetworkInfo_NetworkFuel}: {MathUtils.RoundToHundredth(_powerSourceComponent.Data.Fuel)}/{_powerSourceComponent.Data.FuelCapacity}";
    }
    if (HasPowerStorage)
    {
      if (outString != "")
      {
        outString += "\n";
      }
      outString += $"{ModTranslations.Power_NetworkInfo_NetworkPowerCapacity}: {MathUtils.RoundToHundredth(_powerStorageComponent.Data.Energy)}/{_powerStorageComponent.Data.EnergyCapacity}";
    }

    // Only need networkId from either of these.
    if (HasPowerStorage)
    {
      outString += "\n";
      outString += PowerNetworkController.GetNetworkPowerStatusString(_powerStorageComponent.NetworkId);
    }
    else if (HasPowerSource)
    {
      outString += "\nNetwork Data";
      outString += PowerNetworkController.GetNetworkPowerStatusString(_powerSourceComponent.NetworkId);
    }

    var netId = HasPowerStorage ? _powerStorageComponent.NetworkId : HasPowerSource ? _powerSourceComponent.NetworkId : "";
    PowerSimulationData simData = null;
    if (!string.IsNullOrEmpty(netId))
    {
      PowerSystemClusterManager.TryBuildPowerNetworkSimData(netId, out simData);
    }
    if (simData != null)
    {
      outString += "\n" + PowerFlowDebugFormatter.FormatRateStatus(simData);
    }
    outString += "\n[<color=yellow><b>Hold E</b></color>] Power Settings & Debugger";

    return outString;
  }

  /// <summary>
  /// Ignore this only for item hovering which cannot be done...yet.
  /// </summary>
  /// <returns></returns>
  [ExcludeFromCodeCoverage(Justification = "Valheim Hoverable GetHoverName MonoBehaviour adapter.")]
  public string GetHoverName()
  {
    return "Power Source";
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Hoverable GetHoverOffset MonoBehaviour adapter.")]
  public float GetHoverOffset()
  {
    return 0f;
  }
}