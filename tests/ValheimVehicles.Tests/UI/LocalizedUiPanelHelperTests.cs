using System;
using System.IO;
using BepInEx.Configuration;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
public class LocalizedUiPanelHelperTests
{
  private UnityTestHarness _harness = null!;

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityUiHarnessModule());
  }

  [TearDown]
  public void TearDown()
  {
    _harness.Dispose();
  }

  [Test]
  public void ResolveText_ReturnsLocalizedWhenNonEmpty_AndFallbackWhenBlank()
  {
    Assert.That(LogisticsUIPanel.ResolveText("Localized", "Fallback"), Is.EqualTo("Localized"));
    Assert.That(LogisticsUIPanel.ResolveText("   ", "Fallback"), Is.EqualTo("Fallback"));
    Assert.That(LogisticsUIPanel.ResolveText(null, "Fallback"), Is.EqualTo("Fallback"));

    Assert.That(HarnessConfiguratorPanel.ResolveText("Harness", "Fallback"), Is.EqualTo("Harness"));
    Assert.That(HarnessConfiguratorPanel.ResolveText("", "Fallback"), Is.EqualTo("Fallback"));

    Assert.That(WaterZoneEditorPanel.ResolveText("Water", "Fallback"), Is.EqualTo("Water"));
    Assert.That(WaterZoneEditorPanel.ResolveText(null, "Fallback"), Is.EqualTo("Fallback"));

    Assert.That(LogisticsItemPickerWidget.ResolveText("Picker", "Fallback"), Is.EqualTo("Picker"));
    Assert.That(LogisticsItemPickerWidget.ResolveText(" ", "Fallback"), Is.EqualTo("Fallback"));

    Assert.That(PowerSettingsUIPanel.ResolveText("Power", "Fallback"), Is.EqualTo("Power"));
    Assert.That(PowerSettingsUIPanel.ResolveText(null, "Fallback"), Is.EqualTo("Fallback"));

    Assert.That(RailMapToggleButton.ResolveText("Rail", "Fallback"), Is.EqualTo("Rail"));
    Assert.That(RailMapToggleButton.ResolveText("", "Fallback"), Is.EqualTo("Fallback"));
  }

  [Test]
  public void LogisticsItemPickerWidget_PickerState_Reset_TrimsAndResetsFields()
  {
    var state = new LogisticsItemPickerWidget.PickerState
    {
      SelectedItemPrefab = "Wood",
      Quantity = 42,
      Reserve = 5,
      SearchQuery = "wood",
      ShowAllInventoryItems = true
    };

    state.Reset("  Iron  ", quantity: 20, reserve: 3);

    Assert.That(state.SelectedItemPrefab, Is.EqualTo("Iron"));
    Assert.That(state.Quantity, Is.EqualTo(20));
    Assert.That(state.Reserve, Is.EqualTo(3));
    Assert.That(state.SearchQuery, Is.EqualTo(string.Empty));
    Assert.That(state.ShowAllInventoryItems, Is.False);

    state.Reset(null);
    Assert.That(state.SelectedItemPrefab, Is.EqualTo(string.Empty));
    Assert.That(state.Quantity, Is.EqualTo(10));
    Assert.That(state.Reserve, Is.EqualTo(0));
  }

  [Test]
  public void WaterZoneEditorPanel_InstanceAndHide_SafeWhenNotOpen()
  {
    Assert.That(WaterZoneEditorPanel.Instance, Is.Not.Null);
    Assert.That(WaterZoneEditorPanel.IsOpen, Is.False);
    Assert.DoesNotThrow(WaterZoneEditorPanel.Hide);
  }

  [Test]
  public void PowerSettingsUIPanel_CanBeInstantiatedOnGameObject()
  {
    var go = new GameObject("PowerSettingsUIPanel_Test");
    var panel = go.AddComponent<PowerSettingsUIPanel>();
    Assert.That(panel, Is.Not.Null);
    Assert.That(PowerSettingsUIPanel.Instance, Is.Null);
  }

  [Test]
  public void LogisticsItemPickerWidget_EnsureCatalogBuilt_IsSafeWhenObjectDbMissing()
  {
    Assert.DoesNotThrow(LogisticsItemPickerWidget.EnsureCatalogBuilt);
  }

  [Test]
  public void RailMapToggleButton_GetButtonLabelAndLifecycle_WorkSafelyWithoutConfig()
  {
    Assert.That(RailMapToggleButton.GetButtonLabel(true), Is.Not.Empty);
    Assert.That(RailMapToggleButton.GetButtonLabel(false), Is.Not.Empty);

    var previousEntry = RailConfig.ShowRoutesOnMap;
    RailConfig.ShowRoutesOnMap = null!;
    try
    {
      var go = new GameObject("RailMapToggleButton_Test");
      var toggle = go.AddComponent<RailMapToggleButton>();

      Assert.DoesNotThrow(() =>
      {
        toggle.Initialize(null, null);
        toggle.OnToggleClicked();
        toggle.HandleConfigChanged(this, EventArgs.Empty);
        toggle.RefreshVisual();
        toggle.OnDestroy();
      });
    }
    finally
    {
      RailConfig.ShowRoutesOnMap = previousEntry;
    }
  }

  [Test]
  public void RailMapToggleButton_InitializeClickConfigChangeAndDestroy_UpdatesLabelAndButtonColors()
  {
    var previousEntry = RailConfig.ShowRoutesOnMap;
    var tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_rail_toggle_test_{Guid.NewGuid():N}.cfg");
    try
    {
      var configFile = new ConfigFile(tempConfigPath, false) { SaveOnConfigSet = false };
      RailConfig.ShowRoutesOnMap = configFile.Bind("Rail", "ShowRoutesOnMap", false, "Test toggle");

      var btnGo = new GameObject("RailMapToggleButton_Full", typeof(RectTransform), typeof(Button));
      var button = btnGo.GetComponent<Button>();
      var labelGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
      labelGo.transform.SetParent(btnGo.transform, false);
      var label = labelGo.GetComponent<Text>();
      var toggle = btnGo.AddComponent<RailMapToggleButton>();

      var expectedOffNormal = new Color(0.22f, 0.22f, 0.24f, 0.92f);
      var expectedOffHighlight = new Color(0.32f, 0.32f, 0.36f, 1f);
      var expectedOnNormal = new Color(0.24f, 0.48f, 0.30f, 1f);
      var expectedOnHighlight = new Color(0.30f, 0.58f, 0.38f, 1f);

      toggle.Initialize(button, label);
      Assert.That(label.text, Is.EqualTo(RailMapToggleButton.GetButtonLabel(false)));
      Assert.That(button.colors.normalColor, Is.EqualTo(expectedOffNormal));
      Assert.That(button.colors.highlightedColor, Is.EqualTo(expectedOffHighlight));

      // Clicking the button toggles config ON and updates visuals
      button.onClick.Invoke();
      Assert.That(RailConfig.ShowRoutesOnMap.Value, Is.True);
      Assert.That(label.text, Is.EqualTo(RailMapToggleButton.GetButtonLabel(true)));
      Assert.That(button.colors.normalColor, Is.EqualTo(expectedOnNormal));
      Assert.That(button.colors.highlightedColor, Is.EqualTo(expectedOnHighlight));

      // External config change triggers HandleConfigChanged and reverts visuals OFF
      RailConfig.ShowRoutesOnMap.Value = false;
      Assert.That(label.text, Is.EqualTo(RailMapToggleButton.GetButtonLabel(false)));
      Assert.That(button.colors.normalColor, Is.EqualTo(expectedOffNormal));
      Assert.That(button.colors.highlightedColor, Is.EqualTo(expectedOffHighlight));

      // OnDestroy unsubscribes button click and config events
      toggle.OnDestroy();
      button.onClick.Invoke();
      Assert.That(RailConfig.ShowRoutesOnMap.Value, Is.False);

      RailConfig.ShowRoutesOnMap.Value = true;
      Assert.That(label.text, Is.EqualTo(RailMapToggleButton.GetButtonLabel(false)));
    }
    finally
    {
      RailConfig.ShowRoutesOnMap = previousEntry;
      if (File.Exists(tempConfigPath))
      {
        try { File.Delete(tempConfigPath); } catch { /* best-effort */ }
      }
    }
  }
}
