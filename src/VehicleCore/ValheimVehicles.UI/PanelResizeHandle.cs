using System;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.UI;

/// <summary>
/// Reusable bottom-right corner "dog-ear" drag-to-resize handle for any uGUI panel.
/// Ignores parent LayoutGroups, stays on top of sibling UI elements, and uses a
/// procedural corner triangle sprite so it never relies on missing font glyphs.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class PanelResizeHandle : MonoBehaviour,
  IBeginDragHandler, IDragHandler, IEndDragHandler,
  IPointerEnterHandler, IPointerExitHandler
{
  private static Sprite? _dogEarSprite;

  private static readonly Color IdleColor = new(0.55f, 0.68f, 0.82f, 0.72f);
  private static readonly Color HoverColor = new(0.78f, 0.90f, 1.00f, 0.96f);

  private RectTransform? _targetPanel;
  private Image? _handleImage;
  private Vector2 _minSize = new(640f, 420f);
  private Vector2 _maxSize = new(1800f, 1040f);
  private Action<Vector2>? _onResized;
  private bool _allowX = true;
  private bool _allowY = true;

  private Vector2 _dragStartPointerParentLocal;
  private Vector2 _dragStartSize;

  public static PanelResizeHandle Attach(
    RectTransform targetPanel,
    Vector2? minSize = null,
    Vector2? maxSize = null,
    Action<Vector2>? onResized = null)
  {
    // Attach independent right-edge (horizontal) and bottom-edge (vertical) resize strips
    AttachEdgeStrip(targetPanel, "ResizeEdgeRight", allowX: true, allowY: false, minSize, maxSize, onResized);
    AttachEdgeStrip(targetPanel, "ResizeEdgeBottom", allowX: false, allowY: true, minSize, maxSize, onResized);

    var handleGo = new GameObject("ResizeHandle", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
    handleGo.transform.SetParent(targetPanel, false);
    handleGo.transform.SetAsLastSibling();

    var le = handleGo.GetComponent<LayoutElement>();
    le.ignoreLayout = true;

    var rt = (RectTransform)handleGo.transform;
    rt.anchorMin = new Vector2(1f, 0f);
    rt.anchorMax = new Vector2(1f, 0f);
    rt.pivot = new Vector2(1f, 0f);
    rt.anchoredPosition = Vector2.zero;
    rt.sizeDelta = new Vector2(32f, 32f);

    var img = handleGo.GetComponent<Image>();
    img.sprite = GetOrCreateDogEarSprite();
    img.color = IdleColor;
    img.raycastTarget = true;

    var handle = handleGo.AddComponent<PanelResizeHandle>();
    handle._targetPanel = targetPanel;
    handle._handleImage = img;
    if (minSize.HasValue) handle._minSize = minSize.Value;
    if (maxSize.HasValue) handle._maxSize = maxSize.Value;
    handle._onResized = onResized;
    return handle;
  }

  private void LateUpdate()
  {
    if (_targetPanel != null && transform.GetSiblingIndex() != _targetPanel.childCount - 1)
    {
      transform.SetAsLastSibling();
    }
  }

  public void OnPointerEnter(PointerEventData eventData)
  {
    if (_handleImage != null) _handleImage.color = HoverColor;
  }

  public void OnPointerExit(PointerEventData eventData)
  {
    if (_handleImage != null) _handleImage.color = IdleColor;
  }

  public void OnBeginDrag(PointerEventData eventData)
  {
    if (_targetPanel == null) return;
    _dragStartSize = _targetPanel.sizeDelta;
    var parentRect = _targetPanel.parent as RectTransform ?? _targetPanel;
    RectTransformUtility.ScreenPointToLocalPointInRectangle(
      parentRect, eventData.position, eventData.pressEventCamera, out _dragStartPointerParentLocal);
  }

  public void OnDrag(PointerEventData eventData)
  {
    if (_targetPanel == null) return;
    var parentRect = _targetPanel.parent as RectTransform ?? _targetPanel;
    if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
          parentRect, eventData.position, eventData.pressEventCamera, out var currentParentLocal))
    {
      return;
    }

    // Center-pivoted panels grow equally on both sides when sizeDelta changes,
    // so multiply pointer delta by 2 to keep the dragged edge/corner under the cursor.
    var rawDelta = currentParentLocal - _dragStartPointerParentLocal;
    var pivotScaleX = Mathf.Approximately(_targetPanel.pivot.x, 0.5f) ? 2f : 1f;
    var pivotScaleY = Mathf.Approximately(_targetPanel.pivot.y, 0.5f) ? 2f : 1f;
    var scaledDelta = new Vector2(
      _allowX ? rawDelta.x * pivotScaleX : 0f,
      _allowY ? rawDelta.y * pivotScaleY : 0f);

    var parentSize = new Vector2(
      parentRect.rect.width > 100f ? parentRect.rect.width : Screen.width,
      parentRect.rect.height > 100f ? parentRect.rect.height : Screen.height);
    var maxBounds = new Vector2(parentSize.x * 0.80f, parentSize.y * 0.80f);
    var clampedSize = PanelResizeMath.ComputeClampedSize(_dragStartSize, scaledDelta, _minSize, maxBounds);
    _targetPanel.sizeDelta = clampedSize;
    _targetPanel.anchoredPosition = PanelResizeMath.ClampAnchoredPositionToParent(
      _targetPanel.anchoredPosition, clampedSize, parentSize);
  }

  private static void AttachEdgeStrip(
    RectTransform targetPanel,
    string name,
    bool allowX,
    bool allowY,
    Vector2? minSize,
    Vector2? maxSize,
    Action<Vector2>? onResized)
  {
    var strip = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
    strip.transform.SetParent(targetPanel, false);
    strip.GetComponent<LayoutElement>().ignoreLayout = true;

    var rt = (RectTransform)strip.transform;
    if (allowX && !allowY)
    {
      rt.anchorMin = new Vector2(1f, 0f);
      rt.anchorMax = new Vector2(1f, 1f);
      rt.pivot = new Vector2(1f, 0.5f);
      rt.offsetMin = new Vector2(-10f, 32f);
      rt.offsetMax = new Vector2(0f, 0f);
    }
    else
    {
      rt.anchorMin = new Vector2(0f, 0f);
      rt.anchorMax = new Vector2(1f, 0f);
      rt.pivot = new Vector2(0.5f, 0f);
      rt.offsetMin = new Vector2(0f, 0f);
      rt.offsetMax = new Vector2(-32f, 10f);
    }

    var img = strip.GetComponent<Image>();
    img.color = new Color(0.55f, 0.68f, 0.82f, 0.08f);
    img.raycastTarget = true;

    var handle = strip.AddComponent<PanelResizeHandle>();
    handle._targetPanel = targetPanel;
    handle._handleImage = img;
    handle._allowX = allowX;
    handle._allowY = allowY;
    if (minSize.HasValue) handle._minSize = minSize.Value;
    if (maxSize.HasValue) handle._maxSize = maxSize.Value;
    handle._onResized = onResized;
  }

  public void OnEndDrag(PointerEventData eventData)
  {
    if (_targetPanel == null) return;
    _onResized?.Invoke(_targetPanel.sizeDelta);
  }

  private static Sprite GetOrCreateDogEarSprite()
  {
    if (_dogEarSprite != null) return _dogEarSprite;

    const int size = 32;
    var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
    {
      filterMode = FilterMode.Bilinear,
      wrapMode = TextureWrapMode.Clamp
    };

    for (var y = 0; y < size; y++)
    {
      for (var x = 0; x < size; x++)
      {
        // Bottom-right triangle: x + (size - 1 - y) >= size - 1 => x >= y
        if (x >= y)
        {
          // Subtle diagonal grip stripes along the bookmark ear
          var diag = x - y;
          var isStripe = diag == 6 || diag == 12 || diag == 18;
          tex.SetPixel(x, y, isStripe ? new Color(1f, 1f, 1f, 0.95f) : new Color(0.85f, 0.9f, 0.95f, 0.55f));
        }
        else
        {
          tex.SetPixel(x, y, Color.clear);
        }
      }
    }

    tex.Apply();
    _dogEarSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    return _dogEarSprite;
  }
}

/// <summary>
/// Reusable drag-to-move handle for a uGUI panel (typically attached to the header bar).
/// Moves the target panel in parent canvas space without interfering with buttons or resize handles.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class PanelDragHandle : MonoBehaviour, IBeginDragHandler, IDragHandler
{
  private RectTransform? _targetPanel;
  private Vector2 _dragStartPointerParentLocal;
  private Vector2 _dragStartAnchoredPos;

  public static PanelDragHandle Attach(GameObject dragZone, RectTransform targetPanel)
  {
    var img = dragZone.GetComponent<Image>();
    if (img == null)
    {
      img = dragZone.AddComponent<Image>();
      img.color = new Color(0f, 0f, 0f, 0f); // transparent raycast target
    }

    img.raycastTarget = true;
    var handle = dragZone.AddComponent<PanelDragHandle>();
    handle._targetPanel = targetPanel;
    return handle;
  }

  public void OnBeginDrag(PointerEventData eventData)
  {
    if (_targetPanel == null) return;
    _dragStartAnchoredPos = _targetPanel.anchoredPosition;
    var parentRect = _targetPanel.parent as RectTransform ?? _targetPanel;
    RectTransformUtility.ScreenPointToLocalPointInRectangle(
      parentRect, eventData.position, eventData.pressEventCamera, out _dragStartPointerParentLocal);
  }

  public void OnDrag(PointerEventData eventData)
  {
    if (_targetPanel == null) return;
    var parentRect = _targetPanel.parent as RectTransform ?? _targetPanel;
    if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
          parentRect, eventData.position, eventData.pressEventCamera, out var currentParentLocal))
    {
      return;
    }

    var parentSize = new Vector2(
      parentRect.rect.width > 100f ? parentRect.rect.width : Screen.width,
      parentRect.rect.height > 100f ? parentRect.rect.height : Screen.height);
    var desiredPos = _dragStartAnchoredPos + (currentParentLocal - _dragStartPointerParentLocal);
    _targetPanel.anchoredPosition = PanelResizeMath.ClampAnchoredPositionToParent(
      desiredPos, _targetPanel.sizeDelta, parentSize);
  }
}
