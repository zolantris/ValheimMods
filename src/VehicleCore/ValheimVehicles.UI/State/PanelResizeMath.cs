using UnityEngine;

namespace ValheimVehicles.UI.State;

/// <summary>
/// Pure C# resize calculation for bottom-right corner drag handles on uGUI panels.
/// </summary>
public static class PanelResizeMath
{
  public static Vector2 ComputeClampedSize(
    Vector2 startSize,
    Vector2 localPointerDelta,
    Vector2 minSize,
    Vector2 maxSize)
  {
    var safeMinX = IsFinite(minSize.x) ? Mathf.Max(100f, minSize.x) : 400f;
    var safeMinY = IsFinite(minSize.y) ? Mathf.Max(100f, minSize.y) : 300f;
    var safeMaxX = IsFinite(maxSize.x) ? Mathf.Max(safeMinX, maxSize.x) : Mathf.Max(safeMinX, 1800f);
    var safeMaxY = IsFinite(maxSize.y) ? Mathf.Max(safeMinY, maxSize.y) : Mathf.Max(safeMinY, 1080f);

    var dx = IsFinite(localPointerDelta.x) ? localPointerDelta.x : 0f;
    var dy = IsFinite(localPointerDelta.y) ? localPointerDelta.y : 0f;

    var baseW = IsFinite(startSize.x) ? startSize.x : safeMinX;
    var baseH = IsFinite(startSize.y) ? startSize.y : safeMinY;

    // Bottom-right corner: +X widens, -Y (dragging downward) increases height.
    var targetW = Mathf.Clamp(baseW + dx, safeMinX, safeMaxX);
    var targetH = Mathf.Clamp(baseH - dy, safeMinY, safeMaxY);
    return new Vector2(targetW, targetH);
  }

  /// <summary>
  /// Clamps a center-anchored panel's anchoredPosition so none of its four edges
  /// can be dragged or expanded off-screen.
  /// </summary>
  public static Vector2 ClampAnchoredPositionToParent(
    Vector2 anchoredPos,
    Vector2 panelSize,
    Vector2 parentSize,
    float margin = 8f)
  {
    var safeParentW = IsFinite(parentSize.x) && parentSize.x > 0f ? parentSize.x : 1920f;
    var safeParentH = IsFinite(parentSize.y) && parentSize.y > 0f ? parentSize.y : 1080f;
    var safePanelW = IsFinite(panelSize.x) && panelSize.x > 0f ? panelSize.x : 0f;
    var safePanelH = IsFinite(panelSize.y) && panelSize.y > 0f ? panelSize.y : 0f;
    var safeMargin = IsFinite(margin) && margin >= 0f ? margin : 0f;

    var maxOffsetX = Mathf.Max(0f, (safeParentW - safePanelW) * 0.5f - safeMargin);
    var maxOffsetY = Mathf.Max(0f, (safeParentH - safePanelH) * 0.5f - safeMargin);

    var x = IsFinite(anchoredPos.x) ? Mathf.Clamp(anchoredPos.x, -maxOffsetX, maxOffsetX) : 0f;
    var y = IsFinite(anchoredPos.y) ? Mathf.Clamp(anchoredPos.y, -maxOffsetY, maxOffsetY) : 0f;
    return new Vector2(x, y);
  }

  public static Vector2 ClampPanelAnchoredPosition(
    Vector2 anchoredPosition,
    Vector2 rectSize,
    Vector2 sizeDelta,
    Vector2 parentRectSize,
    float fallbackPanelWidth = 980f,
    float fallbackPanelHeight = 760f,
    float fallbackParentWidth = 1920f,
    float fallbackParentHeight = 1080f,
    float margin = 8f)
  {
    var effectivePanelSize = new Vector2(
      IsPositiveFinite(rectSize.x) ? rectSize.x : (IsPositiveFinite(sizeDelta.x) ? sizeDelta.x : fallbackPanelWidth),
      IsPositiveFinite(rectSize.y) ? rectSize.y : (IsPositiveFinite(sizeDelta.y) ? sizeDelta.y : fallbackPanelHeight));

    var effectiveParentSize = new Vector2(
      IsPositiveFinite(parentRectSize.x) ? parentRectSize.x : fallbackParentWidth,
      IsPositiveFinite(parentRectSize.y) ? parentRectSize.y : fallbackParentHeight);

    return ClampAnchoredPositionToParent(
      anchoredPosition,
      effectivePanelSize,
      effectiveParentSize,
      margin);
  }

  private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
  private static bool IsPositiveFinite(float v) => IsFinite(v) && v > 0f;
}
