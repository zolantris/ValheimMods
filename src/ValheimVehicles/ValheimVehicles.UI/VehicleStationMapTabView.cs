using System;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.UI;

/// <summary>
/// Renders the Vehicle Station "Map" tab:
/// - Local player World Map pin toggles (Rail Pylons/Routes, Vehicle Stations, Live Rail Vehicles)
/// - Quick-launch button for the Interactive Network Map overlay
/// </summary>
public static class VehicleStationMapTabView
{
  internal static string ResolveText(string? localized, string fallback)
  {
    return string.IsNullOrWhiteSpace(localized) ? fallback : localized!;
  }

  internal static string FormatToggleState(bool isOn)
  {
    return isOn
      ? ResolveText(ModTranslations.StationMap_Shown, "Shown")
      : ResolveText(ModTranslations.StationMap_Hidden, "Hidden");
  }

  internal static string FormatPylonsStatus(bool isOn)
  {
    return string.Format(
      ResolveText(ModTranslations.StationMap_StatusPylons, "World map rail pylons: {0}"),
      FormatToggleState(isOn));
  }

  internal static string FormatStationsStatus(bool isOn)
  {
    return string.Format(
      ResolveText(ModTranslations.StationMap_StatusStations, "World map vehicle stations: {0}"),
      FormatToggleState(isOn));
  }

  internal static string FormatRailVehiclesStatus(bool isOn)
  {
    return string.Format(
      ResolveText(ModTranslations.StationMap_StatusRailVehicles, "World map rail vehicles: {0}"),
      FormatToggleState(isOn));
  }

  internal static string FormatOpenInteractiveMapLabel(string stationName)
  {
    return string.Format(
      ResolveText(ModTranslations.StationMap_OpenInteractiveMap, "Open Interactive Network Map ({0})"),
      stationName);
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager.Instance runtime UI layout glue.")]
  public static void Build(
    Transform contentRoot,
    VehicleStationData station,
    Action requestRebuild,
    Action<string> setStatus,
    Action openInteractiveMap)
  {
    if (contentRoot == null || station == null) return;

    CreateText(
      contentRoot,
      ResolveText(ModTranslations.StationMap_WorldMapSettingsTitle, "World Map Display Settings (Local Player)"),
      15,
      new Color(1f, 0.85f, 0.45f));
    CreateText(
      contentRoot,
      ResolveText(ModTranslations.StationMap_WorldMapSettingsDesc, "These toggles only affect your local Valheim world map and update immediately."),
      13,
      new Color(0.78f, 0.82f, 0.88f));

    var showPylons = RailConfig.ShowRoutesOnMap?.Value ?? false;
    CreateToggleRow(
      contentRoot,
      ResolveText(ModTranslations.StationMap_TogglePylonsLabel, "Rail Pylon Towers & Routes"),
      showPylons,
      () =>
      {
        if (RailConfig.ShowRoutesOnMap == null) return;
        RailConfig.ShowRoutesOnMap.Value = !RailConfig.ShowRoutesOnMap.Value;
        setStatus(FormatPylonsStatus(RailConfig.ShowRoutesOnMap.Value));
        requestRebuild();
      });

    var showStations = RailConfig.ShowStationsOnMap?.Value ?? true;
    CreateToggleRow(
      contentRoot,
      ResolveText(ModTranslations.StationMap_ToggleStationsLabel, "Vehicle Stations"),
      showStations,
      () =>
      {
        if (RailConfig.ShowStationsOnMap == null) return;
        RailConfig.ShowStationsOnMap.Value = !RailConfig.ShowStationsOnMap.Value;
        setStatus(FormatStationsStatus(RailConfig.ShowStationsOnMap.Value));
        requestRebuild();
      });

    var showCars = RailConfig.ShowRailCarsOnMap?.Value ?? true;
    CreateToggleRow(
      contentRoot,
      ResolveText(ModTranslations.StationMap_ToggleRailVehiclesLabel, "Live Rail Vehicles"),
      showCars,
      () =>
      {
        if (RailConfig.ShowRailCarsOnMap == null) return;
        RailConfig.ShowRailCarsOnMap.Value = !RailConfig.ShowRailCarsOnMap.Value;
        setStatus(FormatRailVehiclesStatus(RailConfig.ShowRailCarsOnMap.Value));
        requestRebuild();
      });

    CreateSpacer(contentRoot, 12f);
    CreateText(
      contentRoot,
      ResolveText(ModTranslations.StationMap_InteractiveMapTitle, "Interactive Network Map"),
      15,
      new Color(1f, 0.85f, 0.45f));
    CreateText(
      contentRoot,
      ResolveText(ModTranslations.StationMap_InteractiveMapDesc, "View all stations, routes, and pylon towers on a dedicated network map without cluttering the base world map."),
      13,
      new Color(0.78f, 0.82f, 0.88f));

    var actionRow = CreateHorizontalRow(contentRoot, RailUIPanelLogic.ButtonHeight + 4f);
    var openMapLabel = FormatOpenInteractiveMapLabel(station.Name);
    CreateButton(actionRow, openMapLabel, false, openInteractiveMap,
      RailUIPanelLogic.ComputeButtonWidth(openMapLabel));
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager.Instance runtime UI layout glue.")]
  private static void CreateToggleRow(Transform parent, string label, bool isOn, Action onToggle)
  {
    var row = CreateHorizontalRow(parent, RailUIPanelLogic.ButtonHeight + 2f);
    var labelGo = new GameObject("ToggleLabel", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
    labelGo.transform.SetParent(row, false);
    var txt = labelGo.GetComponent<Text>();
    txt.text = label;
    txt.font = GUIManager.Instance != null ? GUIManager.Instance.AveriaSerifBold : Resources.GetBuiltinResource<Font>("Arial.ttf");
    txt.fontSize = 14;
    txt.color = Color.white;
    txt.alignment = TextAnchor.MiddleLeft;
    var labelLe = labelGo.GetComponent<LayoutElement>();
    labelLe.flexibleWidth = 1f;
    labelLe.minHeight = 28f;

    var btn = CreateButton(row, FormatToggleState(isOn), isOn, onToggle, 92f);
    var btnLe = btn.GetComponent<LayoutElement>();
    if (btnLe != null)
    {
      btnLe.flexibleWidth = 0f;
      btnLe.preferredWidth = 120f;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager.Instance runtime UI layout glue.")]
  private static Transform CreateHorizontalRow(Transform parent, float height)
  {
    var go = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var hlg = go.GetComponent<HorizontalLayoutGroup>();
    hlg.spacing = 8f;
    hlg.childAlignment = TextAnchor.MiddleLeft;
    hlg.childForceExpandWidth = false;
    hlg.childForceExpandHeight = false;
    var le = go.GetComponent<LayoutElement>();
    le.minHeight = height;
    le.preferredHeight = height;
    return go.transform;
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager.Instance runtime UI layout glue.")]
  private static void CreateSpacer(Transform parent, float height)
  {
    var go = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var le = go.GetComponent<LayoutElement>();
    le.minHeight = height;
    le.preferredHeight = height;
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager.Instance runtime UI layout glue.")]
  private static void CreateText(Transform parent, string text, int fontSize, Color color)
  {
    var go = new GameObject("Label", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var txt = go.GetComponent<Text>();
    txt.text = text;
    txt.font = GUIManager.Instance != null ? GUIManager.Instance.AveriaSerifBold : Resources.GetBuiltinResource<Font>("Arial.ttf");
    txt.fontSize = fontSize;
    txt.color = color;
    txt.alignment = TextAnchor.MiddleLeft;
    var le = go.GetComponent<LayoutElement>();
    le.minHeight = fontSize + 8f;
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager.Instance runtime UI layout glue.")]
  private static Button CreateButton(
    Transform parent,
    string label,
    bool highlighted,
    Action onClick,
    float width)
  {
    var btnGo = GUIManager.Instance.CreateButton(
      label,
      parent,
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      Vector2.zero,
      width,
      RailUIPanelLogic.ButtonHeight);
    var le = btnGo.GetComponent<LayoutElement>() ?? btnGo.AddComponent<LayoutElement>();
    le.minWidth = width;
    le.preferredWidth = width;
    le.minHeight = RailUIPanelLogic.ButtonHeight;
    le.preferredHeight = RailUIPanelLogic.ButtonHeight;
    le.flexibleWidth = 0f;

    var txt = btnGo.GetComponentInChildren<Text>();
    if (txt != null) txt.fontSize = RailUIPanelLogic.ButtonFontSize;

    var btn = btnGo.GetComponent<Button>();
    if (btn != null)
    {
      if (highlighted)
      {
        var colors = btn.colors;
        colors.normalColor = new Color(0.24f, 0.48f, 0.30f, 1f);
        colors.highlightedColor = new Color(0.30f, 0.58f, 0.38f, 1f);
        btn.colors = colors;
      }
      btn.onClick.AddListener(() => onClick());
    }

    return btn!;
  }
}
