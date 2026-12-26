using Jotunn.Managers;
using UnityEngine;

namespace ValheimVehicles.Prefabs;

/// <summary>
/// Shared helper for constructing placeholder prefab roots and primitive cube geometry
/// when dedicated Unity AssetBundle prefabs are unavailable.
/// </summary>
public static class PlaceholderPrefabBuilder
{
  public static GameObject CreatePlaceholderRoot(string prefabName)
  {
    var root = PrefabManager.Instance.CreateEmptyPrefab(prefabName, true);
    var rootRenderer = root.GetComponent<MeshRenderer>();
    if (rootRenderer != null) Object.DestroyImmediate(rootRenderer);
    var rootFilter = root.GetComponent<MeshFilter>();
    if (rootFilter != null) Object.DestroyImmediate(rootFilter);
    var rootBoxCol = root.GetComponent<BoxCollider>();
    if (rootBoxCol != null) Object.DestroyImmediate(rootBoxCol);
    return root;
  }

  public static GameObject AddCubePart(
    Transform parent,
    string partName,
    Vector3 localPosition,
    Vector3 localScale,
    Color tint,
    bool withCollider = true)
  {
    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
    cube.name = partName;
    cube.transform.SetParent(parent, false);
    cube.transform.localPosition = localPosition;
    cube.transform.localScale = localScale;

    if (!withCollider)
    {
      var col = cube.GetComponent<Collider>();
      if (col != null) Object.DestroyImmediate(col);
    }

    var renderer = cube.GetComponent<Renderer>();
    if (renderer != null)
    {
      var baseMat = LoadValheimAssets.woodFloorPiece != null
        ? LoadValheimAssets.woodFloorPiece.GetComponentInChildren<MeshRenderer>(true)?.sharedMaterial
        : null;
      var mat = baseMat != null
        ? new Material(baseMat) { color = tint }
        : new Material(Shader.Find("Custom/Piece") ?? Shader.Find("Sprites/Default")) { color = tint };
      renderer.sharedMaterial = mat;
    }

    return cube;
  }
}
