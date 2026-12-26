using PowerSystem.Config;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Propulsion.Rudder;
using ValheimVehicles.Providers;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;
using ValheimVehicles.Tests.RailSystem;
using PowerSystem.Services;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public partial class VehicleMovementControllerCoverageTests
{
  protected const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _physics = null!;
  private UnityMathAndHierarchyModule _mathModule = null!;
  private Harmony _harmony = null!;

  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;
  private readonly List<ZDO> _createdZdos = new();

  // Saved global/static state restored in TearDown
  private object? _prevZNet;
  private object? _prevZdoMan;
  private object? _prevZRoutedRpc;
  private object? _prevZoneSystem;
  private static EnvMan? _fakeEnvMan;
  private object? _prevMinimap;
  private Player? _prevLocalPlayer;
  private bool _prevForceDisableInit;
  private bool _prevHasGizmoModEnabled;
  private VehicleMovementController.PhysicsTarget _prevPhysicsSyncTarget;
  private bool _prevFlightSkipBalancing;
  private bool _prevCanApplyRightingForce;
  private bool _prevCanRunSideways;
  private bool _prevCanRunForward;
  private bool _prevCanRunBack;
  private bool _prevCanRunLeft;
  private bool _prevCanRunRight;
  private bool _prevShouldHaulingLineSnap;
  private float _prevParentSyncMinDelay;

  // Stub state for patched Unity/Valheim boundaries
  private static bool _fakeIsDedicated;
  private static bool _fakeIsServer;
  private static long _fakeSessionId = 100L;
  private static readonly HashSet<long> _connectedPeers = new();
  private static float _fakeWaterLevel = 30f;
  private static float _fakeGroundHeight = 10f;
  private static Func<Vector3, float>? _fakeWaterLevelFunc;
  private static Func<Vector3, float>? _fakeGroundHeightFunc;
  private static Vector3 _fakeWindDir = Vector3.forward;
  private static float _fakeWindIntensity = 1f;
  private static readonly HashSet<string> _buttonsHeld = new();
  private static readonly HashSet<string> _buttonsDown = new();
  private static readonly HashSet<string> _buttonsUp = new();
  private static readonly Dictionary<long, Player> _playersById = new();
  private static readonly HashSet<Character> _onboardCharacters = new();
  private static readonly HashSet<Character> _teleportingCharacters = new();
  private static readonly HashSet<Player> _attachedPlayers = new();
  private static readonly HashSet<Player> _attachedToShipPlayers = new();
  private static readonly HashSet<Player> _encumberedPlayers = new();
  private static readonly HashSet<Player> _sailingPowerPlayers = new();
  private static readonly Dictionary<Player, float> _playerHealth = new();
  private static readonly Dictionary<Player, long> _playerOwnerUid = new();
  private static readonly Dictionary<Player, ZDOID> _playerZdoid = new();
  private static readonly Dictionary<Player, string> _playerNames = new();
  private static Camera? _fakeMainCamera;
  private static readonly List<string> _globalKeysSet = new();
  private static readonly List<string> _globalKeysRemoved = new();
  private static readonly List<(long target, string method, object[] args)> _rpcCalls = new();
  private static readonly List<string> _registeredRpcs = new();
  private static readonly List<string> _unregisteredRpcs = new();
  private static readonly List<string> _invokedMethods = new();
  private static readonly List<string> _cancelledInvokes = new();
  private static readonly List<(Vector3 force, Vector3 pos, ForceMode mode)> _appliedForces = new();
  private static readonly List<(Vector3 torque, ForceMode mode)> _appliedTorques = new();
  private static readonly List<(Collider a, Collider b, bool ignore)> _ignoredCollisions = new();
  private static readonly List<(Player player, MessageHud.MessageType type, string msg)> _playerMessages = new();
  private static readonly List<(Player player, HitData hit)> _playerDamages = new();
  private static readonly List<(Player player, float stamina)> _playerStaminaUsed = new();
  private static int _claimOwnershipCalls;
  private static bool _claimOwnershipSucceeds = true;
  private static bool _fakeInvokeRpcDispatchesLocally;
  private static Vector3[] _fakeMeshVertices = Array.Empty<Vector3>();
  private static int _ramCollisionEnterCalls;
  private static int _ramTriggerEnterCalls;
  private static int _landInitCalls;
  private static readonly List<string> _steeringHoverMessages = new();

  // Per-Rigidbody extra state not tracked by RigidbodyHarnessModule
  private sealed class ExtraBodyState
  {
    public float Mass = 1000f;
    public float Drag;
    public float AngularDrag;
    public float MaxLinearVelocity = 100f;
    public float MaxAngularVelocity = 7f;
    public float MaxDepenetrationVelocity = 10f;
    public RigidbodyConstraints Constraints = RigidbodyConstraints.None;
    public LayerMask IncludeLayers;
    public LayerMask ExcludeLayers;
    public Vector3 CenterOfMass = Vector3.zero;
    public bool AutomaticCenterOfMass = true;
    public Vector3 InertiaTensor = Vector3.one * 100f;
    public Quaternion InertiaTensorRotation = Quaternion.identity;
    public int WakeUpCalls;
    public int SleepCalls;
    public int ResetCenterOfMassCalls;
  }

  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private static readonly Dictionary<Rigidbody, ExtraBodyState> _extraBodies = new(RefEq<Rigidbody>.Instance);
  private static readonly Dictionary<BoxCollider, Vector3> _boxSizes = new(RefEq<BoxCollider>.Instance);
  private static readonly Dictionary<BoxCollider, Vector3> _boxCenters = new(RefEq<BoxCollider>.Instance);
  private static readonly Dictionary<Collider, bool> _colliderEnabled = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Collision, (Transform tr, Collider col, Rigidbody? rb, ContactPoint[] contacts)> _collisions = new(RefEq<Collision>.Instance);
  private static readonly Dictionary<int, Collider> _contactThisColliders = new();
  private static readonly Dictionary<int, Collider> _contactOtherColliders = new();

  private static ExtraBodyState GetExtraBody(Rigidbody body)
  {
    if (!_extraBodies.TryGetValue(body, out var s))
    {
      s = new ExtraBodyState();
      _extraBodies[body] = s;
    }
    return s;
  }

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZNetIsServerField =
    typeof(ZNet).GetField("m_isServer", AnyMember)!;
  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", AnyMember)
    ?? typeof(ZDOMan).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZRoutedRpcInstanceField =
    typeof(ZRoutedRpc).GetField("s_instance", AnyMember)
    ?? typeof(ZRoutedRpc).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZoneSystemInstanceField =
    typeof(ZoneSystem).GetField("m_instance", AnyMember)
    ?? typeof(ZoneSystem).GetField("s_instance", AnyMember)!;
  private static readonly FieldInfo MinimapInstanceField =
    typeof(Minimap).GetField("m_instance", AnyMember)
    ?? typeof(Minimap).GetField("s_instance", AnyMember)!;
  private static readonly FieldInfo ZdoPositionField =
    typeof(ZDO).GetField("m_position", AnyMember)!;
  private static readonly FieldInfo IsLandField =
    typeof(VehicleManager).GetField("m_isLandVehicle", AnyMember)!;
  private static readonly FieldInfo IsRailField =
    typeof(VehicleManager).GetField("m_isRailVehicle", AnyMember)!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _physics = new RigidbodyHarnessModule();
    _mathModule = new UnityMathAndHierarchyModule();
    _unity.UseModule(_physics);
    _unity.UseModule(_mathModule);
    _unity.Registry.FixedDeltaTime = 0.02f;
    _unity.Registry.DeltaTime = 0.02f;
    _unity.Registry.FrameCount = 1;
    PowerServiceRegistry.Register(PowerNetworkService.Instance);
    _unity.Registry.RealtimeSinceStartup = 10f;

    ResetStaticTestState();

    // Save static fields
    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevZRoutedRpc = ZRoutedRpcInstanceField.GetValue(null);
    _prevZoneSystem = ZoneSystemInstanceField.GetValue(null);
    _prevMinimap = MinimapInstanceField.GetValue(null);
    _prevLocalPlayer = Player.m_localPlayer;
    _prevForceDisableInit = ZNetView.m_forceDisableInit;
    _prevHasGizmoModEnabled = PatchConfig.HasGizmoModEnabled;
    _prevPhysicsSyncTarget = VehicleMovementController.PhysicsSyncTarget;
    _prevFlightSkipBalancing = VehicleMovementController.FLIGHT_SkipBalancingForce;
    _prevCanApplyRightingForce = VehicleMovementController.CanApplyRightingForce;
    _prevCanRunSideways = VehicleMovementController.CanRunSidewaysWaterForceUpdate;
    _prevCanRunForward = VehicleMovementController.CanRunForwardWaterForce;
    _prevCanRunBack = VehicleMovementController.CanRunBackWaterForce;
    _prevCanRunLeft = VehicleMovementController.CanRunLeftWaterForce;
    _prevCanRunRight = VehicleMovementController.CanRunRightWaterForce;
    _prevShouldHaulingLineSnap = VehicleMovementController.ShouldHaulingLineSnapOnZeroStamina;
    _prevParentSyncMinDelay = VehicleMovementController.ParentSyncMinimumDelayInMs;

    ZNetView.m_forceDisableInit = false;
    PatchConfig.HasGizmoModEnabled = false;
    VehicleMovementController.PhysicsSyncTarget = VehicleMovementController.PhysicsTarget.VehicleShip;
    VehicleMovementController.FLIGHT_SkipBalancingForce = false;
    VehicleMovementController.CanApplyRightingForce = true;
    VehicleMovementController.CanRunSidewaysWaterForceUpdate = true;
    VehicleMovementController.CanRunForwardWaterForce = true;
    VehicleMovementController.CanRunBackWaterForce = true;
    VehicleMovementController.CanRunLeftWaterForce = true;
    VehicleMovementController.CanRunRightWaterForce = true;
    VehicleMovementController.ShouldHaulingLineSnapOnZeroStamina = false;
    VehicleMovementController.ParentSyncMinimumDelayInMs = 5f;
    VehicleMovementController.Instances.Clear();
    VehicleMovementController.MonoUpdaterInstances.Clear();
    VehicleManager.VehicleInstances.Clear();

    BindAllConfigs();
    SetupValheimSingletons();
    PatchExternalBoundaries();
    LayerHelpers.InitializeLayerMasks();
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Register(WaterZoneServiceImpl.Instance);
    VehicleMovementRegistry.Register(RaftMovementProvider.ModeId, () => new RaftMovementProvider());
    VehicleMovementRegistry.Register(LandMovementProvider.ModeId, () => new LandMovementProvider());
    VehicleMovementRegistry.Register(SubmarineBallastProvider.ModeId, () => new SubmarineBallastProvider());
    VehicleMovementRegistry.Register(RailMovementProvider.ModeId, () => new RailMovementProvider());
  }

  [TearDown]
  public void TearDown()
  {
    VehicleMovementRegistry.Unregister(RaftMovementProvider.ModeId);
    VehicleMovementRegistry.Unregister(LandMovementProvider.ModeId);
    VehicleMovementRegistry.Unregister(SubmarineBallastProvider.ModeId);
    VehicleMovementRegistry.Unregister(RailMovementProvider.ModeId);
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Reset();
    PowerServiceRegistry.Reset();
    _harmony?.UnpatchAll(_harmony.Id);

    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore */ }
    }
    _createdZdos.Clear();

    VehicleMovementController.Instances.Clear();
    VehicleMovementController.MonoUpdaterInstances.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleMovementController.PhysicsSyncTarget = _prevPhysicsSyncTarget;
    VehicleMovementController.FLIGHT_SkipBalancingForce = _prevFlightSkipBalancing;
    VehicleMovementController.CanApplyRightingForce = _prevCanApplyRightingForce;
    VehicleMovementController.CanRunSidewaysWaterForceUpdate = _prevCanRunSideways;
    VehicleMovementController.CanRunForwardWaterForce = _prevCanRunForward;
    VehicleMovementController.CanRunBackWaterForce = _prevCanRunBack;
    VehicleMovementController.CanRunLeftWaterForce = _prevCanRunLeft;
    VehicleMovementController.CanRunRightWaterForce = _prevCanRunRight;
    VehicleMovementController.ShouldHaulingLineSnapOnZeroStamina = _prevShouldHaulingLineSnap;
    VehicleMovementController.ParentSyncMinimumDelayInMs = _prevParentSyncMinDelay;

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    ZRoutedRpcInstanceField.SetValue(null, _prevZRoutedRpc);
    ZoneSystemInstanceField.SetValue(null, _prevZoneSystem);
    _fakeEnvMan = null;
    MinimapInstanceField.SetValue(null, _prevMinimap);
    Player.m_localPlayer = _prevLocalPlayer;
    ZNetView.m_forceDisableInit = _prevForceDisableInit;
    PatchConfig.HasGizmoModEnabled = _prevHasGizmoModEnabled;

    ResetStaticTestState();

    _physics.Reset();
    _unity.Dispose();

    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { /* ignore */ }
    }
  }

  private static void ResetStaticTestState()
  {
    _fakeIsDedicated = false;
    _fakeIsServer = false;
    _fakeSessionId = 100L;
    _connectedPeers.Clear();
    _fakeWaterLevel = 30f;
    _fakeGroundHeight = 10f;
    _fakeWaterLevelFunc = null;
    _fakeGroundHeightFunc = null;
    _fakeWindDir = Vector3.forward;
    _fakeWindIntensity = 1f;
    _buttonsHeld.Clear();
    _buttonsDown.Clear();
    _buttonsUp.Clear();
    _playersById.Clear();
    _onboardCharacters.Clear();
    _teleportingCharacters.Clear();
    _attachedPlayers.Clear();
    _attachedToShipPlayers.Clear();
    _encumberedPlayers.Clear();
    _sailingPowerPlayers.Clear();
    _playerHealth.Clear();
    _playerOwnerUid.Clear();
    _playerZdoid.Clear();
    _playerNames.Clear();
    _fakeMainCamera = null;
    _globalKeysSet.Clear();
    _globalKeysRemoved.Clear();
    _rpcCalls.Clear();
    _registeredRpcs.Clear();
    _unregisteredRpcs.Clear();
    _invokedMethods.Clear();
    _cancelledInvokes.Clear();
    _appliedForces.Clear();
    _appliedTorques.Clear();
    _ignoredCollisions.Clear();
    _playerMessages.Clear();
    _playerDamages.Clear();
    _playerStaminaUsed.Clear();
    _claimOwnershipCalls = 0;
    _claimOwnershipSucceeds = true;
    _fakeInvokeRpcDispatchesLocally = false;
    _fakeMeshVertices = Array.Empty<Vector3>();
    _ramCollisionEnterCalls = 0;
    _ramTriggerEnterCalls = 0;
    _landInitCalls = 0;
    _steeringHoverMessages.Clear();
    _extraBodies.Clear();
    _boxSizes.Clear();
    _boxCenters.Clear();
    _colliderEnabled.Clear();
    _collisions.Clear();
    _contactThisColliders.Clear();
    _contactOtherColliders.Clear();
  }

  private void BindAllConfigs()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_vmc_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, saveOnInit: false);

    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.AllowFlight), false);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.FlightClimbingOffset), 2f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.BallastClimbingOffset), 1f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.FlightVerticalToggle), false);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.FlightHasRudderOnly), false);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.VerticalSmoothingSpeed), 1f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.TurnPowerNoRudder), 1f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.TurnPowerWithRudder), 2f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.SlowAndReverseWithoutControls), false);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.ShouldLiftAnchorOnSpeedChange), false);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.WheelDeadZone), 0.05f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.AllowBaseGameSailRotation), true);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.VehicleRudderSpeedBack), 1f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.VehicleRudderSpeedSlow), 1f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.VehicleRudderSpeedHalf), 2f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.VehicleRudderSpeedFull), 3f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.VehicleLandSpeedBack), 5f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.VehicleLandSpeedSlow), 5f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.VehicleLandSpeedHalf), 10f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.VehicleLandSpeedFull), 20f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirection), false);

    SetConfig(typeof(WaterConfig), nameof(WaterConfig.WaterBallastEnabled), false);
    SetConfig(typeof(WaterConfig), nameof(WaterConfig.AboveSurfaceBallastMaxShipSizeAboveWater), 0.5f);
    SetConfig(typeof(WaterConfig), nameof(WaterConfig.EXPERIMENTAL_AboveSurfaceBallastUsesShipMass), false);

    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.VehicleCenterOfMassOffset), 0f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.MaxLinearVelocity), 30f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.MaxLinearYVelocity), 10f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.MaxAngularVelocity), 1.5f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.landDrag), 0.5f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.landAngularDrag), 0.5f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.flightDrag), 0.3f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.flightAngularDrag), 0.3f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.flightDamping), 0.1f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.flightSidewaysDamping), 0.2f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.flightSteerForce), 1f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.flightSailForceFactor), 0.2f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.waterDrag), 0.4f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.waterAngularDrag), 0.4f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.waterDamping), 0.05f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.waterSidewaysDamping), 0.05f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.waterAngularDamping), 0.05f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.waterSteerForce), 0.8f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.waterSailForceFactor), 0.15f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.waterDeltaForceMultiplier), 1f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.submersibleDrag), 0.6f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.submersibleAngularDrag), 0.6f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.submersibleDamping), 0.1f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.submersibleSidewaysDamping), 0.1f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.submersibleAngularDamping), 0.1f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.submersibleSteerForce), 0.6f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.submersibleSailForceFactor), 0.1f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.force), 10f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.forceDistance), 5f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.backwardForce), 2f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.waterRockForceUnanchored), 0.15f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.waterRockForceAnchored), 0.075f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.waterRockForceSubmarine), 0.05f);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.floatationVelocityMode), ForceMode.Acceleration);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.sailingVelocityMode), ForceMode.Acceleration);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.turningVelocityMode), ForceMode.Acceleration);

    SetConfig(typeof(VehicleGuiMenuConfig), nameof(VehicleGuiMenuConfig.AutoShowVehicleColliders), false);
    SetConfig(typeof(VehicleGuiMenuConfig), nameof(VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients), false);
    SetConfig(typeof(VehicleGuiMenuConfig), nameof(VehicleGuiMenuConfig.HasAutoAnchorDelay), false);
    SetConfig(typeof(VehicleGuiMenuConfig), nameof(VehicleGuiMenuConfig.AutoAnchorDelayTime), 1f);

    SetConfig(typeof(PrefabConfig), nameof(PrefabConfig.VehicleDockVerticalHeight), 15f);
    SetConfig(typeof(PrefabConfig), nameof(PrefabConfig.VehicleDockPositionChangeSpeed), 1f);
    SetConfig(typeof(PrefabConfig), nameof(PrefabConfig.EnableLandVehicles), true);

    SetConfig(typeof(RamConfig), nameof(RamConfig.LandVehiclesAreRams), true);
    SetConfig(typeof(RamConfig), nameof(RamConfig.WaterVehiclesAreRams), true);
    SetConfig(typeof(RamConfig), nameof(RamConfig.AllowVehicleCollisionBelowFullSpeed), false);
    SetConfig(typeof(RamConfig), nameof(RamConfig.HasMaximumDamageCap), false);

    SetConfig(typeof(PowerSystemConfig), nameof(PowerSystemConfig.LandVehicle_DoNotRequirePower), false);
    SetConfig(typeof(PowerSystemConfig), nameof(PowerSystemConfig.LandVehicle_InternalEitrCapacity), 100f);
    SetConfig(typeof(PowerSystemConfig), nameof(PowerSystemConfig.LandVehicle_EitrCostPerMeter), 1f);
    SetConfig(typeof(PowerSystemConfig), nameof(PowerSystemConfig.LandVehicle_TurnInPlaceEitrPerDegree), 0.1f);
    SetConfig(typeof(PowerSystemConfig), nameof(PowerSystemConfig.LandVehicle_InternalChargeRatePerSecond), 2f);

    SetConfig(typeof(PatchConfig), nameof(PatchConfig.ComfyGizmoPatchCreativeHasNoRotation), false);
    SetConfig(typeof(VehicleGlobalConfig), nameof(VehicleGlobalConfig.ForceVehicleOwnerShipTakeoverTime), 0.05f);
#if DEBUG
    SetConfig(typeof(InputsConfig), nameof(InputsConfig.AnchorKeyboardShortcut), KeyboardShortcut.Empty);
#endif
  }

  private void SetConfig<T>(Type configType, string memberName, T defaultValue)
  {
    var entry = _configFile.Bind(configType.Name, memberName, defaultValue);
    var prop = configType.GetProperty(memberName, AnyMember);
    if (prop != null)
    {
      prop.SetValue(null, entry);
      return;
    }
    var field = configType.GetField(memberName, AnyMember);
    if (field != null)
    {
      field.SetValue(null, entry);
      return;
    }
    Assert.Fail($"Config member {configType.Name}.{memberName} not found.");
  }

  private void SetupValheimSingletons()
  {
    var znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    ZNetIsServerField.SetValue(ZNetIsServerField.IsStatic ? null : znet, false);
    typeof(ZNet).GetField("m_peers", AnyMember)?.SetValue(znet, new List<ZNetPeer>());
    ZNetInstanceField.SetValue(null, znet);

    var zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_sessionID", AnyMember)?.SetValue(zdoMan, _fakeSessionId);
    typeof(ZDOMan).GetField("m_clientChangeQueue", AnyMember)?.SetValue(zdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_objectsByID", AnyMember)?.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField.SetValue(null, zdoMan);

    var routedRpc = (ZRoutedRpc)FormatterServices.GetUninitializedObject(typeof(ZRoutedRpc));
    ZRoutedRpcInstanceField.SetValue(null, routedRpc);

    var zoneSystem = (ZoneSystem)FormatterServices.GetUninitializedObject(typeof(ZoneSystem));
    zoneSystem.m_waterLevel = 30f;
    ZoneSystemInstanceField.SetValue(null, zoneSystem);

    _fakeEnvMan = (EnvMan)FormatterServices.GetUninitializedObject(typeof(EnvMan));

    var minimap = (Minimap)FormatterServices.GetUninitializedObject(typeof(Minimap));
    minimap.m_mode = Minimap.MapMode.Small;
    MinimapInstanceField.SetValue(null, minimap);
  }

  private void PatchExternalBoundaries()
  {
    _harmony = new Harmony($"com.valheimvehicles.tests.vmc.{Guid.NewGuid():N}");
    var skip = new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(SkipPrefix));
    var strip = new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(StripOriginalBody));

    void PatchIcall(MethodBase? target, string prefixName)
    {
      if (target == null) return;
      _harmony.Patch(
        target,
        prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), prefixName),
        transpiler: strip);
    }

    // Extra Rigidbody ICalls
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.mass)), nameof(GetMass));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.mass)), nameof(SetMass));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.drag)), nameof(GetDrag));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.drag)), nameof(SetDrag));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.angularDrag)), nameof(GetAngularDrag));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.angularDrag)), nameof(SetAngularDrag));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.linearDamping)), nameof(GetDrag));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearDamping)), nameof(SetDrag));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.angularDamping)), nameof(GetAngularDrag));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.angularDamping)), nameof(SetAngularDrag));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.maxLinearVelocity)), nameof(GetMaxLinearVelocity));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.maxLinearVelocity)), nameof(SetMaxLinearVelocity));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.maxAngularVelocity)), nameof(GetMaxAngularVelocity));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.maxAngularVelocity)), nameof(SetMaxAngularVelocity));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.maxDepenetrationVelocity)), nameof(GetMaxDepenetrationVelocity));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.maxDepenetrationVelocity)), nameof(SetMaxDepenetrationVelocity));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.constraints)), nameof(GetConstraints));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.constraints)), nameof(SetConstraints));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.includeLayers)), nameof(GetIncludeLayers));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.includeLayers)), nameof(SetIncludeLayers));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.excludeLayers)), nameof(GetExcludeLayers));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.excludeLayers)), nameof(SetExcludeLayers));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.centerOfMass)), nameof(GetCenterOfMass));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.centerOfMass)), nameof(SetCenterOfMass));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.worldCenterOfMass)), nameof(GetWorldCenterOfMass));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.automaticCenterOfMass)), nameof(GetAutomaticCenterOfMass));
    PatchIcall(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.automaticCenterOfMass)), nameof(SetAutomaticCenterOfMass));
    PatchIcall(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.ResetCenterOfMass)), nameof(ResetCenterOfMass));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.inertiaTensor)), nameof(GetInertiaTensor));
    PatchIcall(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.inertiaTensorRotation)), nameof(GetInertiaTensorRotation));
    PatchIcall(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.WakeUp)), nameof(WakeUp));
    PatchIcall(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.Sleep)), nameof(Sleep));
    PatchIcall(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddForceAtPosition), new[] { typeof(Vector3), typeof(Vector3), typeof(ForceMode) }), nameof(AddForceAtPositionStub));
    PatchIcall(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddTorque), new[] { typeof(Vector3), typeof(ForceMode) }), nameof(AddTorqueStub));

    // Collider / BoxCollider / Physics / LayerMask / Mesh / MonoBehaviour Invoke
    PatchIcall(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(GetBoxSize));
    PatchIcall(AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(SetBoxSize));
    PatchIcall(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(GetBoxCenter));
    PatchIcall(AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(SetBoxCenter));
    PatchIcall(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(GetColliderBounds));
    PatchIcall(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(GetColliderEnabled));
    PatchIcall(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(SetColliderEnabled));
    PatchIcall(AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPoint), new[] { typeof(Vector3) }), nameof(ClosestPointStub));
    PatchIcall(AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPointOnBounds), new[] { typeof(Vector3) }), nameof(ClosestPointStub));
    PatchIcall(AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }), nameof(IgnoreCollisionStub));
    PatchIcall(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }), nameof(GetMaskStub));
    PatchIcall(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(GetMeshVertices));
    PatchIcall(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.Invoke), new[] { typeof(string), typeof(float) }), nameof(InvokeStub));
    PatchIcall(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.InvokeRepeating), new[] { typeof(string), typeof(float), typeof(float) }), nameof(InvokeRepeatingStub));
    PatchIcall(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.CancelInvoke), new[] { typeof(string) }), nameof(CancelInvokeStub));
    PatchIcall(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.transform)), nameof(GetCollisionTransform));
    PatchIcall(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.collider)), nameof(GetCollisionCollider));
    PatchIcall(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.rigidbody)), nameof(GetCollisionRigidbody));
    PatchIcall(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contacts)), nameof(GetCollisionContacts));
    PatchIcall(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contactCount)), nameof(GetCollisionContactCount));
    PatchIcall(AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.thisCollider)), nameof(GetContactThisCollider));
    PatchIcall(AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.otherCollider)), nameof(GetContactOtherCollider));

    // Valheim singletons & boundaries
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(ZDO), "SetSector"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Heightmap), nameof(Heightmap.ForceGenerateAll)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(IsDedicatedStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(IsServerStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetUID)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetUidStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetPeer), new[] { typeof(long) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetPeerStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetSessionID)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetSessionIdStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZoneSystem), nameof(ZoneSystem.GetGroundHeight), new[] { typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetGroundHeightStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZoneSystem), nameof(ZoneSystem.SetGlobalKey), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(SetGlobalKeyStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZoneSystem), nameof(ZoneSystem.RemoveGlobalKey), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(RemoveGlobalKeyStub)));
    _harmony.Patch(AccessTools.Method(typeof(Minimap), nameof(Minimap.SetMapMode)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Floating), nameof(Floating.GetWaterLevel), new[] { typeof(Vector3), typeof(WaterVolume).MakeByRefType() }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetWaterLevelStub)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(EnvMan), nameof(EnvMan.instance)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetEnvManInstanceStub)));
    _harmony.Patch(AccessTools.Method(typeof(EnvMan), nameof(EnvMan.GetWindDir)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetWindDirStub)));
    _harmony.Patch(AccessTools.Method(typeof(EnvMan), nameof(EnvMan.GetWindIntensity)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetWindIntensityStub)));
    var zInputType = AccessTools.TypeByName("ZInput");
    if (zInputType != null)
    {
      _harmony.Patch(AccessTools.Method(zInputType, "GetButton", new[] { typeof(string) }),
        prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetButtonStub)));
      _harmony.Patch(AccessTools.Method(zInputType, "GetButtonDown", new[] { typeof(string) }),
        prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetButtonDownStub)));
      _harmony.Patch(AccessTools.Method(zInputType, "GetButtonUp", new[] { typeof(string) }),
        prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetButtonUpStub)));
    }
    var utilsType = AccessTools.TypeByName("Utils");
    if (utilsType != null)
    {
      _harmony.Patch(AccessTools.Method(utilsType, "GetMainCamera"),
        prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetMainCameraStub)));
    }
    _harmony.Patch(AccessTools.Method(typeof(WaterZoneUtils), nameof(WaterZoneUtils.IsOnboard), new[] { typeof(Character) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(IsOnboardStub)));

    // ZNetView RPC / Ownership
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(string), typeof(object[]) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(InvokeRpcSelfStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(long), typeof(string), typeof(object[]) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(InvokeRpcTargetStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZRoutedRpc), nameof(ZRoutedRpc.InvokeRoutedRPC), new[] { typeof(long), typeof(ZDOID), typeof(string), typeof(object[]) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(InvokeRoutedRpcStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(ClaimOwnershipStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.Unregister)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(UnregisterRpcStub)));

    foreach (var m in typeof(ZNetView).GetMethods(BindingFlags.Public | BindingFlags.Instance))
    {
      if (m.Name != nameof(ZNetView.Register)) continue;
      if (!m.IsGenericMethodDefinition) continue;
      var genCount = m.GetGenericArguments().Length;
      if (genCount == 1)
      {
        _harmony.Patch(m.MakeGenericMethod(typeof(float)), prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(RegisterRpcStub)));
        _harmony.Patch(m.MakeGenericMethod(typeof(int)), prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(RegisterRpcStub)));
        _harmony.Patch(m.MakeGenericMethod(typeof(bool)), prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(RegisterRpcStub)));
        _harmony.Patch(m.MakeGenericMethod(typeof(long)), prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(RegisterRpcStub)));
      }
      else if (genCount == 3)
      {
        _harmony.Patch(m.MakeGenericMethod(typeof(bool), typeof(long), typeof(long)), prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(RegisterRpcStub)));
      }
    }

    // Player / Character boundaries
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.GetPlayer), new[] { typeof(long) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetPlayerStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetPlayerIdStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerName)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetPlayerNameStub)));
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetOwner)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetCharacterOwnerStub)));
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetCharacterZdoidStub)));
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.IsAttached)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(IsAttachedStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.IsAttached)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(IsAttachedStub)));
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.IsAttachedToShip)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(IsAttachedToShipStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.IsAttachedToShip)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(IsAttachedToShipStub)));
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.IsTeleporting)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(IsTeleportingStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.IsTeleporting)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(IsTeleportingStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.StartDoodadControl)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.AttachStart)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.AttachStop)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.Message)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(PlayerMessageStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.InGhostMode)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(ReturnFalseStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.InGodMode)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(ReturnFalseStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.IsDebugFlying)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(ReturnFalseStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.IsEncumbered)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(IsEncumberedStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.UseStamina)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(UseStaminaStub)));
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetHealth)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(GetHealthStub)));
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.Damage)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(DamageStub)));
    _harmony.Patch(AccessTools.Method(typeof(SEMan), nameof(SEMan.HaveStatusAttribute), new[] { typeof(StatusEffect.StatusAttribute) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(HaveStatusAttributeStub)));
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), nameof(VehicleOnboardController.AddOrRemovePlayerBlockingCameraWhileControlling)),
      prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), nameof(VehicleOnboardController.RemovePlayerBlockingCameraWhileOnboard)),
      prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), nameof(VehicleOnboardController.UpdateCameraZoom)),
      prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.UpdateAnchorState)),
      prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.StopHauling)),
      prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.UpdateShipEffects)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.AddVehicleParent)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.RemoveVehicleParent)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.SyncAllPrefabsToVehiclePosition), new[] { typeof(int) }), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleRamAoe), nameof(VehicleRamAoe.OnCollisionEnterHandler)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(RamCollisionEnterStub)));
    _harmony.Patch(AccessTools.Method(typeof(VehicleRamAoe), nameof(VehicleRamAoe.OnTriggerEnterHandler)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(RamTriggerEnterStub)));
    _harmony.Patch(AccessTools.Method(typeof(VehicleLandMovementController), nameof(VehicleLandMovementController.Initialize), new[] { typeof(Bounds) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(LandInitStub)));
    _harmony.Patch(AccessTools.Method(typeof(SteeringWheelComponent), nameof(SteeringWheelComponent.UpdateSteeringHoverMessage), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(SteeringHoverStub)));
    _harmony.Patch(AccessTools.Method(typeof(ComfyGizmo_Patch), nameof(ComfyGizmo_Patch.GetNearestSnapRotation)),
      prefix: new HarmonyMethod(typeof(VehicleMovementControllerCoverageTests), nameof(SnapRotationStub)));
  }

  #region Harmony Stubs

  private static bool SkipPrefix() => false;
  private static bool ReturnFalseStub(ref bool __result) { __result = false; return false; }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        if (mi.ReturnType == typeof(bool) || mi.ReturnType == typeof(int) || mi.ReturnType == typeof(byte) || mi.ReturnType == typeof(short))
          yield return new CodeInstruction(OpCodes.Ldc_I4_0);
        else if (mi.ReturnType == typeof(float))
          yield return new CodeInstruction(OpCodes.Ldc_R4, 0f);
        else
        {
          var local = il.DeclareLocal(mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloca, local);
          yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloc, local);
        }
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool GetMass(Rigidbody __instance, ref float __result) { __result = GetExtraBody(__instance).Mass; return false; }
  private static bool SetMass(Rigidbody __instance, float value) { GetExtraBody(__instance).Mass = value; return false; }
  private static bool GetDrag(Rigidbody __instance, ref float __result) { __result = GetExtraBody(__instance).Drag; return false; }
  private static bool SetDrag(Rigidbody __instance, float value) { GetExtraBody(__instance).Drag = value; return false; }
  private static bool GetAngularDrag(Rigidbody __instance, ref float __result) { __result = GetExtraBody(__instance).AngularDrag; return false; }
  private static bool SetAngularDrag(Rigidbody __instance, float value) { GetExtraBody(__instance).AngularDrag = value; return false; }
  private static bool GetMaxLinearVelocity(Rigidbody __instance, ref float __result) { __result = GetExtraBody(__instance).MaxLinearVelocity; return false; }
  private static bool SetMaxLinearVelocity(Rigidbody __instance, float value) { GetExtraBody(__instance).MaxLinearVelocity = value; return false; }
  private static bool GetMaxAngularVelocity(Rigidbody __instance, ref float __result) { __result = GetExtraBody(__instance).MaxAngularVelocity; return false; }
  private static bool SetMaxAngularVelocity(Rigidbody __instance, float value) { GetExtraBody(__instance).MaxAngularVelocity = value; return false; }
  private static bool GetMaxDepenetrationVelocity(Rigidbody __instance, ref float __result) { __result = GetExtraBody(__instance).MaxDepenetrationVelocity; return false; }
  private static bool SetMaxDepenetrationVelocity(Rigidbody __instance, float value) { GetExtraBody(__instance).MaxDepenetrationVelocity = value; return false; }
  private static bool GetConstraints(Rigidbody __instance, ref RigidbodyConstraints __result) { __result = GetExtraBody(__instance).Constraints; return false; }
  private static bool SetConstraints(Rigidbody __instance, RigidbodyConstraints value) { GetExtraBody(__instance).Constraints = value; return false; }
  private static bool GetIncludeLayers(Rigidbody __instance, ref LayerMask __result) { __result = GetExtraBody(__instance).IncludeLayers; return false; }
  private static bool SetIncludeLayers(Rigidbody __instance, LayerMask value) { GetExtraBody(__instance).IncludeLayers = value; return false; }
  private static bool GetExcludeLayers(Rigidbody __instance, ref LayerMask __result) { __result = GetExtraBody(__instance).ExcludeLayers; return false; }
  private static bool SetExcludeLayers(Rigidbody __instance, LayerMask value) { GetExtraBody(__instance).ExcludeLayers = value; return false; }
  private static bool GetCenterOfMass(Rigidbody __instance, ref Vector3 __result) { __result = GetExtraBody(__instance).CenterOfMass; return false; }
  private static bool SetCenterOfMass(Rigidbody __instance, Vector3 value) { GetExtraBody(__instance).CenterOfMass = value; return false; }
  private static bool GetWorldCenterOfMass(Rigidbody __instance, ref Vector3 __result)
  {
    __result = __instance.position + __instance.rotation * GetExtraBody(__instance).CenterOfMass;
    return false;
  }
  private static bool GetAutomaticCenterOfMass(Rigidbody __instance, ref bool __result) { __result = GetExtraBody(__instance).AutomaticCenterOfMass; return false; }
  private static bool SetAutomaticCenterOfMass(Rigidbody __instance, bool value) { GetExtraBody(__instance).AutomaticCenterOfMass = value; return false; }
  private static bool ResetCenterOfMass(Rigidbody __instance)
  {
    var s = GetExtraBody(__instance);
    s.CenterOfMass = Vector3.zero;
    s.ResetCenterOfMassCalls++;
    return false;
  }
  private static bool GetInertiaTensor(Rigidbody __instance, ref Vector3 __result) { __result = GetExtraBody(__instance).InertiaTensor; return false; }
  private static bool GetInertiaTensorRotation(Rigidbody __instance, ref Quaternion __result) { __result = GetExtraBody(__instance).InertiaTensorRotation; return false; }
  private static bool WakeUp(Rigidbody __instance) { GetExtraBody(__instance).WakeUpCalls++; return false; }
  private static bool Sleep(Rigidbody __instance) { GetExtraBody(__instance).SleepCalls++; return false; }
  private static bool AddForceAtPositionStub(Rigidbody __instance, Vector3 force, Vector3 position, ForceMode mode)
  {
    _appliedForces.Add((force, position, mode));
    return false;
  }
  private static bool AddTorqueStub(Rigidbody __instance, Vector3 torque, ForceMode mode)
  {
    _appliedTorques.Add((torque, mode));
    return false;
  }

  private static bool GetBoxSize(BoxCollider __instance, ref Vector3 __result)
  {
    __result = _boxSizes.TryGetValue(__instance, out var s) ? s : Vector3.one * 4f;
    return false;
  }
  private static bool SetBoxSize(BoxCollider __instance, Vector3 value) { _boxSizes[__instance] = value; return false; }
  private static bool GetBoxCenter(BoxCollider __instance, ref Vector3 __result)
  {
    __result = _boxCenters.TryGetValue(__instance, out var c) ? c : Vector3.zero;
    return false;
  }
  private static bool SetBoxCenter(BoxCollider __instance, Vector3 value) { _boxCenters[__instance] = value; return false; }

  private static bool GetColliderBounds(Collider __instance, ref Bounds __result)
  {
    var center = __instance.transform != null ? __instance.transform.position : Vector3.zero;
    var size = Vector3.one * 4f;
    if (__instance is BoxCollider bc)
    {
      if (_boxCenters.TryGetValue(bc, out var c)) center += c;
      if (_boxSizes.TryGetValue(bc, out var s)) size = s;
    }
    __result = new Bounds(center, size);
    return false;
  }

  private static bool GetColliderEnabled(Collider __instance, ref bool __result)
  {
    __result = !_colliderEnabled.TryGetValue(__instance, out var e) || e;
    return false;
  }
  private static bool SetColliderEnabled(Collider __instance, bool value) { _colliderEnabled[__instance] = value; return false; }

  private static bool ClosestPointStub(Collider __instance, Vector3 position, ref Vector3 __result)
  {
    Bounds b = default;
    GetColliderBounds(__instance, ref b);
    __result = new Vector3(
      Mathf.Clamp(position.x, b.min.x, b.max.x),
      Mathf.Clamp(position.y, b.min.y, b.max.y),
      Mathf.Clamp(position.z, b.min.z, b.max.z));
    return false;
  }

  private static bool IgnoreCollisionStub(Collider collider1, Collider collider2, bool ignore)
  {
    _ignoredCollisions.Add((collider1, collider2, ignore));
    return false;
  }

  private static bool GetMaskStub(string[] layerNames, ref int __result)
  {
    var mask = 0;
    if (layerNames != null)
    {
      foreach (var name in layerNames)
      {
        if (string.IsNullOrEmpty(name)) continue;
        if (name == "piece") mask |= 1 << 10;
        else if (name == "piece_nonsolid") mask |= 1 << 16;
        else mask |= 1 << (Math.Abs(name.GetHashCode()) % 31);
      }
    }
    __result = mask;
    return false;
  }

  private static bool GetMeshVertices(Mesh __instance, ref Vector3[] __result) { __result = _fakeMeshVertices; return false; }
  private static bool InvokeStub(MonoBehaviour __instance, string methodName, float time) { _invokedMethods.Add(methodName); return false; }
  private static bool InvokeRepeatingStub(MonoBehaviour __instance, string methodName, float time, float repeatRate) { _invokedMethods.Add(methodName); return false; }
  private static bool CancelInvokeStub(MonoBehaviour __instance, string methodName) { _cancelledInvokes.Add(methodName); return false; }

  private static bool GetCollisionTransform(Collision __instance, ref Transform? __result)
  {
    __result = _collisions.TryGetValue(__instance, out var c) ? c.tr : null;
    return false;
  }
  private static bool GetCollisionCollider(Collision __instance, ref Collider? __result)
  {
    __result = _collisions.TryGetValue(__instance, out var c) ? c.col : null;
    return false;
  }
  private static bool GetCollisionRigidbody(Collision __instance, ref Rigidbody? __result)
  {
    __result = _collisions.TryGetValue(__instance, out var c) ? c.rb : null;
    return false;
  }
  private static bool GetCollisionContacts(Collision __instance, ref ContactPoint[] __result)
  {
    __result = _collisions.TryGetValue(__instance, out var c) ? c.contacts : Array.Empty<ContactPoint>();
    return false;
  }
  private static bool GetCollisionContactCount(Collision __instance, ref int __result)
  {
    __result = _collisions.TryGetValue(__instance, out var c) ? c.contacts.Length : 0;
    return false;
  }
  private static bool GetContactThisCollider(ContactPoint __instance, ref Collider? __result)
  {
    var id = (int)(typeof(ContactPoint).GetField("m_ThisColliderInstanceID", AnyMember)?.GetValue(__instance) ?? 0);
    _contactThisColliders.TryGetValue(id, out __result);
    return false;
  }
  private static bool GetContactOtherCollider(ContactPoint __instance, ref Collider? __result)
  {
    var id = (int)(typeof(ContactPoint).GetField("m_OtherColliderInstanceID", AnyMember)?.GetValue(__instance) ?? 0);
    _contactOtherColliders.TryGetValue(id, out __result);
    return false;
  }

  protected Collision CreateTestCollision(Transform tr, Collider col, Rigidbody? rb = null, params (Collider thisCol, Collider otherCol)[] contacts)
  {
    var collision = (Collision)FormatterServices.GetUninitializedObject(typeof(Collision));
    var pts = new ContactPoint[contacts.Length];
    for (var i = 0; i < contacts.Length; i++)
    {
      object boxed = default(ContactPoint);
      var thisId = 1000 + i * 2;
      var otherId = 1001 + i * 2;
      typeof(ContactPoint).GetField("m_ThisColliderInstanceID", AnyMember)?.SetValue(boxed, thisId);
      typeof(ContactPoint).GetField("m_OtherColliderInstanceID", AnyMember)?.SetValue(boxed, otherId);
      _contactThisColliders[thisId] = contacts[i].thisCol;
      _contactOtherColliders[otherId] = contacts[i].otherCol;
      pts[i] = (ContactPoint)boxed;
    }
    _collisions[collision] = (tr, col, rb, pts);
    return collision;
  }

  private static bool IsDedicatedStub(ref bool __result) { __result = _fakeIsDedicated; return false; }
  private static bool IsServerStub(ref bool __result) { __result = _fakeIsServer; return false; }
  private static bool GetUidStub(ref long __result) { __result = _fakeSessionId; return false; }
  private static bool GetSessionIdStub(ref long __result) { __result = _fakeSessionId; return false; }
  private static bool GetPeerStub(long uid, ref ZNetPeer? __result)
  {
    __result = _connectedPeers.Contains(uid)
      ? (ZNetPeer)FormatterServices.GetUninitializedObject(typeof(ZNetPeer))
      : null;
    return false;
  }
  private static bool GetGroundHeightStub(Vector3 p, ref float __result)
  {
    __result = _fakeGroundHeightFunc != null ? _fakeGroundHeightFunc(p) : _fakeGroundHeight;
    return false;
  }
  private static bool SetGlobalKeyStub(string name) { _globalKeysSet.Add(name); return false; }
  private static bool RemoveGlobalKeyStub(string name) { _globalKeysRemoved.Add(name); return false; }
  private static bool GetWaterLevelStub(Vector3 p, ref WaterVolume previousAndOut, ref float __result)
  {
    __result = _fakeWaterLevelFunc != null ? _fakeWaterLevelFunc(p) : _fakeWaterLevel;
    return false;
  }
  private static bool GetEnvManInstanceStub(ref EnvMan? __result) { __result = _fakeEnvMan; return false; }
  private static bool GetWindDirStub(ref Vector3 __result) { __result = _fakeWindDir; return false; }
  private static bool GetWindIntensityStub(ref float __result) { __result = _fakeWindIntensity; return false; }
  private static bool GetButtonStub(string name, ref bool __result) { __result = _buttonsHeld.Contains(name); return false; }
  private static bool GetButtonDownStub(string name, ref bool __result) { __result = _buttonsDown.Contains(name); return false; }
  private static bool GetButtonUpStub(string name, ref bool __result) { __result = _buttonsUp.Contains(name); return false; }
  private static bool GetMainCameraStub(ref Camera? __result) { __result = _fakeMainCamera; return false; }
  private static bool IsOnboardStub(Character? character, ref bool __result)
  {
    __result = character != null && _onboardCharacters.Contains(character);
    return false;
  }

  private static bool InvokeRpcSelfStub(ZNetView __instance, string method, object[] parameters)
  {
    _rpcCalls.Add((0L, method, parameters));
    return false;
  }

  private static bool InvokeRpcTargetStub(ZNetView __instance, long targetID, string method, object[] parameters)
  {
    _rpcCalls.Add((targetID, method, parameters));
    return false;
  }

  private static bool InvokeRoutedRpcStub(long targetPeerID, ZDOID targetZDO, string methodName, object[] parameters)
  {
    _rpcCalls.Add((targetPeerID, methodName, parameters));
    return false;
  }

  private static bool ClaimOwnershipStub(ZNetView __instance)
  {
    _claimOwnershipCalls++;
    var zdo = (ZDO?)typeof(ZNetView).GetField("m_zdo", AnyMember)?.GetValue(__instance);
    if (_claimOwnershipSucceeds && zdo != null)
      zdo.SetOwner(_fakeSessionId);
    return false;
  }

  private static bool RegisterRpcStub(string name) { _registeredRpcs.Add(name); return false; }
  private static bool UnregisterRpcStub(string name) { _unregisteredRpcs.Add(name); return false; }

  private static bool GetPlayerStub(long playerID, ref Player? __result)
  {
    _playersById.TryGetValue(playerID, out __result);
    return false;
  }

  private static bool GetPlayerIdStub(Player __instance, ref long __result)
  {
    foreach (var kvp in _playersById)
      if (ReferenceEquals(kvp.Value, __instance)) { __result = kvp.Key; return false; }
    __result = 0L;
    return false;
  }

  private static bool GetPlayerNameStub(Player __instance, ref string __result)
  {
    __result = _playerNames.TryGetValue(__instance, out var n) ? n : "TestPlayer";
    return false;
  }

  private static bool GetCharacterOwnerStub(Character __instance, ref long __result)
  {
    if (__instance is Player p && _playerOwnerUid.TryGetValue(p, out var uid))
    {
      __result = uid;
      return false;
    }
    __result = _fakeSessionId;
    return false;
  }

  private static bool GetCharacterZdoidStub(Character __instance, ref ZDOID __result)
  {
    if (__instance is Player p && _playerZdoid.TryGetValue(p, out var id))
    {
      __result = id;
      return false;
    }
    __result = new ZDOID(1, 1);
    return false;
  }

  private static bool IsAttachedStub(Character __instance, ref bool __result)
  {
    __result = __instance is Player p && _attachedPlayers.Contains(p);
    return false;
  }

  private static bool IsAttachedToShipStub(Character __instance, ref bool __result)
  {
    __result = __instance is Player p && _attachedToShipPlayers.Contains(p);
    return false;
  }

  private static bool IsTeleportingStub(Character __instance, ref bool __result)
  {
    __result = _teleportingCharacters.Contains(__instance);
    return false;
  }

  private static bool PlayerMessageStub(Player __instance, MessageHud.MessageType type, string msg)
  {
    _playerMessages.Add((__instance, type, msg));
    return false;
  }

  private static bool IsEncumberedStub(Player __instance, ref bool __result)
  {
    __result = _encumberedPlayers.Contains(__instance);
    return false;
  }

  private static bool UseStaminaStub(Player __instance, float v)
  {
    _playerStaminaUsed.Add((__instance, v));
    var f = typeof(Player).GetField("m_stamina", AnyMember);
    if (f != null)
    {
      var cur = (float)f.GetValue(__instance)!;
      f.SetValue(__instance, Math.Max(0f, cur - v));
    }
    return false;
  }

  private static bool GetHealthStub(Character __instance, ref float __result)
  {
    __result = __instance is Player p && _playerHealth.TryGetValue(p, out var h) ? h : 100f;
    return false;
  }

  private static bool DamageStub(Character __instance, HitData hit)
  {
    if (__instance is Player p) _playerDamages.Add((p, hit));
    return false;
  }

  private static bool HaveStatusAttributeStub(SEMan __instance, StatusEffect.StatusAttribute value, ref bool __result)
  {
    if (value != StatusEffect.StatusAttribute.SailingPower) { __result = false; return false; }
    var charField = typeof(SEMan).GetField("m_character", AnyMember);
    var ch = charField?.GetValue(__instance) as Player;
    __result = ch != null && _sailingPowerPlayers.Contains(ch);
    return false;
  }

  private static bool RamCollisionEnterStub() { _ramCollisionEnterCalls++; return false; }
  private static bool RamTriggerEnterStub() { _ramTriggerEnterCalls++; return false; }
  private static bool LandInitStub() { _landInitCalls++; return false; }
  private static bool SteeringHoverStub(string message) { _steeringHoverMessages.Add(message); return false; }
  private static bool SnapRotationStub(float eulerYRotation, ref float __result) { __result = 45f; return false; }

  #endregion

  #region Helpers & Rig Factory

  protected sealed class VehicleRig
  {
    public GameObject RootGo = null!;
    public VehicleMovementController Movement = null!;
    public VehicleManager Manager = null!;
    public VehiclePiecesController Pieces = null!;
    public VehicleOnboardController Onboard = null!;
    public VehicleZSyncTransform ZSync = null!;
    public Rigidbody Body = null!;
    public ZNetView NView = null!;
    public ZDO Zdo = null!;
    public BoxCollider FloatCollider = null!;
    public BoxCollider OnboardCollider = null!;
    public Transform ShipDirection = null!;
    public ConvexHullComponent ConvexHull = null!;
    public GameObject DamageCollidersGo = null!;
  }

  protected ZDO CreateZdo(ZDOID uid, long ownerId = 100L)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    ZdoPositionField.SetValue(zdo, Vector3.zero);
    if (ownerId != 0L) zdo.SetOwner(ownerId);
    _createdZdos.Add(zdo);
    return zdo;
  }

  protected Player CreateTestPlayer(
    long playerId,
    long ownerUid = 100L,
    string name = "Player1",
    bool onboard = false,
    bool attached = false,
    bool attachedToShip = false)
  {
    var go = new GameObject($"Player_{playerId}");
    go.SetActive(false);
    var player = go.AddComponent<Player>();
    var body = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(go, body);
    SetPrivateField(player, "m_body", body);
    SetPrivateField(player, "m_stamina", 100f);

    var seman = (SEMan)FormatterServices.GetUninitializedObject(typeof(SEMan));
    typeof(SEMan).GetField("m_character", AnyMember)?.SetValue(seman, player);
    typeof(Character).GetField("m_seman", AnyMember)?.SetValue(player, seman);

    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nview);
    var zdo = CreateZdo(new ZDOID(1000L + playerId, (uint)playerId), ownerUid);
    typeof(ZNetView).GetField("m_zdo", AnyMember)?.SetValue(nview, zdo);
    typeof(Character).GetField("m_nview", AnyMember)?.SetValue(player, nview);

    _playersById[playerId] = player;
    _playerOwnerUid[player] = ownerUid;
    _playerZdoid[player] = zdo.m_uid;
    _playerNames[player] = name;
    _playerHealth[player] = 100f;
    if (onboard) _onboardCharacters.Add(player);
    if (attached) _attachedPlayers.Add(player);
    if (attachedToShip) _attachedToShipPlayers.Add(player);

    return player;
  }

  protected VehicleRig CreateVehicleRig(
    uint zdoId = 1,
    long ownerId = 100L,
    bool isLandVehicle = false,
    bool isRailVehicle = false,
    bool initialized = true,
    bool withPieces = true,
    bool withConvexHull = true)
  {
    var rootGo = new GameObject(isLandVehicle ? PrefabNames.LandVehicle : "ValheimVehicles_WaterVehicle");
    var body = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(rootGo, body);
    body.isKinematic = false;
    body.useGravity = true;
    body.position = Vector3.zero;
    body.rotation = Quaternion.identity;

    // Hierarchy: vehicle_movement / orientation + damage_colliders
    var movementChild = new GameObject("vehicle_movement");
    movementChild.transform.SetParent(rootGo.transform, false);
    var orientationChild = new GameObject(PrefabNames.VehicleShipMovementOrientation);
    orientationChild.transform.SetParent(movementChild.transform, false);
    var damageCollidersGo = new GameObject("damage_colliders");
    damageCollidersGo.transform.SetParent(movementChild.transform, false);

    var floatColliderGo = new GameObject("float_collider");
    floatColliderGo.transform.SetParent(rootGo.transform, false);
    var floatCollider = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(floatColliderGo, floatCollider);
    _boxSizes[floatCollider] = new Vector3(6f, 2f, 10f);
    _boxCenters[floatCollider] = Vector3.zero;

    var onboardColliderGo = new GameObject("onboard_collider");
    onboardColliderGo.transform.SetParent(rootGo.transform, false);
    var onboardCollider = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(onboardColliderGo, onboardCollider);
    _boxSizes[onboardCollider] = new Vector3(8f, 6f, 12f);
    _boxCenters[onboardCollider] = new Vector3(0f, 2f, 0f);

    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(rootGo, nview);
    var zdo = CreateZdo(new ZDOID(1L, zdoId), ownerId);
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(nview, zdo);

    var manager = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);
    IsLandField.SetValue(manager, isLandVehicle);
    IsRailField.SetValue(manager, isRailVehicle);
    typeof(VehicleManager).GetProperty(nameof(VehicleManager.IsInitialized))!.SetValue(manager, initialized);
    manager.m_nview = nview;
    manager.FloatCollider = floatCollider;
    manager.OnboardCollider = onboardCollider;

    var cfgSync = (VehicleConfigSyncComponent)FormatterServices.GetUninitializedObject(typeof(VehicleConfigSyncComponent));
    _unity.Registry.RegisterComponent(rootGo, cfgSync);
    var customCfg = (VehicleCustomConfig)FormatterServices.GetUninitializedObject(typeof(VehicleCustomConfig));
    typeof(VehicleConfigSyncComponent).BaseType!
      .GetField("_customConfig", AnyMember)?.SetValue(cfgSync, customCfg);
    typeof(VehicleManager).GetField("_vehicleConfigSync", AnyMember)?.SetValue(manager, cfgSync);
    typeof(VehicleManager).GetField("_hasInitVehicleConfigSync", AnyMember)?.SetValue(manager, true);
    manager.VehicleConfigSync = cfgSync;

    var piecesGo = new GameObject(PrefabNames.VehiclePiecesContainer);
    var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);
    pieces.Manager = manager;
    pieces.m_nview = nview;
    pieces.m_zdo = zdo;
    pieces.m_pieces = new List<ZNetView>();
    pieces.m_tempPieces = new List<ZNetView>();
    pieces.m_mastPieces.Clear();
    pieces.m_rudderPieces.Clear();
    pieces.m_anchorPieces = new List<ZNetView>();
    pieces.m_localRigidbody = body;
    pieces.m_syncRigidbody = body;
    var pieceDataDictField = typeof(BasePiecesController).GetField("m_prefabPieceDataItems", AnyMember);
    if (pieceDataDictField != null && pieceDataDictField.GetValue(pieces) == null)
    {
      pieceDataDictField.SetValue(pieces, Activator.CreateInstance(pieceDataDictField.FieldType));
    }
    if (withPieces) pieces.m_pieces.Add(nview);

    var convexHull = (ConvexHullComponent)FormatterServices.GetUninitializedObject(typeof(ConvexHullComponent));
    _unity.Registry.RegisterComponent(piecesGo, convexHull);
    convexHull.convexHullMeshes = new List<GameObject>();
    convexHull.convexHullMeshColliders = new List<MeshCollider>();
    if (withConvexHull)
    {
      var meshGo = new GameObject("ConvexHullMesh");
      var mc = (MeshCollider)FormatterServices.GetUninitializedObject(typeof(MeshCollider));
      _unity.Registry.RegisterComponent(piecesGo, mc);
      convexHull.convexHullMeshes.Add(meshGo);
      convexHull.convexHullMeshColliders.Add(mc);
    }
    pieces.convexHullComponent = convexHull;
    pieces.m_convexHullAPI = convexHull;
    typeof(BasePiecesController).GetProperty(nameof(BasePiecesController.IsInitialPieceActivationComplete), AnyMember)
      ?.SetValue(pieces, initialized);
    typeof(VehiclePiecesController).GetProperty(nameof(VehiclePiecesController.BaseVehicleInitState), AnyMember)
      ?.SetValue(pieces, initialized ? InitializationState.Complete : InitializationState.Pending);

    var onboard = rootGo.AddComponent<VehicleOnboardController>();
    onboard.Manager = manager;
    onboard.PiecesController = pieces;

    var zsync = (VehicleZSyncTransform)FormatterServices.GetUninitializedObject(typeof(VehicleZSyncTransform));
    _unity.Registry.RegisterComponent(rootGo, zsync);
    zsync.m_body = body;
    zsync.m_nview = nview;

    var movement = (VehicleMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(rootGo, movement);
    // Initialize field initializers that GetUninitializedObject skips
    typeof(VehicleMovementController).GetField("_anchorHelmInputQueue", AnyMember)!.SetValue(movement, new AnchorHelmInputQueue());
    typeof(VehicleMovementController).GetField("_parentSyncRoutine", AnyMember)!.SetValue(movement, new CoroutineHandle(movement));
    typeof(VehicleMovementController).GetField("_teleportWatchdogCoroutine", AnyMember)!.SetValue(movement, new CoroutineHandle(movement));
    typeof(VehicleMovementController).GetField("_rotationFixRoutine", AnyMember)!.SetValue(movement, new CoroutineHandle(movement));
    typeof(VehicleMovementController).GetField("_isInvalid", AnyMember)!.SetValue(movement, true);
    typeof(VehicleMovementController).GetField("_isLandMovementControllerInvalid", AnyMember)!.SetValue(movement, true);
    typeof(VehicleMovementController).GetField("_prevGravity", AnyMember)!.SetValue(movement, true);
    typeof(VehicleMovementController).GetField("_rudderForce", AnyMember)!.SetValue(movement, 1f);
    typeof(VehicleMovementController).GetField("_vanillaSailPosition", AnyMember)!.SetValue(movement, 1f);
    typeof(VehicleMovementController).GetField("maxYLinearVelocity", AnyMember)!.SetValue(movement, 10f);
    movement.directionalForceUnanchored = 0.15f;
    movement.directionalForceSubmarine = 0.05f;
    movement.directionalForceAnchored = 0.075f;
    movement.maxForce = 0.5f;
    movement.m_rudderSpeed = 0.5f;
    movement.m_rudderRotationMax = 30f;
    movement.m_backwardForce = 50f;
    movement.m_force = 0.5f;
    movement.m_forceDistance = 5f;
    movement.m_stearForce = 0.5f;
    movement.m_sailForceFactor = 0.1f;
    movement.m_disableLevel = -0.5f;
    movement.shouldUpdateLandInputs = true;
    movement.CanApplyWaterEdgeForce = true;
    movement.centerOfMassForceOffsetDifferenceMultiplier = 1f;
    movement.YawTorqueStrength = 20000f;
    movement.YawAccelPerError = 3f;
    movement.SideSlipDamping = 6f;
    movement.VelocityAlignRate = 4f;

    movement.m_body = body;
    movement.m_nview = nview;
    ((ValheimBaseGameShip)movement).m_nview = nview;
    movement.m_zdo = zdo;
    movement.Manager = manager;
    movement.PiecesController = pieces;
    movement.OnboardController = onboard;
    movement.MovementController = movement;
    movement.zsyncTransform = zsync;
    movement.m_floatcollider = floatCollider;
    movement.ShipDirection = orientationChild.transform;
    movement.DamageColliders = damageCollidersGo.transform;

    var mastGo = new GameObject(PrefabNames.VehicleSailMast);
    mastGo.transform.SetParent(rootGo.transform, false);
    movement.m_mastObject = mastGo;

    var sailGo = new GameObject(PrefabNames.VehicleSail);
    sailGo.transform.SetParent(rootGo.transform, false);
    movement.m_sailObject = sailGo;

    var rudderGo = new GameObject("Rudder");
    rudderGo.transform.SetParent(rootGo.transform, false);
    movement.m_rudderObject = rudderGo;

    manager.MovementController = movement;
    manager.PiecesController = pieces;
    manager.OnboardController = onboard;
    pieces.MovementController = movement;

    return new VehicleRig
    {
      RootGo = rootGo,
      Movement = movement,
      Manager = manager,
      Pieces = pieces,
      Onboard = onboard,
      ZSync = zsync,
      Body = body,
      NView = nview,
      Zdo = zdo,
      FloatCollider = floatCollider,
      OnboardCollider = onboardCollider,
      ShipDirection = orientationChild.transform,
      ConvexHull = convexHull,
      DamageCollidersGo = damageCollidersGo
    };
  }

  protected static object? InvokePrivate(object instance, string methodName, params object?[] args)
  {
    var m = instance.GetType().GetMethod(methodName, AnyMember);
    Assert.That(m, Is.Not.Null, $"Method {methodName} not found on {instance.GetType().Name}");
    return m!.Invoke(instance, args);
  }

  protected static T GetPrivateField<T>(object instance, string fieldName)
  {
    var f = instance.GetType().GetField(fieldName, AnyMember);
    Assert.That(f, Is.Not.Null, $"Field {fieldName} not found on {instance.GetType().Name}");
    return (T)f!.GetValue(instance)!;
  }

  protected static void SetPrivateField(object instance, string fieldName, object? value)
  {
    var f = instance.GetType().GetField(fieldName, AnyMember);
    Assert.That(f, Is.Not.Null, $"Field {fieldName} not found on {instance.GetType().Name}");
    f!.SetValue(instance, value);
  }

  protected static int StableHash(string str)
  {
    var num1 = 5381;
    var num2 = num1;
    for (var i = 0; i < str.Length && str[i] != '\0'; i += 2)
    {
      num1 = ((num1 << 5) + num1) ^ str[i];
      if (i == str.Length - 1 || str[i + 1] == '\0') break;
      num2 = ((num2 << 5) + num2) ^ str[i + 1];
    }
    return num1 + num2 * 1566083941;
  }

  protected static void DrainCoroutine(IEnumerator routine, int maxSteps = 50)
  {
    var steps = 0;
    while (steps < maxSteps && routine.MoveNext())
    {
      steps++;
      if (routine.Current is IEnumerator nested)
      {
        DrainCoroutine(nested, maxSteps - steps);
      }
    }
  }

  #endregion
}
