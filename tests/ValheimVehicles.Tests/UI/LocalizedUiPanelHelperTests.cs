using System;
using NUnit.Framework;
using NUnity;
using UnityEngine;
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
  public void RailMapToggleButton_GetButtonLabelAndLifecycle_WorkSafelyWithoutConfig()
  {
    Assert.That(RailMapToggleButton.GetButtonLabel(true), Is.Not.Empty);
    Assert.That(RailMapToggleButton.GetButtonLabel(false), Is.Not.Empty);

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
}
