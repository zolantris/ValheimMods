using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NUnity;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class VehicleUiMenuComponentTests
{
  private Harmony _harmony = null!;
  private UnityTestHarness _unity = null!;
  private static int _initCalls;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.uimenuc.{System.Guid.NewGuid():N}");
    _initCalls = 0;

    _harmony.Patch(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingleWithParent", new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleUiMenuComponentTests), nameof(InstantiatePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(VehicleUIMenuSectionItem), nameof(VehicleUIMenuSectionItem.Initialize)),
      prefix: new HarmonyMethod(typeof(VehicleUiMenuComponentTests), nameof(InitializePrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private static bool InstantiatePrefix(UnityEngine.Object data, Transform parent, bool worldPositionStays, ref UnityEngine.Object __result)
  {
    var clone = new GameObject(data.name + "(Clone)");
    if (data is GameObject origGo && origGo.GetComponent<VehicleUIMenuSectionItem>() != null)
    {
      clone.AddComponent<VehicleUIMenuSectionItem>();
    }
    __result = clone;
    return false;
  }

  private static bool InitializePrefix()
  {
    _initCalls++;
    return false;
  }

  [Test]
  public void Start_AndGenerateSections_CoversAllVariantsNullFallbackAndAddComponentFallback()
  {
    var contentGo = new GameObject("Content");
    var inputPrefab = new GameObject("InputPrefab");
    inputPrefab.AddComponent<VehicleUIMenuSectionItem>();
    var checkboxPrefab = new GameObject("CheckboxPrefab"); // intentionally omits VehicleUIMenuSectionItem to test fallback
    var sliderPrefab = new GameObject("SliderPrefab");
    sliderPrefab.AddComponent<VehicleUIMenuSectionItem>();

    var menuGo = new GameObject("Menu");
    var menu = menuGo.AddComponent<VehicleUiMenuComponent>();
    menu.Content = contentGo.transform;
    menu.InputPrefab = inputPrefab;
    menu.CheckboxPrefab = checkboxPrefab;
    menu.SliderPrefab = sliderPrefab;
    menu.Sections = new List<SectionItemType>
    {
      new SectionItemType { Title = "In", Variant = SectionItemVariant.Input },
      new SectionItemType { Title = "Chk", Variant = SectionItemVariant.Checkbox },
      new SectionItemType { Title = "Sld", Variant = SectionItemVariant.Slider },
      new SectionItemType { Title = "Unk", Variant = (SectionItemVariant)99 },
    };

    typeof(VehicleUiMenuComponent)
      .GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(menu, null);

    Assert.That(_initCalls, Is.EqualTo(3));

    var getPrefab = typeof(VehicleUiMenuComponent).GetMethod("GetPrefab", BindingFlags.Instance | BindingFlags.NonPublic)!;
    Assert.That(getPrefab.Invoke(menu, new object[] { SectionItemVariant.Input }), Is.SameAs(inputPrefab));
    Assert.That(getPrefab.Invoke(menu, new object[] { SectionItemVariant.Checkbox }), Is.SameAs(checkboxPrefab));
    Assert.That(getPrefab.Invoke(menu, new object[] { SectionItemVariant.Slider }), Is.SameAs(sliderPrefab));
    Assert.That(getPrefab.Invoke(menu, new object[] { (SectionItemVariant)99 }), Is.Null);

    // Update calls HandleEditorInput cleanly when Slider is null
    typeof(VehicleUiMenuComponent)
      .GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(menu, null);
  }
}
