using ValheimVehicles.SharedScripts;
using PowerSystem.Components;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using PowerSystem;
using PowerSystem.Config;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using PowerSystem.Enums;
using PowerSystem.SharedScripts;
using PowerSystem.UI;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Debug;
using Zolantris.ModUtils.Power;
namespace PowerSystem.Integrations;

public class PowerHoverComponent : MonoBehaviour, Hoverable, Interactable
{
  public PowerHoverComponent() {}

  private PowerSourceBridge _powerSourceComponent;
  private PowerStorageBridge _powerStorageComponent;
  private bool HasPowerStorage = false;
  private bool HasPowerSource = false;
  public static int AddManyCount = 10;
  public static int AddOneCount = 1;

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


  public void ClearPendingFuelPromises(string pendingPromiseId)
  {
    PendingFuelPromises.Remove(pendingPromiseId);
    PendingFuelPromisesResolutions.Remove(pendingPromiseId);
  }

  public IEnumerator WaitForFuelToCommit(List<FuelToCommit> fuelPromise, string pendingPromiseId, string addedMessage, PowerSourceData sourceData)
  {
    var timer = DebugSafeTimer.StartNew();
    while (timer.ElapsedMilliseconds < 10000f && PendingFuelPromisesResolutions.TryGetValue(pendingPromiseId, out var isPending) && isPending)
      yield return null;
    if (timer.ElapsedMilliseconds >= 10000f && PendingFuelPromisesResolutions.TryGetValue(pendingPromiseId, out var stillPending) && stillPending)
    {
      ClearPendingFuelPromises(pendingPromiseId);

      if (Player.m_localPlayer != null)
      {
        Player.m_localPlayer.Message(MessageHud.MessageType.TopLeft, PowerLocalization.Localize(PowerLocalization.Key_PowerSourceFailedToAdd, "Failed to add fuel."));
      }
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
        RemoveItemsByName(container.m_inventory, EitrInventoryItem_TokenId, pendingContainerAmount);
      }
      if (player != null && player.GetInventory() != null)
      {
        RemoveItemsByName(player.m_inventory, EitrInventoryItem_TokenId, pendingPlayerAmount);
      }
    }

    if (Player.m_localPlayer != null)
    {
      Player.m_localPlayer.Message(MessageHud.MessageType.TopLeft, addedMessage);
    }
    ClearPendingFuelPromises(pendingPromiseId);

    sourceData?.Load();
  }

  internal static int RemoveItemsByName(Inventory? inventory, string tokenId, int amount)
  {
    if (inventory == null || amount <= 0) return 0;
    var removed = 0;
    try
    {
      while (amount > 0)
      {
        var item = inventory.GetItem(tokenId);
        if (item == null) break;
        var take = Mathf.Min(item.m_stack, amount);
        if (take <= 0) break;
        if (!inventory.RemoveItem(item, take)) break;
        removed += take;
        amount -= take;
      }
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"Error removing items by name: {e}");
    }
    return removed;
  }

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

  public string GetMessageAboutFuel(int addedFromPlayer, int addedFromContainer)
  {
    var message = "";
    var fuelName = PowerLocalization.Localize(PowerLocalization.Key_PowerSourceFuelNameEitr, "Eitr");
    if (addedFromContainer > 0)
    {
      message += $"{PowerLocalization.Localize(PowerLocalization.Key_PowerSourceAddedFromContainer, "Added from container")} ({addedFromContainer}) ({fuelName})";
    }

    if (addedFromPlayer > 0)
    {
      message += $"{PowerLocalization.Localize(PowerLocalization.Key_PowerSourceAddedFromPlayer, "Added from player")} ({addedFromPlayer}) \n({fuelName})";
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
  public bool TryAddFuel(Humanoid user, int amountToAdd, bool canRemove = false)
  {
    if (PowerSystemConfig.PowerSource_AllowNearbyFuelingWithEitr.Value && Time.fixedTime > _lastSearchTime + _NearbyChestSearchDebounce)
    {
      _lastSearchTime = Time.fixedTime;
      UpdateNearbyChests();
    }
    var originalAmountToAddForPlayer = amountToAdd;
    if (user == null || !user.IsPlayer()) return false;
    var player = user.GetComponent<Player>();
    if (player == null) return false;

    List<FuelToCommit> fuelCommits = new();
    var fuelCommitId = Guid.NewGuid().ToString();

    var playerInventory = player.GetInventory();
    if (playerInventory == null) return false;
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

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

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
    var baseString = PowerConduit.Mode == PowerConduitMode.Charge
      ? PowerLocalization.Localize(PowerLocalization.Key_ChargePlateName, "Power Charge Plate")
      : PowerLocalization.Localize(PowerLocalization.Key_DrainPlateName, "Power Drain Plate");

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


  public string GetHoverText()
  {
    var outString = "";
    if (HasPowerSource)
    {
      outString += $"{PowerLocalization.Localize(PowerLocalization.Key_PowerSourceAddOne, "[<color=yellow><b>$KEY_Use</b></color>] Add 1 Eitr")}\n{PowerLocalization.Localize(PowerLocalization.Key_PowerSourceAddMany, "[<color=yellow><b>$KEY_AltPlace+$KEY_Use</b></color>] Add 10 Eitr")}\n";
      outString += $"{PowerLocalization.Localize(PowerLocalization.Key_NetworkFuel, "Fuel")}: {MathUtils.RoundToHundredth(_powerSourceComponent.Data.Fuel)}/{_powerSourceComponent.Data.FuelCapacity}";
    }
    if (HasPowerStorage)
    {
      if (outString != "")
      {
        outString += "\n";
      }
      outString += $"{PowerLocalization.Localize(PowerLocalization.Key_NetworkPowerCapacity, "Energy")}: {MathUtils.RoundToHundredth(_powerStorageComponent.Data.Energy)}/{_powerStorageComponent.Data.EnergyCapacity}";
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
  public string GetHoverName()
  {
    return "Power Source";
  }

  public float GetHoverOffset()
  {
    return 0f;
  }
}