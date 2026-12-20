using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Helpers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;

namespace ValheimVehicles.Components;

public class HarnessMechanismComponent : MonoBehaviour, Hoverable, Interactable, INetView
{
  public const string Key_ForcedSeat = "ValheimVehicles_HarnessForced";
  public const string Key_BeltActive = "ValheimVehicles_HarnessActive";
  public const string Key_PlayerId = "ValheimVehicles_HarnessPlayer";
  public const string Key_MaxDistance = "ValheimVehicles_HarnessMaxDistance";
  public const string Key_BounceMode = "ValheimVehicles_HarnessBounceMode";

  public float m_tetherRange = 10f;
  public float m_snapDistance = HarnessCore.DefaultMaxHarnessDistance;
  public float m_forcePerMeter = 6f;
  public float m_maximumForce = 20f;
  public float m_windBackSpeed = 8f;
  public float m_windBackDuration = 0.6f;
  public float m_fallBelowThreshold = 1.5f;

  private static readonly HashSet<long> SuppressedPlayers = new();
  private static readonly Dictionary<long, HarnessMechanismComponent> ActiveHarnessByPlayer = new();

  private Transform m_attachPoint;
  private Transform m_beltAnchor;
  private Transform m_returnPoint;
  private LineRenderer m_lineRenderer;
  private Player m_beltPlayer;
  private long m_beltPlayerId = -1;
  private bool m_beltActive;
  private bool m_forcedSeatActive;
  private bool m_forcedSeatApplied;
  private bool m_bounceAtMaxDistance;
  private bool m_isWindingBack;
  private Player m_windBackPlayer;
  private Vector3 m_windBackStartPosition;
  private float m_windBackElapsed;
  private float m_activeWindBackDuration = 0.6f;
  private bool m_savedIsKinematic;
  private bool m_savedDetectCollisions = true;
  private bool m_rpcRegistered;
  private string m_lastZdoState;
  private SafeRPCHandler m_rpcHandler;
  private GameObject m_harnessObject;
  private HarnessLineInteractable m_harnessInteractable;
  private GameObject m_playerHarnessVisual;
  private Transform m_playerHarnessParent;
  private Vector3 m_playerHarnessBaseScale = Vector3.one;
  private HarnessLineControlState m_lineControlState = HarnessLineControlState.Default;
  private bool m_hasHoldOffset;
  private Vector3 m_holdOffsetFromAnchor;

  public ZNetView? m_nview { get; set; }
  public ZDO? m_zdo { get; set; }

  public float MaxHarnessDistance => m_snapDistance;
  public bool BounceAtMaxDistance => m_bounceAtMaxDistance;
  public bool IsOnVehicle => GetComponentInParent<Controllers.VehiclePiecesController>() != null;
  internal long BeltPlayerId => m_beltPlayerId;
  internal HarnessSuspensionMode CurrentSuspensionMode => m_lineControlState.Mode;

  public static bool ShouldSuppressFallDamage(Player player)
  {
    return player != null && SuppressedPlayers.Contains(player.GetPlayerID());
  }

  private void Awake()
  {
    m_nview = GetComponent<ZNetView>();
    m_attachPoint = transform.Find("seat_attach_point");
    m_beltAnchor = transform.Find("ropeattachpoint");
    if (m_beltAnchor == null) m_beltAnchor = transform.Find("belt_anchor");
    m_returnPoint = transform.Find("returnpoint");
    m_lineRenderer = GetComponent<LineRenderer>();
    if (m_lineRenderer == null) m_lineRenderer = gameObject.AddComponent<LineRenderer>();
    if (m_lineRenderer.material == null && LoadValheimAssets.raftMast != null)
    {
      var baseRope = LoadValheimAssets.raftMast.GetComponentInChildren<LineRenderer>(true);
      if (baseRope != null && baseRope.material != null) m_lineRenderer.material = new Material(baseRope.material);
    }

    m_lineRenderer.widthMultiplier = 0.05f;
    m_lineRenderer.textureMode = LineTextureMode.Tile;
    m_lineRenderer.useWorldSpace = true;
    m_lineRenderer.positionCount = 2;
    m_lineRenderer.enabled = false;

    CreateHarness();
    RegisterRpc();
  }

  private void OnEnable()
  {
    RegisterRpc();
  }

  private void RegisterRpc()
  {
    if (m_rpcRegistered || m_nview == null) return;
    m_rpcHandler = new SafeRPCHandler(m_nview);
    m_rpcHandler.Register<ZPackage>(nameof(RPC_HarnessRequest), RPC_HarnessRequest);
    m_rpcHandler.Register<ZPackage>(nameof(RPC_HarnessState), RPC_HarnessState);
    m_rpcHandler.Register<long>(nameof(RPC_HarnessReturnToSafePoint), RPC_HarnessReturnToSafePoint);
    m_rpcHandler.Register<float>(nameof(RPC_HarnessSetMaxDistance), RPC_HarnessSetMaxDistance);
    m_rpcHandler.Register<bool>(nameof(RPC_HarnessSetBounceMode), RPC_HarnessSetBounceMode);
    m_rpcRegistered = true;
  }

  private void CreateHarness()
  {
    m_harnessObject = new GameObject("ValheimVehicles_Harness_LineHarness");
    var nonSolidLayer = LayerMask.NameToLayer("piece_nonsolid");
    if (nonSolidLayer >= 0) m_harnessObject.layer = nonSolidLayer;
    m_harnessObject.transform.SetParent(transform, false);
    var collider = m_harnessObject.AddComponent<BoxCollider>();
    collider.isTrigger = true;
    m_harnessInteractable = m_harnessObject.AddComponent<HarnessLineInteractable>();
    m_harnessInteractable.Owner = this;
    m_harnessObject.SetActive(false);
  }

  private void OnDestroy()
  {
    EndWindBack();
    DestroyPlayerHarnessOverlay();
    if (m_beltPlayerId >= 0)
    {
      SuppressedPlayers.Remove(m_beltPlayerId);
      if (ActiveHarnessByPlayer.TryGetValue(m_beltPlayerId, out var active) && active == this)
      {
        ActiveHarnessByPlayer.Remove(m_beltPlayerId);
      }
    }
  }

  public string GetHoverName()
  {
    return ModTranslations.Harness_Name;
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public string GetHoverText()
  {
    return ModTranslations.Harness_HoverText;
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold || user == null) return false;
    var player = user as Player;
    if (player == null) return false;

    if (alt)
    {
      HarnessConfiguratorPanel.EnsureInstance().Open(this);
      return true;
    }

    RequestBeltToggle(player);
    return true;
  }

  internal bool RequestSelfPull(Player player)
  {
    if (player == null) return false;
    var playerId = player.GetPlayerID();
    if (!HarnessCore.CanTriggerSelfPull(m_beltActive, m_beltPlayerId, playerId))
    {
      return false;
    }

    RequestReturnToSafePoint(playerId);
    return true;
  }

  public void SetMaxDistance(float maxDistance)
  {
    var clamped = HarnessCore.ClampMaxHarnessDistance(maxDistance, IsOnVehicle);
    ApplyMaxDistance(clamped);

    if (m_nview == null || m_nview.GetZDO() == null) return;
    if (m_nview.IsOwner())
    {
      m_nview.GetZDO().Set(Key_MaxDistance, clamped);
      BroadcastState();
      return;
    }

    m_nview.InvokeRPC(m_nview.GetZDO().GetOwner(), nameof(RPC_HarnessSetMaxDistance), clamped);
  }

  private void RPC_HarnessSetMaxDistance(long sender, float maxDistance)
  {
    if (m_nview == null || !m_nview.IsOwner()) return;
    var zdo = m_nview.GetZDO();
    if (zdo == null) return;

    var clamped = HarnessCore.ClampMaxHarnessDistance(maxDistance, IsOnVehicle);
    zdo.Set(Key_MaxDistance, clamped);
    ApplyMaxDistance(clamped);
    BroadcastState();
  }

  public void SetBounceAtMaxDistance(bool bounceAtMaxDistance)
  {
    m_bounceAtMaxDistance = bounceAtMaxDistance;
    if (m_nview == null || m_nview.GetZDO() == null) return;
    if (m_nview.IsOwner())
    {
      m_nview.GetZDO().Set(Key_BounceMode, bounceAtMaxDistance);
      BroadcastState();
      return;
    }

    m_nview.InvokeRPC(m_nview.GetZDO().GetOwner(), nameof(RPC_HarnessSetBounceMode), bounceAtMaxDistance);
  }

  private void RPC_HarnessSetBounceMode(long sender, bool bounceAtMaxDistance)
  {
    if (m_nview == null || !m_nview.IsOwner()) return;
    var zdo = m_nview.GetZDO();
    if (zdo == null) return;

    zdo.Set(Key_BounceMode, bounceAtMaxDistance);
    m_bounceAtMaxDistance = bounceAtMaxDistance;
    BroadcastState();
  }

  private void ApplyMaxDistance(float maxDistance)
  {
    var clamped = HarnessCore.ClampMaxHarnessDistance(maxDistance, IsOnVehicle);
    m_snapDistance = clamped;
    m_tetherRange = HarnessCore.ComputeTetherRangeFromMaxDistance(GetEffectiveMaxDistance());
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

  private void RequestForcedSeatToggle(Player player)
  {
    var playerId = player.GetPlayerID();
    if ((m_forcedSeatActive || m_beltActive) && m_beltPlayerId > 0 && m_beltPlayerId != playerId)
    {
      player.Message(MessageHud.MessageType.Center, "$msg_inuse");
      return;
    }

    if (m_forcedSeatActive && m_beltPlayerId == playerId)
    {
      RequestState(HarnessRequestAction.ForcedOff, playerId);
      return;
    }

    if (m_attachPoint == null) return;
    RequestState(HarnessRequestAction.ForcedOn, playerId);
  }

  private void RequestBeltToggle(Player player)
  {
    var playerId = player.GetPlayerID();
    if (m_beltActive && m_beltPlayerId == playerId)
    {
      RequestState(HarnessRequestAction.ReleaseAll, playerId);
      return;
    }

    // A claimed occupant that no longer exists in the world (teleported/disconnected) is not blocking.
    var occupiedByOther = m_beltActive && m_beltPlayerId > 0 && m_beltPlayerId != playerId &&
                          Player.GetPlayer(m_beltPlayerId) != null;
    var attachedToOther = ActiveHarnessByPlayer.TryGetValue(playerId, out var existingHarness) &&
                          existingHarness != null &&
                          existingHarness != this;
    if (!HarnessCore.CanAttachPlayerToHarness(attachedToOther, occupiedByOther))
    {
      player.Message(
        MessageHud.MessageType.Center,
        occupiedByOther ? "$msg_inuse" : "Release your current harness first");
      return;
    }

    RequestState(HarnessRequestAction.BeltOn, playerId);
  }

  internal void ReleaseHarness(Player player)
  {
    if (m_beltPlayerId != player.GetPlayerID()) return;
    RequestState(HarnessRequestAction.ReleaseAll, m_beltPlayerId);
  }

  private void RequestState(HarnessRequestAction action, long playerId)
  {
    if (m_nview == null || m_nview.GetZDO() == null) return;

    if (m_nview.IsOwner())
    {
      ApplyRequestAsOwner(action, playerId);
      return;
    }

    var package = new ZPackage();
    package.Write((int)action);
    package.Write(playerId);
    m_nview.InvokeRPC(m_nview.GetZDO().GetOwner(), nameof(RPC_HarnessRequest), package);
  }

  private void RPC_HarnessRequest(long sender, ZPackage package)
  {
    if (m_nview == null || !m_nview.IsOwner() || package == null) return;
    var action = (HarnessRequestAction)package.ReadInt();
    var playerId = package.ReadLong();
    ApplyRequestAsOwner(action, playerId);
  }

  private void ApplyRequestAsOwner(HarnessRequestAction action, long playerId)
  {
    if (m_nview == null || !m_nview.IsOwner()) return;
    var zdo = m_nview.GetZDO();
    if (zdo == null) return;

    var nextState = HarnessCore.ApplyRequest(
      new HarnessNetworkState(
        zdo.GetBool(Key_BeltActive),
        zdo.GetBool(Key_ForcedSeat),
        zdo.GetLong(Key_PlayerId)),
      action,
      playerId);
    zdo.Set(Key_BeltActive, nextState.BeltActive);
    zdo.Set(Key_ForcedSeat, nextState.ForcedSeatActive);
    zdo.Set(Key_PlayerId, nextState.PlayerId);

    ApplySyncedState(nextState.BeltActive, nextState.ForcedSeatActive, nextState.PlayerId);
    BroadcastState();
  }

  private void BroadcastState()
  {
    if (m_nview == null || m_nview.GetZDO() == null) return;
    var zdo = m_nview.GetZDO();
    var defaultDistance = IsOnVehicle
      ? HarnessCore.DefaultVehicleAdditionalDistance
      : HarnessCore.DefaultMaxHarnessDistance;
    var package = new ZPackage();
    package.Write(zdo.GetBool(Key_BeltActive));
    package.Write(zdo.GetBool(Key_ForcedSeat));
    package.Write(zdo.GetLong(Key_PlayerId));
    package.Write(zdo.GetFloat(Key_MaxDistance, defaultDistance));
    package.Write(zdo.GetBool(Key_BounceMode));
    m_nview.InvokeRPC(ZNetView.Everybody, nameof(RPC_HarnessState), package);
  }

  private void RPC_HarnessState(long sender, ZPackage package)
  {
    var beltActive = package.ReadBool();
    var forcedSeatActive = package.ReadBool();
    var playerId = package.ReadLong();
    var maxDistance = package.ReadSingle();
    var bounceMode = package.ReadBool();
    m_bounceAtMaxDistance = bounceMode;
    ApplyMaxDistance(maxDistance);
    ApplySyncedState(beltActive, forcedSeatActive, playerId);
  }

  private void Update()
  {
    if (m_nview != null && m_nview.GetZDO() != null)
    {
      var zdo = m_nview.GetZDO();
      var defaultDistance = IsOnVehicle
        ? HarnessCore.DefaultVehicleAdditionalDistance
        : HarnessCore.DefaultMaxHarnessDistance;
      var maxDistance = zdo.GetFloat(Key_MaxDistance, defaultDistance);
      var bounceMode = zdo.GetBool(Key_BounceMode);
      var state = $"{zdo.GetBool(Key_BeltActive)}|{zdo.GetBool(Key_ForcedSeat)}|{zdo.GetLong(Key_PlayerId)}|{maxDistance:0.##}|{bounceMode}";
      if (state != m_lastZdoState)
      {
        m_lastZdoState = state;
        m_bounceAtMaxDistance = bounceMode;
        ApplyMaxDistance(maxDistance);
        ApplySyncedState(
          zdo.GetBool(Key_BeltActive),
          zdo.GetBool(Key_ForcedSeat),
          zdo.GetLong(Key_PlayerId));
      }
    }

    ReleaseStaleOccupantAsOwner();
    CheckGlobalPullHotkey();
  }

  private float m_missingOccupantSeconds;

  private void ReleaseStaleOccupantAsOwner()
  {
    if (!m_beltActive || m_beltPlayerId <= 0 || m_nview == null || !m_nview.IsValid() || !m_nview.IsOwner())
    {
      m_missingOccupantSeconds = 0f;
      return;
    }

    var present = Player.GetPlayer(m_beltPlayerId) != null;
    m_missingOccupantSeconds = present ? 0f : m_missingOccupantSeconds + Time.deltaTime;
    if (!HarnessCore.IsOccupantStale(m_beltActive, m_beltPlayerId, present, m_missingOccupantSeconds)) return;

    m_missingOccupantSeconds = 0f;
    ApplyRequestAsOwner(HarnessRequestAction.ReleaseAll, m_beltPlayerId);
  }

  private bool IsLookingAtHarnessLine(Player localPlayer)
  {
    if (localPlayer == null || m_harnessObject == null || !m_harnessObject.activeInHierarchy)
    {
      return false;
    }

    var hoverObject = localPlayer.GetHoverObject();
    if (hoverObject == null) return false;
    if (hoverObject == m_harnessObject) return true;
    var interactable = hoverObject.GetComponentInParent<HarnessLineInteractable>();
    return interactable != null && interactable == m_harnessInteractable;
  }

  private void ResetLineControlState()
  {
    m_lineControlState = HarnessLineControlState.Default;
    m_hasHoldOffset = false;
  }

  private void CheckGlobalPullHotkey()
  {
    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null || !localPlayer.TakeInput()) return;

    var isLookingAtLine = IsLookingAtHarnessLine(localPlayer);
    var isLocalTethered = HarnessCore.CanTriggerSelfPull(m_beltActive, m_beltPlayerId, localPlayer.GetPlayerID());

    var hotkeyEnabled = PrefabConfig.PlayerHarnessEnableGlobalPullHotkey == null ||
                        PrefabConfig.PlayerHarnessEnableGlobalPullHotkey.Value;
    var shortcutTriggered = PrefabConfig.PlayerHarnessGlobalPullShortcut != null &&
                            PrefabConfig.PlayerHarnessGlobalPullShortcut.Value.IsDown();
    var crouchJumpTriggered = ZInput.GetButton("Crouch") && ZInput.GetButtonDown("Jump");

    if (HarnessCore.ShouldTriggerGlobalPullHotkey(
          hotkeyEnabled,
          m_beltActive,
          isLocalTethered,
          m_isWindingBack,
          shortcutTriggered,
          crouchJumpTriggered,
          isLookingAtLine))
    {
      RequestSelfPull(localPlayer);
      return;
    }

    UpdateLineControlHotkeys(localPlayer, isLocalTethered, isLookingAtLine);
  }

  private void UpdateLineControlHotkeys(Player localPlayer, bool isLocalTethered, bool isLookingAtLine)
  {
    var lineHotkeysEnabled = PrefabConfig.PlayerHarnessEnableLineHotkeys == null ||
                             PrefabConfig.PlayerHarnessEnableLineHotkeys.Value;
    var ascendHeld = PrefabConfig.PlayerHarnessAscendShortcut != null &&
                     PrefabConfig.PlayerHarnessAscendShortcut.Value.IsPressed();
    var descendHeld = PrefabConfig.PlayerHarnessDescendShortcut != null &&
                      PrefabConfig.PlayerHarnessDescendShortcut.Value.IsPressed();
    var primaryKey = PrefabConfig.PlayerHarnessReleaseHoldKeyPrimary != null
      ? PrefabConfig.PlayerHarnessReleaseHoldKeyPrimary.Value
      : KeyCode.LeftShift;
    var secondaryKey = PrefabConfig.PlayerHarnessReleaseHoldKeySecondary != null
      ? PrefabConfig.PlayerHarnessReleaseHoldKeySecondary.Value
      : KeyCode.LeftControl;
    var primaryTap = primaryKey != KeyCode.None && Input.GetKeyDown(primaryKey);
    var secondaryTap = secondaryKey != KeyCode.None && Input.GetKeyDown(secondaryKey);

    var previousMode = m_lineControlState.Mode;
    m_lineControlState = HarnessCore.StepLineControl(
      m_lineControlState,
      lineHotkeysEnabled,
      m_beltActive,
      isLocalTethered,
      m_isWindingBack,
      isLookingAtLine,
      ascendHeld,
      descendHeld,
      primaryTap,
      secondaryTap,
      Time.unscaledTime);

    if (m_lineControlState.Mode == HarnessSuspensionMode.Free)
    {
      m_hasHoldOffset = false;
    }
    else if (previousMode == HarnessSuspensionMode.Free || !m_hasHoldOffset)
    {
      var anchor = m_beltAnchor != null ? m_beltAnchor.position : transform.position;
      m_holdOffsetFromAnchor = localPlayer.transform.position - anchor;
      m_hasHoldOffset = true;
    }
  }

  private void ApplySyncedState(bool beltActive, bool forcedSeatActive, long playerId)
  {
    var previousForced = m_forcedSeatActive;
    var previousPlayerId = m_beltPlayerId;
    m_beltActive = beltActive;
    m_forcedSeatActive = forcedSeatActive;
    m_beltPlayerId = playerId;
    m_lastZdoState = $"{beltActive}|{forcedSeatActive}|{playerId}";
    m_beltPlayer = playerId > 0 ? Player.GetPlayer(playerId) : null;

    if (previousPlayerId > 0 && (previousPlayerId != playerId || !beltActive))
    {
      if (ActiveHarnessByPlayer.TryGetValue(previousPlayerId, out var active) && active == this)
      {
        ActiveHarnessByPlayer.Remove(previousPlayerId);
      }
    }

    if (beltActive && playerId > 0)
    {
      ActiveHarnessByPlayer[playerId] = this;
    }

    if (previousPlayerId > 0 && previousPlayerId != playerId) SuppressedPlayers.Remove(previousPlayerId);

    var localPlayer = Player.m_localPlayer;
    if (localPlayer != null)
    {
      var isLocalTarget = localPlayer.GetPlayerID() == playerId;
      if (isLocalTarget && forcedSeatActive)
      {
        if (!m_forcedSeatApplied || !previousForced || !localPlayer.IsAttached())
        {
          if (m_attachPoint != null)
          {
            localPlayer.AttachStop();
            localPlayer.AttachStart(m_attachPoint, null, true, false, false, "sitting", Vector3.zero);
          }

          m_forcedSeatApplied = true;
        }
      }
      else if (m_forcedSeatApplied)
      {
        localPlayer.AttachStop();
        m_forcedSeatApplied = false;
      }
    }

    if (!beltActive || m_beltPlayer == null)
    {
      ResetLineControlState();
      EndWindBack();
    }

    if (m_beltPlayer == null)
    {
      if (m_beltPlayerId > 0) SuppressedPlayers.Remove(m_beltPlayerId);
      if (m_lineRenderer != null) m_lineRenderer.enabled = false;
      if (m_harnessObject != null) m_harnessObject.SetActive(false);
      DestroyPlayerHarnessOverlay();
      return;
    }

    UpdateSuppression();
    UpdatePlayerHarnessOverlay();
    UpdateHarness();
  }

  private void UpdateSuppression()
  {
    if (m_beltPlayer == null)
    {
      SuppressedPlayers.Remove(m_beltPlayerId);
      return;
    }

    if (HarnessCore.ShouldSuppressFallDamage(m_beltActive, m_forcedSeatActive))
      SuppressedPlayers.Add(m_beltPlayerId);
    else
      SuppressedPlayers.Remove(m_beltPlayerId);
  }

  private void LateUpdate()
  {
    if (m_beltPlayer == null && m_beltPlayerId > 0 &&
        HarnessCore.ShouldShowHarnessOverlay(m_beltActive, m_forcedSeatActive))
    {
      m_beltPlayer = Player.GetPlayer(m_beltPlayerId);
      if (m_beltPlayer != null) UpdateSuppression();
    }

    UpdateHarness();
    UpdatePlayerHarnessOverlay();
  }

  private void UpdatePlayerHarnessOverlay()
  {
    if (!HarnessCore.ShouldShowHarnessOverlay(m_beltActive, m_forcedSeatActive) || m_beltPlayer == null)
    {
      DestroyPlayerHarnessOverlay();
      return;
    }

    var torso = ResolvePlayerTorsoTransform(m_beltPlayer);
    if (torso == null)
    {
      DestroyPlayerHarnessOverlay();
      return;
    }

    if (m_playerHarnessVisual == null)
    {
      m_playerHarnessVisual = CreateMeshOnlyHarnessOverlay(out m_playerHarnessBaseScale);
      if (m_playerHarnessVisual == null) return;
    }

    if (m_playerHarnessParent != torso)
    {
      m_playerHarnessVisual.transform.SetParent(torso, false);
      m_playerHarnessParent = torso;
    }

    var modelIndex = m_beltPlayer.m_visEquipment != null
      ? m_beltPlayer.m_visEquipment.GetModelIndex()
      : 0;
    var alignment = HarnessCore.ResolveHarnessAlignment(
      modelIndex,
      PrefabConfig.PlayerHarnessMalePositionOffset != null
        ? PrefabConfig.PlayerHarnessMalePositionOffset.Value
        : Vector3.zero,
      PrefabConfig.PlayerHarnessMaleRotationOffset != null
        ? PrefabConfig.PlayerHarnessMaleRotationOffset.Value
        : Vector3.zero,
      PrefabConfig.PlayerHarnessFemalePositionOffset != null
        ? PrefabConfig.PlayerHarnessFemalePositionOffset.Value
        : Vector3.zero,
      PrefabConfig.PlayerHarnessFemaleRotationOffset != null
        ? PrefabConfig.PlayerHarnessFemaleRotationOffset.Value
        : Vector3.zero,
      PrefabConfig.PlayerHarnessMaleScale != null
        ? PrefabConfig.PlayerHarnessMaleScale.Value
        : Vector3.one,
      PrefabConfig.PlayerHarnessFemaleScale != null
        ? PrefabConfig.PlayerHarnessFemaleScale.Value
        : Vector3.one);

    var torsoScale = torso.lossyScale;
    var desiredWorldScale = Vector3.Scale(m_playerHarnessBaseScale, alignment.Scale);
    m_playerHarnessVisual.transform.localScale =
      HarnessCore.ComputeCompensatedLocalScale(desiredWorldScale, torsoScale);
    m_playerHarnessVisual.transform.localPosition =
      HarnessCore.ComputeCompensatedLocalPosition(alignment.PositionOffset, torsoScale);
    m_playerHarnessVisual.transform.localRotation = Quaternion.Euler(alignment.RotationOffsetEuler);
    if (!m_playerHarnessVisual.activeSelf) m_playerHarnessVisual.SetActive(true);
  }

  private static Transform ResolvePlayerTorsoTransform(Player player)
  {
    if (player == null) return null;
    var animator = player.m_animator;
    if (animator != null)
    {
      var chest = animator.GetBoneTransform(HumanBodyBones.Chest);
      if (chest != null) return chest;
      var upperChest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
      if (upperChest != null) return upperChest;
      var spine = animator.GetBoneTransform(HumanBodyBones.Spine);
      if (spine != null) return spine;
    }

    return player.transform;
  }

  private static GameObject CreateMeshOnlyHarnessOverlay(out Vector3 baseWorldScale)
  {
    var sourcePrefab = LoadValheimVehicleAssets.PlayerHarness;
    if (sourcePrefab == null)
    {
      baseWorldScale = Vector3.one;
      return null;
    }

    baseWorldScale = sourcePrefab.transform.localScale;
    var overlay = Instantiate(sourcePrefab);
    overlay.name = "ValheimVehicles_PlayerHarness_Overlay";

    foreach (var rb in overlay.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);

    foreach (var joint in overlay.GetComponentsInChildren<Joint>(true)) Destroy(joint);

    foreach (var collider in overlay.GetComponentsInChildren<Collider>(true)) Destroy(collider);

    foreach (var netView in overlay.GetComponentsInChildren<ZNetView>(true)) Destroy(netView);

    foreach (var piece in overlay.GetComponentsInChildren<Piece>(true)) Destroy(piece);

    foreach (var wearNTear in overlay.GetComponentsInChildren<WearNTear>(true)) Destroy(wearNTear);

    foreach (var harness in overlay.GetComponentsInChildren<HarnessMechanismComponent>(true)) Destroy(harness);

    foreach (var lineRenderer in overlay.GetComponentsInChildren<LineRenderer>(true)) Destroy(lineRenderer);

    return overlay;
  }

  private void DestroyPlayerHarnessOverlay()
  {
    if (m_playerHarnessVisual != null)
    {
      Destroy(m_playerHarnessVisual);
      m_playerHarnessVisual = null;
    }

    m_playerHarnessParent = null;
  }

  private void UpdateHarness()
  {
    if (!HarnessCore.ShouldShowHarnessRope(m_beltActive, m_forcedSeatActive) || m_beltPlayer == null)
    {
      if (m_lineRenderer != null) m_lineRenderer.enabled = false;
      if (m_harnessObject != null) m_harnessObject.SetActive(false);
      return;
    }

    var anchor = m_beltAnchor != null ? m_beltAnchor.position : transform.position;
    var torso = m_playerHarnessVisual != null
      ? m_playerHarnessVisual.transform
      : ResolvePlayerTorsoTransform(m_beltPlayer);
    var playerPosition = torso != null ? torso.position : m_beltPlayer.transform.position;
    if (m_lineRenderer != null)
    {
      m_lineRenderer.enabled = true;
      var ropeColor = HarnessCore.ResolveRopeColor(m_lineControlState.Mode);
      m_lineRenderer.startColor = ropeColor;
      m_lineRenderer.endColor = ropeColor;
      m_lineRenderer.SetPosition(0, anchor);
      m_lineRenderer.SetPosition(1, playerPosition);
    }

    var direction = playerPosition - anchor;
    var distance = direction.magnitude;
    if (distance < 0.01f)
    {
      if (m_harnessObject != null) m_harnessObject.SetActive(false);
      return;
    }

    if (m_harnessObject != null)
    {
      m_harnessObject.SetActive(true);
      m_harnessObject.transform.position = (anchor + playerPosition) * 0.5f;
      m_harnessObject.transform.rotation = Quaternion.FromToRotation(Vector3.forward, direction / distance);
      var collider = m_harnessObject.GetComponent<BoxCollider>();
      if (collider != null) collider.size = new Vector3(0.08f, 0.08f, distance);
    }
  }

  private void RequestReturnToSafePoint(long playerId)
  {
    if (m_nview == null || m_nview.GetZDO() == null)
    {
      if (m_beltPlayer != null && m_beltPlayer.GetPlayerID() == playerId)
      {
        BeginWindBack(m_beltPlayer);
      }
      return;
    }

    m_nview.InvokeRPC(ZNetView.Everybody, nameof(RPC_HarnessReturnToSafePoint), playerId);
  }

  private void RPC_HarnessReturnToSafePoint(long sender, long playerId)
  {
    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null || localPlayer.GetPlayerID() != playerId) return;
    if (!m_beltActive || m_beltPlayerId != playerId) return;
    BeginWindBack(localPlayer);
  }

  private Vector3 GetSafeReturnPoint()
  {
    var safeReturnOffset = PrefabConfig.PlayerHarnessSafeReturnOffset != null
      ? PrefabConfig.PlayerHarnessSafeReturnOffset.Value
      : Vector3.zero;
    var baseTransform = m_returnPoint != null ? m_returnPoint : transform;
    return HarnessCore.ResolveSafeReturnPoint(
      baseTransform.position,
      baseTransform.rotation,
      safeReturnOffset);
  }

  private void BeginWindBack(Player player)
  {
    if (player == null || player.m_body == null || m_isWindingBack) return;
    ResetLineControlState();
    m_isWindingBack = true;
    m_windBackPlayer = player;
    m_windBackStartPosition = player.transform.position;
    m_windBackElapsed = 0f;
    var targetPoint = GetSafeReturnPoint();
    var useFixedTime = PrefabConfig.PlayerHarnessReturnUseFixedTime != null &&
                       PrefabConfig.PlayerHarnessReturnUseFixedTime.Value;
    var speedMps = PrefabConfig.PlayerHarnessReturnSpeedMetersPerSecond != null
      ? PrefabConfig.PlayerHarnessReturnSpeedMetersPerSecond.Value
      : 25f;
    var fixedSeconds = PrefabConfig.PlayerHarnessReturnFixedTimeSeconds != null
      ? PrefabConfig.PlayerHarnessReturnFixedTimeSeconds.Value
      : m_windBackDuration;
    m_activeWindBackDuration = HarnessCore.ComputeWindBackDuration(
      Vector3.Distance(m_windBackStartPosition, targetPoint),
      useFixedTime,
      speedMps,
      fixedSeconds);
    m_savedIsKinematic = player.m_body.isKinematic;
    m_savedDetectCollisions = player.m_body.detectCollisions;
    player.m_body.linearVelocity = Vector3.zero;
    player.m_body.angularVelocity = Vector3.zero;
    player.m_body.isKinematic = true;
    player.m_body.detectCollisions = false;
  }

  private void EndWindBack()
  {
    if (!m_isWindingBack) return;
    if (m_windBackPlayer != null && m_windBackPlayer.m_body != null)
    {
      m_windBackPlayer.m_body.detectCollisions = m_savedDetectCollisions;
      m_windBackPlayer.m_body.isKinematic = m_savedIsKinematic;
      if (!m_savedIsKinematic) m_windBackPlayer.m_body.linearVelocity = Vector3.zero;
    }

    m_windBackPlayer = null;
    m_windBackElapsed = 0f;
    m_isWindingBack = false;
  }

  private void FixedUpdate()
  {
    if (!m_beltActive || m_beltPlayer == null)
    {
      EndWindBack();
      return;
    }

    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null || m_beltPlayerId != localPlayer.GetPlayerID()) return;
    if (m_beltPlayer.IsAttached())
    {
      EndWindBack();
      return;
    }

    if (m_beltPlayer.m_body == null) return;

    if (m_isWindingBack)
    {
      var targetPoint = GetSafeReturnPoint();
      m_windBackElapsed += Time.fixedDeltaTime;
      var step = HarnessCore.LerpWindBack(
        m_windBackStartPosition,
        targetPoint,
        m_windBackElapsed,
        m_activeWindBackDuration);

      m_beltPlayer.m_body.MovePosition(step.NextPosition);

      if (step.Arrived)
      {
        EndWindBack();
      }

      return;
    }

    var anchor = m_beltAnchor != null ? m_beltAnchor.position : transform.position;
    var effectiveMaxDistance = GetEffectiveMaxDistance();

    if (m_lineControlState.Mode != HarnessSuspensionMode.Free)
    {
      if (!m_hasHoldOffset)
      {
        m_holdOffsetFromAnchor = m_beltPlayer.transform.position - anchor;
        m_hasHoldOffset = true;
      }

      var normalHeightY = GetSafeReturnPoint().y;
      var climbSpeed = PrefabConfig.PlayerHarnessClimbSpeed != null
        ? PrefabConfig.PlayerHarnessClimbSpeed.Value
        : 3f;

      m_holdOffsetFromAnchor = HarnessCore.ComputeSuspendedOffset(
        m_holdOffsetFromAnchor,
        m_lineControlState.Mode,
        normalHeightY - anchor.y,
        effectiveMaxDistance,
        climbSpeed,
        Time.fixedDeltaTime);
      m_beltPlayer.m_body.linearVelocity = Vector3.zero;
      m_beltPlayer.m_body.MovePosition(anchor + m_holdOffsetFromAnchor);
      return;
    }

    var offset = m_beltPlayer.transform.position - anchor;
    var distance = offset.magnitude;
    var effectiveTetherRange = HarnessCore.ComputeTetherRangeFromMaxDistance(effectiveMaxDistance);
    var outwardSpeed = distance > 0.001f
      ? Mathf.Max(0f, Vector3.Dot(m_beltPlayer.m_body.linearVelocity, offset / distance))
      : 0f;
    var correction = HarnessCore.CalculateCorrection(
      distance, outwardSpeed, effectiveTetherRange, effectiveMaxDistance,
      m_forcePerMeter, m_maximumForce);

    if (correction.ShouldSnap || HarnessCore.ShouldTriggerWindBack(
          distance, effectiveMaxDistance, offset.y, m_fallBelowThreshold))
    {
      if (m_bounceAtMaxDistance && distance > 0.001f)
      {
        var dir = offset / distance;
        var clampedPos = anchor + dir * effectiveMaxDistance;
        m_beltPlayer.m_body.MovePosition(clampedPos);
        m_beltPlayer.m_body.linearVelocity = HarnessCore.ComputeBounceVelocity(
          m_beltPlayer.m_body.linearVelocity,
          offset);
        return;
      }

      RequestReturnToSafePoint(m_beltPlayerId);
      return;
    }

    if (distance > effectiveTetherRange && correction.CorrectionForce > 0f)
      m_beltPlayer.m_body.AddForce(
        -offset.normalized * correction.CorrectionForce,
        ForceMode.Acceleration);
  }

  private float GetEffectiveMaxDistance()
  {
    var piecesController = GetComponentInParent<Controllers.VehiclePiecesController>();
    if (piecesController == null)
    {
      return HarnessCore.ComputeEffectiveMaxDistance(m_snapDistance, 0f, false);
    }

    var hullRadius = piecesController.GetVehicleBounds().extents.magnitude;
    return HarnessCore.ComputeEffectiveMaxDistance(m_snapDistance, hullRadius, true);
  }

  public void InitializeControls(ZNetView netView)
  {
    m_nview = netView;
  }
}

public class HarnessLineInteractable : MonoBehaviour, Hoverable, Interactable
{
  internal HarnessMechanismComponent Owner { get; set; }

  public string GetHoverName()
  {
    return ModTranslations.Harness_Name;
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public string GetHoverText()
  {
    var mode = Owner != null ? Owner.CurrentSuspensionMode : HarnessSuspensionMode.Free;
    var primaryKey = PrefabConfig.PlayerHarnessReleaseHoldKeyPrimary != null
      ? PrefabConfig.PlayerHarnessReleaseHoldKeyPrimary.Value
      : KeyCode.LeftShift;
    var secondaryKey = PrefabConfig.PlayerHarnessReleaseHoldKeySecondary != null
      ? PrefabConfig.PlayerHarnessReleaseHoldKeySecondary.Value
      : KeyCode.LeftControl;
    return HarnessCore.FormatLineHoverText(
      ModTranslations.Harness_LineReleaseText,
      mode,
      primaryKey,
      secondaryKey);
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold || user == null) return false;
    var player = user as Player;
    if (player == null || Owner == null) return false;

    var action = HarnessCore.ResolveLineInteractAction(alt);
    if (action == HarnessLineInteractAction.Disconnect)
    {
      Owner.ReleaseHarness(player);
      return true;
    }

    return Owner.RequestSelfPull(player);
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }
}