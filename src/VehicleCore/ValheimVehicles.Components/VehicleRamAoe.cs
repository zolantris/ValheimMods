using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Serialization;
using ValheimVehicles.Components;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;
using ValheimVehicles.Components;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.Helpers;
using ValheimVehicles.Services;
using Zolantris.ModUtils;
using Logger = Jotunn.Logger;

namespace ValheimVehicles.Helpers;

public class VehicleRamAoe : ValheimAoe, IDeferredTrigger
{
  // Typeof PrefabTiers
  public string materialTier;
  public static List<VehicleRamAoe> RamInstances = [];

  public static HitData.DamageTypes baseDamage;

  [FormerlySerializedAs("minimumVelocityToTriggerHit")]
  public float MinimumVelocityToTriggerHit = 0.5f;

  public VehicleManager? m_vehicle;
  public RamPrefabRegistry.RamType m_RamType;

  [FormerlySerializedAs("m_isVehicleRam")]
  public bool IsVehicleRamType = false;
  private float RamDamageOverallMultiplier = 1f;

  // a catch all to bail and not do damage. This can be set on vehicles to lock in damage at specific speeds and settings.
  public bool CanDamage = true;

  // damages
  public int RamDamageToolTier;
  public float PercentageDamageToSelf = 0f;
  public float RamBasePickAxeDamage = 0f;
  public float RamBaseSlashDamage = 0f;
  public float RamBasePierceDamage = 0f;
  public float RamBaseChopDamage = 0f;
  public float RamBaseBluntDamage = 0f;
  public float RamBaseMaximumDamage = 0f;

  // damage ratios
  public float chopDamageRatio;
  public float pickaxeDamageRatio;
  public float slashDamageRatio;
  public float pierceDamageRatio;
  public float bluntDamageRatio;

  public bool CanDamageSelf = true;
  public bool CanHitWhileHauling = true;
  public float DamageIncreasePercentagePerTier = 1;
  public float MaxVelocityMultiplier = 1f;
  public bool HasMaxDamageCap = RamConfig.HasMaximumDamageCap != null && RamConfig.HasMaximumDamageCap.Value;
  public HitData.DamageTypes selfDamage;
  public Collider[] selfHitColliders = new Collider[50];

  private float _disableTime = 0f;
  private const float _disableTimeMax = 0.5f;
  public static bool CanHitOwners = true;

  public bool isReadyForCollisions { get; set; }
  public bool isRebuildingCollisions
  {
    get;
    set;
  }

  private Rigidbody rigidbody;

  public static List<string> PiecesToMoveOnToVehicle = ["Cart", "Catapult", PrefabNames.LandVehicle];
  public static Regex ExclusionPattern;

  public static readonly Dictionary<Collider, int> ColliderVehicleIdMap = new();
  public static readonly List<Collider> m_collidersCache = new();

  public static void RegisterVehicleColliders(VehicleManager vehicle)
  {
    var id = vehicle.PersistentZdoId;
    foreach (var collider in vehicle.GetComponentsInChildren<Collider>(true))
    {
      if (!collider) continue;
      // var colliderName = collider.name;

      // todo possibly skip treads in this map. Or make a dictionary to skip on certain conditions. 
      // if (PrefabNames.IsVehicleTreadCollider(colliderName)) continue;
      ColliderVehicleIdMap[collider] = id;
    }
  }

  private RamVariantKind GetRamVariantKind()
  {
    return m_RamType switch
    {
      RamPrefabRegistry.RamType.LandVehicle => RamVariantKind.LandVehicle,
      RamPrefabRegistry.RamType.WaterVehicle => RamVariantKind.WaterVehicle,
      RamPrefabRegistry.RamType.Stake => RamVariantKind.Stake,
      RamPrefabRegistry.RamType.Blade => RamVariantKind.Blade,
      _ => throw new ArgumentOutOfRangeException()
    };
  }

  public float GetMinimumVelocityToTriggerRam()
  {
    var val = IsVehicleRamType ? RamConfig.VehicleMinimumVelocityToTriggerHit.Value : RamConfig.MinimumVelocityToTriggerHit.Value;
    return VehicleRamAoeMath.ComputeMinimumVelocity(val, GetRamVariantKind());
  }

  public float GetPercentageDamageToVehicle()
  {
    if (m_RamType is RamPrefabRegistry.RamType.LandVehicle or RamPrefabRegistry.RamType.WaterVehicle)
    {
      return RamConfig.VehiclePercentageDamageToCollisionArea.Value;
    }
    return RamConfig.PercentageDamageToSelf.Value;
  }

  public int GetToolTier()
  {
    if (m_RamType == RamPrefabRegistry.RamType.LandVehicle)
    {
      return RamConfig.LandVehicleRamToolTier.Value;
    }
    if (m_RamType == RamPrefabRegistry.RamType.WaterVehicle)
    {
      return RamConfig.WaterVehicleRamToolTier.Value;
    }
    return RamConfig.RamDamageToolTier.Value;
  }

  public static float VehicleHitForce = 1f;

  public void InitializeFromConfig()
  {
    // must set this first.
    IsVehicleRamType = m_RamType is RamPrefabRegistry.RamType.LandVehicle or RamPrefabRegistry.RamType.WaterVehicle;
    // local config values
    MinimumVelocityToTriggerHit = GetMinimumVelocityToTriggerRam();
    DamageIncreasePercentagePerTier = RamConfig.DamageIncreasePercentagePerTier.Value;
    PercentageDamageToSelf = GetPercentageDamageToVehicle();
    CanHitWhileHauling = RamConfig.CanHitWhileHauling.Value;
    RamDamageToolTier = GetToolTier();
    CanDamageSelf = IsVehicleRamType ? RamConfig.VehicleRamCanDamageSelf.Value : RamConfig.CanDamageSelf.Value;

    switch (m_RamType)
    {
      case RamPrefabRegistry.RamType.LandVehicle:
      case RamPrefabRegistry.RamType.WaterVehicle:
        RamBaseMaximumDamage = RamConfig.RamBaseMaximumDamage.Value;
        MaxVelocityMultiplier = RamConfig.VehicleMaxVelocityMultiplier.Value;
        RamBaseSlashDamage = RamConfig.VehicleRamBaseSlashDamage.Value;
        RamBasePierceDamage = RamConfig.VehicleRamBasePierceDamage.Value;
        RamBaseBluntDamage = RamConfig.VehicleRamBaseBluntDamage.Value;
        RamBasePickAxeDamage = RamConfig.VehicleRamBasePickAxeDamage.Value;
        RamBaseChopDamage = RamConfig.VehicleRamBaseChopDamage.Value;
        m_hitTerrain = RamConfig.VehicleRamCanHitEnvironmentOrTerrain.Value;
        m_hitProps = RamConfig.VehicleRamCanHitEnvironmentOrTerrain.Value;
        m_hitCharacters = RamConfig.VehicleRamCanHitCharacters.Value;
        m_hitFriendly = RamConfig.VehicleRamCanHitFriendly.Value;
        m_hitEnemy = RamConfig.VehicleRamCanHitEnemies.Value;
        m_hitParent = RamConfig.VehicleRamCanDamageSelf.Value;
        m_attackForce = VehicleHitForce;
        break;
      case RamPrefabRegistry.RamType.Stake:
      case RamPrefabRegistry.RamType.Blade:
        RamBaseMaximumDamage = RamConfig.VehicleRamBaseMaximumDamage.Value;
        MaxVelocityMultiplier = RamConfig.MaxVelocityMultiplier.Value;
        RamBaseSlashDamage = RamConfig.RamBaseSlashDamage.Value;
        RamBasePierceDamage = RamConfig.RamBasePierceDamage.Value;
        RamBaseBluntDamage = RamConfig.RamBaseBluntDamage.Value;
        RamBasePickAxeDamage = RamConfig.RamBasePickAxeDamage.Value;
        RamBaseChopDamage = RamConfig.RamBaseChopDamage.Value;

        m_hitTerrain = RamConfig.CanHitEnvironmentOrTerrain.Value;
        m_hitProps = RamConfig.CanHitEnvironmentOrTerrain.Value;
        m_hitCharacters = RamConfig.CanHitCharacters.Value;
        m_hitFriendly = RamConfig.CanHitFriendly.Value;
        m_hitEnemy = RamConfig.CanHitEnemies.Value;
        m_hitParent = RamConfig.CanDamageSelf.Value;
        m_attackForce = 0.1f;
        break;
      default:
        throw new ArgumentOutOfRangeException();
    }

    m_blockable = false;
    m_dodgeable = false;
    m_hitInterval = VehicleRamAoeMath.ClampHitInterval(RamConfig.RamHitInterval.Value);

    // todo need to tweak this
    m_damageSelf = !RamConfig.CanDamageSelf.Value ? 0 : 1;
    m_toolTier = RamDamageToolTier;
    m_attackForce = 5;

    var baseRadius = IsVehicleRamType ? RamConfig.VehicleRamHitRadius.Value : RamConfig.HitRadius.Value;
    m_radius = VehicleRamAoeMath.ComputeHitRadius(baseRadius, GetRamVariantKind());

    m_useTriggers = true;
    m_triggerEnterOnly = !IsVehicleRamType && RamConfig.AllowContinuousDamage.Value;
    m_useCollider = null;
    m_useAttackSettings = true;
    m_ttl = 0;

    // must be called otherwise nothing will happen when this InitializeConfig is called
    SetBaseDamageFromConfig();
  }

  public float GetTotalDamage(float slashDamage, float bluntDamage,
    float chopDamage,
    float pickaxeDamage, float pierceDamage)
  {
    return VehicleRamAoeMath.ComputeTotalDamage(slashDamage, bluntDamage, chopDamage, pickaxeDamage, pierceDamage);
  }

  public void InitAoe()
  {
    m_attackForce = 0f;
    base.Awake();
  }

  public override void Awake()
  {
    if (!RamInstances.Contains(this)) RamInstances.Add(this);
    ExclusionPattern = GenerateRegexFromList(PiecesToMoveOnToVehicle);
    rigidbody = GetComponent<Rigidbody>();

    // Prevents problems with items and other objects. Letting collisions hit every layer is not optimal so scoping to only includes/excludes layers is better.
    // rigidbody.excludeLayers = LayerHelpers.RamColliderExcludeLayers;
    // rigidbody.includeLayers = LayerHelpers.PhysicalLayers;
  }

  public void OnBoundsRebuildStart()
  {
    isRebuildingCollisions = true;
    _disableTime = Time.fixedTime + _disableTimeMax;
  }

  public override void OnDisable()
  {
    if (RamInstances.Contains(this)) RamInstances.Remove(this);

    base.OnDisable();
  }

  public void OnDestroy()
  {
    ColliderVehicleIdMap.RemoveNullKeys();
  }

  public void Start()
  {
    // must initialize after Awake so we can set these values after AddComponent is called.
    InitializeFromConfig();
    InitAoe();

    Invoke(nameof(UpdateReadyForCollisions), 1f);
  }

  public override void OnEnable()
  {
    if (!RamInstances.Contains(this)) RamInstances.Add(this);

    UpdateColliderCache();

    Invoke(nameof(UpdateReadyForCollisions), 1f);
    base.OnEnable();
  }

  public void UpdateReadyForCollisions()
  {
    CancelInvoke(nameof(UpdateReadyForCollisions));
    if (!m_nview)
    {
      isReadyForCollisions = false;
      Invoke(nameof(UpdateReadyForCollisions), 1);
      return;
    }

    var isVehicleChild = m_nview.GetZDO().GetInt(VehicleZdoVars.MBParentId);
    if (isVehicleChild == 0)
    {
      isReadyForCollisions = true;
      return;
    }

    // Must be within the BaseVehiclePieces after initialization otherwise this AOE could attempt to damage items within the raft ball
    var root = transform.root;
    var rootName = root.name;

    var isChildOfBaseVehicle =
      PrefabNames.IsVehicle(rootName) ||
      rootName.StartsWith(PrefabNames.VehiclePiecesContainer) ||
      rootName.StartsWith(
        PrefabNames
          .VehicleMovingPiecesContainer);
    if (!isChildOfBaseVehicle)
    {
      isReadyForCollisions = false;
      Invoke(nameof(UpdateReadyForCollisions), 1);
      return;
    }

    isReadyForCollisions = true;
  }

  public float GetRelativeVelocity(Collider collider)
  {
    var colliderVelocity = collider.attachedRigidbody != null ? collider.attachedRigidbody.linearVelocity : Vector3.zero;
    var hasVehicle = m_vehicle != null && m_vehicle.MovementController != null && m_vehicle.MovementController.m_body != null;
    var vehicleVelocity = hasVehicle ? m_vehicle!.MovementController!.m_body.linearVelocity : Vector3.zero;
    return VehicleRamAoeMath.ComputeRelativeVelocityMagnitude(colliderVelocity, vehicleVelocity, hasVehicle);
  }

  public bool UpdateDamageFromVelocityCollider(Collider collider)
  {
    if (!collider) return false;
    var relativeVelocity = GetRelativeVelocity(collider);
    // reset damage to base damage if one of these is not available, will still recalculate later
    // exit to apply damage that has no velocity
    if (IsVehicleRamType && m_vehicle == null &&
        collider.attachedRigidbody == null)
    {
      m_damage = baseDamage;
      return false;
    }

    return UpdateDamageFromVelocity(relativeVelocity, collider);
  }

  public bool UpdateDamageFromVelocity(float relativeVelocityMagnitude, Collider collider)
  {
    var config = new RamDamageConfig
    {
      Variant = GetRamVariantKind(),
      MinimumVelocityToTriggerHit = MinimumVelocityToTriggerHit,
      MaxVelocityMultiplier = MaxVelocityMultiplier,
      OverallMultiplier = RamDamageOverallMultiplier,
      DamageIncreasePercentagePerTier = DamageIncreasePercentagePerTier,
      IsTier3 = materialTier == PrefabTiers.Tier3,
      HasMaxDamageCap = HasMaxDamageCap,
      MaxDamageCap = RamBaseMaximumDamage,
      PercentageDamageToSelf = PercentageDamageToSelf,
      CanDamageSelf = CanDamageSelf,
      BaseDamage = new RamDamageBreakdown
      {
        Blunt = baseDamage.m_blunt,
        Pierce = baseDamage.m_pierce,
        Slash = baseDamage.m_slash,
        Chop = baseDamage.m_chop,
        Pickaxe = baseDamage.m_pickaxe
      }
    };

    var currentRatios = new RamDamageRatios
    {
      Blunt = bluntDamageRatio,
      Pierce = pierceDamageRatio,
      Slash = slashDamageRatio,
      Chop = chopDamageRatio,
      Pickaxe = pickaxeDamageRatio
    };

    var result = VehicleRamAoeMath.ComputeDamageFromVelocity(relativeVelocityMagnitude, config, currentRatios);

    bluntDamageRatio = result.UpdatedRatios.Blunt;
    pierceDamageRatio = result.UpdatedRatios.Pierce;
    slashDamageRatio = result.UpdatedRatios.Slash;
    chopDamageRatio = result.UpdatedRatios.Chop;
    pickaxeDamageRatio = result.UpdatedRatios.Pickaxe;

    if (!result.ShouldApplyDamage)
    {
      if (result.AttackForce > 0f)
      {
        m_attackForce = result.AttackForce;
        m_damage = new HitData.DamageTypes
        {
          m_blunt = 0,
          m_pierce = 0,
          m_slash = 0,
          m_chop = 0,
          m_pickaxe = 0
        };
      }
      return false;
    }

    m_attackForce = result.AttackForce;
    m_damage = new HitData.DamageTypes
    {
      m_blunt = result.Damage.Blunt,
      m_pierce = result.Damage.Pierce,
      m_slash = result.Damage.Slash,
      m_chop = result.Damage.Chop,
      m_pickaxe = result.Damage.Pickaxe
    };

    selfDamage = new HitData.DamageTypes
    {
      m_blunt = result.SelfDamage.Blunt,
      m_pierce = result.SelfDamage.Pierce,
      m_slash = result.SelfDamage.Slash,
      m_chop = result.SelfDamage.Chop,
      m_pickaxe = result.SelfDamage.Pickaxe
    };

    m_damageSelf = result.DamageSelfScalar;
    return true;
  }

  public HitData? cachedSelfDamageHitData = new();
  // todo might need to set this to Boat (but I saw no damage)
  public HitData.HitType damageSelfHitType = HitData.HitType.EnemyHit;

  public HitData GetHitData(Collider collider, Vector3 collisionPoint)
  {
    if (cachedSelfDamageHitData != null) return cachedSelfDamageHitData;
    var collisionDir = collider.bounds.center.DirTo(collisionPoint);
    var hitData = new HitData
    {
      m_point = collisionPoint,
      m_hitCollider = collider,
      m_damage = selfDamage,
      m_dir = collisionDir,
      m_blockable = false,
      m_dodgeable = false,
      m_pushForce = 0,
      m_backstabBonus = 1,
      m_ranged = false,
      m_ignorePVP = true,
      m_toolTier = (short)RamDamageToolTier,
      m_hitType = damageSelfHitType,
      m_radius = m_radius // todo might not be necessary
    };

    cachedSelfDamageHitData = hitData;
    return hitData;
  }

  /// <summary>
  /// For vehicle ram variants
  /// </summary>
  /// <param name="collider"></param>
  public void OnHitSelfVehiclePieces(Collider collider)
  {
    if (m_vehicle == null || m_vehicle.PiecesController == null) return;
    var selfBreakdown = new RamDamageBreakdown
    {
      Blunt = selfDamage.m_blunt,
      Pierce = selfDamage.m_pierce,
      Slash = selfDamage.m_slash,
      Chop = selfDamage.m_chop,
      Pickaxe = selfDamage.m_pickaxe
    };
    if (!VehicleRamAoeMath.ShouldApplySelfVehicleAreaDamage(selfBreakdown))
    {
      return;
    }

    // todo possibly check collider type and use closestPoint
    var collisionPoint = collider.ClosestPointOnBounds(transform.position);

    // only hit piece layer to avoid hitting player and other layers that might not be a piece but could be on the vehicle.
    var hitCount = Physics.OverlapSphereNonAlloc(collisionPoint, m_radius, selfHitColliders, LayerHelpers.PieceLayer);
    cachedSelfDamageHitData = null;

    if (hitCount < 1) return;

    for (var i = 0; i < hitCount && i < selfHitColliders.Length; i++)
    {
      var hitCollider = selfHitColliders[i];
      if (hitCollider == null) continue;
      var isPieceController = hitCollider.transform.root == m_vehicle.PiecesController.transform;
      if (!isPieceController) continue;
      var wnt = hitCollider.GetComponentInParent<WearNTear>();
      if (!wnt) continue;
      var hitData = GetHitData(collider, collisionPoint);
      wnt.Damage(hitData);
    }
  }

  private void IgnoreCollider(Collider collider, bool IsRetry = false)
  {
    var shouldRetry = false;
    if (m_collidersCache.Count == 0 || IsRetry)
    {
      UpdateColliderCache();
    }

    foreach (var childCollider in m_collidersCache)
    {
      if (childCollider == null)
      {
        shouldRetry = true;

        // if retry do not break again if suddenly getting a null on the retry.
        if (!IsRetry)
        {
          break;
        }
        continue;
      }
      Physics.IgnoreCollision(childCollider, collider, true);
    }

    if (!IsRetry && shouldRetry)
    {
      IgnoreCollider(collider, true);
    }
  }

  public void UpdateReloadingTime()
  {
    isRebuildingCollisions = VehicleRamAoeMath.IsCollisionRebuildActive(Time.fixedTime, _disableTime);
    if (!isRebuildingCollisions)
    {
      _disableTime = 0f;
    }
  }

  /// <summary>
  /// For Skipping a hit but not ignoring physics.
  /// </summary>
  /// <param name="collider"></param>
  /// <returns></returns>
  public override bool ShouldHit(Collider collider)
  {
    if (IsVehicleStationDockedNoDamage()) return false;
    if (!IsReady()) return false;
    if (TryIgnoreVehicleCollider(collider)) return false;
    var colliderObj = collider.gameObject;

    // don't hit terrain or items with vehicles.
    if (colliderObj.layer == LayerHelpers.ItemLayer || colliderObj.layer == LayerHelpers.TerrainLayer)
    {
      return false;
    }

    var character = collider.GetComponentInParent<Character>();
    if (WaterZoneUtils.IsOnboard(character))
    {
      IgnoreCollider(collider);
      return false;
    }

    var relativeVelocity = GetRelativeVelocity(collider);
    if (relativeVelocity < MinimumVelocityToTriggerHit) return false;

    return base.ShouldHit(collider);
  }

  private bool ShouldMoveToPieceController(Collider collider)
  {
    if (m_vehicle == null) return false;
    if (m_vehicle.PiecesController == null) return false;

    var root = collider.transform.root;
    if (PrefabNames.IsVehicle(root.name)) return false;

    if (ExclusionPattern.IsMatch(root.name) || LayerHelpers.IsItemLayer(collider.gameObject.layer))
    {
      var netView = root.GetComponent<ZNetView>();
      if (!netView) return false;
      m_vehicle.PiecesController.AddTemporaryPiece(netView);
      return true;
    }

    return false;
  }

  public void UpdateColliderCache()
  {
    GetComponentsInChildren(true, m_collidersCache);
  }

  public bool TryIgnoreVehicleCollider(Collider collider)
  {
    if (m_vehicle == null || m_vehicle.PiecesController == null || collider == null) return false;
    var vehicleId = 0;

    VehiclePiecesController.m_prefabPieceColliderToIdMap.TryGetValue(collider, out vehicleId);
    if (vehicleId == 0)
    {
      ColliderVehicleIdMap.TryGetValue(collider, out vehicleId);
    }

    // Fallback for newly spawned, rebuilt, or convex-hull colliders not yet in the static dictionaries.
    if (vehicleId == 0)
    {
      var otherPieces = collider.GetComponentInParent<VehiclePiecesController>();
      if (otherPieces != null && otherPieces.Manager != null)
      {
        vehicleId = otherPieces.Manager.PersistentZdoId;
      }
      else
      {
        var otherMgr = collider.GetComponentInParent<VehicleManager>();
        if (otherMgr != null)
        {
          vehicleId = otherMgr.PersistentZdoId;
        }
      }
    }

    if (vehicleId == 0) return false;

    // same vehicle.
    if (vehicleId == m_vehicle.PersistentZdoId) return true;

    // Released parent-child pairs remain mutually immune to ram damage for the rest of the session
    // (restored on world reload) so undocking vehicles can never damage each other while separating.
    if (VehicleDockController.IsSessionNoDamageVehiclePair(m_vehicle.PersistentZdoId, vehicleId))
    {
      IgnoreCollider(collider);
      return true;
    }

    if (VehicleManager.VehicleChildToParentMap.ContainsKey(vehicleId) ||
        VehicleManager.VehicleChildToParentMap.ContainsKey(m_vehicle.PersistentZdoId) ||
        (VehicleManager.VehicleParentToChildrenMap.TryGetValue(vehicleId, out var childrenIds) &&
         childrenIds != null &&
         childrenIds.Contains(m_vehicle.PersistentZdoId)) ||
        (VehicleManager.VehicleParentToChildrenMap.TryGetValue(m_vehicle.PersistentZdoId, out var myChildrenIds) &&
         myChildrenIds != null &&
         myChildrenIds.Contains(vehicleId)))
    {
      IgnoreCollider(collider);
      return true;
    }

    // Also block damage if dock controllers already record a parent-child tether or active dock transit
    // (covers simultaneous spawn/load and pulling a vehicle through bystander ships).
    if (m_vehicle.DockController != null && m_vehicle.DockController.DockedParentVehicleId == vehicleId)
    {
      IgnoreCollider(collider);
      return true;
    }

    var otherVehicle = VehicleManager.GetVehicle(vehicleId);
    if (otherVehicle != null)
    {
      if (otherVehicle.VehicleParent != null)
      {
        IgnoreCollider(collider);
        return true;
      }

      if (otherVehicle.DockController != null &&
          (otherVehicle.DockController.DockedParentVehicleId == m_vehicle.PersistentZdoId ||
           otherVehicle.DockController.IsEnteringDock ||
           otherVehicle.DockController.IsExitingDock ||
           otherVehicle.DockController.IsTetheredToVehicle))
      {
        IgnoreCollider(collider);
        return true;
      }
    }

    // is a child collider hitting parent. These colliders should be ignored/never fire again.
    if (m_vehicle.VehicleParent != null && m_vehicle.VehicleParent.PersistentZdoId == vehicleId)
    {
      IgnoreCollider(collider);
      return true;
    }

    return false;
  }

  /// <summary>
  /// Ignores anything within the current vehicle and other vehicle movement/float/onboard colliders 
  /// </summary>
  /// <param name="collider"></param>
  /// <returns></returns>
  private bool ShouldIgnore(Collider collider)
  {
    if (!collider) return true;

    VehiclePiecesController? vehiclePiecesController = null;

    var colliderObj = collider.gameObject;

    if (colliderObj.layer == LayerHelpers.ItemLayer)
    {
      if (ComponentSelectors.TryGetVehiclePiecesController(m_vehicle, out var piecesController) && collider.transform.root != piecesController.transform)
      {
        vehiclePiecesController = piecesController;

        var rootPrefabNetView = GetComponentInParent<ZNetView>();
        if (rootPrefabNetView != null)
        {
          piecesController.AddTemporaryPiece(rootPrefabNetView);
        }
      }
      IgnoreCollider(collider);
      return true;
    }

    if (!LayerHelpers.IsContainedWithinLayerMask(colliderObj.layer, LayerHelpers.PhysicalLayerMask))
    {
      IgnoreCollider(collider);
      return false;
    }

    if (TryIgnoreVehicleCollider(collider))
    {
      return true;
    }

    if (!RamConfig.CanHitSwivels.Value && global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Current.IsColliderOnSwivel(collider))
    {
      return true;
    }

    if (ShouldMoveToPieceController(collider))
    {
      IgnoreCollider(collider);
      return true;
    }

    var character = collider.GetComponentInParent<Character>();
    if (character != null)
    {
      if (character.IsTeleporting())
      {
        m_vehicle.MovementController.StartPlayerCollisionAfterTeleport(collider, character);
        return true;
      }

      // Animal/Tameable support.
      if (!character.IsPlayer() && character.IsTamed() && vehiclePiecesController != null)
      {
        var nv = character.GetComponent<ZNetView>();
        vehiclePiecesController.AddTemporaryPiece(nv);
        return false;
      }

      if (WaterZoneUtils.IsOnboard(character))
      {
        IgnoreCollider(collider);
        return true;
      }
    }

    if (m_vehicle != null)
    {
      if (m_vehicle.PiecesController != null &&
          m_vehicle.PiecesController.transform == collider.transform.root)
      {
        IgnoreCollider(collider);
        return true;
      }

      // allows for hitting other vehicles, excludes hitting current vehicle
      if (collider.transform.root == m_vehicle.transform.root)
      {
        IgnoreCollider(collider);
        return true;
      }

      return false;
    }

    if (collider.transform.root != transform.root) return false;

    IgnoreCollider(collider);
    return true;
  }

  /// <summary>
  /// Prevent rams from working until colliders are working on the OnboardVehicle.
  /// If no vehicle, Do nothing for rams outside the vehicle.
  /// </summary>
  /// <returns></returns>
  public bool IsWaitingForOnboardCollider()
  {
    if (!IsVehicleRamType) return false;
    return m_vehicle.OnboardController != null && (!m_vehicle.OnboardController.isReadyForCollisions || m_vehicle.OnboardController.isRebuildingCollisions);
  }
  /// <summary>
  /// Same logic as (VehicleRamAOE,VehicleOnboardController)
  /// </summary>
  /// todo share logic
  /// <returns></returns>
  public bool IsReady()
  {
    var onboard = m_vehicle != null ? m_vehicle.OnboardController : null;
    var state = new RamReadinessState
    {
      CanDamage = CanDamage,
      IsReadyForCollisions = isReadyForCollisions,
      IsRebuildingCollisions = isRebuildingCollisions,
      DisableUntilTime = _disableTime,
      CurrentFixedTime = Time.fixedTime,
      IsVehicleRam = IsVehicleRamType,
      HasVehicle = m_vehicle != null,
      IsVehicleCreative = m_vehicle != null && m_vehicle.isCreative,
      CanHitWhileHauling = CanHitWhileHauling,
      IsPlayerHaulingVehicle = m_vehicle != null && m_vehicle.MovementController != null && m_vehicle.MovementController.isPlayerHaulingVehicle,
      HasOnboardController = onboard != null,
      IsOnboardReadyForCollisions = onboard != null && onboard.isReadyForCollisions,
      IsOnboardRebuildingCollisions = onboard != null && onboard.isRebuildingCollisions
    };

    var ready = VehicleRamAoeMath.EvaluateReadiness(state, out var updatedRebuilding, out var updatedDisableTime);
    isRebuildingCollisions = updatedRebuilding;
    _disableTime = updatedDisableTime;
    return ready;
  }

  public bool IsVehicleStationDockedNoDamage()
  {
    if (m_vehicle == null) return false;
    if (m_vehicle.VehicleParent != null) return true;
    return m_vehicle.DockController != null &&
           m_vehicle.DockController.IsStationDockedNoDamageActive;
  }

  public override void OnCollisionEnterHandler(Collision collision)
  {
    if (IsVehicleStationDockedNoDamage()) return;
    if (!IsReady()) return;
    if (ShouldIgnore(collision.collider)) return;
    if (!UpdateDamageFromVelocity(
          Vector3.Magnitude(collision.relativeVelocity), collision.collider)) return;
    base.OnCollisionEnterHandler(collision);
  }

  public override void OnCollisionStayHandler(Collision collision)
  {
    if (IsVehicleStationDockedNoDamage()) return;
    if (!IsReady()) return;
    if (ShouldIgnore(collision.collider)) return;
    if (!UpdateDamageFromVelocity(
          Vector3.Magnitude(collision.relativeVelocity), collision.collider)) return;
    base.OnCollisionStayHandler(collision);
  }

  public override void OnTriggerEnterHandler(Collider collider)
  {
    if (IsVehicleStationDockedNoDamage()) return;
    if (!IsReady()) return;
    if (ShouldIgnore(collider)) return;
    if (!UpdateDamageFromVelocityCollider(collider)) return;
    base.OnTriggerEnterHandler(collider);
  }

  public override void OnTriggerStayHandler(Collider collider)
  {
    if (IsVehicleStationDockedNoDamage()) return;
    if (!IsReady()) return;
    if (ShouldIgnore(collider)) return;
    if (!UpdateDamageFromVelocityCollider(collider)) return;
    base.OnTriggerStayHandler(collider);
  }

  public override bool OnHit(Collider collider, Vector3 hitPoint)
  {
    var hasHit = base.OnHit(collider, hitPoint);
    if (!hasHit) return false;
    if (!IsVehicleRamType) return true;
    // additional call.
    // do not run for excluded self hit collisions.
    if (!m_hitSelfExcludeList.Contains(collider))
    {
      OnHitSelfVehiclePieces(collider);
    }
    return true;
  }

  public void SetBaseDamage(HitData.DamageTypes data)
  {
    chopDamageRatio = 0;
    pickaxeDamageRatio = 0;
    slashDamageRatio = 0;
    pierceDamageRatio = 0;
    bluntDamageRatio = 0;
    baseDamage = data;
  }

  public void SetBaseDamageFromConfig()
  {
    Logger.LogDebug("Setting Damage config for Ram");
    SetBaseDamage(new HitData.DamageTypes
    {
      m_slash = RamBaseSlashDamage,
      m_pierce = RamBasePierceDamage,
      m_blunt = RamBaseBluntDamage,
      m_chop = RamBaseChopDamage,
      m_pickaxe = RamBasePickAxeDamage
    });
  }

  public static void OnBaseSettingsChange(object sender, EventArgs eventArgs)
  {
    foreach (var instance in RamInstances.ToList())
    {
      if (!instance)
      {
        RamInstances.Remove(instance);
        continue;
      }

      if (RamConfig.RamDamageEnabled.Value)
      {
        instance.InitializeFromConfig();
        instance.InitAoe();
        instance.gameObject.SetActive(true);
      }
      else
      {
        instance.gameObject.SetActive(false);
      }
    }
  }
}