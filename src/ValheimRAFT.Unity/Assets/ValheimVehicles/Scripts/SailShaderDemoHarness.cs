using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.UnityDemo
{
  /// <summary>
  /// Standalone Unity Editor Play-mode harness for testing custom sail shaders,
  /// front/back lighting, colors, horizontal roof sails, and 3-point/4-point
  /// meshes in isolation (e.g. inside Scene/Sails.unity).
  ///
  /// Tip: Set the scene's Main Camera Rendering Path to "Deferred" to match
  /// Valheim's rendering pipeline.
  /// </summary>
  public class SailShaderDemoHarness : MonoBehaviour
  {
    [Header("Material")]
    [Tooltip("Assign SailMat.mat (using Custom/VehicleSailShader).")]
    public Material sailMaterial;

    [Header("Layout")]
    public float spacing = 5.5f;
    public int gridSubdivisions = 8;

    [Header("Lighting Test")]
    public Light directionalLight;
    public bool rotateSun = false;
    public float sunRotationSpeed = 18f;

    [Header("Material Overrides")]
    [Range(0f, 1f)]
    public float translucency = 0.55f;
    [Range(0f, 2f)]
    public float bumpScale = 1f;
    public int renderQueue = 2450;

    private readonly List<Material> _spawnedMaterials = new();
    private readonly List<GameObject> _spawnedObjects = new();

    private void Start()
    {
      RebuildDemoSails();
    }

    private void Update()
    {
      if (rotateSun && directionalLight != null)
      {
        directionalLight.transform.Rotate(Vector3.up, sunRotationSpeed * Time.deltaTime, Space.World);
      }

      for (var i = 0; i < _spawnedMaterials.Count; i++)
      {
        var mat = _spawnedMaterials[i];
        if (mat == null) continue;
        mat.SetFloat("_Translucency", translucency);
        mat.SetFloat("_BumpScale", bumpScale);
        mat.renderQueue = renderQueue;
      }
    }

    private void OnDestroy()
    {
      ClearSpawned();
    }

    [ContextMenu("Rebuild Demo Sails")]
    public void RebuildDemoSails()
    {
      ClearSpawned();

      if (sailMaterial == null)
      {
        Debug.LogWarning("[SailShaderDemoHarness] Assign SailMat.mat to sailMaterial.");
        return;
      }

      // 1. Vertical 4-point White (standard front/back lighting test)
      SpawnQuadSail("Sail_Vertical_White", new Vector3(-spacing * 1.5f, 2.5f, 0f),
        new Vector3(-2f, -2f, 0f), new Vector3(2f, -2f, 0f),
        new Vector3(2f, 2f, 0f), new Vector3(-2f, 2f, 0f),
        Color.white);

      // 2. Vertical 4-point Red (color tint test on both sides)
      SpawnQuadSail("Sail_Vertical_Red", new Vector3(-spacing * 0.5f, 2.5f, 0f),
        new Vector3(-2f, -2f, 0f), new Vector3(2f, -2f, 0f),
        new Vector3(2f, 2f, 0f), new Vector3(-2f, 2f, 0f),
        new Color(0.85f, 0.15f, 0.15f, 1f));

      // 3. Vertical 4-point Green (normal map / wrinkle test)
      SpawnQuadSail("Sail_Vertical_Green", new Vector3(spacing * 0.5f, 2.5f, 0f),
        new Vector3(-2f, -2f, 0f), new Vector3(2f, -2f, 0f),
        new Vector3(2f, 2f, 0f), new Vector3(-2f, 2f, 0f),
        new Color(0.2f, 0.7f, 0.25f, 1f));

      // 4. Horizontal Roof 4-point White (top & underside lighting test)
      SpawnQuadSail("Sail_HorizontalRoof_Quad", new Vector3(spacing * 1.5f, 2.5f, 0f),
        new Vector3(-2f, 0f, -2f), new Vector3(2f, 0f, -2f),
        new Vector3(2f, 0f, 2f), new Vector3(-2f, 0f, 2f),
        Color.white);

      // 5. Tilted 45-deg 4-point White (grazing angle test)
      SpawnQuadSail("Sail_Tilted45_Quad", new Vector3(-spacing * 0.5f, 2.5f, spacing),
        new Vector3(-2f, -1.4f, -1.4f), new Vector3(2f, -1.4f, -1.4f),
        new Vector3(2f, 1.4f, 1.4f), new Vector3(-2f, 1.4f, 1.4f),
        Color.white);

      // 6. Horizontal Roof 3-point Triangle White
      SpawnTriangleSail("Sail_HorizontalRoof_Tri", new Vector3(spacing * 0.5f, 2.5f, spacing),
        new Vector3(-2f, 0f, -1.5f), new Vector3(2f, 0f, -1.5f), new Vector3(0f, 0f, 2f),
        Color.white);
    }

    private void SpawnQuadSail(
      string objName,
      Vector3 position,
      Vector3 bl,
      Vector3 br,
      Vector3 tr,
      Vector3 tl,
      Color color)
    {
      var mesh = BuildQuadGridMesh(bl, br, tr, tl, Mathf.Max(1, gridSubdivisions));
      CreateSailObject(objName, position, mesh, color);
    }

    private void SpawnTriangleSail(
      string objName,
      Vector3 position,
      Vector3 bl,
      Vector3 br,
      Vector3 top,
      Color color)
    {
      var normal = Vector3.Cross(top - bl, br - bl).normalized;
      var offset = normal * 0.002f;

      var verts = new List<Vector3>
      {
        bl + offset, br + offset, top + offset,
        bl - offset, br - offset, top - offset
      };
      var uvs = new List<Vector2>
      {
        new(0f, 0f), new(1f, 0f), new(0.5f, 1f),
        new(0f, 0f), new(1f, 0f), new(0.5f, 1f)
      };
      var tris = new[]
      {
        0, 2, 1, // front
        3, 4, 5  // back (reversed winding)
      };

      var mesh = new Mesh { name = objName };
      mesh.SetVertices(verts);
      mesh.SetUVs(0, uvs);
      mesh.SetTriangles(tris, 0);
      mesh.RecalculateNormals();
      mesh.RecalculateTangents();
      mesh.RecalculateBounds();
      CreateSailObject(objName, position, mesh, color);
    }

    private void CreateSailObject(string objName, Vector3 position, Mesh mesh, Color color)
    {
      var go = new GameObject(objName);
      go.transform.SetParent(transform, false);
      go.transform.localPosition = position;

      var mf = go.AddComponent<MeshFilter>();
      mf.sharedMesh = mesh;

      var mr = go.AddComponent<MeshRenderer>();
      var mat = new Material(sailMaterial)
      {
        name = $"{objName}_Mat"
      };
      mat.SetColor("_MainColor", color);
      mat.SetFloat("_Cull", 2f); // Cull Back
      mat.SetFloat("_MistAlpha", 1f);
      mat.SetFloat("_Translucency", translucency);
      mat.SetFloat("_BumpScale", bumpScale);
      mat.renderQueue = renderQueue;
      mr.sharedMaterial = mat;

      _spawnedMaterials.Add(mat);
      _spawnedObjects.Add(go);
    }

    private static Mesh BuildQuadGridMesh(
      Vector3 bl,
      Vector3 br,
      Vector3 tr,
      Vector3 tl,
      int segments)
    {
      var verts = new List<Vector3>();
      var uvs = new List<Vector2>();
      var tris = new List<int>();

      var normal = Vector3.Cross(tl - bl, br - bl).normalized;
      var offset = normal * 0.002f;

      // Front face vertices
      for (var y = 0; y <= segments; y++)
      {
        var v = (float)y / segments;
        var left = Vector3.Lerp(bl, tl, v);
        var right = Vector3.Lerp(br, tr, v);
        for (var x = 0; x <= segments; x++)
        {
          var u = (float)x / segments;
          verts.Add(Vector3.Lerp(left, right, u) + offset);
          uvs.Add(new Vector2(u, v));
        }
      }

      var frontCount = verts.Count;

      // Back face vertices
      for (var y = 0; y <= segments; y++)
      {
        var v = (float)y / segments;
        var left = Vector3.Lerp(bl, tl, v);
        var right = Vector3.Lerp(br, tr, v);
        for (var x = 0; x <= segments; x++)
        {
          var u = (float)x / segments;
          verts.Add(Vector3.Lerp(left, right, u) - offset);
          uvs.Add(new Vector2(u, v));
        }
      }

      var rowStride = segments + 1;
      for (var y = 0; y < segments; y++)
      {
        for (var x = 0; x < segments; x++)
        {
          var i0 = y * rowStride + x;
          var i1 = i0 + 1;
          var i2 = i0 + rowStride;
          var i3 = i2 + 1;

          // Front face
          tris.Add(i0);
          tris.Add(i2);
          tris.Add(i1);

          tris.Add(i1);
          tris.Add(i2);
          tris.Add(i3);

          // Back face (reversed winding)
          var b0 = frontCount + i0;
          var b1 = frontCount + i1;
          var b2 = frontCount + i2;
          var b3 = frontCount + i3;

          tris.Add(b0);
          tris.Add(b1);
          tris.Add(b2);

          tris.Add(b1);
          tris.Add(b3);
          tris.Add(b2);
        }
      }

      var mesh = new Mesh { name = "DemoQuadSail" };
      mesh.SetVertices(verts);
      mesh.SetUVs(0, uvs);
      mesh.SetTriangles(tris, 0);
      mesh.RecalculateNormals();
      mesh.RecalculateTangents();
      mesh.RecalculateBounds();
      return mesh;
    }

    private void ClearSpawned()
    {
      for (var i = 0; i < _spawnedObjects.Count; i++)
      {
        if (_spawnedObjects[i] != null)
        {
          Destroy(_spawnedObjects[i]);
        }
      }

      for (var i = 0; i < _spawnedMaterials.Count; i++)
      {
        if (_spawnedMaterials[i] != null)
        {
          Destroy(_spawnedMaterials[i]);
        }
      }

      _spawnedObjects.Clear();
      _spawnedMaterials.Clear();
    }
  }
}
