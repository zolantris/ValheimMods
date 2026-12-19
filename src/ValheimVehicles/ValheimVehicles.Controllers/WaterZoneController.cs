using System;
using System.Collections.Generic;
using System.Linq;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.Serialization;
using ValheimVehicles.Attributes;
using ValheimVehicles.Components;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Controllers;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.Structs;
using ValheimVehicles.UI;
using Zolantris.Shared;
using Logger = Jotunn.Logger;

namespace ValheimVehicles.Components;

public class WaterZoneController : CreativeModeColliderComponent, Interactable, Hoverable
{
  private const string RpcSetWaterZoneMode = "RPC_SetWaterZoneMode";
  public ZNetView? netView;
  public WaterZoneMode Mode { get; private set; } = WaterZoneMode.HideWater;
  public static readonly Dictionary<ZDOID, WaterZoneController> Instances = [];

  private VehicleDebugHelpers? _debugComponent;
  private MeshCollider? _meshCollider;
  private MeshRenderer? _mainMeshRenderer;
  private Mesh? _generatedHullMesh;
  private GameObject? _editOverlayObject;
  private MeshFilter? _editOverlayMeshFilter;
  private MeshRenderer? _editOverlayRenderer;
  private MeshCollider? _editOverlayCollider;
  private MaterialPropertyBlock? _editOverlayPropertyBlock;
  private HoverFadeText? _floatingLabel;
  private static readonly int ColorPropId = Shader.PropertyToID("_Color");
  private static Material? _debugEditMaterial;

  private GameObject? _underwaterShellObject;
  private MeshFilter? _underwaterShellMeshFilter;
  private MeshRenderer? _underwaterShellRenderer;
  private Mesh? _underwaterShellMesh;
  private MaterialPropertyBlock? _underwaterShellPropertyBlock;
  private GameObject? _waterlineCapObject;
  private MeshRenderer? _waterlineCapRenderer;
  private GameObject? _waterlineCapRestoreObject;
  private MeshRenderer? _waterlineCapRestoreRenderer;
  private float _nextUnderwaterShellCheckTime;
  private static Material? _underwaterShellMaterial;
  private static Material? _waterMaskDepthRestoreMaterial;
  private static bool _loggedWaterVolumeShaderInfo;
  private static readonly int WaterLevelPropId = Shader.PropertyToID("_WaterLevel");
  private static readonly int DensityPropId = Shader.PropertyToID("_Density");
  private static readonly int DeepStartDistancePropId = Shader.PropertyToID("_DeepStartDistance");
  private static readonly int DistortionPropId = Shader.PropertyToID("_Distortion");
  private static readonly int BlurStrengthPropId = Shader.PropertyToID("_BlurStrength");
  private static readonly int RippleSpeedPropId = Shader.PropertyToID("_RippleSpeed");
  private static readonly int DryZoneCountPropId = Shader.PropertyToID("_DryZoneCount");
  private static readonly int DryZoneInvMatricesPropId = Shader.PropertyToID("_DryZoneInvMatrices");
  private static readonly int SelfDryZoneIndexPropId = Shader.PropertyToID("_SelfDryZoneIndex");
  private static readonly Matrix4x4[] DryZoneMatrixBuffer = new Matrix4x4[UnderwaterShellCore.MaxShaderDryZones];
  private static readonly WaterZoneController?[] ActiveZoneBuffer = new WaterZoneController?[UnderwaterShellCore.MaxShaderDryZones];
  private static readonly Bounds[] ActiveZoneBoundsBuffer = new Bounds[UnderwaterShellCore.MaxShaderDryZones];
  private static readonly bool[] ConnectedClusterMaskBuffer = new bool[UnderwaterShellCore.MaxShaderDryZones];
  private static readonly int[] ClusterBfsQueueBuffer = new int[UnderwaterShellCore.MaxShaderDryZones];
  private static bool _cameraInAnyDryZone;
  public static bool IsCameraInAnyDryZone => _cameraInAnyDryZone;
  private static float _nextDryZoneGlobalSyncTime;
  private int _shaderDryZoneIndex = -1;
  private bool _isInCameraConnectedCluster = true;
  private Mesh? _lastInflatedHullMesh;
  private int _lastInflatedHullVertexCount = -1;
  private float _lastInflatedShellPadding = -1f;
  private static readonly int ShallowColorPropId = Shader.PropertyToID("_ShallowColor");
  private static readonly int DeepColorPropId = Shader.PropertyToID("_DeepColor");
  private static readonly int FresnelColorPropId = Shader.PropertyToID("_FresnelColor");

  private static Material GetUnderwaterShellMaterial()
  {
    if (_underwaterShellMaterial == null)
    {
      if (LoadValheimVehicleAssets.UnderwaterShellMaterial != null)
      {
        _underwaterShellMaterial = LoadValheimVehicleAssets.UnderwaterShellMaterial;
      }
      else
      {
        var shader = Shader.Find("ValheimVehicles/UnderwaterShell");
        if (shader != null)
          _underwaterShellMaterial = new Material(shader)
          {
            enableInstancing = true
          };
        else
          _underwaterShellMaterial = new Material(LoadValheimVehicleAssets.DoubleSidedTransparentMat)
          {
            color = new Color(0.03f, 0.16f, 0.24f, 0.65f),
            renderQueue = 3001,
            enableInstancing = true
          };
      }
    }

    return _underwaterShellMaterial;
  }

  private static Material? GetWaterMaskDepthRestoreMaterial()
  {
    var targetQueue = (WaterConfig.WaterMaskRenderQueue != null ? WaterConfig.WaterMaskRenderQueue.Value : 2899) + 2;
    if (_waterMaskDepthRestoreMaterial == null)
    {
      if (LoadValheimVehicleAssets.WaterMaskDepthRestoreMaterial != null)
      {
        _waterMaskDepthRestoreMaterial = LoadValheimVehicleAssets.WaterMaskDepthRestoreMaterial;
        _waterMaskDepthRestoreMaterial.renderQueue = targetQueue;
      }
      else
      {
        var shader = Shader.Find("ValheimVehicles/WaterMaskDepthRestore");
        if (shader != null)
        {
          _waterMaskDepthRestoreMaterial = new Material(shader)
          {
            renderQueue = targetQueue
          };
        }
      }
    }
    else if (_waterMaskDepthRestoreMaterial.renderQueue != targetQueue)
    {
      _waterMaskDepthRestoreMaterial.renderQueue = targetQueue;
    }

    return _waterMaskDepthRestoreMaterial;
  }

  private static Material GetDebugEditMaterial()
  {
    var targetQueue = WaterConfig.WaterMaskOverlayRenderQueue != null
      ? WaterConfig.WaterMaskOverlayRenderQueue.Value
      : CustomMeshCreatorCore.WaterMaskCreatorRenderQueue;
    if (_debugEditMaterial == null)
    {
      _debugEditMaterial = new Material(LoadValheimVehicleAssets.DoubleSidedTransparentMat)
      {
        color = new Color(0f, 0.55f, 1f, 0.35f),
        renderQueue = targetQueue
      };
      if (_debugEditMaterial.HasProperty("_ZWrite")) _debugEditMaterial.SetInt("_ZWrite", 0);
    }
    else if (_debugEditMaterial.renderQueue != targetQueue)
    {
      _debugEditMaterial.renderQueue = targetQueue;
    }

    return _debugEditMaterial;
  }

  private static void LogWaterVolumeShaderInfoOnce()
  {
    if (_loggedWaterVolumeShaderInfo) return;
    _loggedWaterVolumeShaderInfo = true;

    try
    {
      var waterVolume = FindObjectOfType<WaterVolume>();
      if (waterVolume == null || waterVolume.m_waterSurface == null) return;
      var mat = waterVolume.m_waterSurface.sharedMaterial;
      if (mat == null || mat.shader == null) return;

      var hasStencil = mat.HasProperty("_Stencil") || mat.HasProperty("_StencilComp") || mat.HasProperty("_StencilOp");
      LoggerProvider.LogInfo(
        $"[WaterZone] Runtime WaterVolume shader='{mat.shader.name}', renderQueue={mat.renderQueue}, passCount={mat.passCount}, hasStencilProps={hasStencil}");
    }
    catch (Exception ex)
    {
      LoggerProvider.LogDebug($"[WaterZone] Failed to inspect WaterVolume shader: {ex.Message}");
    }
  }

  public static Dictionary<ZDOID, WaterZoneCharacterData>
    WaterZoneCharacterData = new();

  private static readonly WaterZoneMembershipCore<ZDOID, WaterZoneController> Membership = new();
  private static readonly WaterZoneTransitionCore<ZDOID> PendingExits = new();
  private static readonly List<ZDOID> ExpiredExitBuffer = new();
  private static int _lastPendingExitFlushFrame = -1;

  private ZDOID instanceZdoid = ZDOID.None;

  // can be null as this may not be the type of controller
  private VehicleOnboardController? _onboardController = null;

  public enum WaterZoneControllerType
  {
    Vehicle,
    Static
  }

  public WaterZoneControllerType zoneType = WaterZoneControllerType.Static;
  public Vector3 defaultScale = Vector3.one;

  private new void Awake()
  {
    base.Awake();
    netView = GetComponent<ZNetView>();
    _mainMeshRenderer = GetComponent<MeshRenderer>();
    _onboardController = GetComponentInParent<VehicleOnboardController>();
  }

  public void Start()
  {
    if (ZNetView.m_forceDisableInit) return;

    if (netView == null) netView = GetComponent<ZNetView>();

    if (netView != null && netView.IsValid())
    {
      instanceZdoid = netView.GetZDO().m_uid;
      if (!Instances.ContainsKey(instanceZdoid))
        Instances.Add(instanceZdoid, this);
      netView.Register<int>(RpcSetWaterZoneMode, RPC_SetWaterZoneMode);
    }

    if (_onboardController) zoneType = WaterZoneControllerType.Vehicle;

    InitMaskFromNetview();
  }

  private const float ContainmentTolerance = 0.6f;

  public bool ContainsPoint(Vector3 worldPoint, float tolerance = ContainmentTolerance)
  {
    if (this == null || !isActiveAndEnabled || collider == null || !collider.enabled) return false;

    var closestPoint = collider.ClosestPoint(worldPoint);
    return WaterZoneEditModeCore.IsPointWithinZoneTolerance(worldPoint, closestPoint, tolerance);
  }

  public static bool IsPointInWaterFreeZone(Vector3 worldPoint, float tolerance = ContainmentTolerance)
  {
    if (WaterConfig.UnderwaterAccessMode.Value == WaterConfig.UnderwaterAccessModeType.Disabled)
      return false;

    if (WaterConfig.UnderwaterAccessMode.Value == WaterConfig.UnderwaterAccessModeType.Everywhere)
      return true;

    if (Instances.Count == 0) return false;

    foreach (var zone in Instances.Values)
    {
      if (zone != null && zone.ContainsPoint(worldPoint, tolerance))
        return true;
    }

    return false;
  }

  private bool IsCharacterInsideCollider(Character character)
  {
    if (character == null) return false;
    return ContainsPoint(character.GetCenterPoint(), ContainmentTolerance);
  }

  public static bool IsInWaterFreeZone(Character character)
  {
    if (WaterZoneCharacterData.Count == 0 || character == null) return false;

    var zdoid = character.GetZDOID();
    if (!WaterZoneCharacterData.TryGetValue(zdoid, out var data)) return false;

    // Fast path: verify the tracked zone is still alive and actually contains the character.
    var trackedZone = data.WaterZoneController;
    if (trackedZone != null && trackedZone.IsCharacterInsideCollider(character)) return true;

    // Stale trigger membership (e.g. missed OnTriggerExit on jump/fly/teleport/delete/rebuild):
    // evict the stale zone and check if another active zone still contains the character.
    if (trackedZone != null) Membership.Exit(zdoid, trackedZone);

    var fallbackZone = Membership.GetAnyZone(zdoid);
    while (fallbackZone != null)
    {
      if (fallbackZone.IsCharacterInsideCollider(character))
      {
        data.WaterZoneController = fallbackZone;
        return true;
      }

      Membership.Exit(zdoid, fallbackZone);
      fallbackZone = Membership.GetAnyZone(zdoid);
    }

    WaterZoneCharacterData.Remove(zdoid);
    return false;
  }

  // todo to make an overload that takes vehicleonboard controller.
  public static bool GetWaterZoneController(Character character,
    out WaterZoneController? waterZoneController
    // out VehicleOnboardController? onboardController
  )
  {
    waterZoneController = null;
    if (WaterZoneCharacterData.TryGetValue(character.GetZDOID(),
          out var characterData))
    {
      waterZoneController = characterData.WaterZoneController;
      return characterData.WaterZoneController != null;
    }
    //
    //
    // if (VehicleOnboardController.GetCharacterVehicleMovementController(zdoid,
    //       out VehicleOnboardController? vehicleOnboardController))
    // {
    //   onboardController = vehicleOnboardController;
    //   return true;
    // }

    return false;
  }

  /// <summary>
  /// Main calc for checking zones where player can be underwater
  /// </summary>
  /// <param name="character"></param>
  /// <returns></returns>
  /// <exception cref="ArgumentOutOfRangeException"></exception>
  [GameCacheValue]
  public static bool IsCharacterInWaterFreeZone(Character character)
  {
    return WaterConfig.UnderwaterAccessMode.Value switch
    {
      WaterConfig.UnderwaterAccessModeType.Disabled => false,
      WaterConfig.UnderwaterAccessModeType.Everywhere => true,
      WaterConfig.UnderwaterAccessModeType.OnboardOnly =>
        WaterZoneUtils.IsOnboard(character) || IsInWaterFreeZone(character),
      WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask =>
        WaterZoneUtils.IsOnboard(character) || IsInWaterFreeZone(character),
      WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly =>
        IsInWaterFreeZone(
          character),
      _ => throw new ArgumentOutOfRangeException()
    };
  }

  /// <summary>
  /// To be combined with onboard data. Avoid complicated logic delegating to other controllers.
  /// </summary>
  /// <param name="character"></param>
  /// <param name="waterZoneData"></param>
  /// <returns></returns>
  /// <exception cref="ArgumentOutOfRangeException"></exception>
  public static bool GetCharacterDataFromWaterZone(Character character,
    out WaterZoneCharacterData? waterZoneData)
  {
    waterZoneData = null;
    switch (WaterConfig.UnderwaterAccessMode.Value)
    {
      case WaterConfig.UnderwaterAccessModeType.Disabled:
      case WaterConfig.UnderwaterAccessModeType.Everywhere:
        waterZoneData = null;
        return false;
      case WaterConfig.UnderwaterAccessModeType.OnboardOnly:
      case WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask:
        waterZoneData =
          VehicleOnboardController.GetOnboardCharacterData(character) ??
          GetCharacterWaterZoneData(character);
        return waterZoneData != null;
      case WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly:
        waterZoneData = GetCharacterWaterZoneData(character);
        return waterZoneData != null;
      default:
        throw new ArgumentOutOfRangeException();
    }
  }

  public static WaterZoneCharacterData? GetCharacterWaterZoneData(
    Character character)
  {
    WaterZoneCharacterData.TryGetValue(character.GetZDOID(), out var data);
    return data;
  }

  private void ReleaseAllMembers()
  {
    foreach (var released in Membership.RemoveZone(this)) WaterZoneCharacterData.Remove(released);

    foreach (var pair in WaterZoneCharacterData)
      if (pair.Value.WaterZoneController == this)
        pair.Value.WaterZoneController = Membership.GetAnyZone(pair.Key);
  }

  private void OnDisable()
  {
    ReleaseAllMembers();
  }

  private new void OnDestroy()
  {
    base.OnDestroy();
    if (_generatedHullMesh != null)
    {
      Destroy(_generatedHullMesh);
      _generatedHullMesh = null;
    }

    if (_underwaterShellMesh != null)
    {
      Destroy(_underwaterShellMesh);
      _underwaterShellMesh = null;
    }

    if (_floatingLabel != null)
    {
      Destroy(_floatingLabel.gameObject);
      _floatingLabel = null;
    }

    Instances.Remove(instanceZdoid);
    ReleaseAllMembers();
  }

  private static bool TryFindOverlappingZone(
    Collider? characterCollider,
    WaterZoneController? excludeZone,
    out WaterZoneController? overlappingZone)
  {
    overlappingZone = null;
    if (characterCollider == null || !characterCollider.enabled) return false;

    var charBounds = characterCollider.bounds;
    var charTransform = characterCollider.transform;
    var charPos = charTransform.position;
    var charRot = charTransform.rotation;

    foreach (var zone in Instances.Values)
    {
      if (zone == null || zone == excludeZone || !zone.isActiveAndEnabled) continue;
      var zoneCollider = zone.collider;
      if (zoneCollider == null || !zoneCollider.enabled) continue;

      if (!charBounds.Intersects(zoneCollider.bounds)) continue;

      var zoneTransform = zoneCollider.transform;
      if (Physics.ComputePenetration(
            characterCollider, charPos, charRot,
            zoneCollider, zoneTransform.position, zoneTransform.rotation,
            out _, out _))
      {
        overlappingZone = zone;
        return true;
      }
    }

    return false;
  }

  private static void FlushExpiredPendingExits()
  {
    var frame = Time.frameCount;
    if (_lastPendingExitFlushFrame == frame) return;
    _lastPendingExitFlushFrame = frame;

    if (PendingExits.PendingCount == 0) return;

    var count = PendingExits.CollectExpired(Time.time, ExpiredExitBuffer);
    for (var i = 0; i < count; i++)
    {
      var zdoid = ExpiredExitBuffer[i];
      if (Membership.GetAnyZone(zdoid) != null) continue;

      if (WaterZoneCharacterData.TryGetValue(zdoid, out var data) &&
          data.character != null &&
          TryFindOverlappingZone(data.character.GetCollider(), null, out var overlappingZone) &&
          overlappingZone != null)
      {
        Membership.Enter(zdoid, overlappingZone);
        data.WaterZoneController = overlappingZone;
        continue;
      }

      WaterZoneCharacterData.Remove(zdoid);
    }
  }

  public void OnTriggerEnter(Collider characterCollider)
  {
    var character = characterCollider.GetComponent<Character>();
    if (character == null) return;
    var characterZdoid = character.GetZDOID();

    Membership.Enter(characterZdoid, this);
    PendingExits.CancelPendingExit(characterZdoid);

    // we do not need to keep transitioning the player between areas. This avoids an exit/entry call continuously fighting for ownership
    if (WaterZoneCharacterData.ContainsKey(characterZdoid)) return;

    WaterZoneCharacterData.Add(characterZdoid,
      new WaterZoneCharacterData(character, this));
  }

  public void OnTriggerExit(Collider characterCollider)
  {
    var character = characterCollider.GetComponent<Character>();
    if (character == null) return;

    var characterZdoid = character.GetZDOID();
    var fullyLeft = Membership.Exit(characterZdoid, this);

    if (fullyLeft)
    {
      // Check if the character's entire collider is already overlapping another WaterZone.
      if (TryFindOverlappingZone(characterCollider, this, out var overlappingZone) &&
          overlappingZone != null)
      {
        Membership.Enter(characterZdoid, overlappingZone);
        PendingExits.CancelPendingExit(characterZdoid);
        if (WaterZoneCharacterData.TryGetValue(characterZdoid, out var existingData))
          existingData.WaterZoneController = overlappingZone;
        return;
      }

      // Brief grace window prevents upward buoyancy spikes across tiny seams between adjacent masks.
      PendingExits.SchedulePendingExit(characterZdoid, Time.time);
    }
    else if (WaterZoneCharacterData.TryGetValue(characterZdoid, out var data) &&
             data.WaterZoneController == this)
    {
      data.WaterZoneController = Membership.GetAnyZone(characterZdoid);
    }
  }

  public override void SetMode(bool val)
  {
    if (collider == null) return;
    collider.isTrigger = true;
    collider.includeLayers = LayerHelpers.CharacterLayerMask;
    collider.excludeLayers = ~LayerHelpers.CharacterLayerMask;
  }

  public static List<WaterZoneController> GetOrderedActiveMasks(Vector3 referencePosition)
  {
    var masks = new List<WaterZoneController>();
    foreach (var zone in Instances.Values)
      if (zone != null && zone.gameObject != null)
        masks.Add(zone);

    masks.Sort((a, b) =>
    {
      var distA = (a.GetWorldCenter() - referencePosition).sqrMagnitude;
      var distB = (b.GetWorldCenter() - referencePosition).sqrMagnitude;
      return distA.CompareTo(distB);
    });
    return masks;
  }

  public static WaterZoneController? GetLocalPlayerCurrentMask()
  {
    var player = Player.m_localPlayer;
    if (player == null) return null;
    if (GetWaterZoneController(player, out var currentZone) && currentZone != null) return currentZone;

    if (TryFindOverlappingZone(player.GetCollider(), null, out var overlappingZone)) return overlappingZone;

    return null;
  }

  public Vector3 GetWorldCenter()
  {
    if (collider != null && collider.enabled) return collider.bounds.center;

    return transform.position;
  }

  public void SetConfiguratorVisuals(int oneBasedIndex, Color overlayColor, bool isCurrentMask)
  {
    EnsureEditOverlay();
    if (_editOverlayRenderer != null)
    {
      _editOverlayRenderer.sortingOrder = oneBasedIndex;
      _editOverlayPropertyBlock ??= new MaterialPropertyBlock();
      _editOverlayPropertyBlock.SetColor(ColorPropId, overlayColor);
      _editOverlayRenderer.SetPropertyBlock(_editOverlayPropertyBlock);
    }

    if (_editOverlayObject != null)
    {
      var scaleOffset = WaterMaskConfiguratorCore.ComputeOverlayScaleOffset(oneBasedIndex);
      _editOverlayObject.transform.localScale = Vector3.one * scaleOffset;
    }

    if (_floatingLabel == null)
    {
      _floatingLabel = HoverFadeText.CreateHoverFadeText(transform);
      if (_floatingLabel != null)
      {
        _floatingLabel.transform.SetGlobalScale(Vector3.one);
        _floatingLabel.SetFadeTime(9999f);
      }
    }

    if (_floatingLabel != null)
    {
      _floatingLabel.transform.position = GetWorldCenter() + Vector3.up * 0.5f;
      _floatingLabel.SetText(
        WaterMaskConfiguratorCore.FormatFloatingLabel(oneBasedIndex, Mode, isCurrentMask));
      _floatingLabel.Show();
    }
  }

  public static void RefreshAllConfiguratorVisuals()
  {
    if (!IsEditMode) return;

    var player = Player.m_localPlayer;
    var refPos = player != null ? player.transform.position : Vector3.zero;
    var currentMask = GetLocalPlayerCurrentMask();
    var masks = GetOrderedActiveMasks(refPos);

    for (var i = 0; i < masks.Count; i++)
    {
      var mask = masks[i];
      var color = WaterMaskConfiguratorCore.GetMaskColor(i, WaterMaskConfiguratorCore.DefaultOverlayAlpha);
      mask.SetConfiguratorVisuals(i + 1, color, mask == currentMask);
    }
  }

  public static void OnToggleEditMode(bool isDebug)
  {
    foreach (var waterMaskComponent in Instances.Values.ToList())
    {
      if (waterMaskComponent == null) continue;
      if (isDebug)
        waterMaskComponent.UseDebugComponents();
      else
        waterMaskComponent.UseHiddenComponents();
    }

    if (isDebug) RefreshAllConfiguratorVisuals();
  }

  private void CreateDebugHelperComponent()
  {
    if (_meshCollider != null) return;

    if (_debugComponent == null)
      _debugComponent = gameObject.AddComponent<VehicleDebugHelpers>();

    var boxCollider = GetComponent<BoxCollider>();
    if (boxCollider == null) return;

    _debugComponent.AddColliderToRerender(new DrawTargetColliders
    {
      collider = boxCollider,
      parent = transform,
      lineColor = new Color(0, 0.5f, 1f, 0.8f),
      width = 1f
    });
    _debugComponent.autoUpdateColliders = true;
  }

  private void EnsureEditOverlay()
  {
    if (_editOverlayObject == null)
    {
      _editOverlayObject = new GameObject("WaterMaskEditOverlay");
      _editOverlayObject.transform.SetParent(transform, false);
      _editOverlayObject.transform.localPosition = Vector3.zero;
      _editOverlayObject.transform.localRotation = Quaternion.identity;
      _editOverlayObject.transform.localScale = Vector3.one;
      _editOverlayObject.layer = LayerHelpers.PieceNonSolidLayer;

      _editOverlayMeshFilter = _editOverlayObject.AddComponent<MeshFilter>();
      _editOverlayRenderer = _editOverlayObject.AddComponent<MeshRenderer>();
      _editOverlayRenderer.sharedMaterial = GetDebugEditMaterial();
      _editOverlayRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      _editOverlayRenderer.receiveShadows = false;
      _editOverlayRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
      _editOverlayRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

      // Raycast-only collider for Hoverable/Interactable in edit mode; excludes all physics layers so it never affects character triggers.
      _editOverlayCollider = _editOverlayObject.AddComponent<MeshCollider>();
      _editOverlayCollider.convex = true;
      _editOverlayCollider.isTrigger = true;
      _editOverlayCollider.includeLayers = 0;
      _editOverlayCollider.excludeLayers = ~0;
    }

    var mainMeshFilter = GetComponent<MeshFilter>();
    if (mainMeshFilter != null)
    {
      if (_editOverlayMeshFilter != null) _editOverlayMeshFilter.sharedMesh = mainMeshFilter.sharedMesh;

      if (_editOverlayCollider != null && mainMeshFilter.sharedMesh != null)
      {
        _editOverlayCollider.sharedMesh = null;
        _editOverlayCollider.sharedMesh = mainMeshFilter.sharedMesh;
      }
    }
  }

  private bool IsPlacementGhost()
  {
    if (netView == null) netView = GetComponent<ZNetView>();
    return netView == null || !netView.IsValid() || netView.m_ghost;
  }

  private void SyncMainWaterMaskRenderer()
  {
    if (IsPlacementGhost()) return;
    if (_mainMeshRenderer == null) _mainMeshRenderer = GetComponent<MeshRenderer>();
    if (_mainMeshRenderer == null) return;

    LogWaterVolumeShaderInfoOnce();
    ApplyWaterMaskRenderQueue();

    _mainMeshRenderer.sharedMaterial = CubeMaskMaterial;
    var decision = EvaluateUnderwaterShellDecision(_mainMeshRenderer);
    ApplyWaterMaskVisualDecision(decision);
    UpdateUnderwaterShellVisuals(decision);
  }

  private void ApplyWaterMaskRenderQueue()
  {
    if (CubeMaskMaterial == null || WaterConfig.WaterMaskRenderQueue == null) return;
    var targetQueue = WaterConfig.WaterMaskRenderQueue.Value;
    if (CubeMaskMaterial.renderQueue != targetQueue) CubeMaskMaterial.renderQueue = targetQueue;
  }

  private void ApplyWaterMaskVisualDecision(UnderwaterShellVisualDecision decision)
  {
    if (_mainMeshRenderer == null) return;

    // For surface-intersecting box zones with UnderwaterShell enabled, use a thin horizontal
    // waterline depth-mask cap instead of the full 6-sided cube so water around/behind the cube
    // stays visible from outside while the water surface inside the cube is hidden.
    var useWaterlineCap = decision.SubmersionState == WaterZoneSubmersionState.IntersectingSurface &&
                          decision.ShouldRenderWaterMask &&
                          decision.ShouldRenderUnderwaterShell &&
                          _generatedHullMesh == null;

    if (useWaterlineCap)
    {
      _mainMeshRenderer.enabled = false;
      EnsureWaterlineCap();
      if (_waterlineCapObject != null)
      {
        if (!_waterlineCapObject.activeSelf) _waterlineCapObject.SetActive(true);
        var waterLevel = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;
        var bounds = collider != null ? collider.bounds : _mainMeshRenderer.bounds;
        var localY = UnderwaterShellCore.ComputeWaterlineCapLocalY(bounds.center.y, bounds.size.y, waterLevel);
        _waterlineCapObject.transform.localPosition = new Vector3(0f, localY, 0f);
        _waterlineCapObject.transform.localScale = new Vector3(1f, 0.01f, 1f);
      }

      if (_waterlineCapRenderer != null && _waterlineCapRenderer.sharedMaterial != CubeMaskMaterial)
        _waterlineCapRenderer.sharedMaterial = CubeMaskMaterial;

      var restoreMat = GetWaterMaskDepthRestoreMaterial();
      if (_waterlineCapRestoreObject != null)
      {
        _waterlineCapRestoreObject.SetActive(restoreMat != null);
        if (restoreMat != null && _waterlineCapRestoreRenderer != null &&
            _waterlineCapRestoreRenderer.sharedMaterial != restoreMat)
          _waterlineCapRestoreRenderer.sharedMaterial = restoreMat;
      }
    }
    else
    {
      if (_waterlineCapObject != null && _waterlineCapObject.activeSelf) _waterlineCapObject.SetActive(false);
      _mainMeshRenderer.enabled = decision.ShouldRenderWaterMask;
    }
  }

  private void EnsureWaterlineCap()
  {
    if (_waterlineCapObject != null) return;

    _waterlineCapObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
    _waterlineCapObject.name = "WaterMaskWaterlineCap";
    var capCollider = _waterlineCapObject.GetComponent<Collider>();
    if (capCollider != null) Destroy(capCollider);

    _waterlineCapObject.transform.SetParent(transform, false);
    _waterlineCapObject.transform.localPosition = Vector3.zero;
    _waterlineCapObject.transform.localRotation = Quaternion.identity;
    _waterlineCapObject.transform.localScale = new Vector3(1f, 0.01f, 1f);
    _waterlineCapObject.layer = LayerHelpers.IgnoreRaycastLayer;

    _waterlineCapRenderer = _waterlineCapObject.GetComponent<MeshRenderer>();
    if (_waterlineCapRenderer != null)
    {
      _waterlineCapRenderer.sharedMaterial = CubeMaskMaterial;
      _waterlineCapRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      _waterlineCapRenderer.receiveShadows = false;
      _waterlineCapRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
      _waterlineCapRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
    }

    // Companion depth-restore pass at WaterMaskRenderQueue + 2 (2901) restores _CameraDepthTexture
    // right after Valheim's WaterVolume (2900) so sky, transparents, and UnderwaterShell walls
    // (when viewed from above) are never clipped by the waterline depth mask.
    _waterlineCapRestoreObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
    _waterlineCapRestoreObject.name = "WaterMaskWaterlineCapDepthRestore";
    var restoreCollider = _waterlineCapRestoreObject.GetComponent<Collider>();
    if (restoreCollider != null) Destroy(restoreCollider);

    _waterlineCapRestoreObject.transform.SetParent(_waterlineCapObject.transform, false);
    _waterlineCapRestoreObject.transform.localPosition = Vector3.zero;
    _waterlineCapRestoreObject.transform.localRotation = Quaternion.identity;
    _waterlineCapRestoreObject.transform.localScale = Vector3.one;
    _waterlineCapRestoreObject.layer = LayerHelpers.IgnoreRaycastLayer;

    _waterlineCapRestoreRenderer = _waterlineCapRestoreObject.GetComponent<MeshRenderer>();
    if (_waterlineCapRestoreRenderer != null)
    {
      _waterlineCapRestoreRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      _waterlineCapRestoreRenderer.receiveShadows = false;
      _waterlineCapRestoreRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
      _waterlineCapRestoreRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
    }
  }

  private UnderwaterShellVisualDecision EvaluateUnderwaterShellDecision(MeshRenderer meshRenderer)
  {
    var shellEnabled = WaterConfig.UnderwaterShellEnabled != null &&
                       WaterConfig.UnderwaterShellEnabled.Value;
    var waterLevel = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;
    var bounds = collider != null ? collider.bounds : meshRenderer.bounds;
    return UnderwaterShellCore.EvaluateVisuals(
      Mode,
      shellEnabled,
      bounds.min.y,
      bounds.max.y,
      waterLevel);
  }

  private void EnsureUnderwaterShell(WaterZoneSubmersionState submersionState)
  {
    if (_underwaterShellObject == null)
    {
      _underwaterShellObject = new GameObject("WaterMaskUnderwaterShell");
      _underwaterShellObject.transform.SetParent(transform, false);
      _underwaterShellObject.transform.localPosition = Vector3.zero;
      _underwaterShellObject.transform.localRotation = Quaternion.identity;
      _underwaterShellObject.transform.localScale = Vector3.one;
      _underwaterShellObject.layer = LayerHelpers.IgnoreRaycastLayer;

      _underwaterShellMeshFilter = _underwaterShellObject.AddComponent<MeshFilter>();
      _underwaterShellRenderer = _underwaterShellObject.AddComponent<MeshRenderer>();
      _underwaterShellRenderer.sharedMaterial = GetUnderwaterShellMaterial();
      _underwaterShellRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      _underwaterShellRenderer.receiveShadows = false;
      _underwaterShellRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
      _underwaterShellRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
      _underwaterShellPropertyBlock ??= new MaterialPropertyBlock();
    }

    // Surface-intersecting box zones use flush XZ walls (padding = 0) so the shell aligns
    // exactly with WaterMaskWaterlineCap and never protrudes over surrounding water or into adjacent cubes.
    var padding = submersionState == WaterZoneSubmersionState.IntersectingSurface && _generatedHullMesh == null
      ? 0f
      : WaterConfig.UnderwaterShellPadding != null
        ? WaterConfig.UnderwaterShellPadding.Value
        : UnderwaterShellCore.DefaultShellPaddingMeters;

    if (_generatedHullMesh != null)
    {
      var currentVertCount = _generatedHullMesh.vertexCount;
      var needsInflate = _underwaterShellMesh == null ||
                         _lastInflatedHullMesh != _generatedHullMesh ||
                         _lastInflatedHullVertexCount != currentVertCount ||
                         Mathf.Abs(_lastInflatedShellPadding - padding) > 1e-4f;

      if (needsInflate)
      {
        var inflatedVerts = UnderwaterShellCore.InflateConvexHullVertices(
          _generatedHullMesh.vertices,
          _generatedHullMesh.triangles,
          padding);
        if (_underwaterShellMesh == null)
          _underwaterShellMesh = new Mesh
          {
            name = "WaterMaskUnderwaterShellHull"
          };
        else
          _underwaterShellMesh.Clear();

        _underwaterShellMesh.vertices = inflatedVerts;
        _underwaterShellMesh.triangles = _generatedHullMesh.triangles;
        _underwaterShellMesh.RecalculateNormals();
        _underwaterShellMesh.RecalculateBounds();

        _lastInflatedHullMesh = _generatedHullMesh;
        _lastInflatedHullVertexCount = currentVertCount;
        _lastInflatedShellPadding = padding;
      }

      _underwaterShellObject.transform.localScale = Vector3.one;
      if (_underwaterShellMeshFilter != null && _underwaterShellMeshFilter.sharedMesh != _underwaterShellMesh)
        _underwaterShellMeshFilter.sharedMesh = _underwaterShellMesh;
    }
    else
    {
      var mainMeshFilter = GetComponent<MeshFilter>();
      if (mainMeshFilter != null && _underwaterShellMeshFilter != null)
        _underwaterShellMeshFilter.sharedMesh = mainMeshFilter.sharedMesh;

      var bottomOffset = WaterConfig.UnderwaterShellBottomOffset != null
        ? WaterConfig.UnderwaterShellBottomOffset.Value
        : UnderwaterShellCore.DefaultBottomOffsetMeters;
      var (shellLocalPos, shellLocalScale) =
        UnderwaterShellCore.ComputeChildBoxShellTransform(transform.localScale, padding, bottomOffset);
      _underwaterShellObject.transform.localPosition = shellLocalPos;
      _underwaterShellObject.transform.localScale = shellLocalScale;
    }
  }

  private void UpdateUnderwaterShellVisuals(UnderwaterShellVisualDecision decision)
  {
    var withinDistance = true;
    if (decision.ShouldRenderUnderwaterShell && GameCamera.instance != null)
      withinDistance = UnderwaterShellCore.IsWithinRenderDistance(
        GetWorldCenter(),
        GameCamera.instance.transform.position,
        UnderwaterShellCore.DefaultMaxRenderDistanceMeters);

    var allowedByCluster = !_cameraInAnyDryZone || _isInCameraConnectedCluster;

    if (!decision.ShouldRenderUnderwaterShell || !withinDistance || !allowedByCluster)
    {
      if (_underwaterShellObject != null && _underwaterShellObject.activeSelf) _underwaterShellObject.SetActive(false);

      return;
    }

    EnsureUnderwaterShell(decision.SubmersionState);
    if (_underwaterShellObject == null || _underwaterShellRenderer == null) return;

    if (!_underwaterShellObject.activeSelf) _underwaterShellObject.SetActive(true);

    if (WaterConfig.UnderwaterShellRenderQueue != null &&
        _underwaterShellRenderer.sharedMaterial != null &&
        _underwaterShellRenderer.sharedMaterial.renderQueue != WaterConfig.UnderwaterShellRenderQueue.Value)
      _underwaterShellRenderer.sharedMaterial.renderQueue = WaterConfig.UnderwaterShellRenderQueue.Value;

    _underwaterShellPropertyBlock ??= new MaterialPropertyBlock();
    var waterLevel = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;
    var density = WaterConfig.UnderwaterShellDensity != null
      ? WaterConfig.UnderwaterShellDensity.Value
      : 0.065f;
    var deepStartDistance = WaterConfig.UnderwaterShellDeepStartDistance != null
      ? WaterConfig.UnderwaterShellDeepStartDistance.Value
      : 18f;
    var distortion = WaterConfig.UnderwaterShellDistortion != null
      ? WaterConfig.UnderwaterShellDistortion.Value
      : 0.001f;
    var blurStrength = WaterConfig.UnderwaterShellBlur != null
      ? WaterConfig.UnderwaterShellBlur.Value
      : 1.5f;
    var motionEnabled = WaterConfig.UnderwaterShellMotionEnabled == null ||
                        WaterConfig.UnderwaterShellMotionEnabled.Value;
    var motionSpeed = motionEnabled
      ? WaterConfig.UnderwaterShellMotionSpeed != null ? WaterConfig.UnderwaterShellMotionSpeed.Value : 0.374f
      : 0f;
    _underwaterShellPropertyBlock.SetFloat(WaterLevelPropId, waterLevel);
    _underwaterShellPropertyBlock.SetFloat(DensityPropId, density);
    _underwaterShellPropertyBlock.SetFloat(DeepStartDistancePropId, deepStartDistance);
    _underwaterShellPropertyBlock.SetFloat(DistortionPropId, distortion);
    _underwaterShellPropertyBlock.SetFloat(BlurStrengthPropId, blurStrength);
    _underwaterShellPropertyBlock.SetFloat(RippleSpeedPropId, motionSpeed);
    _underwaterShellPropertyBlock.SetFloat(SelfDryZoneIndexPropId, _shaderDryZoneIndex);
    if (WaterConfig.UnderwaterShellShallowColor != null)
      _underwaterShellPropertyBlock.SetColor(ShallowColorPropId, WaterConfig.UnderwaterShellShallowColor.Value);
    if (WaterConfig.UnderwaterShellDeepColor != null)
      _underwaterShellPropertyBlock.SetColor(DeepColorPropId, WaterConfig.UnderwaterShellDeepColor.Value);
    if (WaterConfig.UnderwaterShellFresnelColor != null)
      _underwaterShellPropertyBlock.SetColor(FresnelColorPropId, WaterConfig.UnderwaterShellFresnelColor.Value);
    _underwaterShellRenderer.SetPropertyBlock(_underwaterShellPropertyBlock);
  }

  private Matrix4x4 GetNormalizedDryZoneMatrix()
  {
    if (_generatedHullMesh != null)
    {
      var b = _generatedHullMesh.bounds;
      return UnderwaterShellCore.ComputeNormalizedDryZoneMatrix(transform.worldToLocalMatrix, b.center, b.size);
    }

    return UnderwaterShellCore.ComputeNormalizedDryZoneMatrix(transform.worldToLocalMatrix, Vector3.zero, Vector3.one);
  }

  private static void SyncGlobalDryZoneShaderArray()
  {
    if (Time.time < _nextDryZoneGlobalSyncTime) return;
    _nextDryZoneGlobalSyncTime = Time.time + 0.25f;

    var cam = GameCamera.instance;
    var camPos = cam != null ? cam.transform.position : Vector3.zero;
    var count = 0;

    foreach (var zone in Instances.Values)
    {
      if (zone == null) continue;
      if (count >= UnderwaterShellCore.MaxShaderDryZones ||
          !zone.isActiveAndEnabled ||
          (cam != null &&
           !UnderwaterShellCore.IsWithinRenderDistance(
             zone.GetWorldCenter(), camPos, UnderwaterShellCore.DefaultMaxRenderDistanceMeters)))
      {
        zone._shaderDryZoneIndex = -1;
        continue;
      }

      zone._shaderDryZoneIndex = count;
      ActiveZoneBuffer[count] = zone;
      ActiveZoneBoundsBuffer[count] = zone.collider != null
        ? zone.collider.bounds
        : new Bounds(zone.GetWorldCenter(), zone.transform.lossyScale);
      DryZoneMatrixBuffer[count++] = zone.GetNormalizedDryZoneMatrix();
    }

    if (count > 0 && cam != null)
    {
      _cameraInAnyDryZone = UnderwaterShellCore.TryComputeCameraConnectedCluster(
        camPos,
        ActiveZoneBoundsBuffer,
        count,
        ConnectedClusterMaskBuffer,
        ClusterBfsQueueBuffer);
      for (var i = 0; i < count; i++)
      {
        var zone = ActiveZoneBuffer[i];
        if (zone != null)
          zone._isInCameraConnectedCluster = !_cameraInAnyDryZone || ConnectedClusterMaskBuffer[i];
      }
    }
    else
    {
      _cameraInAnyDryZone = false;
    }

    Shader.SetGlobalInt(DryZoneCountPropId, count);
    if (count > 0) Shader.SetGlobalMatrixArray(DryZoneInvMatricesPropId, DryZoneMatrixBuffer);
  }

  private void LateUpdate()
  {
    FlushExpiredPendingExits();
    SyncGlobalDryZoneShaderArray();

    if (Time.time < _nextUnderwaterShellCheckTime) return;
    _nextUnderwaterShellCheckTime = Time.time + 0.25f;

    if (IsPlacementGhost()) return;

    if (_mainMeshRenderer == null) _mainMeshRenderer = GetComponent<MeshRenderer>();
    if (_mainMeshRenderer == null) return;

    SyncEditOverlayColliderForPlacement();

    var decision = EvaluateUnderwaterShellDecision(_mainMeshRenderer);
    ApplyWaterMaskRenderQueue();
    ApplyWaterMaskVisualDecision(decision);
    UpdateUnderwaterShellVisuals(decision);
  }

  private static bool IsLocalPlayerPlacingWaterMaskPiece()
  {
    var player = Player.m_localPlayer;
    if (player == null || !player.InPlaceMode()) return false;
    var selectedPiece = player.GetSelectedPiece();
    return selectedPiece != null && CustomMeshCreatorCore.IsWaterMeshRelatedPiece(selectedPiece.name);
  }

  private void SyncEditOverlayColliderForPlacement()
  {
    if (_editOverlayCollider == null) return;

    var isPlacingWaterMask = IsLocalPlayerPlacingWaterMaskPiece();
    var shouldEnableCollider = IsEditMode && !isPlacingWaterMask;
    if (_editOverlayCollider.enabled != shouldEnableCollider)
      _editOverlayCollider.enabled = shouldEnableCollider;
  }

  /// <summary>
  /// Shows the edit-mode overlay while keeping the main underwater depth mask and character trigger untouched.
  /// </summary>
  public void UseDebugComponents()
  {
    CreateDebugHelperComponent();
    SyncMainWaterMaskRenderer();
    EnsureEditOverlay();
    if (_editOverlayObject != null) _editOverlayObject.SetActive(true);
  }

  /// <summary>
  /// Hides the edit-mode overlay without touching the parent WaterZone trigger collider.
  /// </summary>
  public void UseHiddenComponents()
  {
    if (_debugComponent != null) Destroy(_debugComponent);

    SyncMainWaterMaskRenderer();
    if (_editOverlayObject != null) _editOverlayObject.SetActive(false);
    if (_floatingLabel != null) _floatingLabel.Hide();
  }

  public bool SetWaterZoneMode(WaterZoneMode mode, out string? error)
  {
    error = null;
    if (this == null || gameObject == null)
    {
      error = "Water mask no longer exists";
      return false;
    }

    Mode = mode;

    if (netView != null && netView.IsValid())
    {
      if (!netView.IsOwner()) netView.ClaimOwnership();

      var zdo = netView.GetZDO();
      if (zdo != null) zdo.Set(VehicleZdoVars.CustomMeshWaterZoneMode, (int)mode);

      netView.InvokeRPC(ZNetView.Everybody, RpcSetWaterZoneMode, (int)mode);
    }

    ApplyCurrentVisualState();
    return true;
  }

  private void RPC_SetWaterZoneMode(long sender, int rawMode)
  {
    Mode = WaterZoneEditModeCore.NormalizeMode(rawMode);
    ApplyCurrentVisualState();
  }

  public void ApplyCurrentVisualState()
  {
    if (IsEditMode)
      UseDebugComponents();
    else
      UseHiddenComponents();
  }

  public bool DeleteWaterMask(out string? error)
  {
    error = null;
    if (this == null || gameObject == null)
    {
      error = "Water mask no longer exists";
      return false;
    }

    if (netView != null && netView.IsValid())
    {
      if (!netView.IsOwner()) netView.ClaimOwnership();

      if (ZNetScene.instance != null)
      {
        ZNetScene.instance.Destroy(gameObject);
        return true;
      }

      netView.Destroy();
      return true;
    }

    Destroy(gameObject);
    return true;
  }

  public string GetHoverName()
  {
    return "Water Mask";
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public string GetHoverText()
  {
    if (!IsEditMode) return string.Empty;
    var modeLabel = WaterZoneEditModeCore.GetModeLabel(Mode);
    var useKey = Localization.instance != null
      ? Localization.instance.Localize("[<color=yellow><b>$KEY_Use</b></color>]")
      : "[E]";
    return $"Water Mask ({modeLabel})\n{useKey} Edit Water Zone";
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold || !IsEditMode) return false;
    WaterZoneEditorPanel.Show(this);
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

  private static PrimitiveType GetPrimitiveTypeFromZdo(ZDO zdo)
  {
    var primitiveType = zdo.GetInt(
      VehicleZdoVars.CustomMeshPrimitiveType,
      -1);

    // update zdo if invalid
    if (primitiveType == -1)
    {
      zdo.Set(VehicleZdoVars.CustomMeshPrimitiveType,
        (int)PrimitiveType.Cube);
      return PrimitiveType.Cube;
    }

    return (PrimitiveType)primitiveType;
  }

  public void InitPrimitive()
  {
    var zdo = netView!.GetZDO();
    if (zdo == null) return;
    var primitiveType = GetPrimitiveTypeFromZdo(zdo);
    var size = zdo.GetVec3(VehicleZdoVars.CustomMeshScale, defaultScale);
    if (size == Vector3.zero)
    {
      // invalid mesh, destroy it
      Destroy(gameObject);
      return;
    }

    var renderer = GetComponent<MeshRenderer>();
    var meshFilter = GetComponent<MeshFilter>();
    collider = GetComponent<BoxCollider>();
    collider.isTrigger = true;
    collider.includeLayers = LayerHelpers.CharacterLayerMask;
    collider.excludeLayers = ~LayerHelpers.CharacterLayerMask;

    var primitive = GameObject.CreatePrimitive(primitiveType);
    var primitiveMeshFilter = primitive.GetComponent<MeshFilter>();

    gameObject.layer = LayerHelpers.IgnoreRaycastLayer;
    renderer.sharedMaterial = CubeMaskMaterial;
    meshFilter.sharedMesh = primitiveMeshFilter.sharedMesh;
    transform.localScale = size;
    SyncSnapPointsToCollider();

    Destroy(primitive);
  }

  /// <summary>
  /// Repositions all child snappoint transforms to match the exact 8 local corners
  /// of this zone's BoxCollider so snapping always aligns cleanly with the collider bounds.
  /// </summary>
  public void SyncSnapPointsToCollider()
  {
    var boxCollider = GetComponent<BoxCollider>();
    if (boxCollider == null) return;

    var corners = WaterMaskConfiguratorCore.ComputeColliderCornerLocalPositions(
      boxCollider.center,
      boxCollider.size);
    var snapIndex = 0;
    for (var i = 0; i < transform.childCount && snapIndex < corners.Length; i++)
    {
      var child = transform.GetChild(i);
      if (child == null || !child.CompareTag("snappoint")) continue;
      child.localPosition = corners[snapIndex];
      child.localRotation = Quaternion.identity;
      child.localScale = Vector3.one;
      snapIndex++;
    }
  }

  public void ApplyConvexHullMesh(Vector3[] vertices, int[] triangles)
  {
    if (_generatedHullMesh == null)
      _generatedHullMesh = new Mesh
      {
        name = "CustomWaterMaskConvexHull"
      };
    else
      _generatedHullMesh.Clear();

    _generatedHullMesh.vertices = vertices;
    _generatedHullMesh.triangles = triangles;
    _generatedHullMesh.RecalculateNormals();
    _generatedHullMesh.RecalculateBounds();

    var meshFilter = GetComponent<MeshFilter>();
    if (meshFilter != null) meshFilter.sharedMesh = _generatedHullMesh;

    transform.localScale = Vector3.one;

    var legacyBox = GetComponent<BoxCollider>();
    if (legacyBox != null) legacyBox.enabled = false;

    if (_meshCollider == null)
    {
      _meshCollider = GetComponent<MeshCollider>();
      if (_meshCollider == null) _meshCollider = gameObject.AddComponent<MeshCollider>();
    }

    _meshCollider.sharedMesh = null;
    _meshCollider.sharedMesh = _generatedHullMesh;
    _meshCollider.convex = true;
    _meshCollider.isTrigger = true;
    _meshCollider.includeLayers = LayerHelpers.CharacterLayerMask;
    _meshCollider.excludeLayers = ~LayerHelpers.CharacterLayerMask;
    collider = _meshCollider;

    if (IsEditMode)
      UseDebugComponents();
    else
      UseHiddenComponents();
  }

  public bool RegenerateConvexHull(WaterMaskHullData hullData)
  {
    if (hullData == null || hullData.Vertices.Length < 4 || hullData.Triangles.Length < 12)
      return false;

    if (transform.parent != null)
      transform.localPosition = hullData.LocalCenter;
    else
      transform.position = hullData.LocalCenter;

    if (netView != null && netView.IsValid())
    {
      if (!netView.IsOwner()) netView.ClaimOwnership();

      var zdo = netView.GetZDO();
      if (zdo != null)
      {
        var hullBytes = CustomMeshCreatorCore.SerializeHullData(hullData.Vertices, hullData.Triangles);
        zdo.SetPosition(transform.position);
        zdo.SetRotation(transform.rotation);
        zdo.Set(VehicleZdoVars.CustomMeshScale, hullData.LocalSize);
        zdo.Set(VehicleZdoVars.CustomMeshHullData, hullBytes);
      }
    }

    ApplyConvexHullMesh(hullData.Vertices, hullData.Triangles);
    return true;
  }

  public bool RegenerateFromExistingData()
  {
    if (netView != null && netView.IsValid())
    {
      var zdo = netView.GetZDO();
      if (zdo != null)
      {
        var hullBytes = zdo.GetByteArray(VehicleZdoVars.CustomMeshHullData);
        if (CustomMeshCreatorCore.TryDeserializeHullData(hullBytes, out var vertices, out var triangles))
        {
          ApplyConvexHullMesh(vertices, triangles);
          return true;
        }
      }
    }

    InitPrimitive();
    if (IsEditMode)
      UseDebugComponents();
    else
      UseHiddenComponents();
    return true;
  }

  public void InitMaskFromNetview()
  {
    if (ZNetView.m_forceDisableInit || netView == null || !netView.IsValid()) return;
    var zdo = netView.GetZDO();
    if (zdo == null) return;

    Mode = WaterZoneEditModeCore.NormalizeMode(
      zdo.GetInt(VehicleZdoVars.CustomMeshWaterZoneMode, (int)WaterZoneMode.HideWater));

    var hullBytes = zdo.GetByteArray(VehicleZdoVars.CustomMeshHullData);
    if (CustomMeshCreatorCore.TryDeserializeHullData(hullBytes, out var vertices, out var triangles))
    {
      ApplyConvexHullMesh(vertices, triangles);
      return;
    }

    InitPrimitive();
    ApplyCurrentVisualState();
  }
}