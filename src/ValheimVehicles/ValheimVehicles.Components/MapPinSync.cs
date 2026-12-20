using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using DynamicLocations.Constants;
using DynamicLocations.Controllers;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ZdoWatcher;
using Zolantris.Shared;

namespace ValheimVehicles.Components;

public class MapPinSync : MonoBehaviour
{
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  public MapPinSync()
  {
  }

  public struct CustomPinZdoData
  {
    public Minimap.PinData pinData;
    public ZDO zdo;
  }

  private struct RailVehiclePinTrack
  {
    public Minimap.PinData PinData;
    public ZDO Zdo;
    public string RawCarId;
  }

  private Dictionary<Vector3, CustomPinZdoData> _vehiclePins = new();
  private readonly List<RailVehiclePinTrack> _railVehiclePins = new();
  private readonly Dictionary<string, RailCarMovementDriverCore> _railPoseEvaluators = new(StringComparer.Ordinal);
  private float _nextRailPinPositionUpdate;
  public static MapPinSync Instance;
  private ZDO? cachedPlayerSpawnZdo = null;
  private Vector3? cachedLastBedVector = null;
  private Minimap.PinData? cachedLastBedPinData = null;
  private CoroutineHandle? refreshDynamicSpawnPinRoutine;
  private CoroutineHandle? refreshVehiclePinsRoutine;
  private CoroutineHandle? zdoSyncCoroutine;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  public string GetOwnerNameFromZdo(ZDO zdo)
  {
    return CensorShittyWords.FilterUGC(zdo.GetString(ZDOVars.s_ownerName),
      UGCType.CharacterName, Player.m_localPlayer.GetOwner());
  }

  public bool hasInitialized = false;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  public void Awake()
  {
    refreshDynamicSpawnPinRoutine ??= new CoroutineHandle(this);
    refreshVehiclePinsRoutine ??= new CoroutineHandle(this);
    zdoSyncCoroutine ??= new CoroutineHandle(this);

    Instance = this;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private void OnEnable()
  {
    LoadSprites();
    refreshDynamicSpawnPinRoutine ??= new CoroutineHandle(this);
    refreshVehiclePinsRoutine ??= new CoroutineHandle(this);
    zdoSyncCoroutine ??= new CoroutineHandle(this);
    MinimapManager.OnVanillaMapDataLoaded += OnMapReady;
    if (RailConfig.ShowRailCarsOnMap != null)
      RailConfig.ShowRailCarsOnMap.SettingChanged += HandleRailCarPinConfigChanged;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private void OnDisable()
  {
    MinimapManager.OnVanillaMapDataLoaded -= OnMapReady;
    if (RailConfig.ShowRailCarsOnMap != null)
      RailConfig.ShowRailCarsOnMap.SettingChanged -= HandleRailCarPinConfigChanged;

    refreshDynamicSpawnPinRoutine?.Stop();
    refreshVehiclePinsRoutine?.Stop();
    zdoSyncCoroutine?.Stop();

    ClearAllVehiclePins();
    _vehiclePins.Clear();
    _railVehiclePins.Clear();
    _railPoseEvaluators.Clear();
    refreshVehiclePinsRoutine = null;
    hasInitialized = false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private void Update()
  {
    if (!hasInitialized || Minimap.instance == null || ZNet.instance == null) return;
    if (!MapPinSyncCore.ShouldUpdateRailPinPositions(
          Time.unscaledTime,
          _nextRailPinPositionUpdate,
          _railVehiclePins.Count))
      return;

    _nextRailPinPositionUpdate = Time.unscaledTime + MapPinSyncCore.RailPinPositionUpdateIntervalSeconds;
    UpdateRailVehiclePinPositions();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private void UpdateRailVehiclePinPositions()
  {
    var controller = RailNetworkController.Instance;
    if (controller == null || ZNet.instance == null) return;

    var currentTicks = ZNet.instance.GetTime().Ticks;
    for (var i = 0; i < _railVehiclePins.Count; i++)
    {
      var entry = _railVehiclePins[i];
      if (entry.PinData == null || entry.Zdo == null || !entry.Zdo.IsValid()) continue;

      entry.PinData.m_pos = MapPinSyncCore.ResolveRailVehiclePinPosition(
        controller.Simulation,
        entry.RawCarId,
        entry.Zdo.m_uid.UserID,
        entry.Zdo.m_uid.ID,
        currentTicks,
        entry.Zdo.GetPosition(),
        _railPoseEvaluators);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private void HandleRailCarPinConfigChanged(object sender, EventArgs e)
  {
    if (!hasInitialized || !isActiveAndEnabled) return;
    StartVehiclePinSync();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private void OnMapReady()
  {
    if (ZNet.instance == null || Minimap.instance == null) return;
    ZdoWatchController.Instance.GetAllZdoIdGuids();
    // clear everything first
    StopAllCoroutines();
    ClearAllVehiclePins();
    _vehiclePins.Clear();

    StartDynamicSpawnPinSync();
    StartVehiclePinSync();
    StartRefreshAllVehicleZDos();

    hasInitialized = true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  public void StartRefreshAllVehicleZDos()
  {
    zdoSyncCoroutine?.Start(RefreshAllVehicleZDOs());
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  public void StartVehiclePinSync()
  {
    refreshVehiclePinsRoutine?.Start(RefreshVehiclePins());
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  public void StartDynamicSpawnPinSync()
  {
    refreshDynamicSpawnPinRoutine?.Start(RefreshDynamicSpawnPin());
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private bool IsVehiclePinVisible(ZDO zdo, Vector3 point)
  {
    var prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(zdo.GetPrefab()) : null;
    var isRailVehicle = MapPinSyncCore.IsRailVehiclePrefab(prefab != null ? prefab.name : null);
    var showRailCarsOnMap = RailConfig.ShowRailCarsOnMap?.Value ?? true;
    var hasPlayer = Player.m_localPlayer != null;
    var playerPosition = hasPlayer ? Player.m_localPlayer.transform.position : Vector3.zero;
    return MapPinSyncCore.ShouldShowVehiclePin(
      isRailVehicle,
      showRailCarsOnMap,
      MinimapConfig.ShowAllVehiclesOnMap.Value,
      hasPlayer,
      playerPosition,
      point,
      MinimapConfig.VisibleVehicleRadius.Value);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private void ClearSpawnPin(Minimap.PinData? pinData)
  {
    if (pinData != null) Minimap.instance.RemovePin(pinData);

    cachedLastBedPinData = null;
    cachedLastBedVector = null;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private IEnumerator UpdatePlayerSpawnPin()
  {
    // Defensive: Always check singletons before each access (coroutines can yield, and Unity objects can become null between frames)
    if (Minimap.instance == null) yield break;
    if (PlayerSpawnController.Instance == null) yield break;

    // Attempt to get the player spawn ZDO if not cached
    if (cachedPlayerSpawnZdo == null)
      yield return PlayerSpawnController.Instance.FindDynamicZdo(
        LocationVariation.Spawn,
        data => { cachedPlayerSpawnZdo = data; });

    // Re-check: Did we get a valid ZDO?
    if (cachedPlayerSpawnZdo == null)
    {
      ClearSpawnPin(cachedLastBedPinData);
      yield break;
    }

    // Defensive: Ensure Minimap and m_pins are still valid
    if (Minimap.instance == null || Minimap.instance.m_pins == null)
    {
      ClearSpawnPin(cachedLastBedPinData);
      yield break;
    }

    // Defensive: Check if Player.m_localPlayer is valid
    if (Player.m_localPlayer == null)
    {
      ClearSpawnPin(cachedLastBedPinData);
      yield break;
    }

    var nextPosition = cachedPlayerSpawnZdo.GetPosition();

    // Remove previous pin if moved
    if (cachedLastBedVector != nextPosition)
      ClearSpawnPin(cachedLastBedPinData);

    // Only add if pin does not exist
    if (Minimap.instance.m_pins.Contains(cachedLastBedPinData))
      yield break;

    // Add new pin, but check AddPin didn't return null
    var newPin = Minimap.instance.AddPin(
      nextPosition,
      Minimap.PinType.Bed,
      "Spawn",
      false, false,
      Player.m_localPlayer.GetOwner());

    if (newPin == null)
    {
      Debug.LogWarning("[MapPinSync] Failed to add spawn pin: AddPin returned null.");
      yield break;
    }

    cachedLastBedPinData = newPin;
    cachedLastBedVector = nextPosition;
  }


  private readonly WaitForSeconds oneSecondWait = new(1f);

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private MapPinSyncPrecondition EvaluateSyncPreconditions(out YieldInstruction waitInstruction)
  {
    waitInstruction = oneSecondWait;
    var hasZNet = ZNet.instance != null;
    return MapPinSyncCore.EvaluateSyncPreconditions(
      hasZNet,
      hasZNet && ZNet.instance.IsServer(),
      hasZNet && ZNet.instance.IsDedicated(),
      Player.m_localPlayer != null);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  public IEnumerator RefreshDynamicSpawnPin()
  {
    while (isActiveAndEnabled)
    {
      var preconditionState = EvaluateSyncPreconditions(out var waitInstruction);
      if (preconditionState == MapPinSyncPrecondition.Stop) yield break;
      if (preconditionState == MapPinSyncPrecondition.Wait)
      {
        yield return waitInstruction;
        continue;
      }

      yield return UpdatePlayerSpawnPin();
      yield return new WaitForSeconds(
        MapPinSyncCore.ComputeBedSyncInterval(MinimapConfig.BedPinSyncInterval.Value));
    }
  }


  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  public IEnumerator RefreshAllVehicleZDOs()
  {
    while (isActiveAndEnabled)
    {
      var preconditionState = EvaluateSyncPreconditions(out var waitInstruction);
      if (preconditionState == MapPinSyncPrecondition.Stop) yield break;
      if (preconditionState == MapPinSyncPrecondition.Wait)
      {
        yield return waitInstruction;
        continue;
      }

      // heavy call but needed for all vehicles to be searchable on the map.
      ZdoWatchController.Instance.RequestAllPersistentZdosFromServer();
      yield return new WaitForSeconds(30f);
    }
  }

  private static Sprite? _vehicleLandMapSprite;
  private static Sprite? _vehicleWaterMapSprite;
  private static Sprite? _vehicleAirMapSprite;
  private static Sprite? _vehicleRailMapSprite;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  public static void LoadSprites()
  {
    try
    {
      _vehicleLandMapSprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.LandVehicle);
      _vehicleWaterMapSprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.WaterVehicle);
      _vehicleAirMapSprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.AirVehicle);
      _vehicleRailMapSprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.RailVehicle);
    }
    catch (Exception ex)
    {
      Debug.LogError($"Error loading vehicle map sprites: {ex}");
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private static Sprite? GetVehicleMapSprite(ZDO zdo)
  {
    var prefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
    if (prefab == null) return null;
    var isWaterVehicle = prefab.name.StartsWith(PrefabNames.WaterVehicleShip);
    var isAirVehicle = PropulsionConfig.AllowFlight.Value &&
                       (isWaterVehicle || prefab.name.StartsWith(PrefabNames.AirVehicle)) &&
                       zdo.GetFloat(VehicleZdoVars.VehicleTargetHeight) > 5f;
    var isRailVehicle = MapPinSyncCore.IsRailVehiclePrefab(prefab.name);
    var isLandVehicle = prefab.name.StartsWith(PrefabNames.LandVehicle);

    if (isLandVehicle) return _vehicleLandMapSprite;
    if (isAirVehicle) return _vehicleAirMapSprite;
    if (isWaterVehicle) return _vehicleWaterMapSprite;
    if (isRailVehicle) return _vehicleRailMapSprite;

    return null;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private Vector3 ResolveVehiclePinPosition(ZDO zdo, bool isRailVehicle, out string rawCarId)
  {
    rawCarId = string.Empty;
    var fallbackPosition = zdo.GetPosition();
    if (!isRailVehicle) return fallbackPosition;

    rawCarId = zdo.GetString(RailZdoVars.RailCarId, string.Empty);
    var controller = RailNetworkController.Instance;
    if (controller == null || ZNet.instance == null) return fallbackPosition;

    return MapPinSyncCore.ResolveRailVehiclePinPosition(
      controller.Simulation,
      rawCarId,
      zdo.m_uid.UserID,
      zdo.m_uid.ID,
      ZNet.instance.GetTime().Ticks,
      fallbackPosition,
      _railPoseEvaluators);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private void UpdateVehiclePins()
  {
    if (Minimap.instance == null) return;
    if (Minimap.instance.m_pins == null) return;
    if (ZdoWatchController.Instance == null) return;
    if (ZNetScene.instance == null) return;
    if (ZDOMan.instance == null) return;

    var guids = ZdoWatchController.Instance.GetAllZdoIdGuids();

    // Build vehicle ZDO list without extra ToHashSet allocation on a LINQ chain
    var vehicleZdos = new HashSet<ZDO>();
    foreach (var pair in guids)
    {
      var zdoId = pair.Value;
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo == null) continue;
      var prefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
      if (prefab != null && PrefabNames.IsVehicle(prefab.name))
        vehicleZdos.Add(zdo);
    }

    // Build an O(1) lookup from position -> pin to avoid O(n) List.Find per vehicle pin
    var pinsByPos = new Dictionary<Vector3, Minimap.PinData>(Minimap.instance.m_pins.Count);
    foreach (var pin in Minimap.instance.m_pins)
      pinsByPos[pin.m_pos] = pin;

    var pinZdosToSkip = new HashSet<ZDO>();

    // Update existing pins
    var keysToUpdate = new List<(Vector3 oldKey, Vector3 newKey, CustomPinZdoData data)>();
    foreach (var vehiclePin in _vehiclePins)
    {
      if (!pinsByPos.TryGetValue(vehiclePin.Key, out var getPin)) continue;

      var zdoPosition = vehiclePin.Value.zdo.GetPosition();
      getPin.m_pos = zdoPosition;
      var isVisible = IsVehiclePinVisible(vehiclePin.Value.zdo, zdoPosition);

      if (!vehiclePin.Key.Equals(zdoPosition))
        keysToUpdate.Add((vehiclePin.Key, zdoPosition, vehiclePin.Value));

      if (isVisible || vehiclePin.Key.Equals(zdoPosition))
        pinZdosToSkip.Add(vehiclePin.Value.zdo);
    }

    // Apply key updates outside enumeration
    foreach (var (oldKey, newKey, data) in keysToUpdate)
    {
      _vehiclePins.Remove(oldKey);
      if (IsVehiclePinVisible(data.zdo, newKey))
        _vehiclePins[newKey] = data;
    }

    // Add new pins for ZDOs not already processed
    foreach (var zdo in vehicleZdos)
    {
      if (pinZdosToSkip.Contains(zdo)) continue;

      var prefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
      var isRailVehicle = MapPinSyncCore.IsRailVehiclePrefab(prefab != null ? prefab.name : null);
      var position = ResolveVehiclePinPosition(zdo, isRailVehicle, out var rawCarId);
      var isVisible = IsVehiclePinVisible(zdo, position);
      if (isVisible)
      {
        var zdoOwner = zdo.GetOwner();
        var zdoVehicleName = zdo.GetString(VehicleCustomConfig.Key_VehicleName, "Unnamed");

        var pinLabel = $"V:{zdoVehicleName}";
        var pinData = Minimap.instance.AddPin(position,
          Minimap.PinType.Icon4,
          pinLabel, false, false, zdoOwner);

        var vehicleSprite = GetVehicleMapSprite(zdo);
        if (vehicleSprite != null && pinData != null) pinData.m_icon = vehicleSprite;

        if (pinData != null)
        {
          _vehiclePins[position] = new CustomPinZdoData
            { pinData = pinData, zdo = zdo };

          if (isRailVehicle)
          {
            _railVehiclePins.Add(new RailVehiclePinTrack
            {
              PinData = pinData,
              Zdo = zdo,
              RawCarId = rawCarId
            });
          }
        }
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  public IEnumerator RefreshVehiclePins()
  {
    while (isActiveAndEnabled)
    {
      var preconditionState = EvaluateSyncPreconditions(out var waitInstruction);
      if (preconditionState == MapPinSyncPrecondition.Stop) yield break;
      if (preconditionState == MapPinSyncPrecondition.Wait)
      {
        yield return waitInstruction;
        continue;
      }

      // Clear existing pins from both dictionaries
      ClearAllVehiclePins();

      // Yield a frame between clear and rebuild to spread cost
      yield return null;

      // Regenerate all pins
      UpdateVehiclePins();

      yield return new WaitForSeconds(
        MapPinSyncCore.ComputeVehicleSyncInterval(MinimapConfig.VehiclePinSyncInterval.Value));
    }
  }

  /// <summary>
  /// This will attempt to clean pins on a rapid reload so there are no null references.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/ZDO integration adapter; precondition, visibility, and interval logic are tested via MapPinSyncCore.")]
  private void ClearAllVehiclePins()
  {
    if (Minimap.instance == null) return;
    if (Minimap.instance.m_pins == null) return;
    // Remove each pin in _vehiclePins from m_locationPins
    foreach (var vehiclePin in _vehiclePins.Where(vehiclePin =>
               Minimap.instance.m_pins.Contains(vehiclePin.Value.pinData)))
      Minimap.instance.RemovePin(vehiclePin.Value.pinData);

    // Clear the local _vehiclePins dictionary
    _vehiclePins.Clear();
    _railVehiclePins.Clear();
  }
}