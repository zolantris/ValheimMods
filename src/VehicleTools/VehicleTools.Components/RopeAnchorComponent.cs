using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;
using ZdoWatcher;
using ZdoWatcher.ZdoWatcher.Utils;
using Zolantris.ModUtils;
using Logger = Jotunn.Logger;

namespace ValheimVehicles.Components;

public class RopeAnchorComponent : MonoBehaviour, Interactable, Hoverable, Zolantris.ModUtils.Interfaces.IVehicleHaulAnchor
{
  public Transform AnchorTransform => transform;
  public Transform? AttachPoint => m_attachpoint;
  private class Rope
  {
    internal GameObject m_ropeTarget;

    internal RopeAttachmentTarget m_ropeAnchorTarget;

    internal GameObject m_ropeObject;

    internal LineRenderer m_rope;

    internal BoxCollider m_collider;

    internal float m_ropeAttachDistance;

    internal RopeComponent m_ropeComponent;

    internal Transform m_targetTransform;
  }

  public float m_maxRopeDistance = RopeAnchorCore.DefaultMaxRopeDistance;

  internal LineRenderer m_rope;

  internal ZNetView m_nview;

  internal Rigidbody m_rigidbody;

  public static RopeAnchorComponent? m_draggingRopeFrom;

  private List<Rope> m_ropes = new();

  private List<Rope> m_updatingRopes = new();

  private uint m_zdoDataRevision;

  private float m_lastRopeCheckTime;

  public static GameObject? m_draggingRopeTo;

  public bool isHauling = false;
  private static string AttachToText = "";
  private static string StartAttachText = "";
  private static string HaulingStartText = "";
  private static string UseKeyText = "";
  private static string HaulingStopText = "";

  public Transform m_attachpoint;

  public void Awake()
  {
    m_rigidbody = GetComponentInParent<Rigidbody>();
    m_rope = GetComponent<LineRenderer>();
    m_nview = GetComponent<ZNetView>();
    m_attachpoint = transform.Find("attachpoint");
    var wnt = GetComponent<WearNTear>();
    if (!wnt)
    {
      if (m_nview?.m_zdo != null) m_nview?.m_zdo.Reset();
      Destroy(this);
      return;
    }

    wnt.m_onDestroyed =
      (Action)Delegate.Combine(wnt.m_onDestroyed, new Action(DestroyAllRopes));
    LoadFromZDO();

    SetupLocalization();
    Localization.OnLanguageChange += SetupLocalization;
  }

  public void Start()
  {
    m_maxRopeDistance = RopeAnchorCore.ComputeMaxRopeDistance(
      IsDockAnchor(),
      PrefabConfig.VehicleDockVerticalHeight.Value);
  }

  public bool IsDockAnchor()
  {
    if (!gameObject) return false;
    return RopeAnchorCore.IsDockAnchorName(gameObject.name);
  }

  public void OnDestroy()
  {
    Localization.OnLanguageChange -= SetupLocalization;
  }

  private static void SetupLocalization()
  {
    if (Localization.instance == null) return;

    if (UseKeyText == string.Empty)
    {
      UseKeyText = Localization.instance.Localize("[<color=yellow><b>$KEY_Use</b></color>]");
    }

    // alt key for hauling vehicles
    if (HaulingStartText == string.Empty)
    {
      HaulingStartText = Localization.instance.Localize(
        "[<color=yellow><b>$KEY_AltPlace + $KEY_Use</b></color>] $valheim_vehicles_haul_vehicle_start");
    }

    // stop does not need a alt key
    if (HaulingStopText == string.Empty)
    {
      HaulingStopText = Localization.instance.Localize(
        $"{UseKeyText} $valheim_vehicles_haul_vehicle_stop");
    }

    if (AttachToText == string.Empty)
    {
      AttachToText = Localization.instance.Localize(
        $"{UseKeyText} $mb_rope_anchor_attach_to");
    }


    if (StartAttachText == string.Empty)
    {
      StartAttachText = Localization.instance.Localize(
        $"{UseKeyText} $mb_rope_anchor_attach");
    }
  }

  private void DestroyAllRopes()
  {
    while (m_ropes.Count > 0) RemoveRopeAt(0);
  }

  public string GetHoverName()
  {
    return "";
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public string WithYellowBoldStatusText(string val)
  {
    return $"[{ModTranslations.WithBoldText(val, "yellow")}]";
  }

  public string GetDockActionText()
  {
    var disconnectAction = Localization.instance.Localize("$valheim_vehicles_action_disconnect");
    var cancelAction = Localization.instance.Localize("$valheim_vehicles_action_cancel");
    var vehicleDockName = Localization.instance.Localize("$valheim_vehicles_dock");
    var connectAction = Localization.instance.Localize("$valheim_vehicles_action_connect");


    // todo make this more performant. EG don't do this query per frame.
    var vehicleParent = GetComponentInParent<VehiclePiecesController>();


    // no action text for a vehicle dock on a vehicle. Action text should only be shown on land dock not attached to vehicle.
    // early bails on other logic as this should be handled by the rope from the land dock.
    if (vehicleParent && !vehicleParent.Manager.IsDocked()) return "";


    // if on a vehicle or currently with more than 1 rope EG it's attached to a vehicle. This should show a disconnect action.
    if (m_ropes.Count > 0 || vehicleParent && vehicleParent.Manager.IsDocked())
    {
      return $"{WithYellowBoldStatusText(disconnectAction)} {vehicleDockName}";
    }

    if (m_rope && m_rope.enabled)
    {
      // updates status on the fly
      var dragToStatus = "";
      if (m_draggingRopeTo && m_draggingRopeTo.GetComponentInParent<VehiclePiecesController>())
      {
        dragToStatus = WithYellowBoldStatusText(connectAction);
      }
      else if (m_draggingRopeFrom && m_draggingRopeFrom.gameObject == gameObject)
      {
        dragToStatus = WithYellowBoldStatusText(Localization.instance.Localize(cancelAction));
      }

      var parentController = GetComponentInParent<VehiclePiecesController>();

      // do not show an actual while not docked. Only show a description.
      if (parentController && !parentController.Manager.IsDocked())
      {
        return "";
      }

      return $"{dragToStatus} $valheim_vehicles_action_dock_attach_to";
    }

    if (m_draggingRopeTo && m_draggingRopeTo.GetComponentInParent<VehiclePiecesController>())
    {
      return $"{WithYellowBoldStatusText(connectAction)} {vehicleDockName}";
    }

    return $"{WithYellowBoldStatusText(cancelAction)} {vehicleDockName}";
  }

  public string GetCurrentStatusDescriptionText()
  {
    // todo make this more performant. EG don't do this query per frame.
    var dockParent = GetComponentInParent<VehiclePiecesController>();

    if (dockParent && dockParent.Manager.IsDocked())
    {
      return Localization.instance.Localize("$valheim_vehicles_status_dock_connected_desc");
    }
    if (dockParent)
    {
      return Localization.instance.Localize("$valheim_vehicles_status_dock_disconnected_desc");
    }

    return Localization.instance.Localize("$valheim_vehicles_status_dock_use_desc");
  }

  private static List<string> dockHoverItems = new();

  public string GetDockHoverText()
  {
    var actionText = GetDockActionText();
    var statusDescription = GetCurrentStatusDescriptionText();

    var nextAction = Localization.instance.Localize("$valheim_vehicles_action_next_action");

    var actionString = actionText != string.Empty ? $"{UseKeyText} {nextAction} {actionText}" : "";

    dockHoverItems.Clear();

    if (actionString != string.Empty)
    {
      dockHoverItems.Add(actionString);
    }

    dockHoverItems.Add(statusDescription);

    return Localization.instance.Localize(string.Join("\n", dockHoverItems));
  }

  /// <summary>
  /// TODO split this into separate states.
  /// - DockClamp Vehicle
  /// - DockClamp onShore
  /// - Normal Rope.
  /// </summary>
  /// <returns></returns>
  public string GetHoverText()
  {
    if (IsDockAnchor())
    {
      return GetDockHoverText();
    }

    if (isHauling)
    {
      return HaulingStopText;
    }

    if (m_draggingRopeTo != gameObject)
      return $"{StartAttachText}\n{HaulingStartText}";

    return AttachToText;
  }

  public void StopHauling()
  {
    m_rope.enabled = false;
    m_draggingRopeFrom = null;
    isHauling = false;
  }

  public void ToggleHaulingVehicle(Humanoid user)
  {
    isHauling = !isHauling;
    if (!isHauling)
    {
      StopHauling();
    }
    m_draggingRopeFrom = isHauling ? this : null;
    m_rope.enabled = isHauling;

    var player = user.GetComponent<Player>();
    if (player == null) return;
    var piecesController = GetComponentInParent<VehiclePiecesController>();
    if (piecesController == null || piecesController.MovementController == null) return;
    piecesController.MovementController.SetHaulingVehicle(player, this, isHauling);
  }

  public void AddDockPoint(RopeAnchorComponent ropeAnchor)
  {
    if (!ropeAnchor) return;
    if (!ropeAnchor.IsDockAnchor())
    {
      LoggerProvider.LogError("error attempted to attach to the wrong type of RopeAnchorComponent");
      return;
    }

    // do not allow multiple ropes.
    if (m_ropes.Count > 0)
    {
      DestroyAllRopes();
    }

    // dictionary index of 0 since this only connects to another rope anchor
    AttachRope(ropeAnchor, false);
  }

  public void RemoveAllRopes()
  {
    foreach (var mRope in m_ropes)
    {
      if (mRope == null) continue;
      Destroy(mRope.m_ropeObject);
    }

    m_ropes.Clear();
  }

  public bool HandleDisconnectOnOtherRope(VehiclePiecesController vehicleParent)
  {
    var zdo = ZDOMan.instance.GetZDO(vehicleParent.Manager.DockZdoId);
    if (zdo == null || !zdo.IsValid()) return false;
    var netviewInstance = ZNetScene.instance.FindInstance(zdo);
    var otherRopeAnchor = netviewInstance.GetComponent<RopeAnchorComponent>();
    otherRopeAnchor.RemoveAllRopes();

    return true;
  }

  public bool HandleDockAnchorInteract(Humanoid user, bool hold, bool alt)
  {
    var vehicleParent = GetComponentInParent<VehiclePiecesController>();

    if (m_ropes.Count > 0)
    {
      DestroyAllRopes();
      return true;
    }

    // do not do anything if the dock anchor piece is on the vehicle.
    if (vehicleParent)
    {
      if (vehicleParent.Manager.IsDocked())
      {
        if (HandleDisconnectOnOtherRope(vehicleParent) && vehicleParent.Manager.DockZdoId == ZDOID.None) return true;

        vehicleParent.Manager.SetDockedMode(ZDOID.None);
        return true;
      }
      return false;
    }

    if (hold && m_draggingRopeFrom)
    {
      m_draggingRopeFrom = null;
      m_rope.enabled = false;
      return false;
    }

    if (alt)
    {
      return true;
    }

    if (!m_draggingRopeFrom)
    {
      m_draggingRopeFrom = this;
      m_rope.enabled = true;
    }
    else if (m_draggingRopeFrom == this)
    {
      // todo cleanup this block.

      if (m_draggingRopeTo != null && m_draggingRopeTo.gameObject != gameObject)
        AttachRope(m_draggingRopeTo, GetIndexAtLocation(m_draggingRopeTo));

      m_draggingRopeFrom = null;
      m_rope.enabled = false;
    }
    else
    {
      // todo make sure this is accurate
      m_draggingRopeFrom.AttachRope(this);
      m_draggingRopeFrom.m_rope.enabled = false;
      m_draggingRopeFrom = null;
      m_rope.enabled = false;
    }

    return true;
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (IsDockAnchor()) return HandleDockAnchorInteract(user, hold, alt);

    if (hold && m_draggingRopeFrom)
    {
      m_draggingRopeFrom = null;
      m_rope.enabled = false;
      return false;
    }

    if (alt || isHauling)
    {
      ToggleHaulingVehicle(user);
      return true;
    }

    // prevents connecting rope to same object.
    if (m_draggingRopeTo != null && m_draggingRopeFrom != null && m_draggingRopeTo.gameObject == m_draggingRopeFrom.gameObject)
    {
      m_draggingRopeFrom.m_rope.enabled = false;
      m_rope.enabled = false;

      m_draggingRopeFrom = null;
      m_draggingRopeTo = null;

      return true;
    }

    if (!m_draggingRopeFrom)
    {
      m_draggingRopeFrom = this;
      m_rope.enabled = true;
    }
    else if (m_draggingRopeFrom == this)
    {
      // todo cleanup this block.

      if (m_draggingRopeTo != null && m_draggingRopeTo.gameObject != gameObject)
        AttachRope(m_draggingRopeTo, GetIndexAtLocation(m_draggingRopeTo));

      m_draggingRopeFrom = null;
      m_rope.enabled = false;
    }
    else
    {
      // todo make sure this is accurate
      m_draggingRopeFrom.AttachRope(this);
      m_draggingRopeFrom.m_rope.enabled = false;
      m_draggingRopeFrom = null;
      m_rope.enabled = false;
    }

    return true;
  }

  private Transform GetAttachmentTransform(GameObject go,
    RopeAttachmentTarget target)
  {
    if (RopeAnchorCore.TryGetAttachmentPointPath(go.name, target.Index, out var path) &&
        path != null)
    {
      var t = go.transform.Find(path);
      if ((bool)t) return t;
    }

    return go.transform;
  }

  private byte GetIndexAtLocation(GameObject go)
  {
    var netview = go.GetComponentInParent<ZNetView>();
    if (!netview) return 0;

    if (RopeAnchorCore.TryGetAttachmentPointPaths(netview.gameObject.name, out var points) &&
        points != null)
    {
      var playerPos = Player.m_localPlayer.transform.position;
      var positions = new Vector3?[points.Length];
      for (var i = 0; i < points.Length; i++)
      {
        var t = netview.transform.Find(points[i]);
        if ((bool)t)
        {
          positions[i] = t.position;
        }
      }

      return RopeAnchorCore.FindClosestAttachmentIndex(playerPos, positions, m_maxRopeDistance);
    }

    return 0;
  }

  private void AttachRope(GameObject go, byte index, bool shouldPersist = true)
  {
    if (go == null) return;
    var nv = go.GetComponentInParent<ZNetView>();
    if (nv == null || !nv.IsValid()) return;


    // ensures only 1 vehicle can be anchored per dock
    if (IsDockAnchor() && m_ropes.Count > 0)
    {
      DestroyAllRopes();
    }

    var isLocalDockOnVehicle = GetComponentInParent<VehiclePiecesController>();

    var targetVehicle = go.GetComponentInParent<VehiclePiecesController>();

    // do not allow two vehicles to dock to each other. This should not be allowed and should not allow triggering build
    if (IsDockAnchor() && targetVehicle && isLocalDockOnVehicle)
    {
      Player.m_localPlayer.Message(MessageHud.MessageType.Center, "Anchoring two vehicles is not supported");
      return;
    }


    Logger.LogDebug($"AttachRope {index}");
    var id =
      new RopeAttachmentTarget(
        ZdoWatchController.Instance.GetOrCreatePersistentID(nv.m_zdo),
        index);
    if (!RemoveRopeWithID(id))
    {
      CreateNewRope(id);
      if (shouldPersist)
      {
        if (IsDockAnchor())
        {
          if (targetVehicle != null)
          {
            targetVehicle.Manager.SetDockedMode(m_nview.m_zdo.m_uid);
          }
        }

        SaveToZDO();
      }
      CheckRopes();
    }
  }

  private void AttachRope(RopeAnchorComponent ropeAnchorComponent, bool shouldPersist = true)
  {
    var parentid =
      ZdoWatchController.Instance.GetOrCreatePersistentID(ropeAnchorComponent
        .GetParentZDO());
    if (!RemoveRopeWithID(new RopeAttachmentTarget(parentid, 0)) &&
        !(ropeAnchorComponent == this) &&
        !ropeAnchorComponent.RemoveRopeWithID(
          new RopeAttachmentTarget(parentid, 0)))
    {
      CreateNewRope(new RopeAttachmentTarget(parentid, 0));
      if (shouldPersist)
      {
        SaveToZDO();
      }
      CheckRopes();
    }
  }

  private void CreateNewRope(RopeAttachmentTarget target)
  {
    var newRope = new Rope();
    newRope.m_ropeAnchorTarget = target;

    var isDockAnchor = IsDockAnchor();
    newRope.m_ropeObject = new GameObject(RopeAnchorCore.GetRopeObjectName(isDockAnchor));

    newRope.m_ropeObject.layer = LayerMask.NameToLayer("piece_nonsolid");
    newRope.m_collider = newRope.m_ropeObject.AddComponent<BoxCollider>();

    var ropeSize = RopeAnchorCore.GetRopeColliderSize(isDockAnchor);
    newRope.m_collider.size = Vector3.one * ropeSize;

    newRope.m_ropeComponent =
      newRope.m_ropeObject.AddComponent<RopeComponent>();
    newRope.m_rope = newRope.m_ropeObject.AddComponent<LineRenderer>();
    newRope.m_rope.widthMultiplier = m_rope.widthMultiplier;
    newRope.m_rope.material = m_rope.material;
    newRope.m_rope.textureMode = LineTextureMode.Tile;
    newRope.m_ropeObject.transform.SetParent(transform.parent);
    newRope.m_ropeObject.transform.localPosition = Vector3.zero;
    m_ropes.Add(newRope);
  }

  private ZDO GetParentZDO()
  {
    if (!m_nview || m_nview.m_zdo == null) return null;

    return m_nview.m_zdo;
  }

  private bool RemoveRopeWithID(RopeAttachmentTarget target)
  {
    for (var i = 0; i < m_ropes.Count; i++)
      if (m_ropes[i].m_ropeAnchorTarget == target)
      {
        RemoveRopeAt(i);
        return true;
      }

    return false;
  }

  private void SaveToZDO()
  {
    if ((bool)m_nview && m_nview.m_zdo != null)
    {
      var pkg = new ZPackage();
      byte version = 2;
      pkg.Write(version);
      for (var i = 0; i < m_ropes.Count; i++)
      {
        pkg.Write(m_ropes[i].m_ropeAnchorTarget.Id);
        pkg.Write(m_ropes[i].m_ropeAnchorTarget.Index);
      }

      m_nview.m_zdo.Set(VehicleZdoVars.RopeConnections, pkg.GetArray());
    }
  }

  private void LoadFromZDO()
  {
    if ((bool)m_nview && m_nview.m_zdo != null)
    {
      var ropeIds = new List<RopeAttachmentTarget>();
      GetRopesFromZDO(ropeIds);
      for (var i = 0; i < ropeIds.Count; i++) CreateNewRope(ropeIds[i]);
    }
  }

  public List<RopeAttachmentTarget> GetRopeTargets()
  {
    var targets = new List<RopeAttachmentTarget>(m_ropes.Count);
    for (var i = 0; i < m_ropes.Count; i++)
    {
      targets.Add(m_ropes[i].m_ropeAnchorTarget);
    }

    if (targets.Count == 0 && (bool)m_nview && m_nview.m_zdo != null)
    {
      GetRopesFromZDO(targets);
    }

    return targets;
  }

  /// <summary>
  /// Returns current rope targets, including ZDO data before runtime ropes are hydrated.
  /// </summary>
  public List<RopeAttachmentTarget> GetSerializedRopeTargets()
  {
    return GetRopeTargets();
  }

  /// <summary>
  /// Replaces current ropes with remapped serialized targets, persists to ZDO,
  /// and resolves target transforms/springs.
  /// </summary>
  public void ApplySerializedRopes(IReadOnlyList<RopeAttachmentTarget>? targets)
  {
    RemoveAllRopes();
    m_updatingRopes.Clear();

    if (targets != null)
    {
      for (var i = 0; i < targets.Count; i++)
      {
        CreateNewRope(targets[i]);
      }
    }

    SaveToZDO();
    CheckRopes();
  }

  public void ApplyLoadedRopes(IReadOnlyList<RopeAttachmentTarget>? targets)
  {
    if (targets == null || targets.Count == 0)
    {
      return;
    }

    DestroyAllRopes();

    for (var i = 0; i < targets.Count; i++)
    {
      CreateNewRope(targets[i]);
    }

    SaveToZDO();
    CheckRopes();
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

  public void LateUpdate()
  {
    if (!m_nview || m_nview.m_zdo == null) return;

    if (!m_nview.IsOwner() && m_nview.m_zdo.DataRevision != m_zdoDataRevision)
      UpdateRopesFromZDO();

    if (m_rope.enabled && (bool)Player.m_localPlayer)
    {
      m_rope.SetPosition(0, m_attachpoint.position);
      if (!isHauling && (bool)m_draggingRopeTo)
      {
        var index = GetIndexAtLocation(m_draggingRopeTo);
        var t = GetAttachmentTransform(m_draggingRopeTo,
          new RopeAttachmentTarget(0, index));
        if ((bool)t) m_rope.SetPosition(1, t.position);
      }
      else
      {
        m_rope.SetPosition(1,
          ((Humanoid)Player.m_localPlayer).m_visEquipment.m_rightHand.transform
          .position);
      }
    }

    if (Time.time - m_lastRopeCheckTime > 2f)
    {
      CheckRopes();
      m_lastRopeCheckTime = Time.time;
    }

    for (var i = 0; i < m_updatingRopes.Count; i++)
    {
      var rope = m_updatingRopes[i];
      if ((bool)rope.m_ropeObject && (bool)rope.m_ropeTarget)
      {
        var ropeDistance =
          (m_attachpoint.position - rope.m_targetTransform.position).magnitude;
        if (m_nview.IsOwner() && RopeAnchorCore.ShouldBreakRope(
              ropeDistance,
              m_maxRopeDistance,
              rope.m_ropeAttachDistance))
        {
          RemoveUpdatingRopeAt(i);
          continue;
        }

        rope.m_rope.SetPosition(0, m_attachpoint.position);
        rope.m_rope.SetPosition(1, rope.m_targetTransform.position);
      }
      else
      {
        m_updatingRopes.RemoveAt(i);
        i--;
      }
    }
  }

  private void CheckRopes()
  {
    for (var i = 0; i < m_ropes.Count; i++)
    {
      var rope = m_ropes[i];
      if ((bool)rope.m_ropeTarget) continue;

      rope.m_ropeTarget =
        ZdoWatchController.Instance.GetGameObject(rope.m_ropeAnchorTarget.Id);
      if (!rope.m_ropeTarget)
      {
        if (ZNet.instance.IsServer())
        {
          var zdo =
            ZdoWatchController.Instance.GetZdo(rope.m_ropeAnchorTarget.Id);
          if (zdo == null)
          {
            RemoveRopeAt(i);
            i--;
          }
        }

        continue;
      }

      var localAttachpointPosition = m_attachpoint.position;

      var targetTransform =
        GetAttachmentTransform(rope.m_ropeTarget, rope.m_ropeAnchorTarget);
      rope.m_ropeAttachDistance =
        (localAttachpointPosition - targetTransform.position).magnitude;
      rope.m_targetTransform = targetTransform;
      var rb = rope.m_ropeTarget.GetComponentInParent<Rigidbody>();
      if ((bool)rb)
      {
        var spring = rope.m_ropeComponent.GetSpring();
        var springRb = rope.m_ropeComponent.GetComponent<Rigidbody>();
        springRb.isKinematic = true;
        springRb.useGravity = false;
        spring.maxDistance = RopeAnchorCore.ComputeSpringMaxDistance(rope.m_ropeAttachDistance);
        spring.minDistance = 0f;
        spring.spring = 10000f;
        spring.connectedBody = rb;
        spring.autoConfigureConnectedAnchor = false;
        spring.anchor =
          springRb.transform.InverseTransformPoint(localAttachpointPosition);
        spring.connectedAnchor =
          rb.transform.InverseTransformPoint(localAttachpointPosition);
      }

      if (RopeAnchorCore.ShouldUseLocalSpaceRope(
            (bool)rb,
            rope.m_ropeTarget.transform.parent == transform.parent,
            rb == m_rigidbody))
      {
        rope.m_rope.useWorldSpace = false;
        rope.m_rope.SetPosition(0,
          rope.m_rope.transform.InverseTransformPoint(localAttachpointPosition));
        rope.m_rope.SetPosition(1,
          rope.m_rope.transform.InverseTransformPoint(rope.m_targetTransform
            .position));
      }
      else
      {
        m_updatingRopes.Add(rope);
      }
    }
  }

  private void UpdateRopesFromZDO()
  {
    m_zdoDataRevision = m_nview.m_zdo.DataRevision;
    var ropeIds = new HashSet<RopeAttachmentTarget>();
    GetRopesFromZDO(ropeIds);

    var existingTargets = new List<RopeAttachmentTarget>(m_ropes.Count);
    for (var i = 0; i < m_ropes.Count; i++)
    {
      existingTargets.Add(m_ropes[i].m_ropeAnchorTarget);
    }

    RopeAnchorCore.ReconcileRopeTargets(
      existingTargets,
      ropeIds,
      out var indicesToRemove,
      out var targetsToAdd);

    for (var i = indicesToRemove.Count - 1; i >= 0; i--)
    {
      RemoveRopeAt(indicesToRemove[i]);
    }

    for (var i = 0; i < targetsToAdd.Count; i++)
    {
      CreateNewRope(targetsToAdd[i]);
    }
  }

  /// <summary>
  /// Gets the rope target from the ZDO.
  /// </summary>
  ///
  /// WARNING (TODO)
  /// - this might not be persisting rope targets that do not have a persistentID
  /// 
  public static int GetRopeTarget(ZDOID zdoid)
  {
    var zdoparent = ZDOMan.instance.GetZDO(zdoid);
    if (zdoparent != null)
      return ZdoWatchController.Instance.GetOrCreatePersistentID(zdoparent);

    return ZdoUtils.ZdoIdToId(zdoid);
  }

  private void GetRopesFromZDO(ICollection<RopeAttachmentTarget> ropeIds)
  {
    try
    {
      var bytesPkg = m_nview.m_zdo.GetByteArray(VehicleZdoVars.RopeConnections);
      if (bytesPkg != null && bytesPkg.Length != 0)
      {
        var pkg = new ZPackage(bytesPkg);
        var version = pkg.ReadByte();
        while (pkg.GetPos() < pkg.Size())
          ropeIds.Add(new RopeAttachmentTarget(
            version <= 1 ? GetRopeTarget(pkg.ReadZDOID()) : pkg.ReadInt(),
            pkg.ReadByte()));
      }
    }
    catch (Exception)
    {
    }
  }

  private static void SetDockedMode(
    VehiclePiecesController? vehicle,
    ZDOID zdoid)
  {
    if (vehicle == null)
      return;

    vehicle.Manager.SetDockedMode(zdoid);
  }

  private bool IsValidDockConnection(
    RopeAnchorComponent target,
    VehiclePiecesController? localVehicle,
    VehiclePiecesController? targetVehicle)
  {
    if (!RopeAnchorCore.ValidateDockConnection(
          IsDockAnchor(),
          target.IsDockAnchor(),
          localVehicle != null,
          targetVehicle != null,
          out var errorMessage))
    {
      if (Player.m_localPlayer != null && errorMessage != null)
      {
        Player.m_localPlayer.Message(
          MessageHud.MessageType.Center,
          errorMessage);
      }

      return false;
    }

    return true;
  }

  private void SetConnectedVehicleDockMode(
    GameObject? target,
    bool isDocked)
  {
    var localVehicle = GetComponentInParent<VehiclePiecesController>();

    var targetVehicle = target
      ? target.GetComponentInParent<VehiclePiecesController>()
      : null;

    SetDockedMode(localVehicle, isDocked ? m_nview.m_zdo.m_uid : ZDOID.None);

    if (targetVehicle != localVehicle)
      SetDockedMode(targetVehicle, isDocked ? m_nview.m_zdo.m_uid : ZDOID.None);
  }

  private void RemoveUpdatingRopeAt(int i)
  {
    var index = m_ropes.IndexOf(m_updatingRopes[i]);
    if (index != -1) RemoveRopeAt(index);
  }


  private void RemoveRopeAt(int i)
  {
    if (i < 0 || i >= m_ropes.Count)
      return;

    var rope = m_ropes[i];
    var target = rope.m_ropeTarget;

    // Remove local state before saving, so the persisted connections
    // accurately represent the remaining ropes.
    m_ropes.RemoveAt(i);

    if (target != null)
      SetConnectedVehicleDockMode(target, false);
    else
      SetDockedMode(
        GetComponentInParent<VehiclePiecesController>(), ZDOID.None
      );

    if (rope.m_ropeObject != null)
      Destroy(rope.m_ropeObject);

    m_updatingRopes.Remove(rope);
    SaveToZDO();
  }

}