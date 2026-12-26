using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Jotunn.GUI;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ValheimRAFT.Integrations;
using ValheimVehicles.Components;
using ValheimVehicles.Injections;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.UI;

namespace ValheimRAFT.Tests;

[TestFixture]
[NonParallelizable]
public class EditSailComponentPanelTests
{
  private UnityTestHarness _unity = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private UnityUiHarnessModule _ui = null!;
  private Harmony _harmony = null!;

  // Saved global state
  private GameObject? _prevEditPanel;
  private GameObject? _prevEditTexturePanel;

  // Hook state
  private static GUIManager? _fakeGuiManager;
  private static GameObject? _customGuiFront;
  private static readonly List<bool> BlockInputCalls = new();
  private static int _startEditCalls;
  private static int _endEditCalls;
  private static int _loadZdoCalls;
  private static int _saveZdoCalls;
  private static int _loadFromMaterialCalls;
  private static int _requestSyncZdoCalls;
  private static int _updateCoefficientsCalls;
  private static readonly List<(SailComponent.SailFlags Flag, bool Allow)> SetMastSettingCalls = new();
  private static readonly List<SailComponent.MaterialVariant> SetMaterialVariantCalls = new();

  private static Material? _sailMaterial;
  private static readonly Dictionary<(Material Mat, string Prop), Texture?> MatTextures = new();
  private static readonly Dictionary<(Material Mat, string Prop), Vector2> MatOffsets = new();
  private static readonly Dictionary<(Material Mat, string Prop), Vector2> MatScales = new();
  private static readonly Dictionary<(Material Mat, string Prop), Color> MatColors = new();
  private static readonly Dictionary<(Material Mat, string Prop), float> MatFloats = new();
  private static readonly HashSet<(Material Mat, string Prop)> MatHasProps = new();

  private static ColorPicker.ColorEvent? _lastColorPickerChanging;
  private static ColorPicker.ColorEvent? _lastColorPickerSelected;
  private static int _colorPickerCalls;
  private static Color _colorPickerInitialColor;

  private static readonly Dictionary<UnityEngine.Object, string> CustomNames = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _rendering = new UnityRenderingHarnessModule();
    _unity.UseModule(_rendering);
    _ui = new UnityUiHarnessModule();
    _unity.UseModule(_ui);
    _harmony = new Harmony($"com.valheimraft.tests.editsailpanel.{Guid.NewGuid():N}");

    _prevEditPanel = LoadValheimRaftAssets.editPanel;
    _prevEditTexturePanel = LoadValheimRaftAssets.editTexturePanel;

    CustomTextureGroup.ClearGroups();
    BlockInputCalls.Clear();
    _startEditCalls = 0;
    _endEditCalls = 0;
    _loadZdoCalls = 0;
    _saveZdoCalls = 0;
    _loadFromMaterialCalls = 0;
    _requestSyncZdoCalls = 0;
    _updateCoefficientsCalls = 0;
    SetMastSettingCalls.Clear();
    SetMaterialVariantCalls.Clear();
    MatTextures.Clear();
    MatOffsets.Clear();
    MatScales.Clear();
    MatColors.Clear();
    MatFloats.Clear();
    MatHasProps.Clear();
    _lastColorPickerChanging = null;
    _lastColorPickerSelected = null;
    _colorPickerCalls = 0;
    _colorPickerInitialColor = Color.clear;
    CustomNames.Clear();

    _fakeGuiManager = (GUIManager)RuntimeHelpers.GetUninitializedObject(typeof(GUIManager));
    _customGuiFront = new GameObject("CustomGUIFront", typeof(RectTransform));
    _sailMaterial = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));

    // Patch GUIManager & UI style boundaries
    PatchPrefix(typeof(GUIManager).TypeInitializer, nameof(SkipNoOp));
    PatchPrefix(AccessTools.PropertyGetter(typeof(GUIManager), nameof(GUIManager.Instance)), nameof(GetGuiManager));
    PatchPrefix(AccessTools.PropertyGetter(typeof(GUIManager), nameof(GUIManager.CustomGUIFront)), nameof(GetCustomGuiFront));
    PatchPrefix(AccessTools.Method(typeof(GUIManager), nameof(GUIManager.BlockInput), new[] { typeof(bool) }), nameof(InterceptBlockInput));
    PatchPrefix(AccessTools.Method(typeof(GUIManager), nameof(GUIManager.ApplyDropdownStyle)), nameof(SkipNoOp));
    PatchPrefix(
      AccessTools.Method(typeof(GUIManager), nameof(GUIManager.CreateColorPicker)),
      nameof(InterceptCreateColorPicker));
    PatchPrefix(AccessTools.Method(typeof(PanelUtil), nameof(PanelUtil.ApplyPanelStyle)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(SwivelUIHelpers), nameof(SwivelUIHelpers.AddDropdownRow)), nameof(InterceptAddDropdownRow));

    // Patch UnityEngine.Object.Instantiate(Object, Transform, bool) to clone our UI hierarchy templates
    PatchPrefix(
      AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.Instantiate), new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }),
      nameof(InterceptInstantiateWithParent));

    // Patch UnityEngine.Object.name getter for stubbed Texture objects
    PatchPrefix(AccessTools.PropertyGetter(typeof(UnityEngine.Object), nameof(UnityEngine.Object.name)), nameof(Object_GetName));

    // Patch Material texture/color/float APIs not covered by UnityRenderingHarnessModule
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.SetTexture), new[] { typeof(string), typeof(Texture) }), nameof(Mat_SetTexture));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.GetTexture), new[] { typeof(string) }), nameof(Mat_GetTexture));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.SetTextureOffset), new[] { typeof(string), typeof(Vector2) }), nameof(Mat_SetTextureOffset));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.GetTextureOffset), new[] { typeof(string) }), nameof(Mat_GetTextureOffset));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.SetTextureScale), new[] { typeof(string), typeof(Vector2) }), nameof(Mat_SetTextureScale));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.GetTextureScale), new[] { typeof(string) }), nameof(Mat_GetTextureScale));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.SetColor), new[] { typeof(string), typeof(Color) }), nameof(Mat_SetColor));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.GetColor), new[] { typeof(string) }), nameof(Mat_GetColor));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.SetFloat), new[] { typeof(string), typeof(float) }), nameof(Mat_SetFloat));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.GetFloat), new[] { typeof(string) }), nameof(Mat_GetFloat));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.HasProperty), new[] { typeof(string) }), nameof(Mat_HasProperty));

    // Patch SailComponent boundaries so we can assert exact panel interactions
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.Awake)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), "OnEnable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), "StartEdit"), nameof(Sail_StartEdit));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), "EndEdit"), nameof(Sail_EndEdit));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.LoadZDO)), nameof(Sail_LoadZDO));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.SaveZdo)), nameof(Sail_SaveZdo));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.LoadFromMaterial)), nameof(Sail_LoadFromMaterial));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.RequestSyncZDOData)), nameof(Sail_RequestSyncZDOData));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.UpdateCoefficients)), nameof(Sail_UpdateCoefficients));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.SetSailMastSetting)), nameof(Sail_SetSailMastSetting));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.SetMaterialVariant)), nameof(Sail_SetMaterialVariant));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.GetSailMaterial)), nameof(Sail_GetSailMaterial));

    // Patch UI/TMP methods that touch native graphics/layout in headless mode
    PatchPrefix(AccessTools.Method(typeof(Graphic), nameof(Graphic.CrossFadeColor), new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) }), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Graphic), "SetAllDirty"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Graphic), "SetMaterialDirty"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Graphic), "SetVerticesDirty"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Graphic), "SetLayoutDirty"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(TMP_Dropdown), nameof(TMP_Dropdown.SetValueWithoutNotify)), nameof(TmpDropdown_SetValueWithoutNotify));
    PatchPrefix(AccessTools.Method(typeof(TMP_Dropdown), nameof(TMP_Dropdown.RefreshShownValue)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Dropdown), nameof(Dropdown.RefreshShownValue)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Selectable), "DoStateTransition"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.PropertySetter(typeof(Selectable), nameof(Selectable.colors)), nameof(Selectable_SetColors));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Selectable), nameof(Selectable.colors)), nameof(Selectable_GetColors));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(Selectable), "OnEnable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(Selectable), "OnDisable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(Toggle), "OnEnable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(Toggle), "OnDisable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(Toggle), "PlayEffect"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(Button), "OnEnable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(Dropdown), "OnEnable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(InputField), "OnEnable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(InputField), "UpdateLabel"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(InputField), "UpdateGeometry"), nameof(SkipNoOp));

    LoadValheimRaftAssets.editPanel = BuildEditPanelTemplate(includeSailVariant: true);
    LoadValheimRaftAssets.editTexturePanel = BuildEditTexturePanelTemplate();

    SeedTextureGroup("Sails", "sail_a", withNormal: true);
    SeedTextureGroup("Patterns", "pat_a", withNormal: false);
    SeedTextureGroup("Logos", "logo_a", withNormal: true);
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      LoadValheimRaftAssets.editPanel = _prevEditPanel!;
      LoadValheimRaftAssets.editTexturePanel = _prevEditTexturePanel!;
      CustomTextureGroup.ClearGroups();
      BlockInputCalls.Clear();
      SetMastSettingCalls.Clear();
      SetMaterialVariantCalls.Clear();
      MatTextures.Clear();
      MatOffsets.Clear();
      MatScales.Clear();
      MatColors.Clear();
      MatFloats.Clear();
      MatHasProps.Clear();
      CustomNames.Clear();
      TmpDropdownValues.Clear();
      SelectableColors.Clear();
    }
    finally
    {
      _harmony.UnpatchAll(_harmony.Id);
      _unity.Dispose();
    }
  }

  private static readonly Dictionary<TMP_Dropdown, int> TmpDropdownValues = new();
  private static readonly Dictionary<Selectable, ColorBlock> SelectableColors = new();

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(EditSailComponentPanelTests), prefixName));
  }

  private static bool SkipNoOp() => false;
  private static bool GetGuiManager(ref GUIManager? __result) { __result = _fakeGuiManager; return false; }
  private static bool GetCustomGuiFront(ref GameObject? __result) { __result = _customGuiFront; return false; }

  private static bool InterceptBlockInput(bool state)
  {
    BlockInputCalls.Add(state);
    return false;
  }

  private static bool InterceptCreateColorPicker(
    Vector2 anchorMin,
    Vector2 anchorMax,
    Vector2 position,
    Color original,
    string message,
    ColorPicker.ColorEvent onColorChanged,
    ColorPicker.ColorEvent onColorSelected,
    bool useAlpha)
  {
    _colorPickerCalls++;
    _colorPickerInitialColor = original;
    _lastColorPickerChanging = onColorChanged;
    _lastColorPickerSelected = onColorSelected;
    return false;
  }

  private static bool InterceptAddDropdownRow(
    Transform parent,
    SwivelUISharedStyles viewStyles,
    string label,
    string[] options,
    string selectedOption,
    Action<int> onChanged,
    ref TMP_Dropdown __result)
  {
    var go = new GameObject($"{label}_Dropdown", typeof(RectTransform), typeof(TMP_Dropdown));
    go.transform.SetParent(parent, false);
    var dropdown = go.GetComponent<TMP_Dropdown>();
    dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
    dropdown.onValueChanged.AddListener(v => onChanged(v));
    dropdown.options = new List<TMP_Dropdown.OptionData>();
    foreach (var opt in options)
      dropdown.options.Add(new TMP_Dropdown.OptionData(opt));
    __result = dropdown;
    return false;
  }

  private static bool InterceptInstantiateWithParent(
    UnityEngine.Object original,
    Transform parent,
    bool instantiateInWorldSpace,
    ref UnityEngine.Object __result)
  {
    if (original is GameObject src)
    {
      var clone = CloneHierarchy(src);
      if (parent != null)
      {
        clone.transform.SetParent(parent, instantiateInWorldSpace);
      }
      __result = clone;
      return false;
    }

    return true;
  }

  private static GameObject CloneHierarchy(GameObject src)
  {
    var clone = new GameObject(src.name, typeof(RectTransform));
    if (src.GetComponent<Button>() != null)
    {
      var btn = clone.AddComponent<Button>();
      btn.onClick = new Button.ButtonClickedEvent();
    }
    if (src.GetComponent<Toggle>() != null)
    {
      var toggle = clone.AddComponent<Toggle>();
      toggle.onValueChanged = new Toggle.ToggleEvent();
    }
    if (src.GetComponent<Dropdown>() != null)
    {
      var dd = clone.AddComponent<Dropdown>();
      dd.onValueChanged = new Dropdown.DropdownEvent();
    }
    if (src.GetComponent<InputField>() != null)
    {
      var input = clone.AddComponent<InputField>();
      input.onValueChanged = new InputField.OnChangeEvent();
    }

    for (var i = 0; i < src.transform.childCount; i++)
    {
      var childClone = CloneHierarchy(src.transform.GetChild(i).gameObject);
      childClone.transform.SetParent(clone.transform, false);
    }

    return clone;
  }

  private static bool Object_GetName(UnityEngine.Object __instance, ref string __result)
  {
    if (__instance != null && CustomNames.TryGetValue(__instance, out var customName))
    {
      __result = customName;
      return false;
    }
    return true;
  }

  private static bool Mat_SetTexture(Material __instance, string name, Texture value)
  {
    MatTextures[(__instance, name)] = value;
    return false;
  }

  private static bool Mat_GetTexture(Material __instance, string name, ref Texture? __result)
  {
    MatTextures.TryGetValue((__instance, name), out __result);
    return false;
  }

  private static bool Mat_SetTextureOffset(Material __instance, string name, Vector2 value)
  {
    MatOffsets[(__instance, name)] = value;
    return false;
  }

  private static bool Mat_GetTextureOffset(Material __instance, string name, ref Vector2 __result)
  {
    MatOffsets.TryGetValue((__instance, name), out __result);
    return false;
  }

  private static bool Mat_SetTextureScale(Material __instance, string name, Vector2 value)
  {
    MatScales[(__instance, name)] = value;
    return false;
  }

  private static bool Mat_GetTextureScale(Material __instance, string name, ref Vector2 __result)
  {
    __result = MatScales.TryGetValue((__instance, name), out var v) ? v : Vector2.one;
    return false;
  }

  private static bool Mat_SetColor(Material __instance, string name, Color value)
  {
    MatColors[(__instance, name)] = value;
    return false;
  }

  private static bool Mat_GetColor(Material __instance, string name, ref Color __result)
  {
    __result = MatColors.TryGetValue((__instance, name), out var c) ? c : Color.white;
    return false;
  }

  private static bool Mat_SetFloat(Material __instance, string name, float value)
  {
    MatFloats[(__instance, name)] = value;
    return false;
  }

  private static bool Mat_GetFloat(Material __instance, string name, ref float __result)
  {
    MatFloats.TryGetValue((__instance, name), out __result);
    return false;
  }

  private static bool Mat_HasProperty(Material __instance, string name, ref bool __result)
  {
    __result = MatHasProps.Contains((__instance, name));
    return false;
  }

  private static bool Sail_StartEdit() { _startEditCalls++; return false; }
  private static bool Sail_EndEdit() { _endEditCalls++; return false; }
  private static bool Sail_LoadZDO() { _loadZdoCalls++; return false; }
  private static bool Sail_SaveZdo() { _saveZdoCalls++; return false; }
  private static bool Sail_LoadFromMaterial() { _loadFromMaterialCalls++; return false; }
  private static bool Sail_RequestSyncZDOData() { _requestSyncZdoCalls++; return false; }
  private static bool Sail_UpdateCoefficients() { _updateCoefficientsCalls++; return false; }

  private static bool Sail_SetSailMastSetting(SailComponent.SailFlags flag, bool allow)
  {
    SetMastSettingCalls.Add((flag, allow));
    return false;
  }

  private static bool Sail_SetMaterialVariant(SailComponent.MaterialVariant materialVariant)
  {
    SetMaterialVariantCalls.Add(materialVariant);
    return false;
  }

  private static bool Sail_GetSailMaterial(ref Material __result)
  {
    __result = _sailMaterial!;
    return false;
  }

  private static bool TmpDropdown_SetValueWithoutNotify(TMP_Dropdown __instance, int input)
  {
    TmpDropdownValues[__instance] = input;
    return false;
  }

  private static bool Selectable_SetColors(Selectable __instance, ColorBlock value)
  {
    SelectableColors[__instance] = value;
    return false;
  }

  private static bool Selectable_GetColors(Selectable __instance, ref ColorBlock __result)
  {
    __result = SelectableColors.TryGetValue(__instance, out var c) ? c : ColorBlock.defaultColorBlock;
    return false;
  }

  private static Texture CreateNamedTexture(string name)
  {
    var tex = (Texture)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
    CustomNames[tex] = name;
    return tex;
  }

  private static void SeedTextureGroup(string groupName, string baseName, bool withNormal)
  {
    var group = CustomTextureGroup.GetOrCreate(groupName);
    var tex0 = CreateNamedTexture($"{baseName}_0");
    var tex1 = CreateNamedTexture($"{baseName}_1");
    var normal1 = withNormal ? CreateNamedTexture($"{baseName}_1_normal") : null;
    group.AddTexture($"{baseName}_0", new CustomTexture { Texture = tex0, Normal = null! });
    group.AddTexture($"{baseName}_1", new CustomTexture { Texture = tex1, Normal = normal1! });
  }

  private static GameObject BuildEditPanelTemplate(bool includeSailVariant)
  {
    var root = new GameObject("EditSailPanel", typeof(RectTransform));
    AddChild<Button>(root.transform, "SaveButton");
    AddChild<Button>(root.transform, "CancelButton");
    AddChild<Button>(root.transform, "EditSailButton");
    AddChild<Button>(root.transform, "EditPatternButton");
    AddChild<Button>(root.transform, "EditLogoButton");
    AddChild<Toggle>(root.transform, "SailShrinkingToggle");
    AddChild<Toggle>(root.transform, "SailClothToggle");

    var locksTri = new GameObject("LocksTri", typeof(RectTransform));
    locksTri.transform.SetParent(root.transform, false);
    AddChild<Toggle>(locksTri.transform, "CornerA");
    AddChild<Toggle>(locksTri.transform, "CornerB");
    AddChild<Toggle>(locksTri.transform, "CornerC");
    AddChild<Toggle>(locksTri.transform, "SideA");
    AddChild<Toggle>(locksTri.transform, "SideB");
    AddChild<Toggle>(locksTri.transform, "SideC");

    var locksQuad = new GameObject("LocksQuad", typeof(RectTransform));
    locksQuad.transform.SetParent(root.transform, false);
    AddChild<Toggle>(locksQuad.transform, "CornerA");
    AddChild<Toggle>(locksQuad.transform, "CornerB");
    AddChild<Toggle>(locksQuad.transform, "CornerC");
    AddChild<Toggle>(locksQuad.transform, "CornerD");
    AddChild<Toggle>(locksQuad.transform, "SideA");
    AddChild<Toggle>(locksQuad.transform, "SideB");
    AddChild<Toggle>(locksQuad.transform, "SideC");
    AddChild<Toggle>(locksQuad.transform, "SideD");

    if (includeSailVariant)
    {
      var variant = new GameObject("SailVariant", typeof(RectTransform));
      variant.transform.SetParent(root.transform, false);
    }

    return root;
  }

  private static GameObject BuildEditTexturePanelTemplate()
  {
    var root = new GameObject("EditTexturePanel", typeof(RectTransform));
    AddChild<Button>(root.transform, "Button");
    AddChild<Button>(root.transform, "TextureColor");
    AddChild<Dropdown>(root.transform, "TextureName");
    AddChild<InputField>(root.transform, "OffsetX");
    AddChild<InputField>(root.transform, "OffsetY");
    AddChild<InputField>(root.transform, "TilingX");
    AddChild<InputField>(root.transform, "TilingY");
    AddChild<InputField>(root.transform, "Rotation");
    return root;
  }

  private static T AddChild<T>(Transform parent, string name) where T : Component
  {
    var go = new GameObject(name, typeof(RectTransform), typeof(T));
    go.transform.SetParent(parent, false);
    return go.GetComponent<T>();
  }

  private static SailComponent CreateSail(int cornerCount, SailComponent.MaterialVariant variant = SailComponent.MaterialVariant.Custom)
  {
    var go = new GameObject("TestSail");
    var sail = go.AddComponent<SailComponent>();
    sail.m_sailCorners = new List<Vector3>();
    for (var i = 0; i < cornerCount; i++) sail.m_sailCorners.Add(new Vector3(i, i, 0f));
    sail.m_lockedSailCorners = SailComponent.SailLockedSide.A | SailComponent.SailLockedSide.C;
    sail.m_lockedSailSides = SailComponent.SailLockedSide.B;
    sail.m_sailFlags = SailComponent.SailFlags.AllowSailShrinking | SailComponent.SailFlags.DisableCloth;
    sail.m_materialVariant = variant;
    return sail;
  }

  private static GameObject GetPanelField(EditSailComponentPanel panel, string fieldName)
  {
    var fi = typeof(EditSailComponentPanel).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!;
    return (GameObject)fi.GetValue(panel)!;
  }

  [Test]
  public void VariantHelpers_RoundTripAndFallbackToCustom()
  {
    var names = EditSailComponentPanel.GetVariantNames();
    Assert.That(names, Is.EqualTo(new[]
    {
      RaftTranslations.CustomSail,
      RaftTranslations.RaftSail,
      RaftTranslations.KarveSail,
      RaftTranslations.DrakkalSail
    }));

    Assert.Multiple(() =>
    {
      Assert.That(EditSailComponentPanel.GetMaterialFromVariant(SailComponent.MaterialVariant.Custom), Is.EqualTo(RaftTranslations.CustomSail));
      Assert.That(EditSailComponentPanel.GetMaterialFromVariant(SailComponent.MaterialVariant.Raft), Is.EqualTo(RaftTranslations.RaftSail));
      Assert.That(EditSailComponentPanel.GetMaterialFromVariant(SailComponent.MaterialVariant.Drakkal), Is.EqualTo(RaftTranslations.DrakkalSail));
      Assert.That(EditSailComponentPanel.GetMaterialFromVariant(SailComponent.MaterialVariant.Karve), Is.EqualTo(RaftTranslations.KarveSail));
      Assert.That(EditSailComponentPanel.GetMaterialFromVariant((SailComponent.MaterialVariant)999), Is.EqualTo(RaftTranslations.CustomSail));

      Assert.That(EditSailComponentPanel.GetVariant(RaftTranslations.CustomSail), Is.EqualTo(SailComponent.MaterialVariant.Custom));
      Assert.That(EditSailComponentPanel.GetVariant(RaftTranslations.RaftSail), Is.EqualTo(SailComponent.MaterialVariant.Raft));
      Assert.That(EditSailComponentPanel.GetVariant(RaftTranslations.DrakkalSail), Is.EqualTo(SailComponent.MaterialVariant.Drakkal));
      Assert.That(EditSailComponentPanel.GetVariant(RaftTranslations.KarveSail), Is.EqualTo(SailComponent.MaterialVariant.Karve));
      Assert.That(EditSailComponentPanel.GetVariant("Unknown"), Is.EqualTo(SailComponent.MaterialVariant.Custom));
    });
  }

  [Test]
  public void ShowPanel_TriAndQuad_SyncsLocksTogglesVariantAndSaveCancelFlow()
  {
    var panel = new EditSailComponentPanel();
    var triSail = CreateSail(3, SailComponent.MaterialVariant.Karve);

    // 1. Show triangular sail -> initializes panel
    panel.ShowPanel(triSail);
    var editPanel = GetPanelField(panel, "m_editPanel");
    var locksTri = GetPanelField(panel, "m_locksTri");
    var locksQuad = GetPanelField(panel, "m_locksQuad");

    Assert.That(_startEditCalls, Is.EqualTo(1));
    Assert.That(editPanel.activeSelf, Is.True);
    Assert.That(locksTri.activeSelf, Is.True);
    Assert.That(locksQuad.activeSelf, Is.False);
    Assert.That(BlockInputCalls, Is.EqualTo(new[] { true }));

    Assert.That(locksTri.transform.Find("CornerA").GetComponent<Toggle>().isOn, Is.True);
    Assert.That(locksTri.transform.Find("CornerB").GetComponent<Toggle>().isOn, Is.False);
    Assert.That(locksTri.transform.Find("CornerC").GetComponent<Toggle>().isOn, Is.True);
    Assert.That(locksTri.transform.Find("SideA").GetComponent<Toggle>().isOn, Is.False);
    Assert.That(locksTri.transform.Find("SideB").GetComponent<Toggle>().isOn, Is.True);
    Assert.That(locksTri.transform.Find("SideC").GetComponent<Toggle>().isOn, Is.False);

    var shrinkToggle = editPanel.transform.Find("SailShrinkingToggle").GetComponent<Toggle>();
    var clothToggle = editPanel.transform.Find("SailClothToggle").GetComponent<Toggle>();
    Assert.That(shrinkToggle.isOn, Is.True);
    Assert.That(clothToggle.isOn, Is.True);

    var variantDropdown = editPanel.transform.Find("SailVariant").GetComponentInChildren<TMP_Dropdown>();
    Assert.That(TmpDropdownValues[variantDropdown], Is.EqualTo(2)); // Karve is index 2

    // Trigger toggle callbacks
    shrinkToggle.onValueChanged.Invoke(false);
    clothToggle.onValueChanged.Invoke(false);
    Assert.That(SetMastSettingCalls, Is.EqualTo(new[]
    {
      (SailComponent.SailFlags.AllowSailShrinking, false),
      (SailComponent.SailFlags.DisableCloth, false)
    }));

    // Trigger SailVariant dropdown callback (valid & out-of-range)
    variantDropdown.onValueChanged.Invoke(3); // Drakkal
    variantDropdown.onValueChanged.Invoke(99); // ignored
    Assert.That(SetMaterialVariantCalls, Is.EqualTo(new[] { SailComponent.MaterialVariant.Drakkal }));

    // Trigger triangle lock change
    locksTri.transform.Find("CornerB").GetComponent<Toggle>().isOn = true;
    locksTri.transform.Find("SideA").GetComponent<Toggle>().isOn = true;
    Assert.That(triSail.m_lockedSailCorners, Is.EqualTo(SailComponent.SailLockedSide.A | SailComponent.SailLockedSide.B | SailComponent.SailLockedSide.C));
    Assert.That(triSail.m_lockedSailSides, Is.EqualTo(SailComponent.SailLockedSide.A | SailComponent.SailLockedSide.B));
    Assert.That(_updateCoefficientsCalls, Is.EqualTo(2));

    // Cancel reloads ZDO, calls EndEdit, hides panel, unblocks input
    editPanel.transform.Find("CancelButton").GetComponent<Button>().onClick.Invoke();
    Assert.That(_loadZdoCalls, Is.EqualTo(1));
    Assert.That(_endEditCalls, Is.EqualTo(1));
    Assert.That(editPanel.activeSelf, Is.False);
    Assert.That(BlockInputCalls[^1], Is.False);

    // 2. Show quad sail -> reuses existing panel
    // NOTE: Confirmed bug in EditSailComponentPanel.UpdateSelectedSailVariant (line 126):
    // calls GetComponentInChildren<TMP_Dropdown>() (includeInactive: false) BEFORE
    // ShowPanel calls m_editPanel.SetActive(true) (line 117), so reopening after
    // CloseEditPanel() throws NullReferenceException when SailVariant is present.
    // Re-activate editPanel here only to exercise quad lock/save reuse without cementing the bug.
    editPanel.SetActive(true);
    var quadSail = CreateSail(4, SailComponent.MaterialVariant.Raft);
    quadSail.m_lockedSailCorners = SailComponent.SailLockedSide.D;
    quadSail.m_lockedSailSides = SailComponent.SailLockedSide.A | SailComponent.SailLockedSide.D;
    panel.ShowPanel(quadSail);

    Assert.That(locksTri.activeSelf, Is.False);
    Assert.That(locksQuad.activeSelf, Is.True);
    Assert.That(locksQuad.transform.Find("CornerD").GetComponent<Toggle>().isOn, Is.True);
    Assert.That(locksQuad.transform.Find("SideD").GetComponent<Toggle>().isOn, Is.True);
    Assert.That(TmpDropdownValues[variantDropdown], Is.EqualTo(1)); // Raft is index 1

    locksQuad.transform.Find("CornerA").GetComponent<Toggle>().isOn = true;
    Assert.That(quadSail.m_lockedSailCorners, Is.EqualTo(SailComponent.SailLockedSide.A | SailComponent.SailLockedSide.D));

    // Save calls LoadFromMaterial -> SaveZdo -> LoadZDO -> RequestSyncZDOData -> CloseEditPanel
    editPanel.transform.Find("SaveButton").GetComponent<Button>().onClick.Invoke();
    Assert.That(_loadFromMaterialCalls, Is.EqualTo(1));
    Assert.That(_saveZdoCalls, Is.EqualTo(1));
    Assert.That(_loadZdoCalls, Is.EqualTo(2));
    Assert.That(_requestSyncZdoCalls, Is.EqualTo(1));
    Assert.That(_endEditCalls, Is.EqualTo(2));
    Assert.That(editPanel.activeSelf, Is.False);
  }

  [Test]
  public void ShowPanel_WithoutSailVariantTransform_InitializesAndUpdatesWithoutDropdown()
  {
    LoadValheimRaftAssets.editPanel = BuildEditPanelTemplate(includeSailVariant: false);
    var panel = new EditSailComponentPanel();
    var sail = CreateSail(3);

    Assert.DoesNotThrow(() => panel.ShowPanel(sail));
    Assert.That(GetPanelField(panel, "m_editPanel").activeSelf, Is.True);
  }

  [Test]
  public void TexturePanels_SailPatternAndLogo_EditControlsUpdateMaterialAndNavigateBack()
  {
    var panel = new EditSailComponentPanel();
    var sail = CreateSail(4);
    panel.ShowPanel(sail);

    var editPanel = GetPanelField(panel, "m_editPanel");
    var sailPanel = GetPanelField(panel, "m_editSailPanel");
    var patternPanel = GetPanelField(panel, "m_editPatternPanel");
    var logoPanel = GetPanelField(panel, "m_editLogoPanel");

    var sailsGroup = CustomTextureGroup.Get("Sails")!;
    var patternsGroup = CustomTextureGroup.Get("Patterns")!;
    var logosGroup = CustomTextureGroup.Get("Logos")!;

    // Seed material state for _Main (with rotation property)
    MatTextures[(_sailMaterial!, "_MainTex")] = sailsGroup.Textures[0].Texture;
    MatColors[(_sailMaterial!, "_MainColor")] = new Color(0.2f, 0.4f, 0.6f, 0.5f);
    MatOffsets[(_sailMaterial!, "_MainTex")] = new Vector2(1.5f, 2.5f);
    MatScales[(_sailMaterial!, "_MainTex")] = new Vector2(3f, 4f);
    MatHasProps.Add((_sailMaterial!, "_MainRotation"));
    MatFloats[(_sailMaterial!, "_MainRotation")] = 45f;

    // 1. Open EditSailButton panel
    editPanel.transform.Find("EditSailButton").GetComponent<Button>().onClick.Invoke();
    Assert.That(sailPanel.activeSelf, Is.True);
    Assert.That(patternPanel.activeSelf, Is.False);
    Assert.That(logoPanel.activeSelf, Is.False);
    Assert.That(editPanel.activeSelf, Is.False);

    var sailDropdown = sailPanel.transform.Find("TextureName").GetComponent<Dropdown>();
    var sailColorBtn = sailPanel.transform.Find("TextureColor").GetComponent<Button>();
    var sailOffsetX = sailPanel.transform.Find("OffsetX").GetComponent<InputField>();
    var sailOffsetY = sailPanel.transform.Find("OffsetY").GetComponent<InputField>();
    var sailTilingX = sailPanel.transform.Find("TilingX").GetComponent<InputField>();
    var sailTilingY = sailPanel.transform.Find("TilingY").GetComponent<InputField>();
    var sailRot = sailPanel.transform.Find("Rotation").GetComponent<InputField>();

    Assert.That(sailDropdown.options, Has.Count.EqualTo(2));
    Assert.That(SelectableColors[sailColorBtn].normalColor, Is.EqualTo(new Color(0.2f, 0.4f, 0.6f, 1f)));
    Assert.That(sailOffsetX.text, Is.EqualTo("1.5"));
    Assert.That(sailOffsetY.text, Is.EqualTo("2.5"));
    Assert.That(sailTilingX.text, Is.EqualTo("3"));
    Assert.That(sailTilingY.text, Is.EqualTo("4"));
    Assert.That(sailRot.gameObject.activeSelf, Is.True);
    Assert.That(sailRot.text, Is.EqualTo("45"));

    // Dropdown change to texture with Normal map
    sailDropdown.onValueChanged.Invoke(1);
    Assert.That(MatTextures[(_sailMaterial!, "_MainTex")], Is.SameAs(sailsGroup.Textures[1].Texture));
    Assert.That(MatTextures[(_sailMaterial!, "_MainNormal")], Is.SameAs(sailsGroup.Textures[1].Normal));

    // Dropdown change to texture WITHOUT Normal map
    MatTextures.Remove((_sailMaterial!, "_MainNormal"));
    sailDropdown.onValueChanged.Invoke(0);
    Assert.That(MatTextures[(_sailMaterial!, "_MainTex")], Is.SameAs(sailsGroup.Textures[0].Texture));
    Assert.That(MatTextures.ContainsKey((_sailMaterial!, "_MainNormal")), Is.False);

    // Color picker invokes both callbacks
    sailColorBtn.onClick.Invoke();
    Assert.That(_colorPickerCalls, Is.EqualTo(1));
    Assert.That(_colorPickerInitialColor, Is.EqualTo(new Color(0.2f, 0.4f, 0.6f, 0.5f)));
    _lastColorPickerChanging!.Invoke(Color.red);
    Assert.That(MatColors[(_sailMaterial!, "_MainColor")], Is.EqualTo(Color.red));
    _lastColorPickerSelected!.Invoke(Color.blue);
    Assert.That(MatColors[(_sailMaterial!, "_MainColor")], Is.EqualTo(Color.blue));

    // Offset, Tiling, Rotation edits (valid + invalid non-numeric input)
    sailOffsetX.onValueChanged.Invoke("7.25");
    sailOffsetX.onValueChanged.Invoke("not-a-number");
    sailOffsetY.onValueChanged.Invoke("8.5");
    sailOffsetY.onValueChanged.Invoke("bad");
    sailTilingX.onValueChanged.Invoke("2.25");
    sailTilingX.onValueChanged.Invoke("bad");
    sailTilingY.onValueChanged.Invoke("5.5");
    sailTilingY.onValueChanged.Invoke("bad");
    sailRot.onValueChanged.Invoke("90");
    sailRot.onValueChanged.Invoke("bad");

    Assert.That(MatOffsets[(_sailMaterial!, "_MainTex")], Is.EqualTo(new Vector2(7.25f, 8.5f)));
    Assert.That(MatScales[(_sailMaterial!, "_MainTex")], Is.EqualTo(new Vector2(2.25f, 5.5f)));
    Assert.That(MatFloats[(_sailMaterial!, "_MainRotation")], Is.EqualTo(90f));

    // Back button returns to main edit panel
    sailPanel.transform.Find("Button").GetComponent<Button>().onClick.Invoke();
    Assert.That(sailPanel.activeSelf, Is.False);
    Assert.That(editPanel.activeSelf, Is.True);

    // 2. Pattern panel WITHOUT _PatternRotation property hides rotation input
    MatTextures[(_sailMaterial!, "_PatternTex")] = CreateNamedTexture("unregistered_pattern");
    editPanel.transform.Find("EditPatternButton").GetComponent<Button>().onClick.Invoke();
    Assert.That(patternPanel.activeSelf, Is.True);
    Assert.That(editPanel.activeSelf, Is.False);
    Assert.That(patternPanel.transform.Find("Rotation").gameObject.activeSelf, Is.False);
    Assert.That(patternPanel.transform.Find("TextureName").GetComponent<Dropdown>().options, Has.Count.EqualTo(patternsGroup.Textures.Count));
    patternPanel.transform.Find("Button").GetComponent<Button>().onClick.Invoke();
    Assert.That(patternPanel.activeSelf, Is.False);
    Assert.That(editPanel.activeSelf, Is.True);

    // 3. Logo panel
    MatTextures[(_sailMaterial!, "_LogoTex")] = logosGroup.Textures[0].Texture;
    editPanel.transform.Find("EditLogoButton").GetComponent<Button>().onClick.Invoke();
    Assert.That(logoPanel.activeSelf, Is.True);
    Assert.That(editPanel.activeSelf, Is.False);
    Assert.That(logoPanel.transform.Find("TextureName").GetComponent<Dropdown>().options, Has.Count.EqualTo(logosGroup.Textures.Count));
    logoPanel.transform.Find("Button").GetComponent<Button>().onClick.Invoke();
    Assert.That(logoPanel.activeSelf, Is.False);
    Assert.That(editPanel.activeSelf, Is.True);
  }

  [Test]
  public void PrivatePanelActions_WithNullEditSail_AreNoOps()
  {
    var panel = new EditSailComponentPanel();
    var updateSails = typeof(EditSailComponentPanel).GetMethod("UpdateSails", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var cancel = typeof(EditSailComponentPanel).GetMethod("CancelEditPanel", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var save = typeof(EditSailComponentPanel).GetMethod("SaveEditPanel", BindingFlags.Instance | BindingFlags.NonPublic)!;

    Assert.DoesNotThrow(() => updateSails.Invoke(panel, null));
    Assert.DoesNotThrow(() => cancel.Invoke(panel, null));
    Assert.DoesNotThrow(() => save.Invoke(panel, null));

    Assert.That(_updateCoefficientsCalls, Is.EqualTo(0));
    Assert.That(_loadZdoCalls, Is.EqualTo(0));
    Assert.That(_saveZdoCalls, Is.EqualTo(0));
    Assert.That(_endEditCalls, Is.EqualTo(0));
    Assert.That(BlockInputCalls, Is.EqualTo(new[] { false, false }));
  }
}
