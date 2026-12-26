using System;
using System.Collections.Generic;
using UnityEngine;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{
  /// <summary>
  /// Pure-C# hit-testing for inline rich-text hyperlinks inside a Unity <c>Text</c> layout.
  /// </summary>
  public static class MarkdownInlineLinkHitTester
  {
    private const float VerticalTolerancePx = 4f;

    public static MarkdownInlineLinkSpan? FindClickedLink(
      Vector2 localPoint,
      IList<UILineInfo>? lines,
      IList<UICharInfo>? characters,
      float pixelsPerUnit,
      IReadOnlyList<MarkdownInlineLinkSpan>? spans)
    {
      if (lines == null || lines.Count == 0 ||
          characters == null || characters.Count == 0 ||
          spans == null || spans.Count == 0)
      {
        return null;
      }

      var ppu = pixelsPerUnit > 0.001f ? pixelsPerUnit : 1f;
      var px = localPoint.x * ppu;
      var py = localPoint.y * ppu;

      var lineIndex = FindLineIndex(py, lines);
      if (lineIndex < 0)
      {
        return null;
      }

      var lineStart = lines[lineIndex].startCharIdx;
      var lineEnd = lineIndex + 1 < lines.Count ? lines[lineIndex + 1].startCharIdx : characters.Count;
      if (lineEnd > characters.Count)
      {
        lineEnd = characters.Count;
      }

      var clickedChar = -1;
      for (var i = lineStart; i < lineEnd; i++)
      {
        var ch = characters[i];
        if (ch.charWidth <= 0f)
        {
          continue;
        }

        var left = ch.cursorPos.x;
        var right = left + ch.charWidth;
        if (px >= left && px <= right)
        {
          clickedChar = i;
          break;
        }
      }

      if (clickedChar < 0)
      {
        return null;
      }

      for (var i = 0; i < spans.Count; i++)
      {
        var span = spans[i];
        if (clickedChar >= span.StartIndex && clickedChar < span.EndIndex)
        {
          return span;
        }
      }

      return null;
    }

    private static int FindLineIndex(float py, IList<UILineInfo> lines)
    {
      for (var i = 0; i < lines.Count; i++)
      {
        var line = lines[i];
        var top = line.topY + VerticalTolerancePx;
        var bottom = line.topY - line.height - VerticalTolerancePx;
        if (py <= top && py >= bottom)
        {
          return i;
        }
      }

      return -1;
    }
  }
}
