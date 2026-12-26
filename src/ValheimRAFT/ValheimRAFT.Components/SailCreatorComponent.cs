using System.Collections.Generic;
using System.Linq;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ZdoWatcher;
using Logger = Jotunn.Logger;

namespace ValheimVehicles.Components;

public class SailCreatorComponent : MonoBehaviour
{
  private static List<SailCreatorComponent> m_sailCreators = [];

  public static GameObject sailPrefab;
  public int m_sailSize;

  private const string InvalidSailUserMessage =
    "Sail is too small or too narrow. Place the sail points farther apart and do not place them in a straight line.";

  public void Awake()
  {
    if (ZNetView.m_forceDisableInit)
    {
      return;
    }

    if (m_sailCreators.Count > 4)
    {
      m_sailCreators.Clear();
      return;
    }

    if (m_sailCreators.ToList().Any(sailCreator => sailCreator == null))
    {
      m_sailCreators.Clear();
      return;
    }

    if (m_sailCreators.Count > 0 &&
        SailCreatorGeometry.IsCornerDistanceExceeded(
          m_sailCreators[0].transform.position,
          transform.position,
          SailComponent.m_maxDistanceSqr))
    {
      Logger.LogDebug("Sail creator corner distance too far.");
      m_sailCreators.Clear();
    }

    m_sailCreators.Add(this);

    if (m_sailCreators.Count >= m_sailSize)
    {
      CreateSailFromCorners();
    }
  }

  public void CreateSailFromCorners()
  {
    if (m_sailCreators.Count < m_sailSize)
    {
      return;
    }

    if (!sailPrefab)
    {
      return;
    }

    if (!SailCreatorGeometry.IsValidSailCornerCount(m_sailSize))
    {
      Logger.LogError(
        $"Cannot create sail with {m_sailSize} corners. Expected 3 or 4.");

      m_sailCreators.Clear();
      return;
    }

    Logger.LogDebug(
      $"Creating new sail {m_sailCreators.Count}/{m_sailSize}");

    var creators = m_sailCreators
      .Take(m_sailSize)
      .ToList();

    var worldCorners = creators
      .Select(creator => creator.transform.position)
      .ToList();

    /*
     * Reject impossible sails before a networked sail prefab is instantiated.
     * This catches tiny point clusters and nearly-collinear triangles/quads
     * that otherwise produce a paper-thin/line mesh which can be very difficult
     * or impossible to target with the hammer afterward.
     */
    if (!SailComponent.TryValidateSailGeometry(
          worldCorners,
          out var invalidGeometryReason))
    {
      RejectInvalidSailCreation(
        creators,
        invalidGeometryReason);

      return;
    }

    if (!TryResolveSharedParentMast(
          creators,
          out var parentMastComponent))
    {
      return;
    }

    /*
     * Never derive the ordering frame from creators[0]. The first creator is
     * literally the player's first click, so using its transform leaks click
     * order back into the supposedly canonical topology.
     *
     * Prefer the mast's rotational yard because that is also the final parent
     * coordinate system used by the generated sail. If there is no mast, the
     * ordering code falls back to world axes and remains click-order invariant.
     */
    var referenceTransform =
      parentMastComponent && parentMastComponent.m_rotationTransform
        ? parentMastComponent.m_rotationTransform
        : parentMastComponent
          ? parentMastComponent.transform
          : null;

    var center = SailCreatorGeometry.CalculateCentroid(worldCorners);

    var orderedWorldCorners =
      OrderCorners(
        worldCorners,
        center,
        referenceTransform);

    if (orderedWorldCorners.Count != m_sailSize)
    {
      RejectInvalidSailCreation(
        creators,
        "Unable to determine a stable non-degenerate sail plane from the selected points.");

      return;
    }

    /*
     * Validate the canonical point set as well. The first check is deliberately
     * order-independent; this second check protects us if canonicalization ever
     * exposes a collapsed topology in a future ordering change.
     */
    if (!SailComponent.TryValidateSailGeometry(
          orderedWorldCorners,
          out invalidGeometryReason))
    {
      RejectInvalidSailCreation(
        creators,
        invalidGeometryReason);

      return;
    }

    /*
     * Keep the original world orientation behavior. Stability comes from a
     * canonical point order and final-parent-before-build invariant, not from
     * inventing a different sail-object rotation from click order.
     */
    var sailPrefabInstance =
      Instantiate(
        sailPrefab,
        center,
        Quaternion.identity);

    var netView =
      sailPrefabInstance.GetComponent<ZNetView>();

    var sailComponent =
      sailPrefabInstance.GetComponent<SailComponent>();

    if (!netView || !sailComponent)
    {
      Logger.LogError(
        "Created sail prefab is missing ZNetView or SailComponent.");

      Destroy(sailPrefabInstance);
      return;
    }

    /*
     * Establish the FINAL hierarchy before converting corners to local space or
     * starting Magica. Building first and parenting afterward lets Magica cache
     * an initialization pose in the wrong coordinate system.
     */
    if (parentMastComponent &&
        parentMastComponent.m_rotationTransform)
    {
      sailPrefabInstance.transform.SetParent(
        parentMastComponent.m_rotationTransform,
        true);

      var parentNetView =
        parentMastComponent.GetComponent<ZNetView>();

      if (parentNetView &&
          parentNetView.GetZDO() != null &&
          netView.GetZDO() != null)
      {
        var persistentId =
          ZdoWatchController.Instance
            .GetOrCreatePersistentID(
              parentNetView.GetZDO());

        if (persistentId != 0)
        {
          var zdo = netView.GetZDO();

          zdo.Set(
            SailComponent.SailParentIdHash,
            persistentId);

          /*
           * WaitForSailParent() later reparents to m_rotationTransform, so save
           * the position/rotation in that exact local coordinate space.
           */
          zdo.Set(
            SailComponent.SailParentPositionHash,
            sailPrefabInstance.transform.localPosition);

          zdo.Set(
            SailComponent.SailParentRotationHash,
            sailPrefabInstance.transform.localRotation.eulerAngles);
        }
      }
    }

    sailComponent.m_sailCorners = [];

    foreach (var worldCorner in orderedWorldCorners)
    {
      sailComponent.m_sailCorners.Add(
        sailPrefabInstance.transform.InverseTransformPoint(
          worldCorner));
    }

    LogCanonicalCorners(
      sailPrefabInstance.transform,
      orderedWorldCorners);

    /*
     * Import material state after the final renderer/hierarchy exists. The
     * custom-material cache is refreshed inside LoadFromMaterial().
     */
    sailComponent.LoadFromMaterial();

    /*
     * Build last. SailComponent creates the skinned furl rig first and starts
     * Magica only after the source renderer has settled for one frame.
     */
    sailComponent.CreateSailMesh();
    sailComponent.SaveZdo();

    var piece =
      sailPrefabInstance.GetComponent<Piece>();

    var sourcePiece =
      creators[0].GetComponent<Piece>();

    if (piece && sourcePiece)
    {
      var creatorIndex =
        sourcePiece.GetCreatorPlatformUserIdIndex();

      var playerHistory =
        ZNet.World.m_playerHistory;

      // Older pieces may have no platform author recorded in the world's history.
      var creatorPlatformUserId =
        creatorIndex >= 0 &&
        creatorIndex < playerHistory.Count
          ? playerHistory[creatorIndex].m_id
          : Splatform.PlatformUserID.None;

      piece.SetCreator(
        sourcePiece.GetCreator(),
        creatorPlatformUserId);
    }

    AddToVehicle(netView);

    foreach (var creator in creators)
    {
      if (creator)
      {
        Destroy(creator.gameObject);
      }
    }

    m_sailCreators.Clear();
  }

  private static void RejectInvalidSailCreation(
    IReadOnlyList<SailCreatorComponent> creators,
    string reason)
  {
    Logger.LogWarning(
      $"Sail creation rejected: {reason}");

    if (Player.m_localPlayer)
    {
      Player.m_localPlayer.Message(
        MessageHud.MessageType.Center,
        InvalidSailUserMessage);
    }

    /*
     * These creator pieces exist only to collect the corner positions. Once the
     * set is known to be invalid, consume them exactly as a successful sail
     * creation would so the player is not left with orphaned point pieces.
     */
    foreach (var creator in creators)
    {
      if (creator)
      {
        Destroy(creator.gameObject);
      }
    }

    m_sailCreators.Clear();
  }

  private static bool TryResolveSharedParentMast(
    IReadOnlyList<SailCreatorComponent> creators,
    out MastComponent? mastComponent)
  {
    mastComponent = null;

    var masts = creators
      .Select(creator => creator.GetComponentInParent<MastComponent>())
      .Where(mast => mast)
      .Distinct()
      .ToList();

    if (masts.Count == 0)
    {
      return true;
    }

    if (masts.Count == 1)
    {
      mastComponent = masts[0];
      return true;
    }

    Logger.LogError(
      "Cannot create one sail from corners belonging to multiple mast hierarchies.");

    return false;
  }

  private static List<Vector3> OrderCorners(
    IReadOnlyList<Vector3> worldCorners,
    Vector3 center,
    Transform? referenceTransform)
  {
    return referenceTransform
      ? SailCreatorGeometry.OrderCorners(
        worldCorners,
        center,
        referenceTransform.forward,
        referenceTransform.right,
        referenceTransform.up)
      : SailCreatorGeometry.OrderCorners(worldCorners, center);
  }

  private static void LogCanonicalCorners(
    Transform sailTransform,
    IReadOnlyList<Vector3> orderedWorldCorners)
  {
    if (orderedWorldCorners.Count == 4)
    {
      Logger.LogDebug(
        "Canonical sail corners: " +
        $"TR={sailTransform.InverseTransformPoint(orderedWorldCorners[0])}, " +
        $"BR={sailTransform.InverseTransformPoint(orderedWorldCorners[1])}, " +
        $"BL={sailTransform.InverseTransformPoint(orderedWorldCorners[2])}, " +
        $"TL={sailTransform.InverseTransformPoint(orderedWorldCorners[3])}");

      return;
    }

    if (orderedWorldCorners.Count == 3)
    {
      Logger.LogDebug(
        "Canonical triangular sail corners: " +
        $"BL={sailTransform.InverseTransformPoint(orderedWorldCorners[0])}, " +
        $"BR={sailTransform.InverseTransformPoint(orderedWorldCorners[1])}, " +
        $"TOP={sailTransform.InverseTransformPoint(orderedWorldCorners[2])}");
    }
  }

  /**
   * <description/> Delegates to the VehicleController that it is placed within.
   * - This avoids the additional check if possible.
   */
  public void AddToVehicle(ZNetView netView)
  {
    AddToBasicVehicle(netView);
  }

  private bool AddToBasicVehicle(ZNetView netView)
  {
    var baseVehicle =
      m_sailCreators[0].GetComponentInParent<IPieceController>();

    if (baseVehicle != null)
    {
      baseVehicle.AddNewPiece(netView);
      return true;
    }

    return false;
  }
}