using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.UI;

/// <summary>
/// Dedicated uGUI cloned world-map overlay for the Eitr Rail Network.
/// Renders Valheim's terrain map texture (Minimap.instance.m_mapTexture) completely
/// independently of the base game's Minimap, eliminating all interference from
/// base-game pins, vehicle icons, and Minimap click handlers.
/// Supports strict Z-layering for Station Pick Mode, Route Pick Mode, and View Mode.
/// </summary>
[ExcludeFromCodeCoverage]
public class RailInteractiveMapOverlay : MonoBehaviour
{
  private sealed class MapViewportInputHandler : MonoBehaviour, IDragHandler, IScrollHandler
  {
    public Action<Vector2>? OnDragged;
    public Action<float>? OnScrolled;

    public void OnDrag(PointerEventData eventData)
    {
      OnDragged?.Invoke(eventData.delta);
    }

    public void OnScroll(PointerEventData eventData)
    {
      OnScrolled?.Invoke(eventData.scrollDelta.y);
    }
  }

  private const float PanelWidth = 920f;
  private const float PanelHeight = 680f;
  private const float ViewportWidth = 880f;
  private const float ViewportHeight = 560f;

  private bool _isOpen;
  private RailInteractiveMapMode _mode = RailInteractiveMapMode.PickStation;
  private string _sourceStationId = string.Empty;
  private Vector2 _centerUv = new(0.5f, 0.5f);
  private Vector2 _initialCenterUv = new(0.5f, 0.5f);
  private float _zoom = 0.14f;

  private Action<string>? _onStationPicked;
  private Action<string>? _onRoutePicked;
  private Action? _onClosed;

  private GameObject? _rootObj;
  private Text? _headerTitleText;
  private Text? _hintText;
  private RawImage? _mapImage;
  private RectTransform? _viewportRect;
  private RectTransform? _stationLayer;
  private RectTransform? _routeLayer;
  private Sprite? _circleSprite;
  private Sprite? _pylonSprite;
  private Sprite? _stationSprite;

  public bool IsOpen => _isOpen;

  public bool Open(
    RailInteractiveMapMode mode,
    string sourceStationId,
    Vector3 centerWorldPos,
    Action<string>? onStationPicked = null,
    Action<string>? onRoutePicked = null,
    Action? onClosed = null)
  {
    if (Minimap.instance == null || Minimap.instance.m_mapTexture == null)
    {
      return false;
    }

    EnsureCreated();
    if (_rootObj == null || _mapImage == null) return false;

    _mode = mode;
    _sourceStationId = sourceStationId ?? string.Empty;
    _onStationPicked = onStationPicked;
    _onRoutePicked = onRoutePicked;
    _onClosed = onClosed;

    _mapImage.texture = Minimap.instance.m_mapTexture;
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
    {
      _headerTitleText.text = _mode switch
      {
        RailInteractiveMapMode.PickStation => "Rail Map — Select a Station to Connect",
        RailInteractiveMapMode.PickRoute => "Rail Map — Select a Route",
        _ => "Rail Map — Route & Pole Order View"
      };
    }

    if (_hintText != null)
    {
      _hintText.text = _mode switch
      {
        RailInteractiveMapMode.PickStation => "Click any Station icon to connect. Drag to pan, scroll to zoom. (ESC to cancel)",
        RailInteractiveMapMode.PickRoute => "Click any numbered Route pole to open that route. Drag to pan, scroll to zoom. (ESC to cancel)",
        _ => "Inspecting Stations & numbered Route poles. Drag to pan, scroll to zoom. (ESC to return)"
      };
    }

    _isOpen = true;
    _rootObj.SetActive(true);
    GUIManager.BlockInput(true);
    RefreshViewport();
    return true;
  }

  public void Close(bool invokeOnClosed)
  {
    if (!_isOpen) return;
    _isOpen = false;
    var closedCb = _onClosed;
    _onStationPicked = null;
    _onRoutePicked = null;
    _onClosed = null;

    if (_rootObj != null)
    {
      _rootObj.SetActive(false);
    }
    GUIManager.BlockInput(false);

    if (invokeOnClosed)
    {
      closedCb?.Invoke();
    }
  }

  private void Update()
  {
    if (!_isOpen) return;
    if (Input.GetKeyDown(KeyCode.Escape))
    {
      Close(invokeOnClosed: true);
    }
  }

  private void EnsureCreated()
  {
    if (_rootObj != null) return;
    if (GUIManager.CustomGUIFront == null) return;

    _circleSprite = CreateCircleSprite();

    _rootObj = new GameObject("ValheimVehicles_RailInteractiveMap", typeof(RectTransform), typeof(Image));
    _rootObj.transform.SetParent(GUIManager.CustomGUIFront.transform, false);
    var rootRt = _rootObj.GetComponent<RectTransform>();
    rootRt.anchorMin = new Vector2(0.5f, 0.5f);
    rootRt.anchorMax = new Vector2(0.5f, 0.5f);
    rootRt.pivot = new Vector2(0.5f, 0.5f);
    rootRt.sizeDelta = new Vector2(PanelWidth, PanelHeight);
    _rootObj.GetComponent<Image>().color = new Color(0.05f, 0.06f, 0.09f, 0.96f);

    // Header bar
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
    hlg.childControlWidth = false;
    hlg.childControlHeight = true;
    hlg.childForceExpandWidth = false;
    hlg.childForceExpandHeight = false;

    _headerTitleText = CreateText(headerObj.transform, "Rail Map", 18, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange, bold: true);
    var titleLe = _headerTitleText.gameObject.AddComponent<LayoutElement>();
    titleLe.flexibleWidth = 1f;
    titleLe.preferredWidth = 520f;

    CreateHeaderButton(headerObj.transform, "+", 40f, () => AdjustZoom(-0.04f));
    CreateHeaderButton(headerObj.transform, "-", 40f, () => AdjustZoom(0.04f));
    CreateHeaderButton(headerObj.transform, "Center", 82f, () =>
    {
      _centerUv = _initialCenterUv;
      RefreshViewport();
    });
    CreateHeaderButton(headerObj.transform, "Close", 82f, () => Close(invokeOnClosed: true));

    // Clipped Map Viewport
    var viewportObj = new GameObject("MapViewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
    viewportObj.transform.SetParent(_rootObj.transform, false);
    _viewportRect = viewportObj.GetComponent<RectTransform>();
    _viewportRect.anchorMin = new Vector2(0.5f, 0.5f);
    _viewportRect.anchorMax = new Vector2(0.5f, 0.5f);
    _viewportRect.pivot = new Vector2(0.5f, 0.5f);
    _viewportRect.anchoredPosition = new Vector2(0f, -6f);
    _viewportRect.sizeDelta = new Vector2(ViewportWidth, ViewportHeight);
    viewportObj.GetComponent<Image>().color = new Color(0.08f, 0.14f, 0.22f, 1f);

    var inputHandler = viewportObj.AddComponent<MapViewportInputHandler>();
    inputHandler.OnDragged = HandlePanDrag;
    inputHandler.OnScrolled = HandleZoomScroll;

    // Cloned Valheim Map RawImage
    var mapImgObj = new GameObject("MapTexture", typeof(RectTransform), typeof(RawImage));
    mapImgObj.transform.SetParent(viewportObj.transform, false);
    var mapImgRt = mapImgObj.GetComponent<RectTransform>();
    mapImgRt.anchorMin = Vector2.zero;
    mapImgRt.anchorMax = Vector2.one;
    mapImgRt.offsetMin = Vector2.zero;
    mapImgRt.offsetMax = Vector2.zero;
    _mapImage = mapImgObj.GetComponent<RawImage>();
    _mapImage.raycastTarget = false;

    // Dedicated Marker Container (child of viewport so layers stay above MapTexture)
    var markersRoot = new GameObject("MarkersRoot", typeof(RectTransform));
    markersRoot.transform.SetParent(viewportObj.transform, false);
    var markersRt = markersRoot.GetComponent<RectTransform>();
    markersRt.anchorMin = new Vector2(0.5f, 0.5f);
    markersRt.anchorMax = new Vector2(0.5f, 0.5f);
    markersRt.pivot = new Vector2(0.5f, 0.5f);
    markersRt.sizeDelta = new Vector2(ViewportWidth, ViewportHeight);

    _routeLayer = CreateLayer(markersRoot.transform, "RouteLayer");
    _stationLayer = CreateLayer(markersRoot.transform, "StationLayer");

    // Bottom hint bar
    _hintText = CreateText(_rootObj.transform, string.Empty, 14, TextAnchor.MiddleCenter, new Color(0.85f, 0.88f, 0.92f, 1f), bold: false);
    var hintRt = _hintText.GetComponent<RectTransform>();
    hintRt.anchorMin = new Vector2(0f, 0f);
    hintRt.anchorMax = new Vector2(1f, 0f);
    hintRt.pivot = new Vector2(0.5f, 0f);
    hintRt.anchoredPosition = new Vector2(0f, 10f);
    hintRt.sizeDelta = new Vector2(-24f, 28f);

    _rootObj.SetActive(false);
  }

  private void HandlePanDrag(Vector2 deltaPx)
  {
    var uvRect = RailMapPinCore.ComputeUvRect(_centerUv, _zoom, ViewportWidth, ViewportHeight);
    _centerUv = RailMapPinCore.PanCenterUv(_centerUv, deltaPx, uvRect, ViewportWidth, ViewportHeight);
    RefreshViewport();
  }

  private void HandleZoomScroll(float scrollY)
  {
    if (Mathf.Approximately(scrollY, 0f)) return;
    var step = scrollY > 0f ? -_zoom * 0.2f : _zoom * 0.25f;
    AdjustZoom(step);
  }

  private void AdjustZoom(float delta)
  {
    _zoom = RailMapPinCore.ClampZoom(_zoom + delta);
    RefreshViewport();
  }

  private void RefreshViewport()
  {
    if (_mapImage == null || _stationLayer == null || _routeLayer == null) return;
    if (Minimap.instance == null) return;
    var controller = RailNetworkController.Instance;
    if (controller == null) return;

    var uvRect = RailMapPinCore.ComputeUvRect(_centerUv, _zoom, ViewportWidth, ViewportHeight);
    _mapImage.uvRect = uvRect;

    ClearChildren(_stationLayer);
    ClearChildren(_routeLayer);

    var graph = controller.Simulation.Graph;
    var texSize = Minimap.instance.m_textureSize;
    var pixelSize = Minimap.instance.m_pixelSize;

    // 1. Render Route Lines & Route Poles
    var routesInteractive = _mode == RailInteractiveMapMode.PickRoute;
    var showRouteLabels = _mode != RailInteractiveMapMode.PickStation;
    var polePins = RailMapPinCore.BuildRouteAndPolePins(graph, controller.Simulation.GuidePoles, includeRouteLabels: showRouteLabels);

    // Draw connecting segments for connected routes
    foreach (var line in graph.Lines.Values)
    {
      if (line == null || line.GuidePoles == null) continue;
      if (!graph.TryGetStation(line.StationAId, out var stA) || stA == null) continue;
      if (!graph.TryGetStation(line.StationBId, out var stB) || stB == null) continue;

      if (!ColorUtility.TryParseHtmlString(string.IsNullOrWhiteSpace(line.ColorHex) ? RailMapPinCore.DefaultRouteColorHex : line.ColorHex, out var lineColor))
      {
        lineColor = Color.cyan;
      }
      lineColor.a = routesInteractive ? 0.9f : 0.55f;

      var prevPos = RailMapPinCore.MapUvToLocalPos(RailMapPinCore.WorldToMapUv(stA.Position, texSize, pixelSize), uvRect, ViewportWidth, ViewportHeight);
      for (var i = 0; i < line.GuidePoles.Count; i++)
      {
        var nextPos = RailMapPinCore.MapUvToLocalPos(RailMapPinCore.WorldToMapUv(line.GuidePoles[i], texSize, pixelSize), uvRect, ViewportWidth, ViewportHeight);
        DrawLineSegment(_routeLayer, prevPos, nextPos, lineColor, routesInteractive ? 3.5f : 2.5f);
        prevPos = nextPos;
      }
      var endPos = RailMapPinCore.MapUvToLocalPos(RailMapPinCore.WorldToMapUv(stB.Position, texSize, pixelSize), uvRect, ViewportWidth, ViewportHeight);
      DrawLineSegment(_routeLayer, prevPos, endPos, lineColor, routesInteractive ? 3.5f : 2.5f);
    }

    for (var i = 0; i < polePins.Count; i++)
    {
      var desc = polePins[i];
      var uv = RailMapPinCore.WorldToMapUv(desc.Position, texSize, pixelSize);
      var localPos = RailMapPinCore.MapUvToLocalPos(uv, uvRect, ViewportWidth, ViewportHeight);
      if (!RailMapPinCore.IsInsideViewport(localPos, ViewportWidth, ViewportHeight)) continue;

      if (!ColorUtility.TryParseHtmlString(string.IsNullOrWhiteSpace(desc.ColorHex) ? RailMapPinCore.DefaultRouteColorHex : desc.ColorHex, out var dotColor))
      {
        dotColor = Color.cyan;
      }

      var canClickRoute = routesInteractive && desc.Kind == RailMapPinKind.RoutePole && !string.IsNullOrEmpty(desc.EntityId);
      var lineIdCopy = desc.EntityId;
      var pylonSprite = GetPylonMapSprite();
      CreateMarker(
        _routeLayer,
        localPos,
        size: canClickRoute ? 24f : 18f,
        color: pylonSprite != null ? Color.white : dotColor,
        label: desc.Label,
        interactive: canClickRoute,
        onClick: canClickRoute ? () =>
        {
          var cb = _onRoutePicked;
          Close(invokeOnClosed: false);
          cb?.Invoke(lineIdCopy);
        } : null,
        customSprite: pylonSprite,
        rotationDegrees: pylonSprite != null ? desc.RotationDegrees : 0f);
    }

    // 2. Render Stations
    var stationsInteractive = _mode == RailInteractiveMapMode.PickStation;
    var stationSprite = GetStationMapSprite();
    var stationPins = RailMapPinCore.BuildStationPins(graph, _sourceStationId);
    for (var i = 0; i < stationPins.Count; i++)
    {
      var desc = stationPins[i];
      var uv = RailMapPinCore.WorldToMapUv(desc.Position, texSize, pixelSize);
      var localPos = RailMapPinCore.MapUvToLocalPos(uv, uvRect, ViewportWidth, ViewportHeight);
      if (!RailMapPinCore.IsInsideViewport(localPos, ViewportWidth, ViewportHeight)) continue;

      var isSource = string.Equals(desc.EntityId, _sourceStationId, StringComparison.Ordinal);
      var canClickStation = stationsInteractive && !isSource;
      var stationColor = isSource
        ? new Color(0.35f, 0.85f, 1f, 1f)
        : (stationsInteractive ? Color.white : new Color(0.85f, 0.85f, 0.85f, 0.75f));
      var stationIdCopy = desc.EntityId;

      CreateMarker(
        _stationLayer,
        localPos,
        size: stationsInteractive ? 28f : 22f,
        color: stationSprite != null ? stationColor : (isSource ? new Color(0.35f, 0.85f, 1f, 1f) : (stationsInteractive ? new Color(1f, 0.78f, 0.22f, 1f) : new Color(0.85f, 0.85f, 0.85f, 0.65f))),
        label: desc.Label,
        interactive: canClickStation,
        onClick: canClickStation ? () =>
        {
          var cb = _onStationPicked;
          Close(invokeOnClosed: false);
          cb?.Invoke(stationIdCopy);
        } : null,
        customSprite: stationSprite);
    }
  }

  private Sprite? GetPylonMapSprite()
  {
    if (_pylonSprite != null) return _pylonSprite;
    if (LoadValheimVehicleAssets.VehicleSprites != null)
    {
      _pylonSprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.PowerPylonMapIcon);
    }
    return _pylonSprite;
  }

  private Sprite? GetStationMapSprite()
  {
    if (_stationSprite != null) return _stationSprite;
    if (LoadValheimVehicleAssets.VehicleSprites != null)
    {
      _stationSprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.RailStation);
    }
    return _stationSprite;
  }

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
      var lbl = CreateText(go.transform, label, 13, TextAnchor.UpperCenter, Color.white, bold: true);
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

  private static void ClearChildren(Transform parent)
  {
    for (var i = parent.childCount - 1; i >= 0; i--)
    {
      Destroy(parent.GetChild(i).gameObject);
    }
  }

  private static Text CreateText(Transform parent, string content, int fontSize, TextAnchor alignment, Color color, bool bold)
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
    le.preferredWidth = width;
    le.preferredHeight = 34f;
    var btn = btnObj.GetComponent<Button>();
    if (btn != null)
    {
      btn.onClick.AddListener(() => onClick());
    }
  }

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
    {
      for (var x = 0; x < size; x++)
      {
        var dx = x - center;
        var dy = y - center;
        var dSq = dx * dx + dy * dy;
        if (dSq <= innerSq)
        {
          tex.SetPixel(x, y, Color.white);
        }
        else if (dSq <= outerSq)
        {
          tex.SetPixel(x, y, new Color(0.1f, 0.1f, 0.12f, 1f));
        }
        else
        {
          tex.SetPixel(x, y, Color.clear);
        }
      }
    }
    tex.Apply();
    return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
  }
}
