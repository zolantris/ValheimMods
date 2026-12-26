using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ValheimVehicles.Services;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.SharedScripts.VehicleGui
{
  /// <summary>
  /// Handles pointer clicks on inline rich-text hyperlinks embedded inside a Unity <see cref="Text"/> widget.
  /// </summary>
  public sealed class MarkdownInlineLinkHandler : MonoBehaviour, IPointerClickHandler
  {
    private Text? _text;
    private IReadOnlyList<MarkdownInlineLinkSpan>? _spans;
    private Action<string>? _openUrl;
    private Action<string>? _openSubReadme;

    internal Func<RectTransform, Vector2, Camera?, (bool Ok, Vector2 LocalPoint)> ScreenToLocal = DefaultScreenToLocal;
    internal Func<Text, (IList<UILineInfo>? Lines, IList<UICharInfo>? Characters, float PixelsPerUnit)> LayoutDataProvider = DefaultLayoutDataProvider;

    public void Configure(
      Text text,
      IReadOnlyList<MarkdownInlineLinkSpan> spans,
      Action<string> openUrl,
      Action<string> openSubReadme)
    {
      _text = text;
      _spans = spans;
      _openUrl = openUrl;
      _openSubReadme = openSubReadme;
    }

    public void OnPointerClick(PointerEventData? eventData)
    {
      if (eventData == null || _text == null || _spans == null || _spans.Count == 0)
      {
        return;
      }

      var rectTransform = _text.rectTransform;
      if (rectTransform == null)
      {
        return;
      }

      var mapped = ScreenToLocal(rectTransform, eventData.position, eventData.pressEventCamera);
      if (!mapped.Ok)
      {
        return;
      }

      var data = LayoutDataProvider(_text);
      var clicked = MarkdownInlineLinkHitTester.FindClickedLink(
        mapped.LocalPoint,
        data.Lines,
        data.Characters,
        data.PixelsPerUnit,
        _spans);

      if (clicked == null)
      {
        return;
      }

      InvokeLink(clicked);
    }

    private static (bool Ok, Vector2 LocalPoint) DefaultScreenToLocal(
      RectTransform rectTransform,
      Vector2 screenPos,
      Camera? cam)
    {
      var ok = RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screenPos, cam, out var local);
      return (ok, local);
    }

    private static (IList<UILineInfo>? Lines, IList<UICharInfo>? Characters, float PixelsPerUnit) DefaultLayoutDataProvider(Text text)
    {
      var gen = text.cachedTextGenerator;
      return gen == null
        ? (null, null, 1f)
        : (gen.lines, gen.characters, text.pixelsPerUnit);
    }

    public void InvokeLink(MarkdownInlineLinkSpan? span)
    {
      if (span == null || string.IsNullOrWhiteSpace(span.Url))
      {
        return;
      }

      if (span.LinkAction == MarkdownLinkAction.OpenSubReadme)
      {
        _openSubReadme?.Invoke(span.Url);
      }
      else
      {
        _openUrl?.Invoke(span.Url);
      }
    }
  }
}
