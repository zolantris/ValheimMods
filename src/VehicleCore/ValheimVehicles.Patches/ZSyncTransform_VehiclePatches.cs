using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Services;

namespace ValheimVehicles.Patches;

/// <summary>
/// Eliminates visual jitter for remote players and creatures riding any <c>ValheimVehicles</c>
/// vehicle (ships, land vehicles, and rail vehicles).
/// <list type="bullet">
///   <item>
///     <b>Owner side (<c>ZSyncTransform.GetRelativePosition</c>):</b>
///     Vanilla <c>Character.GetRelativePosition</c> checks <c>m_lastGroundBody.GetComponent&lt;ZNetView&gt;()</c>,
///     which always fails on <c>VehiclePiecesContainer</c> because <c>ZNetView</c> lives on the sibling/root
///     <c>VehicleManager</c>. This patch encodes the vehicle root <c>ZDOID</c> with local pose and filtered
///     deck-local velocity in <c>VehiclePiecesContainer</c> space (including during jumps inside the onboard volume).
///   </item>
///   <item>
///     <b>Observer side (<c>ZSyncTransform.ClientSync</c> + render-frame <c>Update</c>/<c>LateUpdate</c>):</b>
///     Keeps remote onboard characters (standing, walking, jumping, or seated on onboard chairs/wheels) parented to
///     their vehicle anchor, smooths motion strictly in vehicle-local space at render rate so Unity's
///     <c>RigidbodyInterpolation</c> carries them in exact lockstep with the deck and local camera, updates their
///     collider <c>Rigidbody</c> kinematically via <c>Rigidbody.Move</c> in <c>FixedUpdate</c>, and never calls
///     global <c>Physics.SyncTransforms()</c>.
///   </item>
/// </list>
/// </summary>
[HarmonyPatch]
public static class ZSyncTransform_VehiclePatches
{
  private sealed class ReferenceComparer : IEqualityComparer<ZSyncTransform>
  {
    public static readonly ReferenceComparer Instance = new();
    public bool Equals(ZSyncTransform? x, ZSyncTransform? y) => ReferenceEquals(x, y);
    public int GetHashCode(ZSyncTransform obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private sealed class TrackedRemoteEntry
  {
    public ZSyncTransform Sync = null!;
    public Character Character = null!;
    public Rigidbody? Body;
    public VehiclePiecesController PiecesController = null!;
    public Transform AnchorTransform = null!;
    public ZDOID ParentZdoId;
    public RemoteCharacterVehicleState State;
  }

  private static readonly Dictionary<ZSyncTransform, TrackedRemoteEntry> TrackedBySync =
    new(ReferenceComparer.Instance);

  private static readonly List<TrackedRemoteEntry> TrackedEntries = new();

  private static readonly Dictionary<ZSyncTransform, CharacterVehicleOwnerVelocityState> OwnerVelocityStates =
    new(ReferenceComparer.Instance);

  internal static int TrackedRemoteCount => TrackedEntries.Count;
  internal static int TrackedOwnerCount => OwnerVelocityStates.Count;

  /// <summary>
  /// Clears all static tracking caches. Intended for test teardown and world-session reset.
  /// </summary>
  internal static void ResetAll()
  {
    for (var i = TrackedEntries.Count - 1; i >= 0; i--)
    {
      RestoreAndUnparent(TrackedEntries[i]);
    }
    TrackedEntries.Clear();
    TrackedBySync.Clear();
    OwnerVelocityStates.Clear();
  }

  internal static bool IsRemoteCharacterTracked(ZSyncTransform? sync)
  {
    return sync != null && TrackedBySync.ContainsKey(sync);
  }

  /// <summary>
  /// Owner-side relative position override for characters standing, walking, or jumping
  /// onboard a <c>ValheimVehicles</c> vehicle. Seated/attached players (<c>Player.m_attached</c>)
  /// fall through to vanilla so their seat/steering-wheel <c>ZNetView</c> remains the anchor.
  /// </summary>
  [HarmonyPatch(typeof(ZSyncTransform), "GetRelativePosition")]
  [HarmonyPrefix]
  public static bool ZSyncTransform_GetRelativePosition_Prefix(
    ZSyncTransform __instance,
    ZDO zdo,
    ref ZDOID parent,
    ref string attachJoint,
    ref Vector3 relativePos,
    ref Quaternion relativeRot,
    ref Vector3 relativeVel,
    ref bool __result)
  {
    if (__instance == null) return true;

    var character = __instance.m_character;
    if (character == null) return true;

    if (character.IsTeleporting())
    {
      OwnerVelocityStates.Remove(__instance);
      return true;
    }

    // Seated / steering-wheel attached players already report their onboard seat piece ZNetView
    // via vanilla Player.GetRelativePosition; let vanilla handle attach encoding cleanly.
    // Edge-climbing players use a dynamic client-local attach point, so encode them directly
    // relative to VehicleManager / VehiclePiecesController for jitter-free multiplayer sync.
    if (character is Player player && player.m_attached && player.m_attachPoint != null &&
        !VehicleEdgeClimbComponent.IsPlayerClimbing(player))
    {
      OwnerVelocityStates.Remove(__instance);
      return true;
    }

    var piecesController = ResolveOwnerVehiclePiecesController(character);
    if (piecesController == null || piecesController.Manager == null)
    {
      OwnerVelocityStates.Remove(__instance);
      return true;
    }

    var vehicleNview = piecesController.Manager.m_nview;
    if (vehicleNview == null || !vehicleNview.IsValid())
    {
      OwnerVelocityStates.Remove(__instance);
      return true;
    }

    var vehicleZdo = vehicleNview.GetZDO();
    if (vehicleZdo == null)
    {
      OwnerVelocityStates.Remove(__instance);
      return true;
    }

    var anchorTransform = piecesController.transform;
    var charTransform = __instance.transform;
    if (!CharacterVehicleSyncCore.ComputeOwnerLocalPose(
          anchorTransform.position,
          anchorTransform.rotation,
          charTransform.position,
          charTransform.rotation,
          out var localPos,
          out var localRot))
    {
      return true;
    }

    OwnerVelocityStates.TryGetValue(__instance, out var velState);
    var localVel = CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(
      ref velState,
      piecesController.GetInstanceID(),
      localPos,
      Time.deltaTime);
    OwnerVelocityStates[__instance] = velState;

    parent = vehicleZdo.m_uid;
    attachJoint = string.Empty;
    relativePos = localPos;
    relativeRot = localRot;
    relativeVel = localVel;
    __result = true;
    return false;
  }

  /// <summary>
  /// Observer-side sync override for non-owner characters attached to a <c>ValheimVehicles</c>
  /// vehicle (either directly via <c>VehicleManager</c> or via an onboard seat/wheel piece).
  /// </summary>
  [HarmonyPatch(typeof(ZSyncTransform), "ClientSync")]
  [HarmonyPrefix]
  public static bool ZSyncTransform_ClientSync_Prefix(ZSyncTransform __instance, float dt)
  {
    if (__instance == null) return true;

    var nview = __instance.m_nview;
    if (nview == null || !nview.IsValid())
    {
      DetachTracked(__instance);
      return true;
    }

    var zdo = nview.GetZDO();
    if (zdo == null)
    {
      DetachTracked(__instance);
      return true;
    }

    var isOwner = zdo.IsOwner();
    var character = __instance.m_character;
    if (character == null || !__instance.m_syncPosition || !__instance.m_characterParentSync || isOwner)
    {
      DetachTracked(__instance);
      return true;
    }

    var parentZdoId = zdo.GetConnectionZDOID(ZDOExtraData.ConnectionType.SyncTransform);
    var attachJoint = zdo.GetString(ZDOVars.s_attachJointHash, string.Empty);
    var hasValidAnchor = TryResolveObserverVehicleAnchor(
      parentZdoId,
      attachJoint,
      out var piecesController,
      out var anchorTransform);

    if (!CharacterVehicleSyncCore.ShouldUseVehicleRelativeObserverSync(
          hasCharacter: true,
          syncPosition: __instance.m_syncPosition,
          characterParentSync: __instance.m_characterParentSync,
          isOwner: false,
          hasValidVehicleAnchor: hasValidAnchor))
    {
      DetachTracked(__instance);
      return true;
    }

    var currentFrame = Time.frameCount;
    if (__instance.m_lastUpdateFrame == currentFrame)
    {
      return false;
    }
    __instance.m_lastUpdateFrame = currentFrame;

    var isNewEntry = !TrackedBySync.TryGetValue(__instance, out var entry);
    var anchorChanged = isNewEntry ||
                        entry!.AnchorTransform != anchorTransform ||
                        entry.ParentZdoId != parentZdoId;

    if (isNewEntry)
    {
      entry = new TrackedRemoteEntry
      {
        Sync = __instance,
        Character = character,
        Body = __instance.m_body,
        PiecesController = piecesController!,
        AnchorTransform = anchorTransform!,
        ParentZdoId = parentZdoId
      };
      TrackedBySync[__instance] = entry;
      TrackedEntries.Add(entry);
    }
    else
    {
      entry!.Character = character;
      entry.Body = __instance.m_body;
      entry.PiecesController = piecesController!;
      entry.AnchorTransform = anchorTransform!;
      entry.ParentZdoId = parentZdoId;
    }

    var charTransform = __instance.transform;
    if (charTransform.parent != anchorTransform)
    {
      charTransform.SetParent(anchorTransform, worldPositionStays: true);
    }

    if (anchorChanged)
    {
      entry.State.HasPose = false;
    }

    var incomingLocalPos = zdo.GetVec3(ZDOVars.s_relPosHash, Vector3.zero);
    var incomingLocalRot = zdo.GetQuaternion(ZDOVars.s_relRotHash, Quaternion.identity);
    var incomingLocalVel = zdo.GetVec3(ZDOVars.s_velHash, Vector3.zero);

    CharacterVehicleSyncCore.IngestNetworkSample(
      ref entry.State,
      zdo.DataRevision,
      incomingLocalPos,
      incomingLocalRot,
      incomingLocalVel,
      charTransform.localPosition,
      charTransform.localRotation,
      isFirstBoardFrame: anchorChanged);

    var body = __instance.m_body;
    if (body != null)
    {
      if (!entry.State.SavedBodyState)
      {
        entry.State.OriginalIsKinematic = body.isKinematic;
        entry.State.OriginalInterpolation = body.interpolation;
        entry.State.SavedBodyState = true;
      }

      body.useGravity = false;
      body.isKinematic = true;
      body.interpolation = RigidbodyInterpolation.None;
    }

    if (__instance.m_syncScale)
    {
      SyncRemoteScale(zdo, charTransform);
    }

    // Skip vanilla ZSyncTransform world-space lerp, body linearVelocity overwrites,
    // and global Physics.SyncTransforms() flushes.
    return false;
  }

  /// <summary>
  /// Steps remote onboard characters' kinematic collider Rigidbodies via <c>Rigidbody.Move</c>
  /// after vehicles have queued their own <c>FixedUpdate</c> movement—zero direct position
  /// setters and zero <c>Physics.SyncTransforms()</c> calls.
  /// </summary>
  [HarmonyPatch(typeof(MonoUpdaters), nameof(MonoUpdaters.FixedUpdate))]
  [HarmonyPostfix]
  public static void MonoUpdaters_FixedUpdate_Postfix()
  {
    SyncTrackedRemoteBodiesFixedUpdate();
  }

  internal static void SyncTrackedRemoteBodiesFixedUpdate()
  {
    for (var i = TrackedEntries.Count - 1; i >= 0; i--)
    {
      var entry = TrackedEntries[i];
      if (!IsEntryValid(entry))
      {
        DetachAtIndex(i);
        continue;
      }

      if (!entry.State.HasPose) continue;

      var body = entry.Body;
      if (body == null) continue;

      GetFixedAnchorPose(entry, out var anchorPos, out var anchorRot);
      if (CharacterVehicleSyncCore.ComputeWorldPoseFromAnchor(
            anchorPos,
            anchorRot,
            entry.State.SmoothedLocalPosition,
            entry.State.SmoothedLocalRotation,
            out var worldPos,
            out var worldRot))
      {
        body.useGravity = false;
        body.isKinematic = true;
        body.interpolation = RigidbodyInterpolation.None;
        body.Move(worldPos, worldRot);
      }
    }
  }

  /// <summary>
  /// Smooths remote onboard characters in vehicle-local space every render frame after Unity
  /// applies <c>RigidbodyInterpolation</c> to the vehicle, eliminating 50Hz-vs-FPS sawtooth jitter.
  /// </summary>
  [HarmonyPatch(typeof(MonoUpdaters), nameof(MonoUpdaters.Update))]
  [HarmonyPostfix]
  public static void MonoUpdaters_Update_Postfix()
  {
    UpdateTrackedRemoteCharacters(Time.deltaTime);
  }

  internal static void UpdateTrackedRemoteCharacters(float deltaTime)
  {
    for (var i = TrackedEntries.Count - 1; i >= 0; i--)
    {
      var entry = TrackedEntries[i];
      if (!IsEntryValid(entry))
      {
        DetachAtIndex(i);
        continue;
      }

      if (!CharacterVehicleSyncCore.StepRenderPose(ref entry.State, deltaTime))
      {
        continue;
      }

      ApplyLocalPoseToTransform(entry);
    }
  }

  /// <summary>
  /// Re-pins tracked remote characters to their smoothed vehicle-local pose right before
  /// rendering without double-advancing smoothing, ensuring zero drift even if another script
  /// adjusted transforms during <c>Update</c> or <c>LateUpdate</c>.
  /// </summary>
  [HarmonyPatch(typeof(MonoUpdaters), nameof(MonoUpdaters.LateUpdate))]
  [HarmonyPostfix]
  public static void MonoUpdaters_LateUpdate_Postfix()
  {
    PinTrackedRemoteCharactersLateUpdate();
  }

  internal static void PinTrackedRemoteCharactersLateUpdate()
  {
    for (var i = TrackedEntries.Count - 1; i >= 0; i--)
    {
      var entry = TrackedEntries[i];
      if (!IsEntryValid(entry))
      {
        DetachAtIndex(i);
        continue;
      }

      if (!entry.State.HasPose) continue;

      ApplyLocalPoseToTransform(entry);
    }
  }

  [HarmonyPatch(typeof(ZSyncTransform), "OnDisable")]
  [HarmonyPostfix]
  public static void ZSyncTransform_OnDisable_Postfix(ZSyncTransform __instance)
  {
    if (__instance == null) return;
    OwnerVelocityStates.Remove(__instance);
    DetachTracked(__instance);
  }

  internal static VehiclePiecesController? ResolveOwnerVehiclePiecesController(Character character)
  {
    if (character == null) return null;

    if (character is Player climbingPlayer &&
        VehicleEdgeClimbComponent.TryGetActivePiecesController(climbingPlayer, out var climbPieces) &&
        climbPieces != null)
    {
      return climbPieces;
    }

    var onboardData = VehicleOnboardController.GetOnboardCharacterData(character);
    if (onboardData != null && onboardData.OnboardController != null &&
        onboardData.OnboardController.PiecesController != null)
    {
      return onboardData.OnboardController.PiecesController;
    }

    var lastGroundBody = character.m_lastGroundBody;
    if (lastGroundBody != null)
    {
      var groundPieces = lastGroundBody.GetComponentInParent<VehiclePiecesController>();
      if (groundPieces != null)
      {
        return groundPieces;
      }
    }

    var parent = character.transform.parent;
    if (parent != null)
    {
      return parent.GetComponentInParent<VehiclePiecesController>();
    }

    return null;
  }

  internal static bool TryResolveObserverVehicleAnchor(
    ZDOID parentZdoId,
    string attachJoint,
    out VehiclePiecesController? piecesController,
    out Transform? anchorTransform)
  {
    piecesController = null;
    anchorTransform = null;

    if (parentZdoId.IsNone()) return false;

    var netScene = ZNetScene.instance;
    if (netScene == null) return false;

    var parentGo = netScene.FindInstance(parentZdoId);
    if (parentGo == null) return false;

    var manager = parentGo.GetComponent<VehicleManager>();
    if (manager != null)
    {
      var pieces = manager.PiecesController;
      if (pieces != null && pieces.isActiveAndEnabled)
      {
        piecesController = pieces;
        anchorTransform = pieces.transform;
        return true;
      }
      return false;
    }

    var onboardPieceController = parentGo.GetComponentInParent<VehiclePiecesController>();
    if (onboardPieceController != null && onboardPieceController.isActiveAndEnabled)
    {
      piecesController = onboardPieceController;
      Transform? jointTransform = null;
      if (!string.IsNullOrEmpty(attachJoint))
      {
        jointTransform = FindDescendantByName(parentGo.transform, attachJoint);
      }
      anchorTransform = jointTransform != null ? jointTransform : parentGo.transform;
      return true;
    }

    return false;
  }

  private static Transform? FindDescendantByName(Transform root, string targetName)
  {
    if (root == null || string.IsNullOrEmpty(targetName)) return null;
    var childCount = root.childCount;
    for (var i = 0; i < childCount; i++)
    {
      var child = root.GetChild(i);
      if (child == null) continue;
      if (child.name == targetName) return child;
      var nested = FindDescendantByName(child, targetName);
      if (nested != null) return nested;
    }
    return null;
  }

  private static void GetFixedAnchorPose(
    TrackedRemoteEntry entry,
    out Vector3 anchorPos,
    out Quaternion anchorRot)
  {
    var pieces = entry.PiecesController;
    var anchor = entry.AnchorTransform;
    if (anchor == pieces.transform && pieces.m_localRigidbody != null)
    {
      anchorPos = pieces.m_localRigidbody.position;
      anchorRot = pieces.m_localRigidbody.rotation;
      return;
    }

    anchorPos = anchor.position;
    anchorRot = anchor.rotation;
  }

  private static void ApplyLocalPoseToTransform(TrackedRemoteEntry entry)
  {
    var charTransform = entry.Sync.transform;
    if (charTransform.parent != entry.AnchorTransform)
    {
      charTransform.SetParent(entry.AnchorTransform, worldPositionStays: true);
    }

    charTransform.localPosition = entry.State.SmoothedLocalPosition;
    if (entry.Sync.m_syncRotation)
    {
      charTransform.localRotation = entry.State.SmoothedLocalRotation;
    }
  }

  private static bool IsEntryValid(TrackedRemoteEntry entry)
  {
    if (entry.Sync == null || entry.Character == null ||
        entry.PiecesController == null || !entry.PiecesController.isActiveAndEnabled ||
        entry.AnchorTransform == null)
    {
      return false;
    }

    var nview = entry.Sync.m_nview;
    if (nview == null || !nview.IsValid())
    {
      return false;
    }

    var zdo = nview.GetZDO();
    if (zdo == null || zdo.IsOwner())
    {
      return false;
    }

    return true;
  }

  internal static void DetachTracked(ZSyncTransform sync)
  {
    if (!TrackedBySync.TryGetValue(sync, out var entry)) return;

    TrackedBySync.Remove(sync);
    var idx = TrackedEntries.IndexOf(entry);
    if (idx >= 0)
    {
      RemoveEntryAt(idx);
    }
    RestoreAndUnparent(entry);
  }

  private static void DetachAtIndex(int index)
  {
    var entry = TrackedEntries[index];
    TrackedBySync.Remove(entry.Sync);
    RemoveEntryAt(index);
    RestoreAndUnparent(entry);
  }

  private static void RemoveEntryAt(int index)
  {
    var last = TrackedEntries.Count - 1;
    if (index != last)
    {
      TrackedEntries[index] = TrackedEntries[last];
    }
    TrackedEntries.RemoveAt(last);
  }

  private static void RestoreAndUnparent(TrackedRemoteEntry entry)
  {
    if (entry.Body != null && entry.State.SavedBodyState)
    {
      entry.Body.isKinematic = entry.State.OriginalIsKinematic;
      entry.Body.interpolation = entry.State.OriginalInterpolation;
      entry.State.SavedBodyState = false;
    }

    if (entry.Sync != null)
    {
      var charTransform = entry.Sync.transform;
      var currentParent = charTransform.parent;
      if (currentParent != null &&
          (currentParent == entry.AnchorTransform ||
           (entry.PiecesController != null && currentParent == entry.PiecesController.transform)))
      {
        charTransform.SetParent(null, worldPositionStays: true);
      }
    }
  }

  private static void SyncRemoteScale(ZDO zdo, Transform target)
  {
    var vecScale = zdo.GetVec3(ZDOVars.s_scaleHash, Vector3.zero);
    if (vecScale != Vector3.zero)
    {
      target.localScale = vecScale;
      return;
    }

    var scalar = zdo.GetFloat(ZDOVars.s_scaleScalarHash, target.localScale.x);
    if (!target.localScale.x.Equals(scalar))
    {
      target.localScale = new Vector3(scalar, scalar, scalar);
    }
  }
}
