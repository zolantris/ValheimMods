using System;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.SharedScripts.UI;
using Zolantris.ModUtils.Interfaces;
using VehicleRails.Integrations;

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
      ? ResolveText(RailTranslations.StationMap_Shown, "Shown")
      : ResolveText(RailTranslations.StationMap_Hidden, "Hidden");
  }

  internal static string FormatPylonsStatus(bool isOn)
  {
    return string.Format(
      ResolveText(RailTranslations.StationMap_StatusPylons, "World map rail pylons: {0}"),
      FormatToggleState(isOn));
  }

  internal static string FormatStationsStatus(bool isOn)
  {
    return string.Format(
      ResolveText(RailTranslations.StationMap_StatusStations, "World map vehicle stations: {0}"),
      FormatToggleState(isOn));
  }

  internal static string FormatRailVehiclesStatus(bool isOn)
  {
    return string.Format(
      ResolveText(RailTranslations.StationMap_StatusRailVehicles, "World map rail vehicles: {0}"),
      FormatToggleState(isOn));
  }

  internal static string FormatOpenInteractiveMapLabel(string stationName)
  {
    return string.Format(
      ResolveText(RailTranslations.StationMap_OpenInteractiveMap, "Open Interactive Network Map ({0})"),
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
      ResolveText(RailTranslations.StationMap_WorldMapSettingsTitle, "World Map Display Settings (Local Player)"),
      15,
      new Color(1f, 0.85f, 0.45f));
    CreateText(
      contentRoot,
      ResolveText(RailTranslations.StationMap_WorldMapSettingsDesc, "These toggles only affect your local Valheim world map and update immediately."),
      13,
      new Color(0.78f, 0.82f, 0.88f));

    var showPylons = RailServiceRegistry.Current.ShowRoutesOnMap;
    CreateToggleRow(
      contentRoot,
      ResolveText(RailTranslations.StationMap_TogglePylonsLabel, "Rail Pylon Towers & Routes"),
      showPylons,
      () =>
      {
        if (!RailServiceRegistry.IsRailSystemActive) return;
        RailServiceRegistry.Current.ShowRoutesOnMap = !RailServiceRegistry.Current.ShowRoutesOnMap;
        setStatus(FormatPylonsStatus(RailServiceRegistry.Current.ShowRoutesOnMap));
        requestRebuild();
      });

    var showStations = RailServiceRegistry.Current.ShowStationsOnMap;
    CreateToggleRow(
      contentRoot,
      ResolveText(RailTranslations.StationMap_ToggleStationsLabel, "Vehicle Stations"),
      showStations,
      () =>
      {
        if (!RailServiceRegistry.IsRailSystemActive) return;
        RailServiceRegistry.Current.ShowStationsOnMap = !RailServiceRegistry.Current.ShowStationsOnMap;
        setStatus(FormatStationsStatus(RailServiceRegistry.Current.ShowStationsOnMap));
        requestRebuild();
      });

    var showCars = RailServiceRegistry.Current.ShowRailCarsOnMap;
    CreateToggleRow(
      contentRoot,
      ResolveText(RailTranslations.StationMap_ToggleRailVehiclesLabel, "Live Rail Vehicles"),
      showCars,
      () =>
      {
        if (!RailServiceRegistry.IsRailSystemActive) return;
        RailServiceRegistry.Current.ShowRailCarsOnMap = !RailServiceRegistry.Current.ShowRailCarsOnMap;
        setStatus(FormatRailVehiclesStatus(RailServiceRegistry.Current.ShowRailCarsOnMap));
        requestRebuild();
      });

    CreateSpacer(contentRoot, 12f);
    CreateText(
      contentRoot,
      ResolveText(RailTranslations.StationMap_InteractiveMapTitle, "Interactive Network Map"),
      15,
      new Color(1f, 0.85f, 0.45f));
    CreateText(
      contentRoot,
      ResolveText(RailTranslations.StationMap_InteractiveMapDesc, "View all stations, routes, and pylon towers on a dedicated network map without cluttering the base world map."),
      13,
      new Color(0.78f, 0.82f, 0.88f));

    var actionRow = CreateHorizontalRow(contentRoot, VehicleGuiLayoutDefaults.ButtonHeight + 4f);
    var openMapLabel = FormatOpenInteractiveMapLabel(station.Name);
    CreateButton(actionRow, openMapLabel, false, openInteractiveMap,
      VehicleGuiLayoutDefaults.ComputeButtonWidth(openMapLabel));
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager.Instance runtime UI layout glue.")]
  private static void CreateToggleRow(Transform parent, string label, bool isOn, Action onToggle)
  {
    var row = CreateHorizontalRow(parent, VehicleGuiLayoutDefaults.ButtonHeight + 2f);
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
      VehicleGuiLayoutDefaults.ButtonHeight);
    var le = btnGo.GetComponent<LayoutElement>() ?? btnGo.AddComponent<LayoutElement>();
    le.minWidth = width;
    le.preferredWidth = width;
    le.minHeight = VehicleGuiLayoutDefaults.ButtonHeight;
    le.preferredHeight = VehicleGuiLayoutDefaults.ButtonHeight;
    le.flexibleWidth = 0f;

    var txt = btnGo.GetComponentInChildren<Text>();
    if (txt != null) txt.fontSize = VehicleGuiLayoutDefaults.ButtonFontSize;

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
