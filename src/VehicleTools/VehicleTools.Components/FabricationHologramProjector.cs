using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.SharedScripts.Fabrication;

namespace ValheimVehicles.Components;

/// <summary>
/// Pure-graphics holographic projector for a Rail Station's pinned vehicle blueprint.
/// Extracts shared meshes and local transforms from prefabs and renders them via
/// <see cref="Graphics.DrawMesh"/> with no colliders, rigidbodies, or ZNetViews.
/// </summary>
[ExcludeFromCodeCoverage]
public class FabricationHologramProjector : MonoBehaviour
{
  private struct MeshEntry
  {
    public Mesh Mesh;
    public Matrix4x4 LocalMatrix;
  }

  private readonly List<MeshEntry> _meshEntries = new();
  private Material? _hologramMaterial;
  private string _loadedBlueprintHash = string.Empty;
  private float _rotationAngle;
  private bool _isFabricating;

  public string StationId { get; set; } = string.Empty;
  public FabricationHologramMode Mode { get; set; } = FabricationHologramMode.StationPreview;
  public float PreviewScale { get; set; } = 0.09f;
  public float PreviewHoverHeight { get; set; } = 3.5f;
  public float PreviewSpinSpeed { get; set; } = 9f;
  public Vector3 DockOffset { get; set; } = new(0f, 2f, 12f);
  public float DockYaw { get; set; }

  public void BindStation(string stationId)
  {
    StationId = stationId ?? string.Empty;
    if (string.IsNullOrWhiteSpace(StationId)) return;
    ApplyStationState(VehicleFabricationController.GetStationSnapshot(StationId));
  }

  private void Awake()
  {
    VehicleFabricationController.OnStationStateChanged += HandleStationStateChanged;
  }

  private void OnDestroy()
  {
    VehicleFabricationController.OnStationStateChanged -= HandleStationStateChanged;
    if (_hologramMaterial != null)
    {
      Destroy(_hologramMaterial);
      _hologramMaterial = null;
    }
  }

  private void HandleStationStateChanged(string stationId, StationFabricationSnapshot snapshot)
  {
    if (stationId != StationId)
    {
      return;
    }

    ApplyStationState(snapshot);
  }

  private void ApplyStationState(StationFabricationSnapshot? snapshot)
  {
    if (snapshot == null) return;

    DockOffset = new Vector3(snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ);
    DockYaw = snapshot.BuildZoneYaw;
    _isFabricating = snapshot.State == FabricationState.Fabricating;

    var newHash = snapshot.PinnedPlan?.BlueprintHash ?? string.Empty;
    if (FabricationHologramSyncCore.ShouldRebuildBlueprint(
          _loadedBlueprintHash,
          newHash,
          _meshEntries.Count > 0))
    {
      RebuildMeshCache(newHash);
    }
  }

  public void RebuildMeshCache(string blueprintHash)
  {
    _meshEntries.Clear();
    _loadedBlueprintHash = blueprintHash;

    if (string.IsNullOrWhiteSpace(blueprintHash) || PrefabManager.Instance == null)
    {
      return;
    }

    var data = VehicleFabricationController.GetPinnedBlueprintData(StationId);
    if (data?.Pieces == null)
    {
      return;
    }

    // Build persistentId -> StoredPieceData lookup so swivel-nested pieces compose
    // their parent swivel's local transform (matching the spawned start pose).
    var pieceByPersistentId = new Dictionary<int, VehicleStorageController.StoredPieceData>();
    for (var i = 0; i < data.Pieces.Count; i++)
    {
      var p = data.Pieces[i];
      if (p != null && p.PersistentId.HasValue && p.PersistentId.Value != 0 &&
          !pieceByPersistentId.ContainsKey(p.PersistentId.Value))
      {
        pieceByPersistentId[p.PersistentId.Value] = p;
      }
    }

    Matrix4x4 ComputeVehicleLocalMatrix(VehicleStorageController.StoredPieceData p)
    {
      var local = Matrix4x4.TRS(
        p.Position.ToVector3(),
        p.Rotation.ToQuaternion(),
        Vector3.one);

      if (!p.PrefabSwivelParentId.HasValue || p.PrefabSwivelParentId.Value == 0)
      {
        return local;
      }

      // Walk parent swivel chain (with cycle guard) and compose parent * child.
      var chain = new List<Matrix4x4> { local };
      var visited = new HashSet<int>();
      if (p.PersistentId.HasValue && p.PersistentId.Value != 0)
      {
        visited.Add(p.PersistentId.Value);
      }

      var curParentId = p.PrefabSwivelParentId.Value;
      while (curParentId != 0 &&
             visited.Add(curParentId) &&
             pieceByPersistentId.TryGetValue(curParentId, out var parentPiece))
      {
        chain.Add(Matrix4x4.TRS(
          parentPiece.Position.ToVector3(),
          parentPiece.Rotation.ToQuaternion(),
          Vector3.one));

        curParentId = parentPiece.PrefabSwivelParentId ?? 0;
      }

      var composed = Matrix4x4.identity;
      for (var c = chain.Count - 1; c >= 0; c--)
      {
        composed *= chain[c];
      }

      return composed;
    }

    for (var i = 0; i < data.Pieces.Count; i++)
    {
      var piece = data.Pieces[i];
      if (piece == null || string.IsNullOrWhiteSpace(piece.PrefabName))
      {
        continue;
      }

      var prefab = PrefabManager.Instance.GetPrefab(piece.PrefabName);
      if (prefab == null)
      {
        continue;
      }

      var pieceMatrix = ComputeVehicleLocalMatrix(piece);

      var filters = prefab.GetComponentsInChildren<MeshFilter>(true);
      for (var f = 0; f < filters.Length; f++)
      {
        var mf = filters[f];
        if (mf == null || mf.sharedMesh == null)
        {
          continue;
        }

        var localToPrefab = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
        _meshEntries.Add(new MeshEntry
        {
          Mesh = mf.sharedMesh,
          LocalMatrix = pieceMatrix * localToPrefab
        });
      }
    }
  }

  private void Update()
  {
    if (_isFabricating || Mode == FabricationHologramMode.Off || _meshEntries.Count == 0)
    {
      return;
    }

    EnsureHologramMaterial();
    if (_hologramMaterial == null)
    {
      return;
    }

    Matrix4x4 rootMatrix;
    if (Mode == FabricationHologramMode.StationPreview)
    {
      var spinSpeed = FabricationConfig.HologramPreviewRotationSpeed != null
        ? FabricationConfig.HologramPreviewRotationSpeed.Value
        : PreviewSpinSpeed;
      var scale = FabricationConfig.HologramPreviewScale != null
        ? FabricationConfig.HologramPreviewScale.Value
        : PreviewScale;
      var offset = FabricationConfig.HologramPreviewOffset != null
        ? FabricationConfig.HologramPreviewOffset.Value
        : Vector3.up * PreviewHoverHeight;

      _rotationAngle = (_rotationAngle + spinSpeed * Time.deltaTime) % 360f;
      var pos = transform.TransformPoint(offset);
      var rot = Quaternion.Euler(0f, _rotationAngle, 0f);
      rootMatrix = Matrix4x4.TRS(pos, rot, Vector3.one * scale);
    }
    else
    {
      var pos = transform.TransformPoint(DockOffset);
      var rot = transform.rotation * Quaternion.Euler(0f, DockYaw, 0f);
      rootMatrix = Matrix4x4.TRS(pos, rot, Vector3.one);
    }

    Color targetColor;
    if (Mode == FabricationHologramMode.StationPreview)
    {
      targetColor = FabricationConfig.HologramPreviewColor != null
        ? FabricationConfig.HologramPreviewColor.Value
        : new Color(1f, 0.78f, 0.25f, 1f);
      targetColor.a = FabricationConfig.HologramPreviewOpacity != null
        ? Mathf.Clamp(FabricationConfig.HologramPreviewOpacity.Value, 0.05f, 1f)
        : 0.45f;
    }
    else
    {
      targetColor = FabricationConfig.HologramBuildZoneColor != null
        ? FabricationConfig.HologramBuildZoneColor.Value
        : new Color(0.30f, 0.95f, 0.65f, 1f);
      targetColor.a = FabricationConfig.HologramBuildZoneOpacity != null
        ? Mathf.Clamp(FabricationConfig.HologramBuildZoneOpacity.Value, 0.05f, 1f)
        : 0.38f;
    }

    _hologramMaterial.color = targetColor;

    for (var i = 0; i < _meshEntries.Count; i++)
    {
      var entry = _meshEntries[i];
      if (entry.Mesh == null)
      {
        continue;
      }

      Graphics.DrawMesh(entry.Mesh, rootMatrix * entry.LocalMatrix, _hologramMaterial, 0);
    }
  }

  private void EnsureHologramMaterial()
  {
    if (_hologramMaterial != null)
    {
      return;
    }

    var shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
    if (shader == null)
    {
      return;
    }

    _hologramMaterial = new Material(shader);
    // Configure Unity Standard shader for true alpha-blended transparency.
    _hologramMaterial.SetFloat("_Mode", 3f);
    _hologramMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
    _hologramMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
    _hologramMaterial.SetInt("_ZWrite", 0);
    _hologramMaterial.DisableKeyword("_ALPHATEST_ON");
    _hologramMaterial.EnableKeyword("_ALPHABLEND_ON");
    _hologramMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");
    _hologramMaterial.renderQueue = 3000;
    _hologramMaterial.color = new Color(1f, 0.78f, 0.25f, 0.45f);
  }
}
