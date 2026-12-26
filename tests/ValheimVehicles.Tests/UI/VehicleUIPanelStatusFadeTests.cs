using System;
using System.Reflection;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.VehicleGui;
using ValheimVehicles.UI;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class VehicleUIPanelStatusFadeTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness().UseModule(new UnityUiHarnessModule());
    _harmony = new Harmony($"com.valheimvehicles.tests.uipanelstatusfade.{Guid.NewGuid():N}");

    var sendChildProp = AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange");
    if (sendChildProp != null)
      _harmony.Patch(sendChildProp, prefix: new HarmonyMethod(typeof(VehicleUIPanelStatusFadeTests), nameof(SkipMethod)));

    var crossFade = AccessTools.Method(typeof(Graphic), nameof(Graphic.CrossFadeColor),
      new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
    if (crossFade != null)
      _harmony.Patch(crossFade, prefix: new HarmonyMethod(typeof(VehicleUIPanelStatusFadeTests), nameof(SkipMethod)));

    PatchMethodIfExists(typeof(Graphic), "OnEnable");
    PatchMethodIfExists(typeof(Graphic), "OnDisable");
    PatchMethodIfExists(typeof(Graphic), "SetAllDirty");
    PatchMethodIfExists(typeof(Graphic), "SetLayoutDirty");
    PatchMethodIfExists(typeof(Graphic), "SetVerticesDirty");
    PatchMethodIfExists(typeof(Graphic), "SetMaterialDirty");
    PatchMethodIfExists(typeof(MaskableGraphic), "OnEnable");
    PatchMethodIfExists(typeof(MaskableGraphic), "OnDisable");
    PatchMethodIfExists(typeof(Text), "OnEnable");
    PatchMethodIfExists(typeof(Text), "OnDisable");
  }

  [TearDown]
  public void TearDown()
  {
    var instanceField = typeof(VehicleUIPanel).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);
    instanceField?.SetValue(null, null);

    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private void PatchMethodIfExists(Type type, string methodName)
  {
    var method = AccessTools.Method(type, methodName);
    if (method != null)
    {
      _harmony.Patch(method, prefix: new HarmonyMethod(typeof(VehicleUIPanelStatusFadeTests), nameof(SkipMethod)));
    }
  }

  private static bool SkipMethod() => false;

  private static (VehicleUIPanel panel, Text statusText) CreatePanelWithStatusText()
  {
    var go = new GameObject("TestVehicleUIPanel");
    var panel = go.AddComponent<VehicleUIPanel>();
    panel.IsConsoleVisibleProvider = () => false;
    panel.GetKeyDownProvider = _ => false;

    var textGo = new GameObject("StatusText", typeof(RectTransform), typeof(Text));
    textGo.transform.SetParent(go.transform, false);
    var statusText = textGo.GetComponent<Text>();

    var statusField = typeof(VehicleUIPanel).GetField("_statusText", BindingFlags.Instance | BindingFlags.NonPublic)!;
    statusField.SetValue(panel, statusText);

    return (panel, statusText);
  }

  private static void InvokeRefreshStatusBar(VehicleUIPanel panel)
  {
    var method = typeof(VehicleUIPanel).GetMethod("RefreshStatusBar", BindingFlags.Instance | BindingFlags.NonPublic)!;
    method.Invoke(panel, null);
  }

  [Test]
  public void Update_WhenPanelClosed_DoesNotAdvanceOrClearStatus()
  {
    var (panel, statusText) = CreatePanelWithStatusText();
    panel.State.SetSavedStatus("opened https://example.com");
    InvokeRefreshStatusBar(panel);

    _unity.StepUpdate(10f);

    Assert.That(panel.State.IsOpen, Is.False);
    Assert.That(panel.State.StatusMessage, Is.Not.Empty);
    Assert.That(panel.State.StatusAlpha, Is.EqualTo(1f));
    Assert.That(statusText.color.a, Is.EqualTo(1f).Within(1e-4f));
  }

  [Test]
  public void Update_FadesAndClearsSavedStatusOverTime()
  {
    var (panel, statusText) = CreatePanelWithStatusText();
    panel.State.Open(VehicleGuiTab.ModInfo);
    panel.State.SetSavedStatus("opened https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md");
    InvokeRefreshStatusBar(panel);

#if DEBUG
    Assert.That(statusText.text, Does.StartWith("Saved (opened https://github.com/zolantris/ValheimMods"));
#else
    Assert.That(statusText.text, Is.EqualTo("Saved"));
#endif
    Assert.That(statusText.color.r, Is.EqualTo(VehicleGuiWidgets.SuccessColor.r).Within(1e-4f));
    Assert.That(statusText.color.g, Is.EqualTo(VehicleGuiWidgets.SuccessColor.g).Within(1e-4f));
    Assert.That(statusText.color.b, Is.EqualTo(VehicleGuiWidgets.SuccessColor.b).Within(1e-4f));
    Assert.That(statusText.color.a, Is.EqualTo(1f).Within(1e-4f));

    // Hold phase: 3.5s elapsed -> still solid.
    _unity.StepUpdate(3.5f);
    Assert.That(statusText.text, Is.Not.Empty);
    Assert.That(statusText.color.a, Is.EqualTo(1f).Within(1e-4f));

    // Fade phase: 4.5s total -> half faded.
    _unity.StepUpdate(1.0f);
    Assert.That(statusText.text, Is.Not.Empty);
    Assert.That(statusText.color.a, Is.EqualTo(0.5f).Within(1e-4f));

    // Past total: 5.1s total -> cleared.
    _unity.StepUpdate(0.6f);
    Assert.That(statusText.text, Is.Empty);
    Assert.That(statusText.color.a, Is.EqualTo(0f).Within(1e-4f));
    Assert.That(panel.State.StatusMessage, Is.Empty);
  }

  [Test]
  public void Update_ErrorStatusUsesErrorColorAndLongerHold()
  {
    var (panel, statusText) = CreatePanelWithStatusText();
    panel.State.Open(VehicleGuiTab.Debugger);
    panel.State.SetErrorStatus("Target missing");
    InvokeRefreshStatusBar(panel);

    Assert.That(statusText.text, Is.EqualTo("Error: Target missing"));
    Assert.That(statusText.color.r, Is.EqualTo(VehicleGuiWidgets.ErrorColor.r).Within(1e-4f));
    Assert.That(statusText.color.g, Is.EqualTo(VehicleGuiWidgets.ErrorColor.g).Within(1e-4f));
    Assert.That(statusText.color.b, Is.EqualTo(VehicleGuiWidgets.ErrorColor.b).Within(1e-4f));
    Assert.That(statusText.color.a, Is.EqualTo(1f).Within(1e-4f));

    // Still solid past saved status duration (5s).
    _unity.StepUpdate(5.5f);
    Assert.That(statusText.text, Is.EqualTo("Error: Target missing"));
    Assert.That(statusText.color.a, Is.EqualTo(1f).Within(1e-4f));

    // Fade at 7.5s total.
    _unity.StepUpdate(2.0f);
    Assert.That(statusText.color.a, Is.EqualTo(0.5f).Within(1e-4f));

    // Cleared past 8s total.
    _unity.StepUpdate(0.6f);
    Assert.That(statusText.text, Is.Empty);
    Assert.That(statusText.color.a, Is.EqualTo(0f).Within(1e-4f));
  }

  [Test]
  public void RefreshStatusBar_WithNullStatusText_DoesNotThrow()
  {
    var go = new GameObject("NullStatusPanel");
    var panel = go.AddComponent<VehicleUIPanel>();
    panel.State.SetSavedStatus("test");

    Assert.DoesNotThrow(() => InvokeRefreshStatusBar(panel));
  }

  [Test]
  public void Update_HandlesAsyncRebuildFlagAndEscapeCloseWithConsoleGuard()
  {
    var (panel, _) = CreatePanelWithStatusText();
    var needsRebuildField = typeof(VehicleUIPanel).GetField("_needsRebuildFromAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

    panel.State.Open(VehicleGuiTab.Snapshots);
    panel.State.AllowEscapeToClose = true;
    panel.State.MarkInteracted();
    needsRebuildField.SetValue(panel, true);

    // Console visible blocks Escape close while still clearing async rebuild flag.
    panel.IsConsoleVisibleProvider = () => true;
    panel.GetKeyDownProvider = key => key == KeyCode.Escape;
    _unity.StepUpdate(0.1f);

    Assert.That((bool)needsRebuildField.GetValue(panel)!, Is.False);
    Assert.That(panel.State.IsOpen, Is.True);

    // Console hidden allows Escape to close the panel.
    panel.IsConsoleVisibleProvider = () => false;
    _unity.StepUpdate(0.1f);

    Assert.That(panel.State.IsOpen, Is.False);
  }

  [Test]
  public void BinaryHelpers_CoverAllStatusColorsSortLabelsAndCycling()
  {
    Assert.That(VehicleUIPanel.GetBinaryStatusColor(BinaryVersionStatus.Ok), Is.EqualTo(VehicleGuiWidgets.SuccessColor));
    Assert.That(VehicleUIPanel.GetBinaryStatusColor(BinaryVersionStatus.Outdated), Is.EqualTo(new Color(0.95f, 0.78f, 0.25f, 1f)));
    Assert.That(VehicleUIPanel.GetBinaryStatusColor(BinaryVersionStatus.NotInstalled), Is.EqualTo(new Color(0.72f, 0.72f, 0.72f, 1f)));
    Assert.That(VehicleUIPanel.GetBinaryStatusColor(BinaryVersionStatus.Missing), Is.EqualTo(VehicleGuiWidgets.ErrorColor));

    Assert.That(VehicleUIPanel.GetBinarySortLabel(BinarySortField.Tree), Is.EqualTo(ModTranslations.BinaryUI_SortTree));
    Assert.That(VehicleUIPanel.GetBinarySortLabel(BinarySortField.Name), Is.EqualTo(ModTranslations.BinaryUI_SortName));
    Assert.That(VehicleUIPanel.GetBinarySortLabel(BinarySortField.Requirement), Is.EqualTo(ModTranslations.BinaryUI_SortRequirement));
    Assert.That(VehicleUIPanel.GetBinarySortLabel(BinarySortField.Version), Is.EqualTo(ModTranslations.BinaryUI_SortVersion));
    Assert.That(VehicleUIPanel.GetBinarySortLabel(BinarySortField.Status), Is.EqualTo(ModTranslations.BinaryUI_SortStatus));
    Assert.That(VehicleUIPanel.GetBinarySortLabel((BinarySortField)999), Is.EqualTo(ModTranslations.BinaryUI_SortTree));

    Assert.That(VehicleUIPanel.GetNextBinarySortField(BinarySortField.Tree), Is.EqualTo(BinarySortField.Name));
    Assert.That(VehicleUIPanel.GetNextBinarySortField(BinarySortField.Name), Is.EqualTo(BinarySortField.Requirement));
    Assert.That(VehicleUIPanel.GetNextBinarySortField(BinarySortField.Requirement), Is.EqualTo(BinarySortField.Version));
    Assert.That(VehicleUIPanel.GetNextBinarySortField(BinarySortField.Version), Is.EqualTo(BinarySortField.Status));
    Assert.That(VehicleUIPanel.GetNextBinarySortField(BinarySortField.Status), Is.EqualTo(BinarySortField.Tree));
    Assert.That(VehicleUIPanel.GetNextBinarySortField((BinarySortField)999), Is.EqualTo(BinarySortField.Tree));
  }
}
