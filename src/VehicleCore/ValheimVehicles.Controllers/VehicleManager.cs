#region

  using System;
  using System.Collections;
  using System.Collections.Generic;
  using System.Diagnostics.CodeAnalysis;
  using Jotunn.Managers;
  using Registry;
  using UnityEngine;
  using ValheimVehicles.BepInExConfig;
  using ValheimVehicles.Constants;
  using ValheimVehicles.Controllers;
  using ValheimVehicles.Enums;
  using ValheimVehicles.Helpers;
  using ValheimVehicles.Interfaces;
  using ValheimVehicles.Prefabs;
  using ValheimVehicles.Services;
  using ValheimVehicles.Shared.Constants;
  using ValheimVehicles.SharedScripts;
  using ValheimVehicles.SharedScripts.Enums;
  using ValheimVehicles.SharedScripts.Helpers;
  using Zolantris.ModUtils;
  using Zolantris.ModUtils.Power;
  using static ValheimVehicles.BepInExConfig.PrefabConfig;
  using Logger = Jotunn.Logger;

#endregion

  namespace ValheimVehicles.Components;

  /// <summary>
  /// The main initializer for all vehicle components and a way to access all properties of the vehicle.
  /// </summary>
  ///
  public class VehicleManager : MonoBehaviour, IVehicleBaseProperties, IVehicleSharedProperties, IVehicleConfig
  {
    public GameObject RudderObject { get; set; }
    public const float MinimumRigibodyMass = 1000;

    // controller used to disable some behaviors when copying the vehicle to prevent spawning the base prefab piece.
    public static bool CanInitHullPiece = true;

    private int _persistentZdoId;
    public int PersistentZdoId => GetPersistentID();

    public IPowerConsumerHandle? PowerConsumerData { get; set; }

    // The rudder force multiplier applied to the ship speed
    private float _rudderForce = 1f;

    public VehicleCustomConfig Config => VehicleConfigSync.Config;

    public GameObject GhostContainer()
    {
      return TransformUtils.GetOrFindObj(_ghostContainer, gameObject,
        PrefabNames.GhostContainer);
    }


    public VehicleVariant vehicleVariant = VehicleVariant.All;

    public GameObject PiecesContainer()
    {
      return TransformUtils.GetOrFindObj(_piecesContainer,
        transform.parent.gameObject,
        PrefabNames.VehiclePiecesContainer);
    }

    public static readonly Dictionary<int, VehicleManager> VehicleInstances = new();

    private GameObject _piecesContainer;
    private GameObject _ghostContainer;
    private ImpactEffect _impactEffect;
    public float TargetHeight => MovementController?.TargetHeight ?? 0f;
    private bool m_isLandVehicle = false;
    public bool IsLandVehicle => m_isLandVehicle;
    private bool m_isRailVehicle = false;
    public bool IsRailVehicle => m_isRailVehicle;
    public bool isCreative;

    private BoxCollider m_floatCollider;
    private BoxCollider m_onboardCollider;

    public static VehicleManager? GetVehicle(int persistentId)
    {
      if (persistentId != 0 && VehicleInstances.TryGetValue(persistentId, out var vehicle))
      {
        return vehicle;
      }
      return null;
    }

    public BoxCollider? FloatCollider
    {
      get => m_floatCollider;
      set => m_floatCollider = value;
    }

    public BoxCollider? OnboardCollider
    {
      get => m_onboardCollider;
      set => m_onboardCollider = value;
    }

    public bool HasVehicleDebugger = false;
    private CoroutineHandle? _validateVehicleCoroutineInstance;
    private CoroutineHandle? _syncVehicleDataInstance;

    public void SetCreativeMode(bool val)
    {
      isCreative = val;
      if (MovementController != null)
        MovementController.UpdateShipCreativeModeRotation();
      UpdateShipEffects();
    }

    /// <summary>
    /// TODO this might need a RPC method if the commitConfigChange is not working
    /// </summary>
    public void SetDockedMode(ZDOID controllingZdoId)
    {
      var updated = new VehicleCustomConfig();
      updated.ApplyFrom(Config);
      updated.DockZdoId = controllingZdoId;

      VehicleConfigSync.CommitConfigChange(updated);
    }

    public bool IsDocked()
    {
      if (DockController != null && DockController.IsDockingOrDocked) return true;
      if (VehicleParent != null) return true;
      if (Config.DockZdoId == ZDOID.None) return false;
      var zdo = ZDOMan.instance.GetZDO(Config.DockZdoId);
      if (zdo == null || !zdo.IsValid()) return false;
      var activeInstance = ZNetScene.instance.FindInstance(zdo);
      if (activeInstance == null) return false;
      return true;
    }

    private VehicleDockController? _dockController;

    public VehicleDockController? DockController =>
      _dockController != null ? _dockController : (_dockController = GetComponent<VehicleDockController>());

    public VehicleDockController GetOrAddDockController()
    {
      if (_dockController == null)
      {
        _dockController = GetComponent<VehicleDockController>();
        if (_dockController == null)
        {
          _dockController = gameObject.AddComponent<VehicleDockController>();
        }
      }

      _dockController.Manager = this;
      _dockController.EnsureRestoredFromZdo();
      return _dockController;
    }

    public void InitializeDockController()
    {
      GetOrAddDockController();
    }


    public GameObject? ShipEffectsObj;
    public VehicleShipEffects? ShipEffects;

    public static bool IsBallastCapable(VehicleVariant variant)
    {
      return Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.IsBallastEnabled && variant == VehicleVariant.All || variant == VehicleVariant.Sub || variant == VehicleVariant.Water;
    }

    public static bool IsFlightCapable(VehicleVariant variant)
    {
      return PropulsionConfig.AllowFlight.Value && variant == VehicleVariant.All || variant == VehicleVariant.Air || variant == VehicleVariant.Water;
    }

  #region IVehicleSharedProperties

    // setters are added here for VehicleManager only
    public bool IsInitialized { get; private set; }
    public bool IsDestroying { get; private set; }
    public bool IsControllerValid { get; private set; }

    public VehicleManager? VehicleParent;
    public int ParentManagerId = 0;

    // 1:many
    public static Dictionary<int, HashSet<int>> VehicleParentToChildrenMap = new();
    // 1:1
    public static Dictionary<int, int> VehicleChildToParentMap = new();

    public static void AddVehicleChildToParentMap(int childManagerId, int parentManagerId)
    {
      if (childManagerId == 0 || parentManagerId == 0 || childManagerId == parentManagerId) return;

      if (!VehicleParentToChildrenMap.TryGetValue(parentManagerId, out var childrenIds))
      {
        VehicleParentToChildrenMap[parentManagerId] = new HashSet<int> { childManagerId };
      }
      else
      {
        childrenIds.Add(childManagerId);
      }

      // 1:1 always.
      VehicleChildToParentMap[childManagerId] = parentManagerId;
    }

    public static void RemoveVehicleChildToParentMap(int childManagerId, int parentManagerId)
    {
      if (VehicleParentToChildrenMap.TryGetValue(parentManagerId, out var childrenIds))
      {
        childrenIds.Remove(childManagerId);
        if (childrenIds.Count == 0)
        {
          VehicleParentToChildrenMap.Remove(parentManagerId);
        }
      }
      VehicleChildToParentMap.Remove(childManagerId);
    }

    public static void AddVehicleParent(VehicleManager parentManager, VehicleManager childManager)
    {
      if (parentManager == null || childManager == null) return;
      if (parentManager.PiecesController == null || childManager.PiecesController == null) return;

      var childZdo = childManager.m_nview != null && childManager.m_nview.IsValid()
        ? childManager.m_nview.GetZDO()
        : null;

      var parentId = parentManager.PersistentZdoId;
      if (parentId == 0 && childZdo != null)
      {
        parentId = childZdo.GetInt(VehicleZdoVars.MBParentId, 0);
      }

      if (parentId == 0)
      {
        return;
      }

      // Persist MBParentId directly on the child vehicle ZDO instead of calling AddNewPiece,
      // which would reparent nested land vehicles under the parent's PiecesController and
      // conflict with world-space FrozenRigidbodySync / parent piece-destruction routines.
      if (childZdo != null && childZdo.IsOwner())
      {
        childZdo.Set(VehicleZdoVars.MBParentId, parentId);
      }

      AddVehicleChildToParentMap(childManager.PersistentZdoId, parentId);

      childManager.VehicleParent = parentManager;
      childManager.ParentManagerId = parentId;

      if (childManager.MovementController != null)
      {
        childManager.MovementController.TryAddOrRemoveFrozenSync();
      }

      var childClamp = childManager.PiecesController.PrimaryDockClamp;
      var parentClamp = parentManager.PiecesController.PrimaryDockClamp;
      if (childClamp != null && parentClamp != null)
      {
        Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Current.AddDockPoint(
          childClamp,
          parentClamp);
      }
    }

    public static void RemoveVehicleParent(VehicleManager childManager)
    {
      if (childManager == null || childManager.MovementController == null || childManager.PiecesController == null) return;
      var childZdo = childManager.m_nview != null ? childManager.m_nview.GetZDO() : null;
      if (childZdo == null && childManager.VehicleParent == null && childManager.ParentManagerId == 0) return;
      var parentId = childZdo != null
        ? childZdo.GetInt(VehicleZdoVars.MBParentId, childManager.ParentManagerId)
        : childManager.ParentManagerId;

      if (childZdo != null)
      {
        VehiclePiecesController.RemoveVehicleDataFromZdo(childZdo);
      }

      RemoveVehicleChildToParentMap(childManager.PersistentZdoId, parentId);

      childManager.ParentManagerId = 0;
      childManager.MovementController.m_frozenSync = null;
      childManager.VehicleParent = null;

      childManager.MovementController.isWaitingForParentVehicleToBeReady = false;
      childManager.MovementController.TryAddOrRemoveFrozenSync();

      var childClamp = childManager.PiecesController.PrimaryDockClamp;
      if (childClamp != null)
      {
        Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Current.RemoveAllRopes(childClamp);
      }

      if (childZdo != null && childManager._vehicleConfigSync != null)
      {
        childManager._vehicleConfigSync.Save(childZdo);
      }
    }

    public VehicleMovementController? MovementController { get; set; }

    private VehicleConfigSyncComponent _vehicleConfigSync = null!;
    private bool _hasInitPrefabSync = false;

    public VehicleConfigSyncComponent VehicleConfigSync
    {
      get => this.GetOrCache(ref _vehicleConfigSync, ref _hasInitPrefabSync);
      set => _vehicleConfigSync = value;
    }

    public VehicleOnboardController? OnboardController { get; set; }
    public global::Zolantris.ModUtils.Interfaces.ILandVehicleController? LandMovementController { get; set; }

    public VehicleManager Manager
    {
      get => this;
      set
      {
        // do nothing
      }
    }

  #endregion

    public VehiclePiecesController? PiecesController { get; set; }

    public ZNetView m_nview { get; set; }
    public ZDO? m_zdo
    {
      get;
      set;
    }

    public Transform vehicleMovementTransform;
    public Transform vehicleMovementCollidersTransform;

    public VehicleDebugHelpers? VehicleDebugHelpersInstance { get; private set; }

    public VehicleManager Instance => this;

    private GameObject? _vehiclePiecesContainerInstance;
    private GUIStyle myButtonStyle;

    public Transform m_controlGuiPos { get; set; }

    public Transform ControlGuiPosition
    {
      get => m_controlGuiPos;
      set => m_controlGuiPos = value;
    }

    public int vehicleConvexHullDataVersionHash = 0;

    public bool IsConvexHullInitialized()
    {
      return vehicleConvexHullDataVersionHash != 0;
    }

    public void SetVehicleMode(VehicleBuildMode val)
    {
      // this should handle the value being updated regardless if SP, LAN host, dedicated.
      _vehicleConfigSync.Request_SyncBuildMode(val);
      // if (m_zdo == null || !m_zdo.IsValid()) return;
      // if (!m_zdo.IsOwner()) m_zdo.TryClaimOwnership();
      //
      // if (val != "build" && val != "readonly")
      // {
      //   LoggerProvider.LogError($"Invalid vehicle build mode. Got {val} expected 'build'|'readonly'");
      //   return;
      // }
      //
      // m_zdo.Set(VehicleZdoVars.VehicleBuildMode, val);
      //
      // _vehicleConfigSync.Config.VehicleBuildMode = val;
    }

    public Rigidbody? MovementControllerRigidbody => MovementController?.m_body;

    public static GameObject GetVehicleMovingPiecesObj(Transform prefabRoot)
    {
      var obj = prefabRoot.Find("vehicle_moving_pieces");
      return obj.gameObject;
    }

    public static GameObject GetVehiclePiecesObj(Transform prefabRoot)
    {
      var obj = prefabRoot.Find("vehicle_ship_pieces");
      return obj.gameObject;
    }

    public static Transform GetVehicleMovementCollidersTransform(
      Transform prefabRoot)
    {
      return prefabRoot.Find("vehicle_movement/colliders");
    }


    public static Transform GetVehicleMovementTransform(Transform prefabRoot)
    {
      return prefabRoot.Find("vehicle_movement");
    }

    public void UpdateIsControllerValid()
    {
      var isValid = isActiveAndEnabled && !IsDestroying &&
                    IsInitialized && !IsDestroying &&
                    PiecesController != null &&
                    MovementController != null &&
                    OnboardController != null &&
                    VehicleConfigSync != null;

      if (IsLandVehicle && LandMovementController == null)
      {
        isValid = false;
      }

      IsControllerValid = isValid;
    }

    public static Transform GetVehicleMovementDamageColliders(
      Transform prefabRoot)
    {
      return prefabRoot.Find("vehicle_movement/damage_colliders");
    }

    public static void OnAllowFlight(object sender, EventArgs eventArgs)
    {
      foreach (var vehicle in VehicleInstances)
        vehicle.Value?.MovementController?.OnFlightChangePolling();
    }


    private static void UpdateShipSounds(VehicleManager vehicleManager)
    {
      if (vehicleManager == null) return;
      if (vehicleManager.ShipEffects == null) return;
      vehicleManager.ShipEffects.m_inWaterSoundRoot.SetActive(VehicleGlobalConfig.EnableShipInWaterSounds.Value);
      vehicleManager.ShipEffects.m_wakeSoundRoot.SetActive(VehicleGlobalConfig.EnableShipWakeSounds.Value);
      vehicleManager.ShipEffects.m_sailSound.gameObject.SetActive(VehicleGlobalConfig.EnableShipSailSounds.Value);
    }

    private static void UpdateAllShipSounds()
    {
      foreach (var vehicleShip in VehicleInstances)
        UpdateShipSounds(vehicleShip.Value);
    }

    public static void UpdateAllLandMovementControllers()
    {
      foreach (var instance in VehicleInstances.Values)
      {
        instance.UpdateLandMovementControllerProperties();
      }
    }

    public static void UpdateAllShipSounds(object sender, EventArgs eventArgs)
    {
      UpdateAllShipSounds();
    }

    /// <summary>
    /// For Hiding the ghost container after the vehicle has initialized.
    /// </summary>
    public void HideGhostContainer()
    {
      var ghostContainer = GhostContainer();
      if (ghostContainer == null) return;
      ghostContainer.SetActive(false);
    }

    /// <summary>
    /// Unloads the Boat Pieces properly
    /// </summary>
    ///
    /// <description>calling cleanup must be done before Unity starts garbage collecting otherwise positions, ZNetViews and other items may be destroyed</description>
    /// 
    public void UnloadAndDestroyPieceContainer()
    {
      if (_vehiclePiecesContainerInstance == null) return;
      if (PiecesController != null)
      {
        PiecesController.CleanUp();
        PiecesController = null;

        if (_vehiclePiecesContainerInstance != null)
        {
          Destroy(_vehiclePiecesContainerInstance);
          _vehiclePiecesContainerInstance = null;
        }
      }
    }

    private void OnDisable()
    {
      _validateVehicleCoroutineInstance?.Stop();
      _syncVehicleDataInstance?.Stop();

      if (PersistentZdoId != 0 && VehicleInstances.ContainsKey(PersistentZdoId))
        VehicleInstances.Remove(PersistentZdoId);

      UpdateIsControllerValid();

      IsControllerValid = false;
    }

    public void OnDestroy()
    {
      IsDestroying = true;
      UnloadAndDestroyPieceContainer();

      if (PersistentZdoId != 0 && VehicleInstances.ContainsKey(PersistentZdoId))
        VehicleInstances.Remove(PersistentZdoId);

      if (MovementController && MovementController != null)
        Destroy(MovementController.gameObject);
    }

    // updates the vehicle water effects if flying/not flying
    public void UpdateShipEffects()
    {
      if (ShipEffectsObj == null) return;
      ShipEffectsObj.SetActive(!(TargetHeight > 0f || isCreative));
    }

    private int GetPersistentID()
    {
      return PersistentIdHelper.GetPersistentIdFrom(m_nview, ref _persistentZdoId);
    }

    public void OnVehicleConfigChange()
    {
      var shouldForceRebuild = false;
      if (LandMovementController != null)
      {
        if (MovementController != null)
        {
          LandMovementController.ForwardDirection = MovementController.ShipDirection;
        }
        LandMovementController.WheelBottomOffset = PhysicsConfig.VehicleLandTreadVerticalOffset.Value;

        if (!Mathf.Approximately(LandMovementController.TreadWidthXScale, Config.TreadScaleX) || !Mathf.Approximately(LandMovementController.MaxTreadLength, Config.TreadLength) || !Mathf.Approximately(LandMovementController.MaxTreadWidth, Config.TreadDistance))
        {
          shouldForceRebuild = true;
          LandMovementController.TreadWidthXScale = Config.TreadScaleX;
          LandMovementController.MaxTreadLength = Config.TreadLength;
          LandMovementController.MaxTreadWidth = Config.TreadDistance;
        }
      }

      // other config here.

      if (Config.HasCustomFloatationHeight && FloatCollider != null)
      {
        if (FloatCollider.transform.localPosition.y != Config.CustomFloatationHeight)
        {
          shouldForceRebuild = true;
          var newPosition = FloatCollider.transform.localPosition;
          newPosition.y = Config.CustomFloatationHeight;

          // for updates floatcollider position.
          FloatCollider.transform.localPosition = newPosition;
        }
      }

      if (PiecesController != null && shouldForceRebuild)
      {
        PiecesController.ForceRebuildBounds();
      }
    }

    private void Awake()
    {
      if (ZNetView.m_forceDisableInit) return;
      m_nview = GetComponent<ZNetView>();
      GetPersistentID();

      // todo figure out why when setting this value on the prefab directly it is inaccurate.
      // has to set itself. Otherwise it is mismatched unless saved as a ZDO value.
      SetVehicleVariant(vehicleVariant);

      VehicleConfigSync = gameObject.GetOrAddComponent<VehicleConfigSyncComponent>();
      VehicleConfigSync.OnLoadSubscriptions += OnVehicleConfigChange;
      // this flag can be updated manually via VehicleCommands.
      HasVehicleDebugger = VehicleGuiMenuConfig.VehicleDebugMenuEnabled.Value;

      vehicleMovementCollidersTransform =
        GetVehicleMovementCollidersTransform(transform);
      vehicleMovementTransform = GetVehicleMovementTransform(transform);

      if (PersistentZdoId == 0)
        Logger.LogWarning("PersistewnZdoId, did not get a zdo from the NetView");

      if (VehicleInstances.ContainsKey(PersistentZdoId))
        Logger.LogDebug("VehicleShip somehow already registered this component");
      else
        VehicleInstances.Add(PersistentZdoId, this);

      if (!m_nview)
      {
        Logger.LogWarning("No NetView but tried to set it before");
        m_nview = GetComponent<ZNetView>();
      }

      if (m_nview)
      {
        m_zdo = m_nview.GetZDO();
      }

      vehicleMovementTransform = GetVehicleMovementTransform(transform);
    }

    private bool ShouldRunInitialization()
    {
      return !IsDestroying && MovementController == null || PiecesController == null ||
             OnboardController == null || VehicleConfigSync == null;
    }

    private bool TryGetControllersToBind([NotNullWhen(true)] out List<IVehicleSharedProperties>? controllersToBind)
    {
      var allControllers = new List<IVehicleSharedProperties?>
      {
        PiecesController,
        MovementController,
        OnboardController,
        VehicleConfigSync
      };

      controllersToBind = null;

      var validControllers = new List<IVehicleSharedProperties>();
      foreach (var controller in allControllers)
      {
        if (controller == null)
        {
          return false;
        }
        validControllers.Add(controller);
      }

      controllersToBind = validControllers;

      return true;
    }

    private List<IVehicleSharedProperties> GetControllersToBind()
    {
      var allControllers = new List<IVehicleSharedProperties>
      {
        PiecesController,
        MovementController,
        OnboardController,
        VehicleConfigSync
      };
      return allControllers;
    }

    public bool InitializeData()
    {
      if (!this.IsNetViewValid()) return false;
      Config.Load(m_nview.GetZDO(), Config);
      return true;
    }

    public void InitializeAllComponents()
    {
      try
      {
        if (!this.IsNetViewValid()) return;
        // must have latest data loaded into the Vehicle otherwise config can be inaccurate.
        if (!InitializeData()) return;

        // Restore persisted docking state and exact dock pose before instantiating pieces
        // or enabling physics so previously docked vehicles spawn directly in docked mode.
        InitializeDockController();

        InitializeVehiclePiecesController();
        InitializeMovementController();
        InitializeOnboardController();
        InitializeShipEffects();
        InitializeLandMovementController();
        InitializePowerConsumerData();

        if (PiecesController != null && MovementController != null)
        {
          PiecesController.m_syncRigidbody = MovementController.m_body;
        }

        if (!TryGetControllersToBind(out var controllersToBind))
        {
          LoggerProvider.LogError("Error while Initializing components. This likely means ValheimVehicles Mod is broken for this Vehicle Type.");
          return;
        }

        BindAllControllersAndData(controllersToBind);

        if (!IsInitialized) return;

        _dockController?.ApplyRestoredDockPoseAndSafety();

        // For starting the vehicle pieces.
        if (PiecesController != null)
        {
          PiecesController.InitFromShip();
          InitStarterPiece();
        }
        else
        {
          Logger.LogError(
            "InitializeAllComponents somehow failed, PiecesController does not exist");
        }
      }
      catch (Exception e)
      {
        IsInitialized = false;
        LoggerProvider.LogError($"Error initializing VehicleManager: {e}");
      }
    }

    public void BindAllControllersAndData(List<IVehicleSharedProperties> controllersToBind)
    {
      // todo get vehicle variant from config before running this so init is not wrong.
      // does not affect any prefabs with hardcoded variants.
      if (!VehicleSharedPropertiesUtils.BindAllControllers(this, controllersToBind, vehicleVariant))
      {
        IsInitialized = false;
        return;
      }

      RebindAllComponents();
      IsDestroying = false;
      IsInitialized = true;
    }

    /// <summary>
    /// TODO might use this instead of getter/setters from VehicleShip shared instance.
    /// </summary>
    public void RebindAllComponents()
    {
      // Init colliders
      if (PiecesController != null)
      {
        FloatCollider = PiecesController.FloatCollider;
        OnboardCollider = PiecesController.OnboardCollider;
      }

      if (MovementController != null && FloatCollider != null)
        MovementController.m_floatcollider = FloatCollider;
    }

    public void InitializeMovementController()
    {
      if (MovementController == null)
      {
        var movementController = GetComponent<VehicleMovementController>();
        if (movementController == null)
          movementController =
            gameObject.AddComponent<VehicleMovementController>();
        MovementController = movementController;
      }

      if (MovementController != null && PiecesController != null)
      {
        MovementController.UpdateAnchorCapabilities();
      }
    }

    public void InitializeShipEffects()
    {
      if (ShipEffectsObj == null)
      {
        ShipEffects = GetComponent<VehicleShipEffects>();
        if (ShipEffects != null) ShipEffectsObj = ShipEffects.gameObject;
      }
    }

    /// <summary>
    /// @Requires MovementController
    /// </summary>
    public void InitializeOnboardController()
    {
      if (PiecesController == null)
      {
        Logger.LogError(
          $"PiecesController {PiecesController} not initialized. We cannot initialize OnboardController without it. The mod is likely unstable. Report this bug.");
        return;
      }

      OnboardController = PiecesController.OnboardCollider
        .gameObject
        .AddComponent<VehicleOnboardController>();
      OnboardController.Manager = this;
    }

    public void UpdateLandMovementControllerProperties(bool shouldSkipLoad = false)
    {
      if (!IsLandVehicle || MovementController == null || LandMovementController == null) return;
      global::Zolantris.ModUtils.Interfaces.LandVehicleServiceRegistry.Current.EnsureFallbackPrefabs(
        LoadValheimVehicleAssets.TankTreadsSingle,
        LoadValheimVehicleAssets.WheelSingle);

      // very important to add these. We always need a base of 30.
      var additionalTurnRate = Mathf.Lerp(40f, 110f, Mathf.Clamp01(PropulsionConfig.VehicleLandTurnSpeed.Value));

      LandMovementController.MaxNeutralTurnRate = additionalTurnRate;
      LandMovementController.MaxMovingTurnRate = additionalTurnRate / 2f;

      // sync's forward dir.
      LandMovementController.ForwardDirection = MovementController.ShipDirection;

      // protect against infinity loads.
      if (!shouldSkipLoad)
      {
        // config controlled. We must skip the load event otherwise this will infinity loop.
        VehicleConfigSync.Load(null, true);
      }

      // todo move to config control
      LandMovementController.WheelBottomOffset = PhysicsConfig.VehicleLandTreadVerticalOffset.Value;
    }

    public void InitializePowerConsumerData()
    {
      if (!IsLandVehicle) return;
      this.WaitForZNetView(netView =>
      {
        PowerConsumerData = PowerConsumerHookRegistry.CreateConsumerHandle(netView.GetZDO());
      });
    }

    public float GetLandVehicleInternalEitrCapacity()
    {
      return VehiclePowerConfigBridge.InternalEitrCapacity;
    }

    public float GetLandVehicleInternalEitr()
    {
      if (m_nview == null || !m_nview.IsValid()) return 0f;
      var zdo = m_nview.GetZDO();
      if (zdo == null) return 0f;
      var capacity = GetLandVehicleInternalEitrCapacity();
      return Mathf.Clamp(zdo.GetFloat(PowerZdoVars.PowerSystem_Energy, 0f), 0f, capacity);
    }

    public void SetLandVehicleInternalEitr(float energy)
    {
      if (m_nview == null || !m_nview.IsValid() || !m_nview.IsOwner()) return;
      var zdo = m_nview.GetZDO();
      if (zdo == null) return;
      var capacity = GetLandVehicleInternalEitrCapacity();
      var clamped = Mathf.Clamp(energy, 0f, capacity);
      ValheimExtensions.SetDelta(zdo, PowerZdoVars.PowerSystem_Energy, clamped);
      ValheimExtensions.SetDelta(zdo, PowerZdoVars.PowerSystem_EnergyCapacity, capacity);
    }

    public void GetOnboardPowerStorageTotals(out float totalEnergy, out float totalCapacity)
    {
      totalEnergy = 0f;
      totalCapacity = 0f;
      if (!PowerServiceRegistry.IsPowerSystemActive) return;
      var vehicleId = PersistentZdoId;
      if (vehicleId == 0) return;

      PowerServiceRegistry.Current.GetVehicleOnboardStorageTotals(vehicleId, out totalEnergy, out totalCapacity);
    }

    public void ConsumeOnboardPowerStorageEnergy(float amount)
    {
      if (amount <= 0f || !PowerServiceRegistry.IsPowerSystemActive) return;
      var vehicleId = PersistentZdoId;
      if (vehicleId == 0) return;

      PowerServiceRegistry.Current.ConsumeVehicleOnboardStorageEnergy(vehicleId, amount);
    }

    public float ChargeLandVehicleInternalEitrFromOnboardGenerators(float deltaTime)
    {
      if (!IsLandVehicle || deltaTime <= 0f || !PowerServiceRegistry.IsPowerSystemActive) return 0f;
      if (m_nview == null || !m_nview.IsValid() || !m_nview.IsOwner()) return 0f;

      var vehicleId = PersistentZdoId;
      if (vehicleId == 0) return 0f;

      var config = VehiclePowerConfigBridge.GetConfig();
      var capacity = Mathf.Max(0f, config.InternalEitrCapacity);
      var currentInternal = GetLandVehicleInternalEitr();
      if (currentInternal >= capacity - 0.0001f) return 0f;

      var missing = capacity - currentInternal;
      var totalTransferred = PowerServiceRegistry.Current.ChargeVehicleFromOnboardSources(
        vehicleId,
        deltaTime,
        missing,
        config.InternalChargeRatePerSecond);
      currentInternal = Mathf.Min(capacity, currentInternal + totalTransferred);

      // Also top up the vehicle's internal Eitr buffer from onboard PowerStorage pieces so the vehicle acts as a power demand.
      if (currentInternal < capacity - 0.0001f)
      {
        GetOnboardPowerStorageTotals(out var availableStorageEitr, out _);
        if (availableStorageEitr > 0f)
        {
          var transferredFromStorage = LandVehiclePowerModel.ChargeInternalEitr(
            currentInternal,
            capacity,
            availableStorageEitr,
            deltaTime,
            in config,
            out var updatedInternal);

          if (transferredFromStorage > 0f)
          {
            ConsumeOnboardPowerStorageEnergy(transferredFromStorage);
            currentInternal = updatedInternal;
            totalTransferred += transferredFromStorage;
          }
        }
      }

      if (totalTransferred > 0f)
      {
        SetLandVehicleInternalEitr(currentInternal);
      }

      return totalTransferred;
    }

    public string GetLandVehiclePowerHoverStatus()
    {
      var internalEitr = GetLandVehicleInternalEitr();
      var internalCap = GetLandVehicleInternalEitrCapacity();
      GetOnboardPowerStorageTotals(out var storageEitr, out var storageCap);
      return LandVehiclePowerModel.FormatHoverStatus(
        internalEitr,
        internalCap,
        storageEitr,
        storageCap,
        ModTranslations.Power_NetworkInfo_NetworkLowPower);
    }

    public string GetLandVehicleDrivingHudText(string? stateLabel = null)
    {
      var internalEitr = GetLandVehicleInternalEitr();
      var internalCap = GetLandVehicleInternalEitrCapacity();
      GetOnboardPowerStorageTotals(out var storageEitr, out var storageCap);
      return LandVehiclePowerModel.FormatDrivingHudText(
        internalEitr,
        internalCap,
        storageEitr,
        storageCap,
        stateLabel);
    }

    /// <summary>
    /// For land vehicles
    /// </summary>
    public void InitializeLandMovementController()
    {
      if (!IsLandVehicle) return;
      if (LandMovementController == null)
      {
        LandMovementController = global::Zolantris.ModUtils.Interfaces.LandVehicleServiceRegistry.Current
          .AttachOrGetController(gameObject, PiecesController);
      }

      if (LandMovementController == null)
      {
        Logger.LogError("Error initializing WheelController");
        return;
      }

      LandMovementController.InputTurnForce = 0;
      LandMovementController.InputMovement = 0;
      UpdateLandMovementControllerProperties();
    }

    public void Start()
    {
      if (HasVehicleDebugger && PiecesController) AddOrRemoveVehicleDebugger();

      // Required for vehicle to update well.
      SetVehicleVariant(vehicleVariant);

      UpdateShipSounds(this);
      UpdateShipEffects();
    }

    public void SetVehicleVariant(VehicleVariant variant)
    {
      vehicleVariant = variant;
      m_isLandVehicle = variant == VehicleVariant.Land;
      m_isRailVehicle = variant == VehicleVariant.Rail;
    }

    private IEnumerator ValidateVehicleCoroutineRoutine()
    {
      while (isActiveAndEnabled)
      {
        if (ShouldRunInitialization())
        {
          InitializeAllComponents();
          yield return null;
        }

        UpdateIsControllerValid();

        yield return new WaitForSeconds(0.1f);
        yield return new WaitForFixedUpdate();
      }

      IsControllerValid = false;
    }

    public static float VehiclePropertySyncInterval = 5f;

    private IEnumerator SyncVehiclePropertiesRoutine()
    {
      while (isActiveAndEnabled)
      {
        // make sure these syncs happen after the first fixed update.
        yield return new WaitForFixedUpdate();

        if (m_zdo == null || !m_zdo.IsValid())
        {
          continue;
        }

        // syncs a few keys
        vehicleConvexHullDataVersionHash = m_zdo.GetInt(VehicleZdoVars.VehicleConvexHullDataVersionHash, 0);

        // wait at end vs beginning to be more accurate first load.
        yield return new WaitForSeconds(VehiclePropertySyncInterval);
      }
    }

    public void OnEnable()
    {
      // OnEnable should always reset this value.
      IsDestroying = false;
      IsInitialized = false;

      _validateVehicleCoroutineInstance ??= new CoroutineHandle(this);
      _syncVehicleDataInstance ??= new CoroutineHandle(this);

      if (!this.IsNetViewValid(out var netView))
      {
        m_nview = GetComponent<ZNetView>();
        netView = m_nview;
      }

      if (m_nview)
      {
        m_zdo = m_nview.GetZDO();
      }

      GetPersistentID();

      if (PersistentZdoId != 0 && !VehicleInstances.ContainsKey(PersistentZdoId))
        VehicleInstances.Add(PersistentZdoId, this);

      PhysicUtils.IgnoreAllCollisionsBetweenChildren(transform);

      if (netView)
      {
        InitializeAllComponents();
      }

      if (HasVehicleDebugger && PiecesController != null)
        AddOrRemoveVehicleDebugger();

      _validateVehicleCoroutineInstance.Start(ValidateVehicleCoroutineRoutine());
      _syncVehicleDataInstance.Start(SyncVehiclePropertiesRoutine());
    }

    public void UpdateShipZdoPosition()
    {
      if (!(bool)m_nview || m_nview.GetZDO() == null || m_nview.m_ghost ||
          PiecesController == null ||
          !isActiveAndEnabled) return;
      var zdo = m_nview.GetZDO();

      zdo.SetPosition(PiecesController.m_localRigidbody.worldCenterOfMass);
    }

    private VehicleStarterPieceSpec GetStarterPieceSpec()
    {
      return VehicleStarterPieceCore.ResolveSpec(
        vehicleVariant,
        StartingPiece?.Value,
        LandVehicleStartingPiece?.Value,
        RailVehicleStartingPiece?.Value);
    }

    private GameObject? ResolveStarterPiecePrefab(VehicleStarterPieceSpec spec)
    {
      var prefab = PrefabManager.Instance.GetPrefab(spec.PrefabName);
      if (prefab != null) return prefab;

      LoggerProvider.LogError(
        $"Failed to find starter piece prefab '{spec.PrefabName}' for vehicle variant {vehicleVariant}; falling back to '{VehicleStarterPieceCore.FallbackStarterPrefabName}'.");
      return PrefabManager.Instance.GetPrefab(VehicleStarterPieceCore.FallbackStarterPrefabName);
    }

    /**
     * toggle VehicleShip ability to init pieces
     * todo swap out prefab for a prefab type check similar to vehicle storage api.
     */
    public static VehicleManager? InitWithoutStarterPiece(Transform obj)
    {
      CanInitHullPiece = false;
      try
      {
        var shipPrefab =
          PrefabManager.Instance.GetPrefab(PrefabNames.WaterVehicleShip);
        var ship = Instantiate(shipPrefab, obj.position,
          obj.rotation, null);

        CanInitHullPiece = true;
        return ship.GetComponent<VehicleManager>();
      }
      catch
      {
        CanInitHullPiece = true;
      }

      return null;
    }

    private void InitStarterPiece()
    {
      if (PiecesController == null) return;

      var hasValidNetView = m_nview != null && m_nview.IsValid();
      var isOwner = hasValidNetView && m_nview.IsOwner();

      if (!CanInitHullPiece)
      {
        if (VehicleStarterPieceCore.ShouldMarkInitCompleteWithoutStarterPiece(
              CanInitHullPiece, hasValidNetView, isOwner))
        {
          m_nview.GetZDO()?.Set(
            VehicleZdoVars.ZdoKeyBaseVehicleInitState, true);
        }
        return;
      }

      var pieceCount = PiecesController.GetPieceCount();
      var isGhost = m_nview != null && m_nview.m_ghost;
      if (!VehicleStarterPieceCore.ShouldInitStarterPieces(
            CanInitHullPiece,
            hasValidNetView,
            isOwner,
            isGhost,
            pieceCount,
            PiecesController.BaseVehicleInitState))
      {
        return;
      }

      // Having this value sooner is better
      GetPersistentID();

      var spec = GetStarterPieceSpec();
      var prefab = ResolveStarterPiecePrefab(spec);
      if (prefab == null)
      {
        LoggerProvider.LogError(
          $"Unable to initialize starter piece(s) for vehicle {name} ({vehicleVariant}): no valid starter prefab found.");
        return;
      }

      var localTransform = transform;
      var vehiclePosition = localTransform.position;
      var vehicleRotation = localTransform.rotation;
      var spawnedAny = false;

      for (var i = 0; i < spec.LocalPositions.Count; i++)
      {
        var spawnPosition = VehicleStarterPieceCore.ComputeWorldSpawnPosition(
          vehiclePosition,
          vehicleRotation,
          spec.LocalPositions[i]);
        var hull = Instantiate(prefab, spawnPosition, vehicleRotation, null);
        if (hull == null) continue;
        var hullNetView = hull.GetComponent<ZNetView>();
        if (hullNetView == null) continue;
        PiecesController.AddNewPiece(hullNetView);
        spawnedAny = true;
      }

      if (spawnedAny)
      {
        PiecesController.SetInitComplete();
      }
    }

    public void AddOrRemoveVehicleDebugger()
    {
      if (!isActiveAndEnabled) return;
      // early exit if this should not be added. only need to remove this for performance reasons if the player has specifically flagged the debugger off.
      if (!HasVehicleDebugger)
      {
        Destroy(VehicleDebugHelpersInstance);
        VehicleDebugHelpersInstance = null;
        return;
      }

      if (VehicleDebugHelpersInstance != null) return;
      if (MovementController == null || !MovementController.FloatCollider ||
          !MovementController.OnboardCollider)
      {
        CancelInvoke(nameof(AddOrRemoveVehicleDebugger));
        Invoke(nameof(AddOrRemoveVehicleDebugger), 1);
        return;
      }

      VehicleDebugHelpersInstance =
        gameObject.AddComponent<VehicleDebugHelpers>();

      VehicleDebugHelpersInstance.AddColliderToRerender(new DrawTargetColliders
      {
        collider = MovementController.FloatCollider,
        lineColor = Color.green,
        parent = transform
      });

      VehicleDebugHelpersInstance.AddColliderToRerender(new DrawTargetColliders
      {
        collider = MovementController.OnboardCollider,
        lineColor = Color.yellow,
        parent = transform
      });
      VehicleDebugHelpersInstance.VehicleObj = gameObject;
      VehicleDebugHelpersInstance.vehicleManagerInstance = this;
    }

    /// <summary>
    /// Initializes the WaterVehicleController on the PiecePrefabGameObject
    /// </summary>
    /// <note>
    /// this must be added instead of on the prefab otherwise PlacedPiece cannot get the data in time
    ///
    /// This does not call InitFromShip due to init from ship require other values to be set on VehicleShip before running the command.
    /// </note>
    public void InitializeVehiclePiecesController()
    {
      if (ZNetView.m_forceDisableInit) return;
      if (m_nview == null || m_nview.GetZDO() == null || m_nview.m_ghost ||
          PiecesController != null || PersistentZdoId == 0 || _vehiclePiecesContainerInstance != null) return;

      var ladders = GetComponentsInChildren<Ladder>();
      foreach (var ladder in ladders)
        ladder.m_useDistance = 10f;

      var vehiclePiecesContainer = VehiclePiecesPrefab.VehiclePiecesContainer;
      if (!vehiclePiecesContainer) return;

      var localTransform = transform;
      _vehiclePiecesContainerInstance =
        Instantiate(vehiclePiecesContainer, localTransform.position,
          localTransform.rotation);

      PiecesController = _vehiclePiecesContainerInstance
        .AddComponent<VehiclePiecesController>();
    }

  #region IVehicleConfig

    public string Version
    {
      get => Config.Version;
      set
      {
      }
    }

    public float TreadDistance
    {
      get => Config.TreadDistance;
      set {}
    }

    public float TreadLength
    {
      get => Config.TreadLength;
      set {}
    }

    public float TreadHeight
    {
      get => Config.TreadHeight;
      set {}
    }

    public float TreadScaleX
    {
      get => Config.TreadScaleX;
      set {}
    }

    public bool HasCustomFloatationHeight
    {
      get => Config.HasCustomFloatationHeight;
      set {}
    }

    public float CustomFloatationHeight
    {
      get => Config.CustomFloatationHeight;
      set {}
    }

    public float CenterOfMassOffset
    {
      get => Config.CenterOfMassOffset;
      set {}
    }

    public ZDOID DockZdoId
    {
      get => Config.DockZdoId;
      set {}
    }

    public string VehicleName
    {
      get => Config.VehicleName;
      set {}
    }

    public VehicleBuildMode BuildMode
    {
      get => Config.BuildMode;
      set {}
    }

  #endregion

  }