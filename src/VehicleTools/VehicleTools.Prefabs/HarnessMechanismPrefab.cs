using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Prefabs.Registry;

public class HarnessMechanismPrefab : RegisterPrefab<HarnessMechanismPrefab>
{
  public override void OnRegister()
  {
    var prefab = LoadValheimVehicleAssets.HarnessMechanism != null
      ? PrefabManager.Instance.CreateClonedPrefab(PrefabNames.HarnessMechanism, LoadValheimVehicleAssets.HarnessMechanism)
      : PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.HarnessMechanism, true);

    if (prefab.TryGetComponent<Rigidbody>(out var existingBody))
    {
      Object.DestroyImmediate(existingBody);
    }

    var attachPoint = new GameObject("seat_attach_point").transform;
    attachPoint.SetParent(prefab.transform, false);
    attachPoint.localPosition = new Vector3(0f, 0.25f, 0f);

    if (prefab.transform.Find("ropeattachpoint") == null)
    {
      var beltAnchor = new GameObject("belt_anchor").transform;
      beltAnchor.SetParent(prefab.transform, false);
      beltAnchor.localPosition = new Vector3(0f, 0.75f, 0f);
    }

    PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.HarnessMechanism, prefab);
    var netView = PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);
    if (netView != null)
    {
      netView.m_distant = true;
    }

    var lineRenderer = prefab.AddComponent<LineRenderer>();
    var baseRope = LoadValheimAssets.raftMast != null
      ? LoadValheimAssets.raftMast.GetComponentInChildren<LineRenderer>(true)
      : null;
    if (baseRope != null && baseRope.material != null)
    {
      lineRenderer.material = new Material(baseRope.material);
    }
    lineRenderer.widthMultiplier = 0.05f;
    lineRenderer.textureMode = LineTextureMode.Tile;
    lineRenderer.useWorldSpace = true;
    lineRenderer.enabled = false;
    lineRenderer.positionCount = 2;

    prefab.AddComponent<HarnessMechanismComponent>();

    var wearNTear = PrefabRegistryHelpers.SetWearNTear(prefab);
    wearNTear.m_supports = true;
    PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab);
    PrefabRegistryHelpers.FixCollisionLayers(prefab);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, false, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Propulsion),
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.HarnessMechanism),
      Enabled = true,
      Requirements =
      [
        new RequirementConfig
        {
          Amount = 10,
          Item = "Wood",
          Recover = true
        }
      ]
    }));
  }
}
