using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ValheimVehicles.SharedScripts.VehicleGui;

namespace ValheimVehicles.UI;

/// <summary>
/// Reusable standalone uGUI world-map viewport decoupled from vanilla <see cref="Minimap"/>
/// pins, click handlers, and shared cartography-table data.
/// Uses <see cref="InteractiveMapViewportCore"/> for aspect-preserving pan, zoom, fit, and projection.
/// </summary>
public class InteractiveWorldMapViewport : MonoBehaviour
{
  public sealed class MapViewportInputHandler : MonoBehaviour, IDragHandler, IScrollHandler
  {
    public Action<Vector2>? OnDragged;
    public Action<float>? OnScrolled;

    public void OnDrag(PointerEventData eventData)
    {
      if (eventData != null)
      {
        OnDragged?.Invoke(eventData.delta);
      }
    }

    public void OnScroll(PointerEventData eventData)
    {
      if (eventData != null)
      {
        OnScrolled?.Invoke(eventData.scrollDelta.y);
      }
    }
  }

  public const float DefaultViewportWidth = 800f;
  public const float DefaultViewportHeight = 640f;
  public const int DefaultFallbackTextureSize = 2048;
  public const float DefaultFallbackPixelSize = 12f;

  private bool _showSharedMapData;
  private Vector2 _centerUv = new(0.5f, 0.5f);
  private float _zoom = 0.25f;
  private int _fallbackTextureSize = DefaultFallbackTextureSize;
  private float _fallbackPixelSize = DefaultFallbackPixelSize;
  private Vector2 _lastViewportSize;

  private RectTransform? _viewportRect;
  private RawImage? _mapImage;
  private Material? _mapMaterial;
  private Minimap? _warmedMinimapInstance;
  private Transform? _backgroundMarkerLayer;
  private Transform? _interactiveMarkerLayer;
  private Texture2D? _circleTexture;
  private Sprite? _circleSprite;

  public bool ShowSharedMapData => _showSharedMapData;
  public Vector2 CenterUv => _centerUv;
  public float Zoom => _zoom;
  public Rect CurrentUvRect { get; private set; } = new(0f, 0f, 1f, 1f);
  public RectTransform? ViewportRect => _viewportRect;
  public RawImage? MapImage => _mapImage;
  public Transform? BackgroundMarkerLayer => _backgroundMarkerLayer;
  public Transform? InteractiveMarkerLayer => _interactiveMarkerLayer;

  public event Action? OnViewportChanged;
  public event Action? OnUserNavigated;

  internal static bool NeedsLargeMapWarmup(bool isSameWarmedInstance, bool isLargeModeActive)
  {
    return !isSameWarmedInstance && !isLargeModeActive;
  }

  internal static Material? ResolveSourceMapMaterial(
    Material? largeImageMaterial,
    Material? largeShaderMaterial,
    Material? smallImageMaterial,
    Material? smallShaderMaterial)
  {
    if (largeImageMaterial != null) return largeImageMaterial;
    if (largeShaderMaterial != null) return largeShaderMaterial;
    if (smallImageMaterial != null) return smallImageMaterial;
    return smallShaderMaterial;
  }

  public static InteractiveWorldMapViewport Attach(Transform parent, bool showSharedMapData = false)
  {
    var viewportObj = new GameObject(
      "InteractiveWorldMapViewport",
      typeof(RectTransform),
      typeof(Image),
      typeof(RectMask2D),
      typeof(LayoutElement));
    viewportObj.transform.SetParent(parent, false);

    var bgImage = viewportObj.GetComponent<Image>();
    bgImage.color = new Color(0.10f, 0.12f, 0.16f, 0.96f);

    var le = viewportObj.GetComponent<LayoutElement>();
    le.flexibleWidth = 1f;
    le.flexibleHeight = 1f;
    le.minWidth = 260f;
    le.minHeight = 260f;

    var mapImgObj = new GameObject("MapTexture", typeof(RectTransform), typeof(RawImage));
    mapImgObj.transform.SetParent(viewportObj.transform, false);
    var mapImgRt = (RectTransform)mapImgObj.transform;
    mapImgRt.anchorMin = Vector2.zero;
    mapImgRt.anchorMax = Vector2.one;
    mapImgRt.pivot = new Vector2(0.5f, 0.5f);
    mapImgRt.offsetMin = Vector2.zero;
    mapImgRt.offsetMax = Vector2.zero;
    mapImgRt.localScale = Vector3.one;
    mapImgRt.localRotation = Quaternion.identity;

    var mapImage = mapImgObj.GetComponent<RawImage>();
    mapImage.raycastTarget = false;
    mapImage.maskable = false;
    mapImage.color = new Color(0.14f, 0.18f, 0.22f, 1f);

    var markersRoot = new GameObject("MarkersRoot", typeof(RectTransform));
    markersRoot.transform.SetParent(viewportObj.transform, false);
    var markersRt = (RectTransform)markersRoot.transform;
    markersRt.anchorMin = Vector2.zero;
    markersRt.anchorMax = Vector2.one;
    markersRt.offsetMin = Vector2.zero;
    markersRt.offsetMax = Vector2.zero;

    var backgroundLayer = CreateLayer(markersRoot.transform, "BackgroundMarkerLayer");
    var interactiveLayer = CreateLayer(markersRoot.transform, "InteractiveMarkerLayer");

    var viewport = viewportObj.AddComponent<InteractiveWorldMapViewport>();
    viewport._showSharedMapData = showSharedMapData;
    viewport._viewportRect = (RectTransform)viewportObj.transform;
    viewport._mapImage = mapImage;
    viewport._backgroundMarkerLayer = backgroundLayer;
    viewport._interactiveMarkerLayer = interactiveLayer;

    var inputHandler = viewportObj.AddComponent<MapViewportInputHandler>();
    inputHandler.OnDragged = viewport.HandlePanDrag;
    inputHandler.OnScrolled = viewport.HandleZoomScroll;

    return viewport;
  }

  public void PrepareForOpen(
    Vector3 centerWorldPos,
    int fallbackTextureSize = DefaultFallbackTextureSize,
    float fallbackPixelSize = DefaultFallbackPixelSize)
  {
    _fallbackTextureSize = fallbackTextureSize > 0 ? fallbackTextureSize : DefaultFallbackTextureSize;
    _fallbackPixelSize = fallbackPixelSize > 0f ? fallbackPixelSize : DefaultFallbackPixelSize;

    var minimap = Minimap.instance;
    if (minimap != null)
    {
      EnsureMinimapTexturesLoaded(minimap, centerWorldPos);
      ApplyMinimapTextureAndMaterial(minimap);
    }

    ResolveTextureMetrics(out var texSize, out var pixelSize);
    _centerUv = InteractiveMapViewportCore.WorldToMapUv(centerWorldPos, texSize, pixelSize);
    RefreshTextureAndUniforms();
  }

  public void SetView(Vector2 centerUv, float zoom)
  {
    _centerUv = centerUv;
    _zoom = InteractiveMapViewportCore.ClampZoom(zoom);
    RefreshTextureAndUniforms();
    OnViewportChanged?.Invoke();
  }

  public void CenterOnWorldPosition(Vector3 worldPos, float? zoomOverride = null)
  {
    ResolveTextureMetrics(out var texSize, out var pixelSize);
    _centerUv = InteractiveMapViewportCore.WorldToMapUv(worldPos, texSize, pixelSize);
    if (zoomOverride.HasValue)
    {
      _zoom = InteractiveMapViewportCore.ClampZoom(zoomOverride.Value);
    }

    RefreshTextureAndUniforms();
    OnViewportChanged?.Invoke();
  }

  public void FitWorldPositions(
    IReadOnlyList<Vector3>? worldPositions,
    Vector3 fallbackCenter,
    float defaultZoom = 0.25f,
    float minFitZoom = 0.08f,
    float paddingFactor = 1.35f)
  {
    ResolveTextureMetrics(out var texSize, out var pixelSize);
    GetViewportSize(out var vpW, out var vpH);
    InteractiveMapViewportCore.ComputeFitView(
      worldPositions,
      texSize,
      pixelSize,
      vpW,
      vpH,
      fallbackCenter,
      defaultZoom,
      minFitZoom,
      paddingFactor,
      out _centerUv,
      out _zoom);
    RefreshTextureAndUniforms();
    OnViewportChanged?.Invoke();
  }

  public void ZoomIn()
  {
    AdjustZoom(-Mathf.Max(0.01f, _zoom * 0.2f), isUserAction: true);
  }

  public void ZoomOut()
  {
    AdjustZoom(Mathf.Max(0.01f, _zoom * 0.25f), isUserAction: true);
  }

  public void AdjustZoom(float delta, bool isUserAction)
  {
    _zoom = InteractiveMapViewportCore.ClampZoom(_zoom + delta);
    if (isUserAction)
    {
      OnUserNavigated?.Invoke();
    }

    RefreshTextureAndUniforms();
    OnViewportChanged?.Invoke();
  }

  public void HandlePanDrag(Vector2 deltaPx)
  {
    GetViewportSize(out var vpW, out var vpH);
    var uvRect = InteractiveMapViewportCore.ComputeUvRect(_centerUv, _zoom, vpW, vpH);
    _centerUv = InteractiveMapViewportCore.PanCenterUv(_centerUv, deltaPx, uvRect, vpW, vpH);
    OnUserNavigated?.Invoke();
    RefreshTextureAndUniforms();
    OnViewportChanged?.Invoke();
  }

  public void HandleZoomScroll(float scrollY)
  {
    if (Mathf.Approximately(scrollY, 0f)) return;
    var step = scrollY > 0f ? -Mathf.Max(0.01f, _zoom * 0.2f) : Mathf.Max(0.01f, _zoom * 0.25f);
    AdjustZoom(step, isUserAction: true);
  }

  public bool ProjectWorldToLocal(Vector3 worldPos, out Vector2 localPos, float margin = 24f)
  {
    ResolveTextureMetrics(out var texSize, out var pixelSize);
    GetViewportSize(out var vpW, out var vpH);
    var uvRect = InteractiveMapViewportCore.ComputeUvRect(_centerUv, _zoom, vpW, vpH);
    var uv = InteractiveMapViewportCore.WorldToMapUv(worldPos, texSize, pixelSize);
    localPos = InteractiveMapViewportCore.MapUvToLocalPos(uv, uvRect, vpW, vpH);
    return InteractiveMapViewportCore.IsInsideViewport(localPos, vpW, vpH, margin);
  }

  public void GetViewportSize(out float width, out float height)
  {
    if (_viewportRect != null)
    {
      var rect = _viewportRect.rect;
      if (rect.width > 1f && rect.height > 1f)
      {
        width = rect.width;
        height = rect.height;
        return;
      }
    }

    width = DefaultViewportWidth;
    height = DefaultViewportHeight;
  }

  public void RefreshTextureAndUniforms()
  {
    GetViewportSize(out var vpW, out var vpH);
    _lastViewportSize = new Vector2(vpW, vpH);
    var uvRect = InteractiveMapViewportCore.ComputeUvRect(_centerUv, _zoom, vpW, vpH);
    CurrentUvRect = uvRect;

    if (_mapImage != null)
    {
      _mapImage.uvRect = uvRect;
    }

    var minimap = Minimap.instance;
    if (_mapMaterial == null || minimap == null) return;

    ResolveTextureMetrics(out var texSize, out var pixelSize);
    var clampedZoom = InteractiveMapViewportCore.ClampZoom(Mathf.Min(uvRect.width, uvRect.height));
    if (_mapMaterial.HasProperty("_zoom"))
      _mapMaterial.SetFloat("_zoom", clampedZoom);
    if (_mapMaterial.HasProperty("_pixelSize"))
      _mapMaterial.SetFloat("_pixelSize", InteractiveMapViewportCore.ComputeShaderPixelSize(clampedZoom));
    if (_mapMaterial.HasProperty("_mapCenter"))
    {
      var centerWorld = InteractiveMapViewportCore.MapUvToWorld(uvRect.center, texSize, pixelSize);
      _mapMaterial.SetVector("_mapCenter", centerWorld);
    }

    if (_mapMaterial.HasProperty("_SharedFade"))
    {
      _mapMaterial.SetFloat("_SharedFade", _showSharedMapData ? minimap.m_sharedMapDataFade : 0f);
    }

    if (minimap.m_mapTexture != null && _mapMaterial.HasProperty("_MainTex"))
      _mapMaterial.SetTexture("_MainTex", minimap.m_mapTexture);
    if (minimap.m_forestMaskTexture != null && _mapMaterial.HasProperty("_MaskTex"))
      _mapMaterial.SetTexture("_MaskTex", minimap.m_forestMaskTexture);
    if (minimap.m_heightTexture != null && _mapMaterial.HasProperty("_HeightTex"))
      _mapMaterial.SetTexture("_HeightTex", minimap.m_heightTexture);
    if (minimap.m_fogTexture != null && _mapMaterial.HasProperty("_FogTex"))
      _mapMaterial.SetTexture("_FogTex", minimap.m_fogTexture);

    if (_mapImage != null)
    {
      _mapImage.SetAllDirty();
    }
  }

  public void ClearMarkers()
  {
    ClearChildren(_backgroundMarkerLayer);
    ClearChildren(_interactiveMarkerLayer);
  }

  public Sprite? GetOrCreateCircleSprite()
  {
    if (_circleSprite != null) return _circleSprite;
    try
    {
      const int size = 32;
      _circleTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
      {
        filterMode = FilterMode.Bilinear,
        wrapMode = TextureWrapMode.Clamp
      };

      var center = (size - 1) * 0.5f;
      var radius = size * 0.44f;
      for (var y = 0; y < size; y++)
      {
        for (var x = 0; x < size; x++)
        {
          var dx = x - center;
          var dy = y - center;
          var dist = Mathf.Sqrt(dx * dx + dy * dy);
          if (dist <= radius - 1.5f)
          {
            _circleTexture.SetPixel(x, y, Color.white);
          }
          else if (dist <= radius)
          {
            var alpha = Mathf.Clamp01((radius - dist) / 1.5f);
            _circleTexture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
          }
          else
          {
            _circleTexture.SetPixel(x, y, Color.clear);
          }
        }
      }

      _circleTexture.Apply();
      _circleSprite = Sprite.Create(_circleTexture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
      return _circleSprite;
    }
    catch
    {
      return null;
    }
  }

  internal void EnsureMinimapTexturesLoaded(Minimap minimap, Vector3 centerWorldPos)
  {
    if (minimap == null) return;

    if (!minimap.m_hasGenerated && WorldGenerator.instance != null)
    {
      var world = ZNet.m_world;
      if (world == null || !minimap.TryLoadMinimapTextureData(world.m_seed))
      {
        minimap.GenerateWorldMap();
      }

      minimap.LoadMapData();
      minimap.m_hasGenerated = true;
    }

    var isSameWarmed = _warmedMinimapInstance != null && ReferenceEquals(_warmedMinimapInstance, minimap);
    var isLargeActive = minimap.m_mode == Minimap.MapMode.Large &&
                        minimap.m_largeRoot != null &&
                        minimap.m_largeRoot.activeSelf;
    if (NeedsLargeMapWarmup(isSameWarmed, isLargeActive))
    {
      var previousMode = minimap.m_mode;
      try
      {
        minimap.SetMapMode(Minimap.MapMode.Large);
        minimap.CenterMap(centerWorldPos);
        Canvas.ForceUpdateCanvases();
      }
      finally
      {
        minimap.SetMapMode(previousMode);
        if (previousMode == Minimap.MapMode.Small)
        {
          var player = Player.m_localPlayer;
          var playerPos = player != null ? player.transform.position : centerWorldPos;
          minimap.CenterMap(playerPos);
        }
      }

      _warmedMinimapInstance = minimap;
    }
    else if (!isSameWarmed)
    {
      _warmedMinimapInstance = minimap;
    }
  }

  private void ApplyMinimapTextureAndMaterial(Minimap minimap)
  {
    if (_mapImage == null || minimap == null) return;

    if (minimap.m_mapTexture != null)
    {
      _mapImage.texture = minimap.m_mapTexture;
      _mapImage.color = Color.white;
    }

    var sourceMat = ResolveSourceMapMaterial(
      minimap.m_mapImageLarge != null ? minimap.m_mapImageLarge.material : null,
      minimap.m_mapLargeShader,
      minimap.m_mapImageSmall != null ? minimap.m_mapImageSmall.material : null,
      minimap.m_mapSmallShader);

    if (sourceMat != null)
    {
      try
      {
        if (_mapMaterial == null || _mapMaterial.shader != sourceMat.shader)
        {
          if (_mapMaterial != null) Destroy(_mapMaterial);
          _mapMaterial = new Material(sourceMat);
        }
        else
        {
          _mapMaterial.CopyPropertiesFromMaterial(sourceMat);
        }

        if (minimap.m_mapTexture != null && _mapMaterial.HasProperty("_MainTex"))
          _mapMaterial.SetTexture("_MainTex", minimap.m_mapTexture);
        if (minimap.m_forestMaskTexture != null && _mapMaterial.HasProperty("_MaskTex"))
          _mapMaterial.SetTexture("_MaskTex", minimap.m_forestMaskTexture);
        if (minimap.m_heightTexture != null && _mapMaterial.HasProperty("_HeightTex"))
          _mapMaterial.SetTexture("_HeightTex", minimap.m_heightTexture);
        if (minimap.m_fogTexture != null && _mapMaterial.HasProperty("_FogTex"))
          _mapMaterial.SetTexture("_FogTex", minimap.m_fogTexture);
        if (_mapMaterial.HasProperty("_SharedFade"))
          _mapMaterial.SetFloat("_SharedFade", _showSharedMapData ? minimap.m_sharedMapDataFade : 0f);

        _mapImage.material = _mapMaterial;
      }
      catch
      {
        _mapImage.material = null;
      }
    }
    else
    {
      _mapImage.material = null;
    }

    _mapImage.SetMaterialDirty();
    _mapImage.SetVerticesDirty();
  }

  private void ResolveTextureMetrics(out int textureSize, out float pixelSize)
  {
    var minimap = Minimap.instance;
    if (minimap != null && minimap.m_textureSize > 0 && minimap.m_pixelSize > 0f)
    {
      textureSize = minimap.m_textureSize;
      pixelSize = minimap.m_pixelSize;
      return;
    }

    textureSize = _fallbackTextureSize;
    pixelSize = _fallbackPixelSize;
  }

  private void Update()
  {
    if (_viewportRect == null) return;
    var currentSize = _viewportRect.rect.size;
    if ((currentSize - _lastViewportSize).sqrMagnitude > 0.25f)
    {
      _lastViewportSize = currentSize;
      RefreshTextureAndUniforms();
      OnViewportChanged?.Invoke();
    }
  }

  private void OnDestroy()
  {
    if (_mapMaterial != null)
    {
      Destroy(_mapMaterial);
      _mapMaterial = null;
    }

    if (_circleSprite != null)
    {
      Destroy(_circleSprite);
      _circleSprite = null;
    }

    if (_circleTexture != null)
    {
      Destroy(_circleTexture);
      _circleTexture = null;
    }
  }

  private static Transform CreateLayer(Transform parent, string name)
  {
    var layer = new GameObject(name, typeof(RectTransform));
    layer.transform.SetParent(parent, false);
    var rt = (RectTransform)layer.transform;
    rt.anchorMin = Vector2.zero;
    rt.anchorMax = Vector2.one;
    rt.offsetMin = Vector2.zero;
    rt.offsetMax = Vector2.zero;
    return layer.transform;
  }

  private static void ClearChildren(Transform? parent)
  {
    if (parent == null) return;
    for (var i = parent.childCount - 1; i >= 0; i--)
    {
      var child = parent.GetChild(i);
      if (child != null && child.gameObject != null)
      {
        Destroy(child.gameObject);
      }
    }
  }
}
