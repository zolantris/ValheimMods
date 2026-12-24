using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.UI;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class VehicleGuiListComponentTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  private static Jotunn.Managers.GUIManager? _mockGuiManager;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityUiHarnessModule());
    _mockGuiManager = null;
    _harmony = new Harmony($"com.valheimvehicles.tests.guilist.{Guid.NewGuid():N}");
    var sendChildProp = AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange");
    if (sendChildProp != null)
    {
      _harmony.Patch(sendChildProp, prefix: new HarmonyMethod(typeof(VehicleGuiListComponentTests), nameof(SkipMethod)));
    }
    var crossFade = AccessTools.Method(typeof(Graphic), nameof(Graphic.CrossFadeColor), new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
    if (crossFade != null)
    {
      _harmony.Patch(crossFade, prefix: new HarmonyMethod(typeof(VehicleGuiListComponentTests), nameof(SkipMethod)));
    }
    var guiManagerGetInstance = AccessTools.PropertyGetter(typeof(Jotunn.Managers.GUIManager), nameof(Jotunn.Managers.GUIManager.Instance));
    if (guiManagerGetInstance != null)
    {
      _harmony.Patch(guiManagerGetInstance, prefix: new HarmonyMethod(typeof(VehicleGuiListComponentTests), nameof(ReturnMockGuiManager)));
    }
    var createButton = AccessTools.Method(
      typeof(Jotunn.Managers.GUIManager),
      nameof(Jotunn.Managers.GUIManager.CreateButton),
      new[] { typeof(string), typeof(Transform), typeof(Vector2), typeof(Vector2), typeof(Vector2), typeof(float), typeof(float) });
    if (createButton != null)
    {
      _harmony.Patch(createButton, prefix: new HarmonyMethod(typeof(VehicleGuiListComponentTests), nameof(MockCreateButton)));
    }
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private static bool SkipMethod() => false;
  private static bool ReturnMockGuiManager(ref Jotunn.Managers.GUIManager? __result)
  {
    __result = _mockGuiManager;
    return false;
  }

  private static bool MockCreateButton(string text, Transform parent, ref GameObject __result)
  {
    var go = new GameObject("JotunnButton", typeof(RectTransform), typeof(Image), typeof(Button));
    go.transform.SetParent(parent, false);
    var labelGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
    labelGo.transform.SetParent(go.transform, false);
    labelGo.GetComponent<Text>().text = text;
    __result = go;
    return false;
  }

  private static IEnumerable<CodeInstruction> StripVoidBody(IEnumerable<CodeInstruction> instructions)
  {
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static readonly List<object> RetainedInputEvents = new();

  private static void SuppressInputFieldEventFinalize(InputField input)
  {
    foreach (var field in typeof(InputField).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
    {
      if (field.FieldType.FullName == "UnityEngine.Event")
      {
        var ev = field.GetValue(input);
        if (ev != null)
        {
          GC.SuppressFinalize(ev);
          RetainedInputEvents.Add(ev);
        }
      }
    }
  }

  [Test]
  public void CreateListControls_LocksRowAndControlHeights_SoInputsDoNotStretchVertically_Regression()
  {
    var parent = new GameObject("RightColumn", typeof(RectTransform), typeof(VerticalLayoutGroup));
    var state = new GuiListState(sortAscending: true);
    var rebuildCount = 0;

    var search = VehicleGuiListComponent.CreateListControls(
      parent.transform,
      state,
      "Sort: Distance",
      "Search swivels...",
      () => rebuildCount++);
    SuppressInputFieldEventFinalize(search);

    var rowTransform = search.transform.parent;
    Assert.That(rowTransform != null, Is.True);

    var rowLayout = rowTransform!.GetComponent<HorizontalLayoutGroup>();
    var rowElement = rowTransform.GetComponent<LayoutElement>();
    Assert.That(rowLayout.childForceExpandHeight, Is.False);
    Assert.That(rowLayout.childForceExpandWidth, Is.False);
    Assert.That(rowElement.minHeight, Is.EqualTo(38f));
    Assert.That(rowElement.preferredHeight, Is.EqualTo(38f));
    Assert.That(rowElement.flexibleHeight, Is.EqualTo(0f));

    var searchElement = search.GetComponent<LayoutElement>();
    Assert.That(searchElement.minHeight, Is.EqualTo(38f));
    Assert.That(searchElement.preferredHeight, Is.EqualTo(38f));
    Assert.That(searchElement.flexibleHeight, Is.EqualTo(0f));

    var sortButton = rowTransform.GetComponentInChildren<Button>(true);
    Assert.That(sortButton != null, Is.True);
    var buttonElement = sortButton!.GetComponent<LayoutElement>();
    Assert.That(buttonElement.minHeight, Is.EqualTo(36f));
    Assert.That(buttonElement.preferredHeight, Is.EqualTo(36f));
    Assert.That(buttonElement.flexibleHeight, Is.EqualTo(0f));
    Assert.That(buttonElement.flexibleWidth, Is.EqualTo(0f));

    // Clicking sort toggles direction and requests rebuild
    sortButton.onClick.Invoke();
    Assert.That(state.SortAscending, Is.False);
    Assert.That(rebuildCount, Is.EqualTo(1));

    // Search input updates state and requests rebuild
    search.onValueChanged.Invoke("swivel");
    Assert.That(state.SearchQuery, Is.EqualTo("swivel"));
    Assert.That(rebuildCount, Is.EqualTo(2));

    // Spacer attaches flexibleWidth = 1
    VehicleGuiListComponent.AddActionSpacer(rowTransform);
    var spacer = rowTransform.Find("ActionSpacer");
    Assert.That(spacer != null, Is.True);
    Assert.That(spacer!.GetComponent<LayoutElement>().flexibleWidth, Is.EqualTo(1f));
  }

  [Test]
  public void CreateListControls_UsesJotunnGuiManagerButton_WhenInstanceAvailable()
  {
    _mockGuiManager = (Jotunn.Managers.GUIManager)RuntimeHelpers.GetUninitializedObject(typeof(Jotunn.Managers.GUIManager));
    var parent = new GameObject("RightColumn", typeof(RectTransform), typeof(VerticalLayoutGroup));
    var state = new GuiListState(sortAscending: false);
    var rebuildCount = 0;

    var search = VehicleGuiListComponent.CreateListControls(
      parent.transform,
      state,
      "Sort: Name",
      "Search...",
      () => rebuildCount++);
    SuppressInputFieldEventFinalize(search);

    var rowTransform = search.transform.parent;
    Assert.That(rowTransform != null, Is.True);

    var sortButton = rowTransform!.GetComponentInChildren<Button>(true);
    Assert.That(sortButton != null, Is.True);
    Assert.That(sortButton!.gameObject.name, Is.EqualTo("JotunnButton"));

    var buttonText = sortButton.GetComponentInChildren<Text>(true);
    Assert.That(buttonText != null, Is.True);
    Assert.That(buttonText!.fontSize, Is.EqualTo(20));
    Assert.That(buttonText.color, Is.EqualTo(Color.white));

    sortButton.onClick.Invoke();
    Assert.That(state.SortAscending, Is.True);
    Assert.That(rebuildCount, Is.EqualTo(1));
  }

  [Test]
  public void CreateListControls_CreatesClickableSortFieldButton_WhenCallbackProvided()
  {
    var parent = new GameObject("RightColumn", typeof(RectTransform), typeof(VerticalLayoutGroup));
    var state = new GuiListState(sortAscending: false);
    var rebuildCount = 0;
    var sortFieldClicks = 0;

    var search = VehicleGuiListComponent.CreateListControls(
      parent.transform,
      state,
      "Sort: Date",
      "Search snapshot name or source...",
      () => rebuildCount++,
      () => sortFieldClicks++);
    SuppressInputFieldEventFinalize(search);

    var rowTransform = search.transform.parent;
    Assert.That(rowTransform != null, Is.True);

    var buttons = rowTransform!.GetComponentsInChildren<Button>(true);
    Assert.That(buttons.Length, Is.EqualTo(2));

    var sortFieldButton = buttons[0];
    Assert.That(sortFieldButton.gameObject.name, Is.EqualTo("SortFieldButton"));
    var fieldLayout = sortFieldButton.GetComponent<LayoutElement>();
    Assert.That(fieldLayout.minWidth, Is.EqualTo(110f));
    Assert.That(fieldLayout.preferredWidth, Is.EqualTo(120f));
    Assert.That(fieldLayout.minHeight, Is.EqualTo(36f));
    Assert.That(fieldLayout.preferredHeight, Is.EqualTo(36f));
    Assert.That(sortFieldButton.GetComponentInChildren<Text>(true).text, Is.EqualTo("Sort: Date"));

    sortFieldButton.onClick.Invoke();
    Assert.That(sortFieldClicks, Is.EqualTo(1));
    Assert.That(rebuildCount, Is.EqualTo(1));
  }

  [Test]
  public void CreateListControls_UsesJotunnSortFieldButton_WhenGuiManagerAvailable()
  {
    _mockGuiManager = (Jotunn.Managers.GUIManager)RuntimeHelpers.GetUninitializedObject(typeof(Jotunn.Managers.GUIManager));
    var parent = new GameObject("RightColumn", typeof(RectTransform), typeof(VerticalLayoutGroup));
    var state = new GuiListState(sortAscending: false);
    var rebuildCount = 0;
    var sortFieldClicks = 0;

    var search = VehicleGuiListComponent.CreateListControls(
      parent.transform,
      state,
      "Sort: Name",
      "Search...",
      () => rebuildCount++,
      () => sortFieldClicks++);
    SuppressInputFieldEventFinalize(search);

    var rowTransform = search.transform.parent;
    Assert.That(rowTransform != null, Is.True);

    var buttons = rowTransform!.GetComponentsInChildren<Button>(true);
    Assert.That(buttons.Length, Is.EqualTo(2));

    var sortFieldButton = buttons[0];
    Assert.That(sortFieldButton.gameObject.name, Is.EqualTo("JotunnButton"));
    var fieldText = sortFieldButton.GetComponentInChildren<Text>(true);
    Assert.That(fieldText.text, Is.EqualTo("Sort: Name"));
    Assert.That(fieldText.fontSize, Is.EqualTo(14));
    Assert.That(fieldText.color, Is.EqualTo(Color.white));

    sortFieldButton.onClick.Invoke();
    Assert.That(sortFieldClicks, Is.EqualTo(1));
    Assert.That(rebuildCount, Is.EqualTo(1));
  }

  [Test]
  public void VehicleStationBuilderTabView_ToggleBuildSortField_SwitchesBetweenDateAndName()
  {
    Assert.That(
      VehicleStationBuilderTabView.ToggleBuildSortField(SnapshotSortField.Date),
      Is.EqualTo(SnapshotSortField.Name));
    Assert.That(
      VehicleStationBuilderTabView.ToggleBuildSortField(SnapshotSortField.Name),
      Is.EqualTo(SnapshotSortField.Date));
    Assert.That(
      VehicleStationBuilderTabView.GetBuildSortLabel(SnapshotSortField.Date),
      Is.EqualTo("Sort: Date"));
    Assert.That(
      VehicleStationBuilderTabView.GetBuildSortLabel(SnapshotSortField.Name),
      Is.EqualTo("Sort: Name"));
  }
}
