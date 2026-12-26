using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.Components;

namespace ValheimVehicles.Controllers;

/// <summary>
/// Manages the world-space radius circle indicator drawn around a vehicle
/// selected for scrapping in the Rail Station UI.
/// </summary>
public static class VehicleScrapHighlightController
{
  private static GameObject? _scrapHighlightRoot;
  private static LineRenderer? _scrapHighlightLine;

  public static GameObject? ActiveHighlightRoot => _scrapHighlightRoot;
  public static LineRenderer? ActiveHighlightLine => _scrapHighlightLine;

  public static void SetHighlight(VehicleManager? vehicle)
  {
    ClearHighlight();
    if (vehicle == null)
    {
      return;
    }

    var anchorTransform = vehicle.PiecesController != null
      ? vehicle.PiecesController.transform
      : vehicle.transform;

    var rendererBounds = new List<Bounds>();
    var seenRenderers = new HashSet<Renderer>();

    if (vehicle.PiecesController != null)
    {
      CollectRendererBounds(vehicle.PiecesController.transform, rendererBounds, seenRenderers);
      if (vehicle.PiecesController.m_pieces != null)
      {
        for (var i = 0; i < vehicle.PiecesController.m_pieces.Count; i++)
        {
          var pieceNv = vehicle.PiecesController.m_pieces[i];
          if (pieceNv != null)
          {
            CollectRendererBounds(pieceNv.transform, rendererBounds, seenRenderers);
          }
        }
      }
    }

    CollectRendererBounds(vehicle.transform, rendererBounds, seenRenderers);

    var circle = VehicleScrapHighlightCore.ComputeBoundingCircle(
      anchorTransform.position,
      rendererBounds);

    CreateHighlightRing(anchorTransform, circle);
  }

  public static void ClearHighlight()
  {
    if (_scrapHighlightRoot != null)
    {
      Object.Destroy(_scrapHighlightRoot);
    }

    _scrapHighlightRoot = null;
    _scrapHighlightLine = null;
  }

  internal static void CreateHighlightRing(Transform anchorTransform, ScrapHighlightCircle circle)
  {
    _scrapHighlightRoot = new GameObject("ValheimVehicles_ScrapHighlight");
    _scrapHighlightRoot.transform.SetParent(anchorTransform, false);
    _scrapHighlightRoot.transform.localPosition = Vector3.zero;
    _scrapHighlightRoot.transform.localRotation = Quaternion.identity;
    _scrapHighlightRoot.transform.localScale = Vector3.one;

    _scrapHighlightLine = _scrapHighlightRoot.AddComponent<LineRenderer>();
    _scrapHighlightLine.useWorldSpace = false;
    _scrapHighlightLine.loop = true;
    _scrapHighlightLine.shadowCastingMode = ShadowCastingMode.Off;
    _scrapHighlightLine.receiveShadows = false;
    _scrapHighlightLine.startWidth = 0.25f;
    _scrapHighlightLine.endWidth = 0.25f;
    _scrapHighlightLine.startColor = new Color(1f, 0.25f, 0.15f, 1f);
    _scrapHighlightLine.endColor = new Color(1f, 0.55f, 0.25f, 1f);

    var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
    if (shader != null)
    {
      var mat = new Material(shader);
      // Render above Valheim's water transparent queue (3000) so rings on water vehicles stay visible.
      mat.renderQueue = 3100;
      _scrapHighlightLine.material = mat;
    }

    var points = VehicleScrapHighlightCore.BuildCirclePoints(
      new Vector3(circle.LocalCenter.x, 0f, circle.LocalCenter.z),
      circle.Radius);
    _scrapHighlightLine.positionCount = points.Length;
    _scrapHighlightLine.SetPositions(points);

    var animator = _scrapHighlightRoot.AddComponent<VehicleScrapHighlightAnimator>();
    animator.Configure(circle.MinLocalY, circle.MaxLocalY);
  }

  internal static void CollectRendererBounds(
    Transform? root,
    List<Bounds> rendererBounds,
    HashSet<Renderer> seenRenderers)
  {
    if (root == null)
    {
      return;
    }

    var renderers = root.GetComponentsInChildren<Renderer>(true);
    for (var i = 0; i < renderers.Length; i++)
    {
      var renderer = renderers[i];
      if (renderer == null ||
          renderer is LineRenderer ||
          renderer is ParticleSystemRenderer ||
          renderer is TrailRenderer ||
          !seenRenderers.Add(renderer))
      {
        continue;
      }

      rendererBounds.Add(renderer.bounds);
    }
  }
}

public sealed class VehicleScrapHighlightAnimator : MonoBehaviour
{
  private float _minLocalY = VehicleScrapHighlightCore.DefaultVerticalOffset;
  private float _maxLocalY = VehicleScrapHighlightCore.DefaultVerticalOffset + VehicleScrapHighlightCore.DefaultMinScanHeight;
  private float _speed = VehicleScrapHighlightCore.DefaultScanSpeed;
  private float _elapsed;

  public void Configure(float minLocalY, float maxLocalY, float speed = VehicleScrapHighlightCore.DefaultScanSpeed)
  {
    _minLocalY = minLocalY;
    _maxLocalY = maxLocalY;
    _speed = speed;
    _elapsed = 0f;
    ApplyHeight(0f);
  }

  private void Update()
  {
    _elapsed += Time.deltaTime;
    ApplyHeight(_elapsed);
  }

  internal void ApplyHeight(float elapsedSeconds)
  {
    var y = VehicleScrapHighlightCore.ComputeScanOffsetY(elapsedSeconds, _minLocalY, _maxLocalY, _speed);
    transform.localPosition = new Vector3(0f, y, 0f);
  }
}
