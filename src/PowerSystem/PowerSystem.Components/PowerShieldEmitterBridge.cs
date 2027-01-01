using System.Collections.Generic;
using PowerSystem.Compute;
using PowerSystem.Config;
using PowerSystem.Enums;
using PowerSystem.Integrations;
using PowerSystem.RPC;
using PowerSystem.Services;
using PowerSystem.SharedScripts;
using PowerSystem.UI;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Components;

/// <summary>
/// Valheim bridge for PowerSystem Shield Emitters (Dome, 4x4, 8x8, Custom Convex Hull).
/// Manages physical barrier mesh/collider, shader/material visual updates (health tint,
/// cracks, hit distortion, adaptive scale), one-way exit enforcement, and player interaction.
/// </summary>
public class PowerShieldEmitterBridge :
  PowerNetworkDataEntity<PowerShieldEmitterBridge, PowerShieldEmitterComponent, PowerShieldEmitterData>,
  Hoverable,
  Interactable
{
  public static readonly List<PowerShieldEmitterBridge> Instances = new();

  private static readonly int PropShieldColor = Shader.PropertyToID("_ShieldColor");
  private static readonly int PropColor = Shader.PropertyToID("_Color");
  private static readonly int PropCrackIntensity = Shader.PropertyToID("_CrackIntensity");
  private static readonly int PropDistortionStrength = Shader.PropertyToID("_DistortionStrength");
  private static readonly int PropHitPoint = Shader.PropertyToID("_HitPoint");
  private static readonly int PropTileScale = Shader.PropertyToID("_TileScale");
  private static readonly int PropOpacity = Shader.PropertyToID("_Opacity");

  private static Material? _cachedValheimBubbleMaterial;
  private static Material? _cachedCustomShieldMaterial;

  private GameObject? _barrierObject;
  private MeshFilter? _barrierMeshFilter;
  private MeshRenderer? _barrierMeshRenderer;
  private MeshCollider? _barrierMeshCollider;
  private PowerShieldBarrierReceiver? _barrierReceiver;
  private Mesh? _runtimeMesh;
  private MaterialPropertyBlock? _propertyBlock;
  private PowerShieldMeshData? _cachedMeshData;

  private PowerShieldType _builtMeshType = (PowerShieldType)(-1);
  private float _builtRadius = -1f;
  private float _builtWidth = -1f;
  private float _builtHeight = -1f;
  private bool _meshDirty = true;

  private float _lastHoldInteractTime = -10f;
  private bool _localPlayerTrackedInside;
  private bool _localPlayerCollisionIgnored;
  private Collider? _ignoredPlayerCollider;

  public string NetworkId => Data != null ? Data.NetworkId : string.Empty;
  public bool IsBarrierDeployed => Data != null && Data.IsBarrierDeployed;
  public PowerShieldMeshData? CurrentMeshData => _cachedMeshData;
  public GameObject? BarrierObject => _barrierObject;
  public MeshCollider? BarrierCollider => _barrierMeshCollider;
  public PowerShieldVisualParameters LastVisualParameters { get; private set; }

  public void SetData(PowerShieldEmitterData data)
  {
    if (data == null) return;
    Data = data;
    Logic.SetData(data);
    _meshDirty = true;
    RefreshBarrierState(Time.time);
  }

  public void OnEnable()
  {
    if (!Instances.Contains(this))
    {
      Instances.Add(this);
    }
    EnsureBarrierChild();
    this.WaitForPowerSystemNodeData<PowerShieldEmitterData>(SetData);
  }

  public void OnDisable()
  {
    RestoreIgnoredPlayerCollision();
    Instances.Remove(this);
    Instances.RemoveAll(x => x == null);
  }

  protected override void OnDestroy()
  {
    RestoreIgnoredPlayerCollision();
    if (_runtimeMesh != null)
    {
      Destroy(_runtimeMesh);
      _runtimeMesh = null;
    }
    base.OnDestroy();
  }

  protected override void RegisterDefaultRPCs()
  {
  }

  public void Update()
  {
    RefreshBarrierState(Time.time);
    UpdateLocalPlayerOneWayExit();
  }

  public void RequestRebuildCustomHull()
  {
    _meshDirty = true;
    RefreshBarrierState(Time.time);
  }

  public void EnsureBarrierChild()
  {
    if (_barrierObject != null) return;

    var existing = transform.Find("ValheimVehicles_ShieldBarrier");
    if (existing != null)
    {
      _barrierObject = existing.gameObject;
    }
    else
    {
      _barrierObject = new GameObject("ValheimVehicles_ShieldBarrier");
      _barrierObject.transform.SetParent(transform, false);
      _barrierObject.transform.localPosition = Vector3.zero;
      _barrierObject.transform.localRotation = Quaternion.identity;
      _barrierObject.transform.localScale = Vector3.one;
      _barrierObject.layer = gameObject.layer;
    }

    _barrierMeshFilter = _barrierObject.GetComponent<MeshFilter>();
    if (_barrierMeshFilter == null) _barrierMeshFilter = _barrierObject.AddComponent<MeshFilter>();

    _barrierMeshRenderer = _barrierObject.GetComponent<MeshRenderer>();
    if (_barrierMeshRenderer == null) _barrierMeshRenderer = _barrierObject.AddComponent<MeshRenderer>();

    _barrierMeshCollider = _barrierObject.GetComponent<MeshCollider>();
    if (_barrierMeshCollider == null) _barrierMeshCollider = _barrierObject.AddComponent<MeshCollider>();

    _barrierReceiver = _barrierObject.GetComponent<PowerShieldBarrierReceiver>();
    if (_barrierReceiver == null) _barrierReceiver = _barrierObject.AddComponent<PowerShieldBarrierReceiver>();
    _barrierReceiver.Emitter = this;

    _propertyBlock ??= new MaterialPropertyBlock();
    ApplyResolvedMaterial();
  }

  public void RefreshBarrierState(float nowTime)
  {
    if (Data == null) return;
    EnsureBarrierChild();
    if (_barrierObject == null) return;

    var shouldDeploy = Data.IsBarrierDeployed;
    if (_barrierObject.activeSelf != shouldDeploy)
    {
      _barrierObject.SetActive(shouldDeploy);
      if (!shouldDeploy)
      {
        RestoreIgnoredPlayerCollision();
      }
    }

    if (!shouldDeploy)
    {
      return;
    }

    if (NeedsMeshRebuild())
    {
      RebuildBarrierMesh();
    }

    ApplyVisualParameters(nowTime);
  }

  public bool NeedsMeshRebuild()
  {
    if (Data == null) return false;
    if (_meshDirty || _cachedMeshData == null) return true;
    if (_builtMeshType != Data.ShieldType) return true;

    switch (Data.ShieldType)
    {
      case PowerShieldType.Dome:
        return !Mathf.Approximately(_builtRadius, Data.EffectiveRadius);
      case PowerShieldType.Rectangle4x4:
      case PowerShieldType.Rectangle8x8:
        return !Mathf.Approximately(_builtWidth, Data.PanelWidth) ||
               !Mathf.Approximately(_builtHeight, Data.PanelHeight);
      case PowerShieldType.Custom:
        return !Mathf.Approximately(_builtRadius, Data.ConfiguredRadius);
      default:
        return false;
    }
  }

  public void RebuildBarrierMesh()
  {
    if (Data == null) return;
    EnsureBarrierChild();

    PowerShieldMeshData meshData;
    switch (Data.ShieldType)
    {
      case PowerShieldType.Rectangle4x4:
      case PowerShieldType.Rectangle8x8:
        meshData = PowerShieldGeometryCore.BuildRectangleMeshData(Data.PanelWidth, Data.PanelHeight);
        break;
      case PowerShieldType.Custom:
      {
        var points = CollectCustomHullLocalPoints();
        var padding = PowerSystemConfig.Shield_CustomHullPadding != null
          ? PowerSystemConfig.Shield_CustomHullPadding.Value
          : 1.25f;
        meshData = PowerShieldGeometryCore.BuildConvexHullMeshData(points, padding);
        Data.SetCustomHullSurfaceArea(meshData.SurfaceArea);
        break;
      }
      case PowerShieldType.Dome:
      default:
        meshData = PowerShieldGeometryCore.BuildDomeMeshData(Data.EffectiveRadius);
        break;
    }

    _cachedMeshData = meshData;
    _builtMeshType = Data.ShieldType;
    _builtRadius = Data.ShieldType == PowerShieldType.Dome ? Data.EffectiveRadius : Data.ConfiguredRadius;
    _builtWidth = Data.PanelWidth;
    _builtHeight = Data.PanelHeight;
    _meshDirty = false;

    if (_runtimeMesh == null)
    {
      _runtimeMesh = new Mesh { name = $"PowerShieldMesh_{Data.ShieldType}" };
    }
    else
    {
      _runtimeMesh.Clear();
    }

    _runtimeMesh.vertices = meshData.Vertices;
    _runtimeMesh.triangles = meshData.Triangles;
    _runtimeMesh.normals = meshData.Normals;
    _runtimeMesh.uv = meshData.Uvs;
    _runtimeMesh.RecalculateBounds();

    if (_barrierMeshFilter != null)
    {
      _barrierMeshFilter.sharedMesh = _runtimeMesh;
    }

    if (_barrierMeshCollider != null)
    {
      _barrierMeshCollider.sharedMesh = null;
      _barrierMeshCollider.sharedMesh = _runtimeMesh;
      _barrierMeshCollider.convex = Data.ShieldType == PowerShieldType.Custom;
      _barrierMeshCollider.enabled = true;
    }
  }

  public List<Vector3> CollectCustomHullLocalPoints()
  {
    var hostPoints = PowerRuntimeHost.VehicleHullPointsProvider?.Invoke(gameObject);
    if (hostPoints != null && hostPoints.Count >= 4)
    {
      return hostPoints;
    }

    var localPoints = new List<Vector3>();
    var scanRadius = Data != null && Data.ConfiguredRadius > 1f
      ? Data.ConfiguredRadius
      : (PowerSystemConfig.Shield_CustomScanRadius != null ? PowerSystemConfig.Shield_CustomScanRadius.Value : 16f);

    var colliders = Physics.OverlapSphere(transform.position, scanRadius);
    if (colliders != null)
    {
      for (var i = 0; i < colliders.Length; i++)
      {
        var col = colliders[i];
        if (col == null) continue;
        if (_barrierObject != null && col.transform.IsChildOf(_barrierObject.transform)) continue;
        if (col.isTrigger) continue;

        var b = col.bounds;
        var min = b.min;
        var max = b.max;
        AddLocalPoint(localPoints, min);
        AddLocalPoint(localPoints, new Vector3(max.x, min.y, min.z));
        AddLocalPoint(localPoints, new Vector3(min.x, max.y, min.z));
        AddLocalPoint(localPoints, new Vector3(min.x, min.y, max.z));
        AddLocalPoint(localPoints, new Vector3(max.x, max.y, min.z));
        AddLocalPoint(localPoints, new Vector3(max.x, min.y, max.z));
        AddLocalPoint(localPoints, new Vector3(min.x, max.y, max.z));
        AddLocalPoint(localPoints, max);
      }
    }

    return localPoints;
  }

  private void AddLocalPoint(List<Vector3> points, Vector3 worldPoint)
  {
    points.Add(transform.InverseTransformPoint(worldPoint));
  }

  public void ApplyVisualParameters(float nowTime)
  {
    if (Data == null || _barrierMeshRenderer == null) return;
    _propertyBlock ??= new MaterialPropertyBlock();

    var boundsExtent = _cachedMeshData != null ? _cachedMeshData.BoundsExtent : Data.EffectiveRadius;
    var visual = PowerShieldVisualCore.Evaluate(
      Data.ShieldType,
      Data.NormalizedHealth,
      nowTime,
      Data.LastHitTime,
      Data.LastHitPoint,
      Data.EffectiveRadius,
      Data.PanelWidth,
      Data.PanelHeight,
      boundsExtent);
    LastVisualParameters = visual;

    _propertyBlock.SetColor(PropShieldColor, visual.TintColor);
    _propertyBlock.SetColor(PropColor, visual.TintColor);
    _propertyBlock.SetFloat(PropCrackIntensity, visual.CrackIntensity);
    _propertyBlock.SetFloat(PropDistortionStrength, visual.DistortionStrength);
    _propertyBlock.SetVector(PropHitPoint, new Vector4(visual.HitPoint.x, visual.HitPoint.y, visual.HitPoint.z, 1f));
    _propertyBlock.SetFloat(PropTileScale, visual.AdaptiveTileScale);
    _propertyBlock.SetFloat(PropOpacity, visual.Opacity);
    _barrierMeshRenderer.SetPropertyBlock(_propertyBlock);
  }

  public void ApplyResolvedMaterial()
  {
    if (_barrierMeshRenderer == null) return;
    var mat = ResolveShieldMaterial();
    if (mat != null)
    {
      _barrierMeshRenderer.sharedMaterial = mat;
    }
  }

  public static Material? ResolveShieldMaterial()
  {
    var preferValheim = PowerSystemConfig.Shield_UseValheimBubbleMaterialFirst != null &&
                        PowerSystemConfig.Shield_UseValheimBubbleMaterialFirst.Value;

    if (preferValheim)
    {
      var vanilla = TryResolveValheimShieldBubbleMaterial();
      if (vanilla != null) return vanilla;
    }

    if (_cachedCustomShieldMaterial != null) return _cachedCustomShieldMaterial;

    var custom = PowerRuntimeHost.ShieldMaterialProvider?.Invoke();
    if (custom != null)
    {
      _cachedCustomShieldMaterial = custom;
      return custom;
    }

    return TryResolveValheimShieldBubbleMaterial();
  }

  internal static void ResetMaterialCacheForTests()
  {
    _cachedValheimBubbleMaterial = null;
    _cachedCustomShieldMaterial = null;
  }

  private static Material? TryResolveValheimShieldBubbleMaterial()
  {
    if (_cachedValheimBubbleMaterial != null) return _cachedValheimBubbleMaterial;
    if (ZNetScene.instance == null) return null;

    var prefab = ZNetScene.instance.GetPrefab("piece_shieldgenerator");
    if (prefab == null) return null;

    var shieldGen = prefab.GetComponentInChildren<ShieldGenerator>(true);
    if (shieldGen == null || shieldGen.m_shieldDome == null) return null;

    var renderer = shieldGen.m_shieldDome.GetComponentInChildren<MeshRenderer>(true);
    if (renderer != null && renderer.sharedMaterial != null)
    {
      _cachedValheimBubbleMaterial = renderer.sharedMaterial;
      return _cachedValheimBubbleMaterial;
    }

    return null;
  }

  public bool IsWorldPointInsideShield(Vector3 worldPoint)
  {
    if (Data == null) return false;
    var local = transform.InverseTransformPoint(worldPoint);
    return PowerShieldGeometryCore.IsPointInsideShield(
      Data.ShieldType,
      local,
      Data.EffectiveRadius,
      Data.PanelWidth,
      Data.PanelHeight,
      _cachedMeshData?.FacePlanes);
  }

  public bool ShouldAllowAttackFromWorldPoint(Vector3 worldOrigin)
  {
    if (Data == null) return false;
    var isInside = IsWorldPointInsideShield(worldOrigin);
    return PowerShieldGeometryCore.ShouldAllowAttack(Data.AttackMode, isInside);
  }

  public void ReceiveImpactDamage(float damage, Vector3 hitPoint)
  {
    if (Data == null || !Data.IsBarrierDeployed) return;
    if (float.IsNaN(damage) || float.IsInfinity(damage) || damage <= 0f) return;

    var zdo = m_nview != null && m_nview.IsValid() ? m_nview.GetZDO() : Data.zdo;
    if (zdo != null && zdo.IsValid())
    {
      PowerShieldRPC.Request_DamageShield(zdo.m_uid, damage, hitPoint);
    }
    else
    {
      var result = Logic.ApplyDamage(damage, hitPoint, Time.time);
      if (result.Absorbed)
      {
        OnShieldHitVisual(hitPoint, result.NormalizedHealth, result.TriggeredOverload);
      }
    }
  }

  public void OnShieldHitVisual(Vector3 hitPoint, float normalizedHealth, bool overloaded)
  {
    if (Data != null)
    {
      Data.LastHitPoint = hitPoint;
      Data.LastHitTime = Time.time;
    }

    RefreshBarrierState(Time.time);
  }

  internal void UpdateLocalPlayerOneWayExit()
  {
    if (Data == null || !Data.IsBarrierDeployed || _barrierMeshCollider == null)
    {
      RestoreIgnoredPlayerCollision();
      return;
    }

    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null)
    {
      RestoreIgnoredPlayerCollision();
      return;
    }

    var playerCollider = localPlayer.GetComponent<Collider>();
    if (playerCollider == null) return;

    var allowOneWay = PowerSystemConfig.Shield_AllowOneWayExit == null || PowerSystemConfig.Shield_AllowOneWayExit.Value;
    var playerPos = localPlayer.transform.position;
    var isInside = IsWorldPointInsideShield(playerPos);
    var isNearBoundary = IsNearBarrierBoundary(playerPos);

    var shouldPassThrough = PowerShieldGeometryCore.EvaluateOneWayExitPassThrough(
      _localPlayerTrackedInside,
      isInside,
      isNearBoundary,
      allowOneWay,
      out _localPlayerTrackedInside);

    if (shouldPassThrough != _localPlayerCollisionIgnored || _ignoredPlayerCollider != playerCollider)
    {
      if (_ignoredPlayerCollider != null && _ignoredPlayerCollider != playerCollider)
      {
        Physics.IgnoreCollision(_barrierMeshCollider, _ignoredPlayerCollider, false);
      }

      Physics.IgnoreCollision(_barrierMeshCollider, playerCollider, shouldPassThrough);
      _localPlayerCollisionIgnored = shouldPassThrough;
      _ignoredPlayerCollider = shouldPassThrough ? playerCollider : null;
    }
  }

  private bool IsNearBarrierBoundary(Vector3 worldPoint)
  {
    if (Data == null) return false;
    var local = transform.InverseTransformPoint(worldPoint);
    switch (Data.ShieldType)
    {
      case PowerShieldType.Dome:
      {
        var dist = local.magnitude;
        return Mathf.Abs(dist - Data.EffectiveRadius) <= 2.25f;
      }
      case PowerShieldType.Rectangle4x4:
      case PowerShieldType.Rectangle8x8:
      {
        var halfW = Data.PanelWidth * 0.5f + 1f;
        var halfH = Data.PanelHeight * 0.5f + 1f;
        return Mathf.Abs(local.z) <= 2.0f && Mathf.Abs(local.x) <= halfW && Mathf.Abs(local.y) <= halfH;
      }
      case PowerShieldType.Custom:
      {
        var planes = _cachedMeshData?.FacePlanes;
        if (planes == null || planes.Length == 0) return true;
        var minAbsDist = float.PositiveInfinity;
        for (var i = 0; i < planes.Length; i++)
        {
          var d = Mathf.Abs(planes[i].GetSignedDistance(local));
          if (d < minAbsDist) minAbsDist = d;
        }
        return minAbsDist <= 2.25f;
      }
      default:
        return false;
    }
  }

  private void RestoreIgnoredPlayerCollision()
  {
    if (_localPlayerCollisionIgnored && _barrierMeshCollider != null && _ignoredPlayerCollider != null)
    {
      Physics.IgnoreCollision(_barrierMeshCollider, _ignoredPlayerCollider, false);
    }
    _localPlayerCollisionIgnored = false;
    _ignoredPlayerCollider = null;
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    var zdo = m_nview != null && m_nview.IsValid() ? m_nview.GetZDO() : Data?.zdo;
    if (hold)
    {
      if (Time.unscaledTime - _lastHoldInteractTime < 0.75f) return true;
      _lastHoldInteractTime = Time.unscaledTime;
      if (zdo == null || !zdo.IsValid()) return false;
      PowerUIEvents.RequestOpenPowerPiece(zdo, GetHoverName());
      return true;
    }

    if (Data == null) return false;
    var nextEnabled = !Data.IsUserEnabled;
    if (zdo != null && zdo.IsValid())
    {
      PowerShieldRPC.Request_ToggleShield(zdo.m_uid, nextEnabled);
    }
    else
    {
      Data.SetUserEnabled(nextEnabled);
    }

    RefreshBarrierState(Time.time);
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

  public string GetHoverText()
  {
    var title = GetHoverName();
    if (Data == null) return title;

    var stateText = FormatStateLabel(Data);
    var integrityLabel = PowerLocalization.Localize(PowerLocalization.Key_ShieldIntegrityLabel, "Integrity");
    var upkeepLabel = PowerLocalization.Localize(PowerLocalization.Key_ShieldUpkeepLabel, "Upkeep");
    var attackModeLabel = PowerLocalization.Localize(PowerLocalization.Key_ShieldAttackModeLabel, "Attack Rule");
    var attackModeText = Data.AttackMode == PowerShieldAttackMode.AllowInteriorAttacks
      ? PowerLocalization.Localize(PowerLocalization.Key_ShieldAttackModeAllowInterior, "Allow Interior Attacks")
      : PowerLocalization.Localize(PowerLocalization.Key_ShieldAttackModeBlockBoth, "Block Both Sides");
    var toggleHint = PowerLocalization.Localize(
      PowerLocalization.Key_ShieldInteractToggle,
      "[<color=yellow><b>$KEY_Use</b></color>] Toggle Shield");
    var settingsHint = PowerLocalization.Localize(
      PowerLocalization.Key_ShieldInteractSettings,
      "[<color=yellow><b>Hold $KEY_Use</b></color>] Power & Shield Settings");

    var extra = Data.ShieldType == PowerShieldType.Dome
      ? $"\n{PowerLocalization.Localize(PowerLocalization.Key_ShieldRadiusLabel, "Radius")}: {MathUtils.RoundToHundredth(Data.EffectiveRadius)}m / {MathUtils.RoundToHundredth(Data.EffectiveMaxRadius)}m"
      : string.Empty;

    return $"{title} [{stateText}]\n" +
           $"{integrityLabel}: {Mathf.RoundToInt(Data.Health)}/{Mathf.RoundToInt(Data.MaxHealth)} ({Mathf.RoundToInt(Data.NormalizedHealth * 100f)}%)\n" +
           $"{upkeepLabel}: {MathUtils.RoundToHundredth(Data.ComputeUpkeepPerSecond())} Eitr/s (Transfer: {MathUtils.RoundToHundredth(Data.AvailableGeneratorTransferRate)} Eitr/s)\n" +
           $"{attackModeLabel}: {attackModeText}{extra}\n" +
           $"{toggleHint}\n{settingsHint}";
  }

  public string GetHoverName()
  {
    if (Data == null) return PowerLocalization.Localize(PowerLocalization.Key_ShieldEmitterDomeName, "Shield Emitter (Dome)");
    return Data.ShieldType switch
    {
      PowerShieldType.Rectangle4x4 => PowerLocalization.Localize(PowerLocalization.Key_ShieldEmitter4x4Name, "Shield Emitter (4x4)"),
      PowerShieldType.Rectangle8x8 => PowerLocalization.Localize(PowerLocalization.Key_ShieldEmitter8x8Name, "Shield Emitter (8x8)"),
      PowerShieldType.Custom => PowerLocalization.Localize(PowerLocalization.Key_ShieldEmitterCustomName, "Shield Emitter (Custom)"),
      _ => PowerLocalization.Localize(PowerLocalization.Key_ShieldEmitterDomeName, "Shield Emitter (Dome)")
    };
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public static string FormatStateLabel(PowerShieldEmitterData data)
  {
    if (data == null) return string.Empty;
    if (data.IsOverloaded)
    {
      var fmt = PowerLocalization.Localize(PowerLocalization.Key_ShieldCooldownFormat, "Overloaded ({0}s)");
      return string.Format(fmt, Mathf.CeilToInt(data.CooldownRemainingSeconds));
    }

    return data.CurrentState switch
    {
      PowerShieldState.Active => PowerLocalization.Localize(PowerLocalization.Key_ShieldStateActive, "Active"),
      PowerShieldState.Disabled => PowerLocalization.Localize(PowerLocalization.Key_ShieldStateDisabled, "Disabled"),
      PowerShieldState.Overloaded => PowerLocalization.Localize(PowerLocalization.Key_ShieldStateOverloaded, "Overloaded"),
      _ => PowerLocalization.Localize(PowerLocalization.Key_ShieldStateUnpowered, "Unpowered")
    };
  }
}
