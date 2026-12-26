using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Components;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using VehicleTools.Integrations;

namespace ValheimVehicles.UI;

public class HarnessConfiguratorPanel : MonoBehaviour
{
  private static HarnessConfiguratorPanel? _instance;

  private GameObject? _panelRoot;
  private Text? _distanceLabel;
  private InputField? _maxDistanceInput;
  private Toggle? _bounceModeToggle;
  private Text? _statusText;
  private HarnessMechanismComponent? _activeHarness;

  [ExcludeFromCodeCoverage(Justification = "Unity singleton lifecycle glue for Jotunn uGUI panel.")]
  public static HarnessConfiguratorPanel EnsureInstance()
  {
    if (_instance != null) return _instance;
    var go = new GameObject("ValheimVehicles_HarnessConfiguratorPanel");
    DontDestroyOnLoad(go);
    _instance = go.AddComponent<HarnessConfiguratorPanel>();
    return _instance;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity lifecycle glue invoking Jotunn GUIManager.BlockInput.")]
  private void OnDestroy()
  {
    if (_instance == this) _instance = null;
    if (_panelRoot != null && _panelRoot.activeSelf)
    {
      GUIManager.BlockInput(false);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity per-frame Input/ZInput polling glue for modal Escape/JoyButtonB close.")]
  private void Update()
  {
    if (_panelRoot == null || !_panelRoot.activeSelf) return;

    if (Input.GetKeyDown(KeyCode.Escape) || ZInput.GetButtonDown("JoyButtonB"))
    {
      Close();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager modal panel open glue; harness parsing rules live in HarnessCore.")]
  public void Open(HarnessMechanismComponent harness)
  {
    if (harness == null) return;
    _activeHarness = harness;
    EnsureBuilt();
    if (_panelRoot == null) return;

    if (_distanceLabel != null)
    {
      _distanceLabel.text = harness.IsOnVehicle
        ? string.Format(
          ResolveText(ToolsTranslations.HarnessUI_VehicleDistanceLabelFormat, "Additional Distance Beyond Vehicle ({0:0}-{1:0}m):"),
          HarnessCore.MinVehicleAdditionalDistance,
          HarnessCore.MaxHarnessDistanceLimit)
        : string.Format(
          ResolveText(ToolsTranslations.HarnessUI_MaxDistanceLabelFormat, "Max Harness Distance ({0:0}-{1:0}m):"),
          HarnessCore.MinHarnessDistance,
          HarnessCore.MaxHarnessDistanceLimit);
    }

    if (_maxDistanceInput != null)
    {
      _maxDistanceInput.text = harness.MaxHarnessDistance.ToString("0.##", CultureInfo.InvariantCulture);
    }

    if (_bounceModeToggle != null)
    {
      _bounceModeToggle.isOn = harness.BounceAtMaxDistance;
    }

    SetStatus(string.Empty, Color.white);
    _panelRoot.SetActive(true);
    GUIManager.BlockInput(true);
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager modal panel close glue.")]
  public void Close()
  {
    if (_panelRoot != null)
    {
      _panelRoot.SetActive(false);
    }
    _activeHarness = null;
    GUIManager.BlockInput(false);
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager woodpanel and uGUI widget construction glue.")]
  private void EnsureBuilt()
  {
    if (_panelRoot != null || GUIManager.CustomGUIFront == null) return;

    _panelRoot = GUIManager.Instance.CreateWoodpanel(
      GUIManager.CustomGUIFront.transform,
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      Vector2.zero,
      440f,
      290f,
      false);
    _panelRoot.name = "ValheimVehicles_HarnessConfiguratorRoot";

    var title = GUIManager.Instance.CreateText(
      ResolveText(ToolsTranslations.HarnessUI_Title, "Harness Configurator"),
      _panelRoot.transform,
      new Vector2(0.5f, 1f),
      new Vector2(0.5f, 1f),
      new Vector2(0f, -28f),
      GUIManager.Instance.AveriaSerifBold,
      20,
      GUIManager.Instance.ValheimOrange,
      true,
      Color.black,
      360f,
      32f,
      false);
    title.GetComponent<Text>().alignment = TextAnchor.MiddleCenter;

    var labelObj = GUIManager.Instance.CreateText(
      string.Format(
        ResolveText(ToolsTranslations.HarnessUI_MaxDistanceLabelFormat, "Max Harness Distance ({0:0}-{1:0}m):"),
        HarnessCore.MinHarnessDistance,
        HarnessCore.MaxHarnessDistanceLimit),
      _panelRoot.transform,
      new Vector2(0.5f, 1f),
      new Vector2(0.5f, 1f),
      new Vector2(0f, -72f),
      GUIManager.Instance.AveriaSerif,
      16,
      Color.white,
      true,
      Color.black,
      360f,
      26f,
      false);
    _distanceLabel = labelObj.GetComponent<Text>();
    _distanceLabel.alignment = TextAnchor.MiddleCenter;

    var inputObj = GUIManager.Instance.CreateInputField(
      _panelRoot.transform,
      new Vector2(0.5f, 1f),
      new Vector2(0.5f, 1f),
      new Vector2(0f, -108f),
      InputField.ContentType.DecimalNumber,
      HarnessCore.DefaultMaxHarnessDistance.ToString("0", CultureInfo.InvariantCulture),
      18,
      200f,
      36f);
    _maxDistanceInput = inputObj.GetComponent<InputField>();

    var toggleObj = GUIManager.Instance.CreateToggle(
      _panelRoot.transform,
      36f,
      36f);
    var toggleRect = toggleObj.GetComponent<RectTransform>();
    toggleRect.anchorMin = new Vector2(0.5f, 1f);
    toggleRect.anchorMax = new Vector2(0.5f, 1f);
    toggleRect.anchoredPosition = new Vector2(-155f, -158f);
    _bounceModeToggle = toggleObj.GetComponent<Toggle>();

    var toggleLabel = GUIManager.Instance.CreateText(
      ResolveText(ToolsTranslations.HarnessUI_BounceToggleLabel, "Bounce at max distance (hang-glide mode)"),
      _panelRoot.transform,
      new Vector2(0.5f, 1f),
      new Vector2(0.5f, 1f),
      new Vector2(22f, -158f),
      GUIManager.Instance.AveriaSerif,
      15,
      Color.white,
      true,
      Color.black,
      320f,
      30f,
      false);
    toggleLabel.GetComponent<Text>().alignment = TextAnchor.MiddleLeft;

    var saveBtn = GUIManager.Instance.CreateButton(
      ResolveText(ToolsTranslations.HarnessUI_Save, "Save"),
      _panelRoot.transform,
      new Vector2(0.5f, 0f),
      new Vector2(0.5f, 0f),
      new Vector2(-75f, 64f),
      130f,
      38f);
    saveBtn.GetComponent<Button>().onClick.AddListener(OnSaveClicked);

    var closeBtn = GUIManager.Instance.CreateButton(
      ResolveText(ToolsTranslations.HarnessUI_Close, "Close"),
      _panelRoot.transform,
      new Vector2(0.5f, 0f),
      new Vector2(0.5f, 0f),
      new Vector2(75f, 64f),
      130f,
      38f);
    closeBtn.GetComponent<Button>().onClick.AddListener(Close);

    var statusObj = GUIManager.Instance.CreateText(
      string.Empty,
      _panelRoot.transform,
      new Vector2(0.5f, 0f),
      new Vector2(0.5f, 0f),
      new Vector2(0f, 24f),
      GUIManager.Instance.AveriaSerif,
      15,
      Color.white,
      true,
      Color.black,
      380f,
      26f,
      false);
    _statusText = statusObj.GetComponent<Text>();
    _statusText.alignment = TextAnchor.MiddleCenter;

    _panelRoot.SetActive(false);
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI save button handler; distance parsing and validation live in HarnessCore.")]
  private void OnSaveClicked()
  {
    if (_activeHarness == null)
    {
      SetStatus(ResolveText(ToolsTranslations.HarnessUI_ErrorUnavailable, "Error: Harness is no longer available."), new Color(1f, 0.45f, 0.45f));
      return;
    }

    var raw = _maxDistanceInput != null ? _maxDistanceInput.text : string.Empty;
    if (!HarnessCore.TryParseMaxDistance(raw, out var parsed, out var error, _activeHarness.IsOnVehicle))
    {
      SetStatus(error, new Color(1f, 0.45f, 0.45f));
      return;
    }

    _activeHarness.SetMaxDistance(parsed);
    if (_bounceModeToggle != null)
    {
      _activeHarness.SetBounceAtMaxDistance(_bounceModeToggle.isOn);
    }
    if (_maxDistanceInput != null)
    {
      _maxDistanceInput.text = _activeHarness.MaxHarnessDistance.ToString("0.##", CultureInfo.InvariantCulture);
    }

#if DEBUG
    SetStatus($"Saved (maxDistance={_activeHarness.MaxHarnessDistance:0.##}m, bounce={_activeHarness.BounceAtMaxDistance})", new Color(0.45f, 1f, 0.55f));
#else
    SetStatus(ResolveText(ToolsTranslations.HarnessUI_StatusSaved, "Saved"), new Color(0.45f, 1f, 0.55f));
#endif
  }

  internal static string ResolveText(string? localized, string fallback) =>
    string.IsNullOrWhiteSpace(localized) ? fallback : localized!;

  [ExcludeFromCodeCoverage(Justification = "uGUI Text status setter glue.")]
  private void SetStatus(string message, Color color)
  {
    if (_statusText == null) return;
    _statusText.text = message;
    _statusText.color = color;
  }
}
