using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;
using Zolantris.ModUtils;

namespace ValheimVehicles.Integrations.Logistics;

/// <summary>
/// Attached to Logistics Collector Crate prefabs.
/// Periodically scans nearby ground ItemDrops (non-alloc), evaluates pull eligibility via
/// <see cref="LogisticsVacuumPlanner"/>, safely claims ZDO ownership, inserts items into the
/// crate's Container inventory, and spawns an animated EitrTransferBeam pull visual.
/// </summary>
public class LogisticsItemVacuumController : MonoBehaviour
{
  private const int MaxOverlapColliders = 64;

  private LogisticsCrateComponent? _crate;
  private Container? _container;
  private ZNetView? _nview;

  private sealed class ActivePull
  {
    public string ItemId = string.Empty;
    public string ItemPrefabName = string.Empty;
    public ItemDrop Drop = null!;
    public Rigidbody? Body;
    public bool WasKinematic;
    public Vector3 StartPos;
    public int PullCount;
    public float Elapsed;
    public float Duration;
  }

  private readonly Collider[] _overlapBuffer = new Collider[MaxOverlapColliders];
  private readonly List<GroundItemCandidate> _candidateScratch = new(32);
  private readonly Dictionary<string, ItemDrop> _candidateDrops = new(32, StringComparer.Ordinal);
  private readonly List<VacuumPullOrder> _orderScratch = new(16);
  private readonly List<LogisticsSlotSnapshot> _slotScratch = new(32);
  private readonly List<ActivePull> _activePulls = new(8);
  private readonly HashSet<string> _activePullIds = new(StringComparer.Ordinal);
  private readonly List<LogisticsCollectorPullVisualEvent> _pullVisualBatchScratch = new(8);

  private float _nextTickTime;
  private int _itemLayerMask;

  private void Awake()
  {
    _crate = GetComponent<LogisticsCrateComponent>();
    _container = GetComponent<Container>();
    _nview = GetComponent<ZNetView>();
    _itemLayerMask = LayerMask.GetMask("item");
    if (_itemLayerMask == 0) _itemLayerMask = ~0;
  }

  private void OnDisable()
  {
    for (var i = 0; i < _activePulls.Count; i++)
    {
      var pull = _activePulls[i];
      if (pull.Body != null)
      {
        pull.Body.isKinematic = pull.WasKinematic;
      }
    }

    _activePulls.Clear();
    _activePullIds.Clear();
  }

  private void Update()
  {
    if (_crate == null || _container == null || _nview == null || !_nview.IsValid()) return;
    if (!_nview.IsOwner()) return;

    if (_activePulls.Count > 0)
    {
      StepActivePulls();
    }

    if (Time.time < _nextTickTime) return;

    var zdo = _nview.GetZDO();
    if (zdo == null) return;

    var defaults = LogisticsConfig.BuildGlobalDefaults();
    var settings = LogisticsCrateZdoCodec.ReadSettings(zdo, _crate.DefaultRole);
    var interval = settings.ResolveTransferIntervalSeconds(defaults);
    _nextTickTime = Time.time + interval;

    if (!settings.Enabled || settings.Role != LogisticsCrateRole.Collector) return;
    if (_container.IsInUse()) return;

    var inventory = _container.GetInventory();
    if (inventory == null) return;

    var radius = settings.ResolveTransferRadius(defaults);
    var hitCount = Physics.OverlapSphereNonAlloc(
      transform.position,
      radius,
      _overlapBuffer,
      _itemLayerMask,
      QueryTriggerInteraction.Collide);

    if (hitCount <= 0) return;

    _candidateScratch.Clear();
    _candidateDrops.Clear();

    for (var i = 0; i < hitCount; i++)
    {
      var col = _overlapBuffer[i];
      if (col == null) continue;

      var drop = col.GetComponentInParent<ItemDrop>();
      if (drop == null || drop.m_itemData == null || drop.m_itemData.m_stack <= 0) continue;

      var dropNv = drop.GetComponent<ZNetView>();
      if (dropNv == null || !dropNv.IsValid()) continue;
      var dropZdo = dropNv.GetZDO();
      if (dropZdo == null) continue;

      var id = dropZdo.m_uid.ToString();
      if (_candidateDrops.ContainsKey(id) || _activePullIds.Contains(id)) continue;

      var prefabName = drop.m_itemData.m_dropPrefab != null
        ? drop.m_itemData.m_dropPrefab.name
        : Utils.GetPrefabName(drop.gameObject);
      if (string.IsNullOrEmpty(prefabName)) continue;

      _candidateDrops[id] = drop;
      _candidateScratch.Add(new GroundItemCandidate(
        id,
        prefabName,
        drop.m_itemData.m_stack,
        Math.Max(1, drop.m_itemData.m_shared?.m_maxStackSize ?? 1),
        drop.transform.position,
        Math.Max(1, drop.m_itemData.m_quality),
        drop.m_itemData.m_variant,
        drop.m_itemData.m_customData != null && drop.m_itemData.m_customData.Count > 0,
        isClaimable: true));
    }

    if (_candidateScratch.Count == 0) return;

    BuildSlotSnapshot(inventory, _slotScratch);
    var snapshot = new LogisticsContainerSnapshot
    {
      CrateId = _crate.CrateId,
      Position = transform.position,
      Width = inventory.GetWidth(),
      Height = inventory.GetHeight(),
      IsInUse = false,
      Settings = settings,
      Slots = _slotScratch
    };

    LogisticsVacuumPlanner.PlanPulls(snapshot, _candidateScratch, defaults, _orderScratch);
    if (_orderScratch.Count == 0) return;

    var connPos = _crate.GetConnectionPointWorldPosition();
    _pullVisualBatchScratch.Clear();
    for (var i = 0; i < _orderScratch.Count; i++)
    {
      var order = _orderScratch[i];
      if (!_candidateDrops.TryGetValue(order.ItemId, out var drop) || drop == null) continue;

      var dropNv = drop.GetComponent<ZNetView>();
      if (dropNv == null || !dropNv.IsValid()) continue;

      var itemStartPos = drop.transform.position;
      var distance = Vector3.Distance(connPos, itemStartPos);
      var pullCost = LogisticsPowerCostHelper.GetEffectiveCollectorPullCost(defaults, distance);
      if (pullCost > 0f && !LogisticsManager.TryConsumeEitrFromCrateNetwork(zdo, pullCost))
      {
        break;
      }

      if (!dropNv.IsOwner())
      {
        dropNv.ClaimOwnership();
      }

      if (drop.m_itemData == null || drop.m_itemData.m_stack <= 0) continue;

      var pullCount = Math.Min(order.PullCount, drop.m_itemData.m_stack);
      if (pullCount <= 0) continue;

      var pullDuration = LogisticsVacuumPlanner.ComputePullDurationSeconds(defaults, distance);
      var rb = drop.GetComponent<Rigidbody>();
      var wasKinematic = rb != null && rb.isKinematic;
      if (rb != null)
      {
        rb.isKinematic = true;
      }

      _activePullIds.Add(order.ItemId);
      _activePulls.Add(new ActivePull
      {
        ItemId = order.ItemId,
        ItemPrefabName = order.ItemPrefabName,
        Drop = drop,
        Body = rb,
        WasKinematic = wasKinematic,
        StartPos = itemStartPos,
        PullCount = pullCount,
        Elapsed = 0f,
        Duration = pullDuration
      });

      LogisticsTransferVisualPool.Instance?.SpawnCollectorPullBeam(
        connPos,
        itemStartPos,
        $"+{pullCount} {order.ItemPrefabName}",
        pullDuration);
      _pullVisualBatchScratch.Add(new LogisticsCollectorPullVisualEvent(
        connPos,
        itemStartPos,
        order.ItemPrefabName,
        pullCount,
        pullDuration));
    }

    if (_pullVisualBatchScratch.Count > 0)
    {
      LogisticsRPC.BroadcastCollectorPullVisuals(_pullVisualBatchScratch);
    }
  }

  private void StepActivePulls()
  {
    if (_crate == null || _container == null) return;
    var connPos = _crate.GetConnectionPointWorldPosition();
    var inventory = _container.GetInventory();

    for (var i = _activePulls.Count - 1; i >= 0; i--)
    {
      var pull = _activePulls[i];
      if (pull.Drop == null || pull.Drop.m_itemData == null || pull.Drop.m_itemData.m_stack <= 0)
      {
        _activePullIds.Remove(pull.ItemId);
        _activePulls.RemoveAt(i);
        continue;
      }

      var dropNv = pull.Drop.GetComponent<ZNetView>();
      if (dropNv == null || !dropNv.IsValid())
      {
        _activePullIds.Remove(pull.ItemId);
        _activePulls.RemoveAt(i);
        continue;
      }

      pull.Elapsed += Time.deltaTime;
      var t = Mathf.Clamp01(pull.Elapsed / Mathf.Max(0.01f, pull.Duration));
      var arcHeight = Mathf.Sin(t * Mathf.PI) * Mathf.Clamp(Vector3.Distance(pull.StartPos, connPos) * 0.12f, 0.25f, 2.5f);
      pull.Drop.transform.position = Vector3.Lerp(pull.StartPos, connPos, t) + Vector3.up * arcHeight;

      if (t < 1f) continue;

      _activePullIds.Remove(pull.ItemId);
      _activePulls.RemoveAt(i);

      if (inventory == null)
      {
        if (pull.Body != null) pull.Body.isKinematic = pull.WasKinematic;
        continue;
      }

      var actualPull = Math.Min(pull.PullCount, pull.Drop.m_itemData.m_stack);
      if (actualPull <= 0)
      {
        if (pull.Body != null) pull.Body.isKinematic = pull.WasKinematic;
        continue;
      }

      var cloned = pull.Drop.m_itemData.Clone();
      cloned.m_stack = actualPull;
      if (!inventory.AddItem(cloned))
      {
        if (pull.Body != null) pull.Body.isKinematic = pull.WasKinematic;
        continue;
      }

      if (actualPull >= pull.Drop.m_itemData.m_stack)
      {
        ZNetScene.instance?.Destroy(pull.Drop.gameObject);
      }
      else
      {
        if (pull.Body != null) pull.Body.isKinematic = pull.WasKinematic;
        pull.Drop.SetStack(pull.Drop.m_itemData.m_stack - actualPull);
      }
    }
  }

  private static void BuildSlotSnapshot(Inventory inventory, List<LogisticsSlotSnapshot> output)
  {
    output.Clear();
    var items = inventory.GetAllItems();
    for (var i = 0; i < items.Count; i++)
    {
      var item = items[i];
      if (item == null || item.m_stack <= 0) continue;
      var prefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : item.m_shared?.m_name ?? string.Empty;
      output.Add(new LogisticsSlotSnapshot(
        prefabName,
        item.m_stack,
        Math.Max(1, item.m_shared?.m_maxStackSize ?? 1),
        Math.Max(1, item.m_quality),
        item.m_variant,
        item.m_customData != null && item.m_customData.Count > 0));
    }
  }
}
