using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.UI;

/// <summary>
/// Dedicated uGUI cloned world-map overlay for the Eitr Rail Network.
/// Renders Valheim's terrain map texture (Minimap.instance.m_mapTexture) completely
/// independently of the base game's Minimap, eliminating all interference from
/// base-game pins, vehicle icons, and Minimap click handlers.
/// Supports strict Z-layering for Station Pick Mode, Route Pick Mode, and View Mode.
/// </summary>
public class RailInteractiveMapOverlay : MonoBehaviour
{
  private sealed class MapViewportInputHandler : MonoBehaviour, IDragHandler, IScrollHandler
  {
    public Action<Vector2>? OnDragged;
    public Action<float>? OnScrolled;

    [ExcludeFromCodeCoverage(Justification = "Unity uGUI EventSystem drag relay.")]
    public void OnDrag(PointerEventData eventData)
    {
      OnDragged?.Invoke(eventData.delta);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity uGUI EventSystem scroll relay.")]
    public void OnScroll(PointerEventData eventData)
    {
      OnScrolled?.Invoke(eventData.scrollDelta.y);
    }
  }

  private const float DefaultPanelWidth = 1120f;
  private const float DefaultPanelHeight = 780f;
  private const float DefaultViewportWidth = 1088f;
  private const float DefaultViewportHeight = 680f;

  private bool _isOpen;
  private RailInteractiveMapMode _mode = RailInteractiveMapMode.PickStation;
  private string _sourceStationId = string.Empty;
  private Vector2 _centerUv = new(0.5f, 0.5f);
  private Vector2 _initialCenterUv = new(0.5f, 0.5f);
  private float _zoom = 0.14f;
  private Vector2 _lastViewportSize;

  private Action<string>? _onStationPicked;
  private Action<string>? _onRoutePicked;
  private Action? _onClosed;
  private HashSet<string>? _allowedStationIds;
  private bool _allowPickingSourceStation;

  private GameObject? _rootObj;
  private Transform? _preferredParent;
  private RectTransform? _matchBoundsSource;
  private Text? _headerTitleText;
  private Text? _hintText;
  private RawImage? _mapImage;
  private Material? _mapMaterial;
  private RectTransform? _viewportRect;
  private RectTransform? _stationLayer;
  private RectTransform? _routeLayer;
  private Sprite? _circleSprite;
  private Sprite? _pylonSprite;
  private Sprite? _stationSprite;

  public bool IsOpen => _isOpen;

  /// <summary>
  /// Configures the overlay to parent under the same Canvas as the Vehicle Station panel
  /// and match its position and dimensions whenever opened.
  /// </summary>
  public void SetHostPanel(Transform? canvasParent, RectTransform? panelBoundsSource)
  {
    _preferredParent = canvasParent;
    _matchBoundsSource = panelBoundsSource;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI / Jotunn GUIManager / Valheim Minimap adapter; UV projection, zoom, pan, and pin descriptors are covered by RailMapPinCoreTests.")]
  public bool Open(
    RailInteractiveMapMode mode,
    string sourceStationId,
    Vector3 centerWorldPos,
    Action<string>? onStationPicked = null,
    Action<string>? onRoutePicked = null,
    Action? onClosed = null,
    HashSet<string>? allowedStationIds = null,
    bool allowPickingSourceStation = false,
    string? headerTitle = null,
    string? hintText = null)
  {
    if (Minimap.instance == null || Minimap.instance.m_mapTexture == null) return false;

    EnsureCreated();
    if (_rootObj == null || _mapImage == null) return false;

    SyncBoundsFromHostPanel();

    _mode = mode;
    _sourceStationId = sourceStationId ?? string.Empty;
    _onStationPicked = onStationPicked;
    _onRoutePicked = onRoutePicked;
    _onClosed = onClosed;
    _allowedStationIds = allowedStationIds;
    _allowPickingSourceStation = allowPickingSourceStation;

    _centerUv = RailMapPinCore.WorldToMapUv(
      centerWorldPos,
      Minimap.instance.m_textureSize,
      Minimap.instance.m_pixelSize);
    _initialCenterUv = _centerUv;
    _zoom = 0.14f;

    // Enforce strict Z-layering via sibling order:
    // - PickStation: routes underneath (non-interactive), stations on TOP (interactive)
    // - PickRoute: stations underneath (non-interactive), routes on TOP (interactive)
    // - ViewOnly: routes underneath, stations on top
    if (_stationLayer != null && _routeLayer != null)
    {
      if (_mode == RailInteractiveMapMode.PickRoute)
      {
        _stationLayer.SetAsFirstSibling();
        _routeLayer.SetAsLastSibling();
      }
      else
      {
        _routeLayer.SetAsFirstSibling();
        _stationLayer.SetAsLastSibling();
      }
    }

    if (_headerTitleText != null)
      _headerTitleText.text = !string.IsNullOrWhiteSpace(headerTitle)
        ? headerTitle!
        : _mode switch
        {
          RailInteractiveMapMode.PickStation => ResolveText(ModTranslations.RailMap_TitlePickStation, "Rail Map — Select a Station to Connect"),
          RailInteractiveMapMode.PickRoute => ResolveText(ModTranslations.RailMap_TitlePickRoute, "Rail Map — Select a Route"),
          _ => ResolveText(ModTranslations.RailMap_TitleViewOnly, "Rail Map — Route & Pole Order View")
        };

    if (_hintText != null)
      _hintText.text = !string.IsNullOrWhiteSpace(hintText)
        ? hintText!
        : _mode switch
        {
          RailInteractiveMapMode.PickStation =>
            ResolveText(ModTranslations.RailMap_HintPickStation, "Click any Station icon to connect. Drag to pan, scroll to zoom. (ESC to cancel)"),
          RailInteractiveMapMode.PickRoute =>
            ResolveText(ModTranslations.RailMap_HintPickRoute, "Click any numbered Route pole to open that route. Drag to pan, scroll to zoom. (ESC to cancel)"),
          _ => ResolveText(ModTranslations.RailMap_HintViewOnly, "Inspecting Stations & numbered Route poles. Drag to pan, scroll to zoom. (ESC to return)")
        };

    // Activate BEFORE binding material/shader uniforms so Unity Graphic.SetMaterialDirty() is not ignored.
    _isOpen = true;
    _rootObj.SetActive(true);
    ApplyMinimapTextureAndMaterial();
    GUIManager.BlockInput(InputsConfig.RailMapBlocksGameInput.Value);
    RefreshViewport();
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI / Jotunn GUIManager adapter.")]
  public void Close(bool invokeOnClosed)
  {
    if (!_isOpen) return;
    _isOpen = false;
    var closedCb = _onClosed;
    _onStationPicked = null;
    _onRoutePicked = null;
    _onClosed = null;
    _allowedStationIds = null;
    _allowPickingSourceStation = false;

    if (_rootObj != null) _rootObj.SetActive(false);
    GUIManager.BlockInput(false);

    if (invokeOnClosed) closedCb?.Invoke();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour Update loop for uGUI viewport resize and Escape input.")]
  private void Update()
  {
    if (!_isOpen) return;
    if (Input.GetKeyDown(KeyCode.Escape))
    {
      Close(true);
      return;
    }

    if (_viewportRect != null)
    {
      var currentSize = _viewportRect.rect.size;
      if ((currentSize - _lastViewportSize).sqrMagnitude > 0.25f)
      {
        _lastViewportSize = currentSize;
        RefreshViewport();
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour OnDestroy cleanup for cloned Minimap Material.")]
  private void OnDestroy()
  {
    if (_mapMaterial != null)
    {
      Destroy(_mapMaterial);
      _mapMaterial = null;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Minimap Material/Texture shader binding adapter.")]
  private void ApplyMinimapTextureAndMaterial()
  {
    if (_mapImage == null || Minimap.instance == null) return;

    _mapImage.texture = Minimap.instance.m_mapTexture;
    _mapImage.color = Color.white;

    var sourceMat = Minimap.instance.m_mapImageLarge != null && Minimap.instance.m_mapImageLarge.material != null
      ? Minimap.instance.m_mapImageLarge.material
      : Minimap.instance.m_mapLargeShader != null
        ? Minimap.instance.m_mapLargeShader
        : Minimap.instance.m_mapImageSmall != null && Minimap.instance.m_mapImageSmall.material != null
          ? Minimap.instance.m_mapImageSmall.material
          : Minimap.instance.m_mapSmallShader;

    if (sourceMat != null)
    {
      if (_mapMaterial == null || _mapMaterial.shader != sourceMat.shader)
      {
        if (_mapMaterial != null) Destroy(_mapMaterial);
        _mapMaterial = Instantiate(sourceMat);
      }
      else
      {
        _mapMaterial.CopyPropertiesFromMaterial(sourceMat);
      }

      if (Minimap.instance.m_mapTexture != null && _mapMaterial.HasProperty("_MainTex"))
        _mapMaterial.SetTexture("_MainTex", Minimap.instance.m_mapTexture);
      if (Minimap.instance.m_forestMaskTexture != null && _mapMaterial.HasProperty("_MaskTex"))
        _mapMaterial.SetTexture("_MaskTex", Minimap.instance.m_forestMaskTexture);
      if (Minimap.instance.m_heightTexture != null && _mapMaterial.HasProperty("_HeightTex"))
        _mapMaterial.SetTexture("_HeightTex", Minimap.instance.m_heightTexture);
      if (Minimap.instance.m_fogTexture != null && _mapMaterial.HasProperty("_FogTex"))
        _mapMaterial.SetTexture("_FogTex", Minimap.instance.m_fogTexture);
      if (_mapMaterial.HasProperty("_SharedFade"))
        _mapMaterial.SetFloat("_SharedFade", Minimap.instance.m_sharedMapDataFade);

      _mapImage.material = _mapMaterial;
      _mapImage.SetAllDirty();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Minimap shader uniform binding adapter; math is covered by RailMapPinCoreTests.")]
  private void UpdateMapShaderUniforms(Rect uvRect, int texSize, float pixelSize)
  {
    if (_mapMaterial == null || Minimap.instance == null) return;

    var clampedZoom = RailMapPinCore.ClampZoom(uvRect.height);
    if (_mapMaterial.HasProperty("_zoom"))
      _mapMaterial.SetFloat("_zoom", clampedZoom);
    if (_mapMaterial.HasProperty("_pixelSize"))
      _mapMaterial.SetFloat("_pixelSize", RailMapPinCore.ComputeShaderPixelSize(clampedZoom));
    if (_mapMaterial.HasProperty("_mapCenter"))
    {
      var centerWorld = RailMapPinCore.MapUvToWorld(uvRect.center, texSize, pixelSize);
      _mapMaterial.SetVector("_mapCenter", centerWorld);
    }
    if (_mapMaterial.HasProperty("_SharedFade"))
      _mapMaterial.SetFloat("_SharedFade", Minimap.instance.m_sharedMapDataFade);
    if (Minimap.instance.m_fogTexture != null && _mapMaterial.HasProperty("_FogTex"))
      _mapMaterial.SetTexture("_FogTex", Minimap.instance.m_fogTexture);

    if (_mapImage != null) _mapImage.SetMaterialDirty();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI RectTransform viewport size adapter.")]
  private void GetViewportSize(out float width, out float height)
  {
    if (_viewportRect != null && _viewportRect.rect.width > 1f && _viewportRect.rect.height > 1f)
    {
      width = _viewportRect.rect.width;
      height = _viewportRect.rect.height;
      return;
    }

    width = DefaultViewportWidth;
    height = DefaultViewportHeight;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI RectTransform sync adapter.")]
  private void SyncBoundsFromHostPanel()
  {
    if (_rootObj == null || _matchBoundsSource == null) return;
    var rootRt = _rootObj.GetComponent<RectTransform>();
    if (rootRt == null) return;

    rootRt.anchorMin = _matchBoundsSource.anchorMin;
    rootRt.anchorMax = _matchBoundsSource.anchorMax;
    rootRt.pivot = _matchBoundsSource.pivot;
    rootRt.anchoredPosition = _matchBoundsSource.anchoredPosition;
    if (_matchBoundsSource.sizeDelta.x > 100f && _matchBoundsSource.sizeDelta.y > 100f)
    {
      rootRt.sizeDelta = _matchBoundsSource.sizeDelta;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI / Jotunn GUIManager / Valheim Minimap hierarchy builder.")]
  private void EnsureCreated()
  {
    if (_rootObj != null) return;
    if (GUIManager.CustomGUIFront == null) return;

    _circleSprite = CreateCircleSprite();

    _rootObj = GUIManager.Instance.CreateWoodpanel(
      GUIManager.CustomGUIFront.transform,
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      Vector2.zero,
      DefaultPanelWidth,
      DefaultPanelHeight,
      false);
    _rootObj.name = "ValheimVehicles_RailInteractiveMap";
    var rootRt = _rootObj.GetComponent<RectTransform>();
    var rootImage = _rootObj.GetComponent<Image>();
    if (rootImage != null)
    {
      rootImage.color = new Color(0.18f, 0.16f, 0.15f, 0.98f);
    }

    // Header bar (draggable)
    var headerObj = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup));
    headerObj.transform.SetParent(_rootObj.transform, false);
    var headerRt = headerObj.GetComponent<RectTransform>();
    headerRt.anchorMin = new Vector2(0f, 1f);
    headerRt.anchorMax = new Vector2(1f, 1f);
    headerRt.pivot = new Vector2(0.5f, 1f);
    headerRt.anchoredPosition = new Vector2(0f, -8f);
    headerRt.sizeDelta = new Vector2(-24f, 40f);
    var hlg = headerObj.GetComponent<HorizontalLayoutGroup>();
    hlg.spacing = 8f;
    hlg.childAlignment = TextAnchor.MiddleLeft;
    hlg.childControlWidth = true;
    hlg.childControlHeight = true;
    hlg.childForceExpandWidth = false;
    hlg.childForceExpandHeight = false;

    PanelDragHandle.Attach(headerObj, rootRt);

    _headerTitleText = CreateText(headerObj.transform, ResolveText(ModTranslations.RailMap_Title, "Rail Map"), 18, TextAnchor.MiddleLeft,
      GUIManager.Instance.ValheimOrange, true);
    _headerTitleText.horizontalOverflow = HorizontalWrapMode.Wrap;
    _headerTitleText.raycastTarget = false;
    var titleLe = _headerTitleText.gameObject.AddComponent<LayoutElement>();
    titleLe.flexibleWidth = 1f;
    titleLe.minWidth = 200f;

    CreateHeaderButton(headerObj.transform, "+", 40f, () => AdjustZoom(-0.04f));
    CreateHeaderButton(headerObj.transform, "-", 40f, () => AdjustZoom(0.04f));
    CreateHeaderButton(headerObj.transform, ResolveText(ModTranslations.RailMap_Center, "Center"), 82f, () =>
    {
      _centerUv = _initialCenterUv;
      RefreshViewport();
    });
    CreateHeaderButton(headerObj.transform, ResolveText(ModTranslations.RailMap_Close, "Close"), 82f, () => Close(true));

    // Map Viewport (stretches with panel resize; RectMask2D lives on MarkersRoot so it never interferes with the map shader)
    var viewportObj = new GameObject("MapViewport", typeof(RectTransform), typeof(Image));
    viewportObj.transform.SetParent(_rootObj.transform, false);
    _viewportRect = viewportObj.GetComponent<RectTransform>();
    _viewportRect.anchorMin = Vector2.zero;
    _viewportRect.anchorMax = Vector2.one;
    _viewportRect.offsetMin = new Vector2(16f, 44f);
    _viewportRect.offsetMax = new Vector2(-16f, -56f);
    var viewportImage = viewportObj.GetComponent<Image>();
    if (viewportImage != null)
    {
      viewportImage.color = new Color(0.18f, 0.16f, 0.15f, 0.98f);
    }

    var inputHandler = viewportObj.AddComponent<MapViewportInputHandler>();
    inputHandler.OnDragged = HandlePanDrag;
    inputHandler.OnScrolled = HandleZoomScroll;

    // Clone Valheim's actual m_mapImageLarge RawImage so all prefab shader/renderer settings match
    GameObject mapImgObj;
    if (Minimap.instance != null && Minimap.instance.m_mapImageLarge != null)
    {
      mapImgObj = Instantiate(Minimap.instance.m_mapImageLarge.gameObject, viewportObj.transform, false);
      mapImgObj.name = "MapTexture";
      mapImgObj.SetActive(true);
      ClearChildren(mapImgObj.transform);
      var clonedInputHandler = mapImgObj.GetComponent<UIInputHandler>();
      if (clonedInputHandler != null) Destroy(clonedInputHandler);
    }
    else
    {
      mapImgObj = new GameObject("MapTexture", typeof(RectTransform), typeof(RawImage));
      mapImgObj.transform.SetParent(viewportObj.transform, false);
    }

    var mapImgRt = mapImgObj.GetComponent<RectTransform>();
    mapImgRt.anchorMin = Vector2.zero;
    mapImgRt.anchorMax = Vector2.one;
    mapImgRt.pivot = new Vector2(0.5f, 0.5f);
    mapImgRt.offsetMin = Vector2.zero;
    mapImgRt.offsetMax = Vector2.zero;
    mapImgRt.localScale = Vector3.one;
    mapImgRt.localRotation = Quaternion.identity;
    _mapImage = mapImgObj.GetComponent<RawImage>();
    if (_mapImage == null) _mapImage = mapImgObj.AddComponent<RawImage>();
    _mapImage.raycastTarget = false;
    _mapImage.maskable = false;

    // Dedicated Clipped Marker Container (stretches with viewport)
    var markersRoot = new GameObject("MarkersRoot", typeof(RectTransform), typeof(RectMask2D));
    markersRoot.transform.SetParent(viewportObj.transform, false);
    var markersRt = markersRoot.GetComponent<RectTransform>();
    markersRt.anchorMin = Vector2.zero;
    markersRt.anchorMax = Vector2.one;
    markersRt.offsetMin = Vector2.zero;
    markersRt.offsetMax = Vector2.zero;

    _routeLayer = CreateLayer(markersRoot.transform, "RouteLayer");
    _stationLayer = CreateLayer(markersRoot.transform, "StationLayer");

    // Bottom hint bar
    _hintText = CreateText(_rootObj.transform, string.Empty, 14, TextAnchor.MiddleCenter,
      new Color(0.85f, 0.88f, 0.92f, 1f), false);
    _hintText.raycastTarget = false;
    var hintRt = _hintText.GetComponent<RectTransform>();
    hintRt.anchorMin = new Vector2(0f, 0f);
    hintRt.anchorMax = new Vector2(1f, 0f);
    hintRt.pivot = new Vector2(0.5f, 0f);
    hintRt.anchoredPosition = new Vector2(0f, 10f);
    hintRt.sizeDelta = new Vector2(-24f, 28f);

    // Attach edge/corner resize handles matching VehicleUIPanel
    PanelResizeHandle.Attach(rootRt, new Vector2(760f, 520f), new Vector2(1800f, 1040f));

    _rootObj.SetActive(false);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI drag/scroll/zoom event handlers; pan and zoom math are covered by RailMapPinCoreTests.")]
  private void HandlePanDrag(Vector2 deltaPx)
  {
    GetViewportSize(out var vpW, out var vpH);
    var uvRect = RailMapPinCore.ComputeUvRect(_centerUv, _zoom, vpW, vpH);
    _centerUv = RailMapPinCore.PanCenterUv(_centerUv, deltaPx, uvRect, vpW, vpH);
    RefreshViewport();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI scroll zoom handler; zoom math is covered by RailMapPinCoreTests.")]
  private void HandleZoomScroll(float scrollY)
  {
    if (Mathf.Approximately(scrollY, 0f)) return;
    var step = scrollY > 0f ? -_zoom * 0.2f : _zoom * 0.25f;
    AdjustZoom(step);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI zoom handler; zoom math is covered by RailMapPinCoreTests.")]
  private void AdjustZoom(float delta)
  {
    _zoom = RailMapPinCore.ClampZoom(_zoom + delta);
    RefreshViewport();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI marker and route line renderer; pin generation and projection are covered by RailMapPinCoreTests.")]
  private void RefreshViewport()
  {
    if (_mapImage == null || _stationLayer == null || _routeLayer == null) return;
    if (Minimap.instance == null) return;
    var controller = RailNetworkController.Instance;
    if (controller == null) return;

    GetViewportSize(out var vpW, out var vpH);
    _lastViewportSize = new Vector2(vpW, vpH);
    var uvRect = RailMapPinCore.ComputeUvRect(_centerUv, _zoom, vpW, vpH);
    _mapImage.uvRect = uvRect;

    ClearChildren(_stationLayer);
    ClearChildren(_routeLayer);

    var graph = controller.Simulation.Graph;
    var texSize = Minimap.instance.m_textureSize;
    var pixelSize = Minimap.instance.m_pixelSize;
    UpdateMapShaderUniforms(uvRect, texSize, pixelSize);

    // 1. Render Route Lines & Route Poles
    var routesInteractive = _mode == RailInteractiveMapMode.PickRoute;
    var showRouteLabels = _mode != RailInteractiveMapMode.PickStation;
    var polePins = RailMapPinCore.BuildRouteAndPolePins(graph, controller.Simulation.PylonTowers, showRouteLabels);

    // Draw connecting segments for connected routes
    foreach (var line in graph.Lines.Values)
    {
      if (line == null || line.PylonTowers == null) continue;
      if (!graph.TryGetStation(line.StationAId, out var stA) || stA == null) continue;
      if (!graph.TryGetStation(line.StationBId, out var stB) || stB == null) continue;

      if (!ColorUtility.TryParseHtmlString(
            string.IsNullOrWhiteSpace(line.ColorHex) ? RailMapPinCore.DefaultRouteColorHex : line.ColorHex,
            out var lineColor)) lineColor = Color.cyan;
      lineColor.a = routesInteractive ? 0.9f : 0.55f;

      var prevPos = RailMapPinCore.MapUvToLocalPos(RailMapPinCore.WorldToMapUv(stA.Position, texSize, pixelSize),
        uvRect, vpW, vpH);
      for (var i = 0; i < line.PylonTowers.Count; i++)
      {
        var nextPos =
          RailMapPinCore.MapUvToLocalPos(RailMapPinCore.WorldToMapUv(line.PylonTowers[i], texSize, pixelSize), uvRect,
            vpW, vpH);
        DrawLineSegment(_routeLayer, prevPos, nextPos, lineColor, routesInteractive ? 3.5f : 2.5f);
        prevPos = nextPos;
      }

      var endPos = RailMapPinCore.MapUvToLocalPos(RailMapPinCore.WorldToMapUv(stB.Position, texSize, pixelSize), uvRect,
        vpW, vpH);
      DrawLineSegment(_routeLayer, prevPos, endPos, lineColor, routesInteractive ? 3.5f : 2.5f);
    }

    for (var i = 0; i < polePins.Count; i++)
    {
      var desc = polePins[i];
      var uv = RailMapPinCore.WorldToMapUv(desc.Position, texSize, pixelSize);
      var localPos = RailMapPinCore.MapUvToLocalPos(uv, uvRect, vpW, vpH);
      if (!RailMapPinCore.IsInsideViewport(localPos, vpW, vpH)) continue;

      if (!ColorUtility.TryParseHtmlString(
            string.IsNullOrWhiteSpace(desc.ColorHex) ? RailMapPinCore.DefaultRouteColorHex : desc.ColorHex,
            out var dotColor)) dotColor = Color.cyan;

      var canClickRoute = routesInteractive && desc.Kind == RailMapPinKind.RoutePole &&
                          !string.IsNullOrEmpty(desc.EntityId);
      var lineIdCopy = desc.EntityId;
      var pylonSprite = GetPylonMapSprite();
      CreateMarker(
        _routeLayer,
        localPos,
        canClickRoute ? 24f : 18f,
        pylonSprite != null ? Color.white : dotColor,
        desc.Label,
        canClickRoute,
        canClickRoute
          ? () =>
          {
            var cb = _onRoutePicked;
            Close(false);
            cb?.Invoke(lineIdCopy);
          }
          : null,
        pylonSprite,
        pylonSprite != null ? desc.RotationDegrees : 0f);
    }

    // 2. Render Stations
    var stationsInteractive = _mode == RailInteractiveMapMode.PickStation;
    var stationSprite = GetStationMapSprite();
    var stationPins = RailMapPinCore.BuildStationPins(graph, _sourceStationId);
    for (var i = 0; i < stationPins.Count; i++)
    {
      var desc = stationPins[i];
      var uv = RailMapPinCore.WorldToMapUv(desc.Position, texSize, pixelSize);
      var localPos = RailMapPinCore.MapUvToLocalPos(uv, uvRect, vpW, vpH);
      if (!RailMapPinCore.IsInsideViewport(localPos, vpW, vpH)) continue;

      var isSource = string.Equals(desc.EntityId, _sourceStationId, StringComparison.Ordinal);
      var canClickStation = RailUIPanelLogic.CanClickInteractiveMapStation(
        stationsInteractive,
        isSource,
        _allowPickingSourceStation,
        desc.EntityId,
        _allowedStationIds);
      var isFilteredOut = _allowedStationIds != null && !_allowedStationIds.Contains(desc.EntityId);
      var stationColor = isFilteredOut
        ? new Color(0.55f, 0.55f, 0.55f, 0.35f)
        : isSource
          ? new Color(0.35f, 0.85f, 1f, 1f)
          : stationsInteractive
            ? Color.white
            : new Color(0.85f, 0.85f, 0.85f, 0.75f);
      var stationIdCopy = desc.EntityId;

      CreateMarker(
        _stationLayer,
        localPos,
        canClickStation ? 28f : 22f,
        stationSprite != null ? stationColor :
        isFilteredOut ? new Color(0.55f, 0.55f, 0.55f, 0.35f) :
        isSource ? new Color(0.35f, 0.85f, 1f, 1f) :
        stationsInteractive ? new Color(1f, 0.78f, 0.22f, 1f) : new Color(0.85f, 0.85f, 0.85f, 0.65f),
        desc.Label,
        canClickStation,
        canClickStation
          ? () =>
          {
            var cb = _onStationPicked;
            Close(false);
            cb?.Invoke(stationIdCopy);
          }
          : null,
        stationSprite);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim asset sprite lookup adapter.")]
  private Sprite? GetPylonMapSprite()
  {
    if (_pylonSprite != null) return _pylonSprite;
    if (LoadValheimVehicleAssets.VehicleSprites != null)
      _pylonSprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.PylonTowerMapIcon);
    return _pylonSprite;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim asset sprite lookup adapter.")]
  private Sprite? GetStationMapSprite()
  {
    if (_stationSprite != null) return _stationSprite;
    if (LoadValheimVehicleAssets.VehicleSprites != null)
      _stationSprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.VehicleStationMapIcon)
                       ?? LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.VehicleStation);
    return _stationSprite;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI marker GameObject builder.")]
  private void CreateMarker(
    Transform parent,
    Vector2 localPos,
    float size,
    Color color,
    string label,
    bool interactive,
    Action? onClick,
    Sprite? customSprite = null,
    float rotationDegrees = 0f)
  {
    var go = new GameObject("Marker", typeof(RectTransform));
    go.transform.SetParent(parent, false);
    var rt = go.GetComponent<RectTransform>();
    rt.anchorMin = new Vector2(0.5f, 0.5f);
    rt.anchorMax = new Vector2(0.5f, 0.5f);
    rt.pivot = new Vector2(0.5f, 0.5f);
    rt.anchoredPosition = localPos;
    rt.sizeDelta = new Vector2(size, size);

    var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
    iconGo.transform.SetParent(go.transform, false);
    var iconRt = iconGo.GetComponent<RectTransform>();
    iconRt.anchorMin = Vector2.zero;
    iconRt.anchorMax = Vector2.one;
    iconRt.offsetMin = Vector2.zero;
    iconRt.offsetMax = Vector2.zero;
    iconRt.pivot = new Vector2(0.5f, 0.5f);
    iconRt.localRotation = Quaternion.Euler(0f, 0f, rotationDegrees);

    var img = iconGo.GetComponent<Image>();
    img.sprite = customSprite != null ? customSprite : _circleSprite;
    img.color = color;
    img.raycastTarget = interactive;

    if (interactive && onClick != null)
    {
      var btn = iconGo.AddComponent<Button>();
      btn.targetGraphic = img;
      var colors = btn.colors;
      colors.normalColor = Color.white;
      colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
      colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
      btn.colors = colors;
      btn.onClick.AddListener(() => onClick());
    }

    if (!string.IsNullOrEmpty(label))
    {
      var lbl = CreateText(go.transform, label, 13, TextAnchor.UpperCenter, Color.white, true);
      lbl.raycastTarget = false;
      var lblRt = lbl.GetComponent<RectTransform>();
      lblRt.anchorMin = new Vector2(0.5f, 0f);
      lblRt.anchorMax = new Vector2(0.5f, 0f);
      lblRt.pivot = new Vector2(0.5f, 1f);
      lblRt.anchoredPosition = new Vector2(0f, -2f);
      lblRt.sizeDelta = new Vector2(180f, 22f);

      var outline = lbl.gameObject.AddComponent<Outline>();
      outline.effectColor = new Color(0f, 0f, 0f, 0.9f);
      outline.effectDistance = new Vector2(1.2f, -1.2f);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI line segment builder.")]
  private static void DrawLineSegment(Transform parent, Vector2 a, Vector2 b, Color color, float thickness)
  {
    var diff = b - a;
    var length = diff.magnitude;
    if (length < 1f) return;

    var go = new GameObject("RouteSeg", typeof(RectTransform), typeof(Image));
    go.transform.SetParent(parent, false);
    var rt = go.GetComponent<RectTransform>();
    rt.anchorMin = new Vector2(0.5f, 0.5f);
    rt.anchorMax = new Vector2(0.5f, 0.5f);
    rt.pivot = new Vector2(0.5f, 0.5f);
    rt.anchoredPosition = (a + b) * 0.5f;
    rt.sizeDelta = new Vector2(length, thickness);
    rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(diff.y, diff.x) * Mathf.Rad2Deg);

    var img = go.GetComponent<Image>();
    img.color = color;
    img.raycastTarget = false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI layer RectTransform builder.")]
  private static RectTransform CreateLayer(Transform parent, string name)
  {
    var go = new GameObject(name, typeof(RectTransform));
    go.transform.SetParent(parent, false);
    var rt = go.GetComponent<RectTransform>();
    rt.anchorMin = Vector2.zero;
    rt.anchorMax = Vector2.one;
    rt.offsetMin = Vector2.zero;
    rt.offsetMax = Vector2.zero;
    return rt;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity Transform child cleanup helper.")]
  private static void ClearChildren(Transform parent)
  {
    for (var i = parent.childCount - 1; i >= 0; i--) Destroy(parent.GetChild(i).gameObject);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI Text builder.")]
  private static Text CreateText(Transform parent, string content, int fontSize, TextAnchor alignment, Color color,
    bool bold)
  {
    var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
    go.transform.SetParent(parent, false);
    var text = go.GetComponent<Text>();
    text.font = GUIManager.Instance.AveriaSerifBold;
    text.text = content;
    text.fontSize = fontSize;
    text.alignment = alignment;
    text.color = color;
    text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
    text.horizontalOverflow = HorizontalWrapMode.Overflow;
    text.verticalOverflow = VerticalWrapMode.Overflow;
    return text;
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager button builder.")]
  private static void CreateHeaderButton(Transform parent, string label, float width, Action onClick)
  {
    var btnObj = GUIManager.Instance.CreateButton(
      label,
      parent,
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      Vector2.zero,
      width,
      34f);
    var le = btnObj.AddComponent<LayoutElement>();
    le.minWidth = width;
    le.preferredWidth = width;
    le.flexibleWidth = 0f;
    le.preferredHeight = 34f;
    var btn = btnObj.GetComponent<Button>();
    if (btn != null) btn.onClick.AddListener(() => onClick());
  }

  [ExcludeFromCodeCoverage(Justification = "Unity Texture2D procedural fallback sprite builder.")]
  private static Sprite CreateCircleSprite()
  {
    const int size = 32;
    var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
    var center = (size - 1) * 0.5f;
    var outerR = size * 0.46f;
    var innerR = size * 0.36f;
    var outerSq = outerR * outerR;
    var innerSq = innerR * innerR;

    for (var y = 0; y < size; y++)
    for (var x = 0; x < size; x++)
    {
      var dx = x - center;
      var dy = y - center;
      var dSq = dx * dx + dy * dy;
      if (dSq <= innerSq)
        tex.SetPixel(x, y, Color.white);
      else if (dSq <= outerSq)
        tex.SetPixel(x, y, new Color(0.1f, 0.1f, 0.12f, 1f));
      else
        tex.SetPixel(x, y, Color.clear);
    }

    tex.Apply();
    return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
  }

  private static string ResolveText(string? localized, string fallback) =>
    string.IsNullOrWhiteSpace(localized) ? fallback : localized!;
}
