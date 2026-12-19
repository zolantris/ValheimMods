using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Bootstrap;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Compat;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Constants;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Serialization;
using ValheimVehicles.Serialization.Snapshots;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.UI;

/// <summary>
/// Modern tabbed uGUI Vehicle Panel modeled on RailUIPanel.
/// Consolidates Local Vehicle Settings, Vehicle Snapshots (Local / Public / Migrations),
/// Mod Info (Docs / Changelog / Additional Info), Debugger, and Commands.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class VehicleUIPanel : MonoBehaviour
{
  private static VehicleUIPanel? _instance;
  public static VehicleUIPanel Instance
  {
    get
    {
      if (_instance == null)
      {
        var go = new GameObject("ValheimVehicles_VehicleUIPanel");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<VehicleUIPanel>();
      }

      return _instance;
    }
  }

  public VehicleGuiState State { get; } = new();
  private IAdminPermissionProvider _adminProvider = SynchronizationManagerAdminProvider.Instance;

  private GameObject? _panelRoot;
  private Transform? _tabBarRoot;
  private Transform? _contentRoot;
  private Text? _titleText;
  private Text? _statusText;
  private float _openedRealtime;
  private string _activeDocRelativePath = "README.md";
  private readonly RaycastHit[] _lookHitBuffer = new RaycastHit[16];
  private readonly List<VehicleManager> _lookCandidates = new();
  private string _snapshotSearch = string.Empty;
  private SnapshotSortField _snapshotSortField = SnapshotSortField.Date;
  private bool _snapshotSortAscending;
  private List<RemoteVehicleDescriptor> _publicVehicles = new();
  private bool _isLoadingPublicVehicles;
  private string _publicLoadError = string.Empty;
  private bool _needsRebuildFromAsync;
  private readonly RemotePackSourceRegistry _remoteSources = new();
  private int _selectedRemoteSourceIndex;
  private bool _remoteSourcesLoaded;
  private string? _renamingSnapshotPath;
  private string? _colliderAuditSummary;

  private static readonly Color BgColor = new(0.09f, 0.11f, 0.14f, 0.96f);
  private static readonly Color TabActiveColor = new(0.22f, 0.34f, 0.48f, 1f);
  private static readonly Color TabInactiveColor = new(0.14f, 0.17f, 0.22f, 1f);
  private static readonly Color AdminGreenColor = new(0.32f, 0.85f, 0.45f, 1f);
  private static readonly Color AdminRedColor = new(0.92f, 0.32f, 0.32f, 1f);

  public void OpenPanel(VehicleGuiTab? targetTab = null, int? vehicleNetId = null)
  {
    EnsureBuilt();
    _colliderAuditSummary = null;
    State.Open(targetTab, vehicleNetId);
    _openedRealtime = Time.unscaledTime;
    if (_panelRoot != null)
    {
      _panelRoot.SetActive(true);
    }

    GUIManager.BlockInput(true);
    RebuildContent();
  }

  public void ClosePanel()
  {
    _colliderAuditSummary = null;
    State.Close();
    if (_panelRoot != null)
    {
      _panelRoot.SetActive(false);
    }

    GUIManager.BlockInput(false);
  }

  private void Update()
  {
    if (!State.IsOpen) return;
    if (_needsRebuildFromAsync)
    {
      _needsRebuildFromAsync = false;
      DecodePendingImagesOnMainThread();
      RebuildContent();
    }

    var elapsed = Time.unscaledTime - _openedRealtime;
    var consoleVisible = Console.IsVisible();
    if (Input.GetKeyDown(KeyCode.Escape) && State.CanCloseOnEscape(elapsed, consoleVisible))
    {
      ClosePanel();
    }
  }

  private void DecodePendingImagesOnMainThread()
  {
    List<KeyValuePair<string, byte[]>> batch;
    lock (_pendingImageBytes)
    {
      if (_pendingImageBytes.Count == 0) return;
      batch = _pendingImageBytes.ToList();
      _pendingImageBytes.Clear();
    }

    foreach (var kvp in batch)
    {
      var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
      if (ImageConversion.LoadImage(tex, kvp.Value, markNonReadable: true))
      {
        _remoteImageCache[kvp.Key] = tex;
      }
      else
      {
        Destroy(tex);
        _remoteImageCache[kvp.Key] = null;
      }
    }
  }

  private void OnDestroy()
  {
    if (State.IsOpen)
    {
      GUIManager.BlockInput(false);
    }

    if (_instance == this)
    {
      _instance = null;
    }
  }

  private void EnsureBuilt()
  {
    if (_panelRoot != null || GUIManager.CustomGUIFront == null) return;

    _panelRoot = new GameObject("VehicleUIPanelRoot", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
    _panelRoot.transform.SetParent(GUIManager.CustomGUIFront.transform, false);

    var rt = (RectTransform)_panelRoot.transform;
    rt.anchorMin = new Vector2(0.5f, 0.5f);
    rt.anchorMax = new Vector2(0.5f, 0.5f);
    rt.sizeDelta = new Vector2(
      Mathf.Clamp(Screen.width * 0.72f, 1080f, 1480f),
      Mathf.Clamp(Screen.height * 0.78f, 700f, 920f));

    var bg = _panelRoot.GetComponent<Image>();
    bg.color = BgColor;

    var layout = _panelRoot.GetComponent<VerticalLayoutGroup>();
    layout.padding = new RectOffset(16, 16, 16, 16);
    layout.spacing = 10f;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = true;
    layout.childForceExpandHeight = false;

    BuildHeader(_panelRoot.transform);
    BuildTabBar(_panelRoot.transform);
    BuildScrollBody(_panelRoot.transform);
    BuildStatusBar(_panelRoot.transform);
    PanelDragHandle.Attach(_panelRoot, rt);
    PanelResizeHandle.Attach(rt, new Vector2(760f, 520f), new Vector2(1800f, 1040f));
    _panelRoot.SetActive(false);
  }

  private void BuildHeader(Transform parent)
  {
    var header = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    header.transform.SetParent(parent, false);
    var le = header.GetComponent<LayoutElement>();
    le.minHeight = 44f;
    le.preferredHeight = 44f;
    le.flexibleHeight = 0f;

    var hl = header.GetComponent<HorizontalLayoutGroup>();
    hl.spacing = 12f;
    hl.childAlignment = TextAnchor.MiddleLeft;
    hl.childControlWidth = true;
    hl.childControlHeight = true;
    hl.childForceExpandWidth = false;
    hl.childForceExpandHeight = false;

    _titleText = CreateText(header.transform, $"Vehicle Panel: v{ValheimRAFT_API.GetPluginVersion()}", 24, Color.white);
    var titleLe = _titleText.gameObject.AddComponent<LayoutElement>();
    titleLe.flexibleWidth = 1f;
    titleLe.minHeight = 38f;
    titleLe.preferredHeight = 38f;

    if (_panelRoot != null)
    {
      PanelDragHandle.Attach(header, (RectTransform)_panelRoot.transform);
    }

    CreateButton(header.transform, "⚙", 52f, () =>
    {
      State.ToggleClientSettings();
      RebuildContent();
    }, true, centerText: true);

    CreateButton(header.transform, "Close", 120f, ClosePanel, true, centerText: true);
  }

  private void BuildTabBar(Transform parent)
  {
    var bar = new GameObject("TabBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    bar.transform.SetParent(parent, false);
    var le = bar.GetComponent<LayoutElement>();
    le.minHeight = 44f;
    le.preferredHeight = 44f;
    le.flexibleHeight = 0f;

    var hl = bar.GetComponent<HorizontalLayoutGroup>();
    hl.spacing = 8f;
    hl.childAlignment = TextAnchor.MiddleLeft;
    hl.childControlWidth = true;
    hl.childControlHeight = true;
    hl.childForceExpandWidth = true;
    hl.childForceExpandHeight = false;
    _tabBarRoot = bar.transform;
  }

  private void BuildScrollBody(Transform parent)
  {
    var body = new GameObject("Body", typeof(RectTransform), typeof(ScrollRect), typeof(Image), typeof(Mask), typeof(LayoutElement));
    body.transform.SetParent(parent, false);
    body.GetComponent<Image>().color = new Color(0.07f, 0.09f, 0.12f, 0.92f);
    var bodyLe = body.GetComponent<LayoutElement>();
    bodyLe.flexibleHeight = 1f;
    bodyLe.minHeight = 200f;

    var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
    content.transform.SetParent(body.transform, false);
    var contentRt = (RectTransform)content.transform;
    contentRt.anchorMin = new Vector2(0f, 1f);
    contentRt.anchorMax = new Vector2(1f, 1f);
    contentRt.pivot = new Vector2(0.5f, 1f);
    contentRt.anchoredPosition = Vector2.zero;
    contentRt.sizeDelta = Vector2.zero;
    var vl = content.GetComponent<VerticalLayoutGroup>();
    vl.padding = new RectOffset(16, 16, 16, 16);
    vl.spacing = 12f;
    vl.childControlWidth = true;
    vl.childControlHeight = true;
    vl.childForceExpandWidth = true;
    vl.childForceExpandHeight = false;

    content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    var sr = body.GetComponent<ScrollRect>();
    sr.content = (RectTransform)content.transform;
    sr.vertical = true;
    sr.horizontal = false;
    _contentRoot = content.transform;
  }

  private void BuildStatusBar(Transform parent)
  {
    var footer = new GameObject("StatusBar", typeof(RectTransform), typeof(LayoutElement));
    footer.transform.SetParent(parent, false);
    var le = footer.GetComponent<LayoutElement>();
    le.minHeight = 32f;
    le.preferredHeight = 32f;
    le.flexibleHeight = 0f;
    _statusText = CreateText(footer.transform, string.Empty, 16, AdminGreenColor);
    StretchRect((RectTransform)_statusText.transform, 4f, 0f);
  }

  private void RebuildContent()
  {
    if (_tabBarRoot == null || _contentRoot == null) return;

    ClearChildren(_tabBarRoot);
    ClearChildren(_contentRoot);

    AddTabButton("Local Settings", VehicleGuiTab.LocalSettings);
    AddTabButton("Snapshots", VehicleGuiTab.Snapshots);
    AddTabButton("Mod Info", VehicleGuiTab.ModInfo);
    AddTabButton("Debugger", VehicleGuiTab.Debugger);
    AddTabButton("Commands", VehicleGuiTab.Commands);

    if (State.IsClientSettingsOpen)
    {
      var settingsCard = CreateColumnCard(_contentRoot, "ClientSettingsCard");
      CreateText(settingsCard, "Client UI Settings", 19, Color.white);
      var row = CreateRow(settingsCard);
      CreateButton(row,
        State.AllowEscapeToClose ? "ESC to Close Panel: ON" : "ESC to Close Panel: OFF",
        300f,
        () =>
        {
          State.AllowEscapeToClose = !State.AllowEscapeToClose;
          State.SetSavedStatus($"allowEsc={State.AllowEscapeToClose}");
          RebuildContent();
        },
        true);
    }

    switch (State.ActiveTab)
    {
      case VehicleGuiTab.LocalSettings:
        RenderLocalSettings();
        break;
      case VehicleGuiTab.Snapshots:
        RenderSnapshots();
        break;
      case VehicleGuiTab.ModInfo:
        RenderModInfo();
        break;
      case VehicleGuiTab.Debugger:
        RenderDebugger();
        break;
      case VehicleGuiTab.Commands:
        RenderCommands();
        break;
    }

    RefreshStatusBar();
  }

  private void AddTabButton(string label, VehicleGuiTab tab)
  {
    if (_tabBarRoot == null) return;
    var btn = CreateButton(_tabBarRoot, label, 0f, () =>
    {
      State.SelectTab(tab);
      RebuildContent();
    }, true, centerText: true);
    var img = btn.GetComponent<Image>();
    if (img != null)
    {
      img.color = State.ActiveTab == tab ? TabActiveColor : TabInactiveColor;
    }
  }

  private VehicleTargetResolution<VehicleManager> ResolveTargetVehicle()
  {
    _lookCandidates.Clear();

    if (GameCamera.instance != null)
    {
      var camTransform = GameCamera.instance.transform;
      var hitCount = Physics.RaycastNonAlloc(
        camTransform.position,
        camTransform.forward,
        _lookHitBuffer,
        50f);

      for (var i = 0; i < hitCount; i++)
      {
        var col = _lookHitBuffer[i].collider;
        if (col == null) continue;
        var mgr = col.GetComponentInParent<VehicleManager>();
        if (mgr == null)
        {
          var pieces = col.GetComponentInParent<VehiclePiecesController>();
          if (pieces != null) mgr = pieces.Manager;
        }

        if (mgr != null)
        {
          _lookCandidates.Add(mgr);
        }
      }
    }

    VehicleManager? onboard = null;
    var helper = VehicleDebugHelpers.GetOnboardVehicleDebugHelper();
    if (helper != null)
    {
      onboard = helper.GetComponentInParent<VehicleManager>();
    }

    return VehicleTargetResolver.Resolve(_lookCandidates, onboard);
  }

  private void RenderLocalSettings()
  {
    if (_contentRoot == null) return;
    var resolution = ResolveTargetVehicle();
    if (!resolution.Success || resolution.Target == null)
    {
      CreateWrappedText(_contentRoot, resolution.ErrorMessage, 18, AdminRedColor);
      return;
    }

    var vehicle = resolution.Target;
    var (leftCol, rightCol) = CreateTwoColumns(_contentRoot);

    CreateText(leftCol, "General & Floatation", 20, Color.white);

    // Vehicle Name editor (persisted via VehicleCustomConfig.VehicleName)
    var nameInput = CreateLabeledInput(leftCol, "Vehicle Name", vehicle.VehicleName ?? string.Empty);
    CreateButton(leftCol, "Save Vehicle Name", 240f, () =>
    {
      var newName = nameInput.text.Trim();
      if (vehicle.VehicleConfigSync == null)
      {
        State.SetErrorStatus("VehicleConfigSync is unavailable.");
      }
      else if (string.IsNullOrWhiteSpace(newName))
      {
        State.SetErrorStatus("Vehicle name cannot be empty.");
      }
      else
      {
        var updated = new VehicleCustomConfig();
        updated.ApplyFrom(vehicle.VehicleConfigSync.Config);
        updated.VehicleName = newName;
        vehicle.VehicleConfigSync.Request_CommitConfigChange(updated);
        if (vehicle.m_nview != null && vehicle.m_nview.IsValid() && vehicle.m_nview.IsOwner())
        {
          vehicle.m_nview.GetZDO()?.Set(VehicleCustomConfig.Key_VehicleName, newName);
        }
        State.SetSavedStatus($"name={newName}");
      }
      RefreshStatusBar();
    }, true);

    // Water Floatation Height editor
    var hasCustomFloat = vehicle.HasCustomFloatationHeight;
    var floatHeightInput = CreateLabeledInput(leftCol, "Water Floatation Height",
      vehicle.CustomFloatationHeight.ToString("F2", CultureInfo.InvariantCulture));
    var floatRow = CreateRow(leftCol);
    CreateButton(floatRow, hasCustomFloat ? "Custom Floatation: ON" : "Custom Floatation: OFF", 240f, () =>
    {
      if (vehicle.VehicleConfigSync == null)
      {
        State.SetErrorStatus("VehicleConfigSync is unavailable.");
        RefreshStatusBar();
        return;
      }

      var next = !vehicle.HasCustomFloatationHeight;
      var h = float.TryParse(floatHeightInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
        ? parsed
        : vehicle.CustomFloatationHeight;
      vehicle.VehicleConfigSync.Request_SyncFloatationMode(next, h);
      State.SetSavedStatus($"customFloat={next}, height={h:F2}");
      RebuildContent();
    }, true);

    CreateButton(floatRow, "Apply Floatation Height", 220f, () =>
    {
      if (vehicle.VehicleConfigSync == null)
      {
        State.SetErrorStatus("VehicleConfigSync is unavailable.");
      }
      else if (!float.TryParse(floatHeightInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
      {
        State.SetErrorStatus("Invalid floatation height number.");
      }
      else
      {
        vehicle.VehicleConfigSync.Request_SyncFloatationMode(true, parsed);
        State.SetSavedStatus($"floatHeight={parsed:F2}");
      }
      RefreshStatusBar();
    }, true);

    // Right column: Land Vehicle / Variant settings
    CreateText(rightCol, $"Vehicle Variant: {vehicle.vehicleVariant}", 20, Color.white);
    if (vehicle.LandMovementController != null && vehicle.VehicleConfigSync != null)
    {
      var cfg = vehicle.VehicleConfigSync.Config;
      var treadDistInput = CreateLabeledInput(rightCol, "Tread Distance", cfg.TreadDistance.ToString("F2", CultureInfo.InvariantCulture));
      var treadLenInput = CreateLabeledInput(rightCol, "Tread Length", cfg.TreadLength.ToString("F2", CultureInfo.InvariantCulture));
      var treadScaleInput = CreateLabeledInput(rightCol, "Tread Scale X", cfg.TreadScaleX.ToString("F2", CultureInfo.InvariantCulture));

      CreateButton(rightCol, "Save Land Vehicle Settings", 280f, () =>
      {
        if (!float.TryParse(treadDistInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out var dist) ||
            !float.TryParse(treadLenInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out var len) ||
            !float.TryParse(treadScaleInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out var scaleX))
        {
          State.SetErrorStatus("Invalid numeric value in land vehicle settings.");
          RefreshStatusBar();
          return;
        }

        var updated = new VehicleCustomConfig();
        updated.ApplyFrom(vehicle.VehicleConfigSync.Config);
        updated.TreadDistance = dist;
        updated.TreadLength = len;
        updated.TreadScaleX = scaleX;
        vehicle.VehicleConfigSync.Request_CommitConfigChange(updated);
        State.SetSavedStatus($"treadDist={dist:F2}, treadLen={len:F2}, scaleX={scaleX:F2}");
        RefreshStatusBar();
      }, true);
    }
    else
    {
      CreateWrappedText(rightCol, "Land vehicle tread settings appear when targeting a land vehicle.", 15, Color.gray);
    }
  }

  private void RenderSnapshots()
  {
    if (_contentRoot == null) return;
    var subRow = CreateRow(_contentRoot);
    CreateSubTabButton(subRow, "Local", State.ActiveSnapshotsSubTab == SnapshotsSubTab.Local, () =>
    {
      State.SelectSnapshotsSubTab(SnapshotsSubTab.Local);
      RebuildContent();
    });
    CreateSubTabButton(subRow, "Public", State.ActiveSnapshotsSubTab == SnapshotsSubTab.Public, () =>
    {
      State.SelectSnapshotsSubTab(SnapshotsSubTab.Public);
      RebuildContent();
    });
    CreateSubTabButton(subRow, "Migrations", State.ActiveSnapshotsSubTab == SnapshotsSubTab.Migrations, () =>
    {
      State.SelectSnapshotsSubTab(SnapshotsSubTab.Migrations);
      RebuildContent();
    });

    if (State.ActiveSnapshotsSubTab == SnapshotsSubTab.Local)
    {
      RenderLocalSnapshots(_contentRoot);
    }
    else if (State.ActiveSnapshotsSubTab == SnapshotsSubTab.Public)
    {
      RenderPublicSnapshots(_contentRoot);
    }
    else
    {
      RenderMigrationSnapshots(_contentRoot);
    }
  }

  private static string GetSavedVehiclesFolder()
  {
    var dir = Path.Combine(Paths.ConfigPath, $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}", "SavedVehicles");
    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
    return dir;
  }

  private List<VehicleSnapshotCatalogEntry> LoadLocalSnapshotEntries()
  {
    var entries = new List<VehicleSnapshotCatalogEntry>();
    var folder = GetSavedVehiclesFolder();
    foreach (var file in Directory.GetFiles(folder, "*.json"))
    {
      var entry = new VehicleSnapshotCatalogEntry
      {
        FilePath = file,
        VehicleName = Path.GetFileNameWithoutExtension(file),
        SavedAtUtc = File.GetLastWriteTimeUtc(file)
      };

      try
      {
        var json = File.ReadAllText(file);
        var validation = VehicleSnapshotValidator.ValidateJson(json, entry.VehicleName);
        entry.SchemaVersion = validation.DetectedSchemaVersion;
        if (!validation.IsValid || validation.Document == null)
        {
          entry.HasParseError = true;
          entry.ParseErrorMessage = string.Join("; ", validation.Errors);
        }
        else
        {
          var doc = validation.Document;
          entry.VehicleName = string.IsNullOrWhiteSpace(doc.VehicleName) ? entry.VehicleName : doc.VehicleName;
          entry.PieceCount = doc.Pieces?.Count ?? 0;
          entry.ModVersion = doc.ModVersion ?? string.Empty;
          entry.OriginType = doc.Origin?.Type ?? VehicleSnapshotOriginType.Local;
          entry.OriginSource = doc.Origin?.Source ?? string.Empty;
          entry.PackName = doc.Origin?.PackName ?? string.Empty;
          entry.MissingMods = VehicleModDependencyChecker.FindMissingMods(doc, BepInExInstalledModProvider.Instance);
        }
      }
      catch (Exception ex)
      {
        entry.HasParseError = true;
        entry.ParseErrorMessage = ex.Message;
      }

      entries.Add(entry);
    }

    return entries;
  }

  private void RenderLocalSnapshots(Transform parent)
  {
    var adminBadge = VehicleAdminGate.Evaluate(_adminProvider);
    var actionRow = CreateRow(parent);
    CreateButton(actionRow, "Save Current Vehicle", 220f, () =>
    {
      VehicleStorageController.SaveClosestVehicle();
      State.SetSavedStatus("saved vehicle snapshot");
      RebuildContent();
    }, true);

    CreateButton(actionRow, "Open Folder", 150f, () =>
    {
      var folder = GetSavedVehiclesFolder();
      try
      {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
          FileName = folder,
          UseShellExecute = true
        });
        State.SetSavedStatus("opened SavedVehicles folder");
      }
      catch (Exception ex)
      {
        State.SetErrorStatus($"Could not open folder: {ex.Message}");
      }
      RefreshStatusBar();
    }, true);

    var searchInput = CreateInlineInput(actionRow, "Search...", _snapshotSearch, val =>
    {
      _snapshotSearch = val;
      RebuildContent();
    });

    CreateButton(actionRow, $"Sort: {_snapshotSortField} {(_snapshotSortAscending ? "▲" : "▼")}", 210f, () =>
    {
      _snapshotSortField = (SnapshotSortField)(((int)_snapshotSortField + 1) % 4);
      RebuildContent();
    }, true);

    CreateButton(actionRow, "Flip Order", 120f, () =>
    {
      _snapshotSortAscending = !_snapshotSortAscending;
      RebuildContent();
    }, true);

    var entries = VehicleSnapshotCatalogFilter.FilterAndSort(
      LoadLocalSnapshotEntries(), _snapshotSearch, _snapshotSortField, _snapshotSortAscending);

    if (entries.Count == 0)
    {
      CreateWrappedText(parent, $"No saved vehicles found in {GetSavedVehiclesFolder()}", 16, Color.gray);
      return;
    }

    foreach (var entry in entries)
    {
      var row = CreateRow(parent);
      var badges = string.Empty;
      if (entry.HasParseError) badges += $" [ERROR: {entry.ParseErrorMessage}]";
      if (entry.HasMissingMods) badges += $" [WARN: {entry.MissingMods.Count} missing mod(s)]";
      if (entry.NeedsMigration) badges += $" [Migrate v{entry.SchemaVersion}->v{VehicleSnapshotSchema.CurrentVersion}]";

      var originLabel = string.IsNullOrWhiteSpace(entry.PackName) ? entry.OriginType.ToString() : $"{entry.OriginType}:{entry.PackName}";
      var info = CreateText(row, $"{entry.VehicleName}  |  {entry.PieceCount} pcs  |  {originLabel}{badges}", 15,
        entry.HasParseError ? AdminRedColor : entry.HasMissingMods ? new Color(0.95f, 0.78f, 0.25f, 1f) : Color.white);
      info.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

      var fileNameNoExt = Path.GetFileNameWithoutExtension(entry.FilePath);
      if (string.Equals(_renamingSnapshotPath, entry.FilePath, StringComparison.OrdinalIgnoreCase))
      {
        var renameRow = CreateRow(parent);
        var renameInput = CreateInlineInput(renameRow, "New name...", fileNameNoExt, null);
        CreateButton(renameRow, "Save Name", 130f, () =>
        {
          if (VehicleSnapshotCatalogFilter.RenameSnapshotFile(entry.FilePath, renameInput.text, out _, out var err))
          {
            _renamingSnapshotPath = null;
            State.SetSavedStatus($"renamed to {renameInput.text.Trim()}");
            RebuildContent();
          }
          else
          {
            State.SetErrorStatus(err);
            RefreshStatusBar();
          }
        }, true);
        CreateButton(renameRow, "Cancel", 100f, () =>
        {
          _renamingSnapshotPath = null;
          RebuildContent();
        }, true);
      }
      else
      {
        var editSprite = LoadValheimVehicleAssets.VehicleSprites != null
          ? LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.EditIcon)
          : null;
        CreateIconButton(row, editSprite, "Edit", 48f, () =>
        {
          _renamingSnapshotPath = entry.FilePath;
          RebuildContent();
        }, true);
      }

      if (entry.NeedsMigration)
      {
        CreateButton(row, $"Migrate (v{entry.SchemaVersion}→v{VehicleSnapshotSchema.CurrentVersion})", 170f, () =>
        {
          var runner = new VehicleSnapshotMigrationRunner();
          var res = runner.MigrateFileWithBackup(entry.FilePath);
          if (res.Success) State.SetSavedStatus($"migrated {entry.VehicleName} to v{res.ToVersion} (backup created)");
          else State.SetErrorStatus(res.ErrorMessage ?? "Migration failed.");
          RebuildContent();
        }, true, centerText: true);
      }

      CreateButton(row, "Spawn", 100f, () =>
      {
        VehicleStorageController.SetSelectedVehicle(fileNameNoExt);
        VehicleStorageController.SpawnSelectedVehicle();
        State.SetSavedStatus($"spawned {entry.VehicleName}");
        RefreshStatusBar();
      }, adminBadge.IsInteractable && !entry.HasParseError);

      CreateButton(row, "Delete", 100f, () =>
      {
        if (File.Exists(entry.FilePath)) File.Delete(entry.FilePath);
        State.SetSavedStatus($"deleted {entry.VehicleName}");
        RebuildContent();
      }, true);
    }
  }

  private void EnsureRemoteSourcesLoaded()
  {
    if (_remoteSourcesLoaded) return;
    _remoteSourcesLoaded = true;
    var path = Path.Combine(Paths.ConfigPath, $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}", "RemoteVehicleSources.json");
    if (File.Exists(path))
    {
      try { _remoteSources.LoadFromJson(File.ReadAllText(path)); }
      catch { /* keep default source */ }
    }
  }

  private void SaveRemoteSources()
  {
    var dir = Path.Combine(Paths.ConfigPath, $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}");
    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "RemoteVehicleSources.json"), _remoteSources.SerializeJson());
  }

  private void RenderPublicSnapshots(Transform parent)
  {
    EnsureRemoteSourcesLoaded();
    if (_selectedRemoteSourceIndex >= _remoteSources.Sources.Count) _selectedRemoteSourceIndex = 0;
    var activeSource = _remoteSources.Sources[_selectedRemoteSourceIndex];

    // Source selector row
    var sourceRow = CreateRow(parent);
    for (var i = 0; i < _remoteSources.Sources.Count; i++)
    {
      var idx = i;
      var src = _remoteSources.Sources[i];
      CreateSubTabButton(sourceRow, $"{src.PackName} ({src.Branch})", idx == _selectedRemoteSourceIndex, () =>
      {
        _selectedRemoteSourceIndex = idx;
        _publicVehicles.Clear();
        RebuildContent();
      });
    }

    var topRow = CreateRow(parent);
    CreateButton(topRow, _isLoadingPublicVehicles ? "Loading..." : $"Refresh: {activeSource.PackName}", 320f, () =>
    {
      if (_isLoadingPublicVehicles) return;
      _isLoadingPublicVehicles = true;
      _publicLoadError = string.Empty;
      RebuildContent();
      _ = LoadPublicVehiclesAsync(activeSource);
    }, !_isLoadingPublicVehicles);

    if (_selectedRemoteSourceIndex > 0)
    {
      CreateButton(topRow, "Remove Source", 160f, () =>
      {
        _remoteSources.RemoveAt(_selectedRemoteSourceIndex);
        _selectedRemoteSourceIndex = 0;
        SaveRemoteSources();
        State.SetSavedStatus("removed remote source");
        RebuildContent();
      }, true);
    }

    // Add GitHub Remote Source (supports any branch!)
    var addCard = CreateColumnCard(parent, "AddRemoteSourceCard");
    CreateText(addCard, "Add Remote Pack Source (GitHub Branch or Thunderstore)", 17, Color.white);
    var ghRow = CreateRow(addCard);
    var packNameIn = CreateInlineInput(ghRow, "Pack Name", "My Branch Pack", null);
    var ownerRepoIn = CreateInlineInput(ghRow, "owner/repo", "zolantris/ValheimMods", null);
    var branchIn = CreateInlineInput(ghRow, "branch", "main", null);
    var pathIn = CreateInlineInput(ghRow, "folder", "vehicles", null);
    CreateButton(ghRow, "Add GitHub", 140f, () =>
    {
      if (!_remoteSources.AddGitHubSource(packNameIn.text, ownerRepoIn.text, branchIn.text, pathIn.text, out var err))
      {
        State.SetErrorStatus(err);
        RefreshStatusBar();
        return;
      }

      _selectedRemoteSourceIndex = _remoteSources.Sources.Count - 1;
      SaveRemoteSources();
      State.SetSavedStatus($"added {ownerRepoIn.text}@{branchIn.text}");
      RebuildContent();
    }, true);

    var tsRow = CreateRow(addCard);
    var tsNameIn = CreateInlineInput(tsRow, "Thunderstore Pack Name", string.Empty, null);
    var tsUrlIn = CreateInlineInput(tsRow, "https://.../manifest.json", string.Empty, null);
    CreateButton(tsRow, "Add Thunderstore", 180f, () =>
    {
      if (!_remoteSources.AddThunderstoreSource(tsNameIn.text, tsUrlIn.text, out var err))
      {
        State.SetErrorStatus(err);
        RefreshStatusBar();
        return;
      }

      _selectedRemoteSourceIndex = _remoteSources.Sources.Count - 1;
      SaveRemoteSources();
      State.SetSavedStatus("added Thunderstore source");
      RebuildContent();
    }, true);

    if (!string.IsNullOrWhiteSpace(_publicLoadError))
    {
      CreateWrappedText(parent, $"Error: {_publicLoadError}", 15, AdminRedColor);
    }

    if (_publicVehicles.Count == 0 && !_isLoadingPublicVehicles)
    {
      CreateWrappedText(parent, $"Click Refresh to list vehicles from {activeSource.PackName}.", 15, Color.gray);
      return;
    }

    foreach (var desc in _publicVehicles)
    {
      var row = CreateRow(parent);
      var lbl = CreateText(row, $"{desc.Name}  |  {desc.PackName} ({desc.OriginSource})", 15, Color.white);
      lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
      CreateButton(row, "Download", 130f, () =>
      {
        _ = DownloadPublicVehicleAsync(desc);
      }, true);
    }
  }

  private async Task LoadPublicVehiclesAsync(RemoteVehiclePackSource source)
  {
    try
    {
      var service = new RemoteVehiclePackService(new SystemNetRemoteHttpClient());
      var list = await service.ListVehiclesAsync(source).ConfigureAwait(false);
      _publicVehicles = list;
    }
    catch (Exception ex)
    {
      _publicLoadError = ex.Message;
    }
    finally
    {
      _isLoadingPublicVehicles = false;
      _needsRebuildFromAsync = true;
    }
  }

  private async Task DownloadPublicVehicleAsync(RemoteVehicleDescriptor desc)
  {
    try
    {
      var service = new RemoteVehiclePackService(new SystemNetRemoteHttpClient());
      var res = await service.DownloadAndSanitizeAsync(desc).ConfigureAwait(false);
      if (!res.Success || string.IsNullOrWhiteSpace(res.SerializedJson))
      {
        State.SetErrorStatus(res.ErrorMessage ?? "Download failed.");
      }
      else
      {
        var outPath = Path.Combine(GetSavedVehiclesFolder(), $"{desc.Name}.json");
        File.WriteAllText(outPath, res.SerializedJson);
        State.SetSavedStatus($"downloaded {desc.Name}");
      }
    }
    catch (Exception ex)
    {
      State.SetErrorStatus(ex.Message);
    }
    finally
    {
      _needsRebuildFromAsync = true;
    }
  }

  private void RenderMigrationSnapshots(Transform parent)
  {
    var runner = new VehicleSnapshotMigrationRunner();
    var pending = LoadLocalSnapshotEntries().Where(e => e.NeedsMigration).ToList();

    if (pending.Count == 0)
    {
      CreateWrappedText(parent, $"All local snapshots are up to date (Schema v{VehicleSnapshotSchema.CurrentVersion}).", 16, AdminGreenColor);
      return;
    }

    CreateWrappedText(parent,
      "Migrations upgrade older snapshot JSON files to the current schema (creating a .bak backup automatically).",
      16, new Color(0.85f, 0.90f, 0.96f, 1f));

    foreach (var step in runner.GetPendingMigrations(1))
    {
      CreateWrappedText(parent, $"  • v{step.FromVersion} → v{step.ToVersion}: {step.Description}", 15, Color.gray);
    }

    CreateButton(parent, $"Migrate All ({pending.Count})", 240f, () =>
    {
      var migrated = 0;
      foreach (var item in pending)
      {
        if (runner.MigrateFileWithBackup(item.FilePath).Success) migrated++;
      }
      State.SetSavedStatus($"migrated {migrated}/{pending.Count} snapshots");
      RebuildContent();
    }, true);

    foreach (var item in pending)
    {
      var row = CreateRow(parent);
      var lbl = CreateText(row, $"{item.VehicleName}  (v{item.SchemaVersion} -> v{VehicleSnapshotSchema.CurrentVersion})", 15, Color.white);
      lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
      CreateButton(row, "Migrate", 120f, () =>
      {
        var res = runner.MigrateFileWithBackup(item.FilePath);
        if (res.Success) State.SetSavedStatus($"migrated {item.VehicleName}");
        else State.SetErrorStatus(res.ErrorMessage ?? "Migration failed.");
        RebuildContent();
      }, true);
    }
  }

  private sealed class SystemNetRemoteHttpClient : IRemoteHttpClient
  {
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
      var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
      c.DefaultRequestHeaders.UserAgent.ParseAdd("ValheimVehicles-Mod/1.0");
      return c;
    }

    public Task<string> GetStringAsync(string url) => Client.GetStringAsync(url);

    public async Task<long?> GetContentLengthAsync(string url)
    {
      using var req = new HttpRequestMessage(HttpMethod.Head, url);
      using var resp = await Client.SendAsync(req).ConfigureAwait(false);
      return resp.Content.Headers.ContentLength;
    }
  }

  private static InputField CreateLabeledInput(Transform parent, string label, string initialValue)
  {
    var row = CreateRow(parent);
    var lbl = CreateText(row, label, 16, Color.white);
    var lblLe = lbl.gameObject.AddComponent<LayoutElement>();
    lblLe.minWidth = 200f;
    lblLe.preferredWidth = 220f;
    lblLe.flexibleWidth = 0f;
    return CreateInlineInput(row, string.Empty, initialValue, null);
  }

  private static InputField CreateInlineInput(Transform parent, string placeholder, string initialValue, Action<string>? onEndEdit)
  {
    var go = new GameObject("InputField", typeof(RectTransform), typeof(Image), typeof(InputField), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var le = go.GetComponent<LayoutElement>();
    le.minHeight = 38f;
    le.preferredHeight = 38f;
    le.flexibleWidth = 1f;
    go.GetComponent<Image>().color = new Color(0.16f, 0.20f, 0.26f, 1f);

    var textComp = CreateText(go.transform, initialValue, 16, Color.white);
    StretchRect((RectTransform)textComp.transform, 8f, 4f);

    var phComp = CreateText(go.transform, placeholder, 16, Color.gray);
    StretchRect((RectTransform)phComp.transform, 8f, 4f);

    var input = go.GetComponent<InputField>();
    input.textComponent = textComp;
    input.placeholder = phComp;
    input.text = initialValue;
    if (onEndEdit != null)
    {
      input.onEndEdit.AddListener(val => onEndEdit(val));
    }

    return input;
  }

  private void RenderModInfo()
  {
    if (_contentRoot == null) return;
    CreateText(_contentRoot, $"ValheimRAFT / ValheimVehicles v{ValheimRAFT_API.GetPluginVersion()}", 20, Color.white);
    var subRow = CreateRow(_contentRoot);
    CreateSubTabButton(subRow, "Docs", State.ActiveModInfoSubTab == ModInfoSubTab.Docs, () =>
    {
      _activeDocRelativePath = "README.md";
      State.SelectModInfoSubTab(ModInfoSubTab.Docs);
      RebuildContent();
    });
    CreateSubTabButton(subRow, "Changelog", State.ActiveModInfoSubTab == ModInfoSubTab.Changelog, () =>
    {
      State.SelectModInfoSubTab(ModInfoSubTab.Changelog);
      RebuildContent();
    });
    CreateSubTabButton(subRow, "Additional Info", State.ActiveModInfoSubTab == ModInfoSubTab.AdditionalInfo, () =>
    {
      State.SelectModInfoSubTab(ModInfoSubTab.AdditionalInfo);
      RebuildContent();
    });

    switch (State.ActiveModInfoSubTab)
    {
      case ModInfoSubTab.Docs:
        if (!string.Equals(_activeDocRelativePath, "README.md", StringComparison.OrdinalIgnoreCase))
        {
          var navRow = CreateRow(_contentRoot);
          CreateButton(navRow, "< Back to README.md", 220f, () =>
          {
            _activeDocRelativePath = "README.md";
            RebuildContent();
          }, true);
        }

        RenderMarkdownFile(_contentRoot, _activeDocRelativePath,
          "# ValheimRAFT / ValheimVehicles\n\nNo local README.md was found in the plugin folder.\n\n[View README on GitHub](https://github.com/zolantris/ValheimMods)");
        break;

      case ModInfoSubTab.Changelog:
        RenderMarkdownFile(_contentRoot, "CHANGELOG.md",
          "# Changelog\n\nNo local CHANGELOG.md was found in the plugin folder.\n\n[View Releases on GitHub](https://github.com/zolantris/ValheimMods/releases)");
        break;

      case ModInfoSubTab.AdditionalInfo:
        RenderAdditionalBinaryInfo(_contentRoot);
        break;
    }
  }

  private void CreateSubTabButton(Transform parent, string label, bool active, Action onClick)
  {
    var btn = CreateButton(parent, label, 0f, onClick, true, centerText: true);
    var img = btn.GetComponent<Image>();
    if (img != null) img.color = active ? TabActiveColor : TabInactiveColor;
  }

  private void RenderMarkdownFile(Transform parent, string relativePath, string fallbackMarkdown)
  {
    var content = TryReadPluginMarkdownFile(relativePath) ?? fallbackMarkdown;
    var blocks = MarkdownDocumentParser.Parse(content);

    foreach (var block in blocks)
    {
      switch (block.Kind)
      {
        case MarkdownBlockKind.Heading:
          var size = block.HeadingLevel == 1 ? 22 : block.HeadingLevel == 2 ? 19 : 17;
          CreateWrappedText(parent, block.Text, size, new Color(0.86f, 0.93f, 1f, 1f));
          RenderInlineLinks(parent, block.Links);
          break;
        case MarkdownBlockKind.BulletItem:
          if (block.Links.Count == 1 && block.Text == $"<color=#78B8FF>{block.Links[0].Label}</color>")
          {
            RenderInlineLinks(parent, block.Links, "  • ↗ ");
          }
          else
          {
            CreateWrappedText(parent, $"  • {block.Text}", 16, Color.white);
            RenderInlineLinks(parent, block.Links);
          }
          break;
        case MarkdownBlockKind.CodeBlock:
          var codeCard = CreateColumnCard(parent, "CodeBlock");
          CreateWrappedText(codeCard, block.Text, 14, new Color(0.75f, 0.95f, 0.80f, 1f));
          break;
        case MarkdownBlockKind.SubReadmeLink:
          CreateHyperlink(parent, $"  • {block.Text}", () =>
          {
            _activeDocRelativePath = block.Url;
            RebuildContent();
          });
          break;
        case MarkdownBlockKind.ExternalLink:
          var prefix = block.IsVideoLink ? "  ▶ " : "  ↗ ";
          CreateHyperlink(parent, $"{prefix}{block.Text}", () =>
          {
            Application.OpenURL(block.Url);
            State.SetSavedStatus($"opened {block.Url}");
            RefreshStatusBar();
          });
          break;
        case MarkdownBlockKind.Image:
          RenderMarkdownImage(parent, block.Url, block.Text, block.ImageWidth);
          break;
        case MarkdownBlockKind.TableRow:
          RenderMarkdownTableRow(parent, block.Cells);
          break;
        default:
          CreateWrappedText(parent, block.Text, 16, new Color(0.90f, 0.92f, 0.95f, 1f));
          RenderInlineLinks(parent, block.Links);
          break;
      }
    }
  }

  private void RenderInlineLinks(Transform parent, List<MarkdownInlineLink> links, string prefix = "  ↗ ")
  {
    if (links == null || links.Count == 0) return;
    foreach (var link in links)
    {
      var url = link.Url;
      var label = link.Label;
      CreateHyperlink(parent, $"{prefix}{label}", () =>
      {
        if (MarkdownDocumentParser.IsSubReadmeLink(url))
        {
          _activeDocRelativePath = url;
          RebuildContent();
        }
        else
        {
          Application.OpenURL(url);
        }
      });
    }
  }

  private static Button CreateHyperlink(Transform parent, string label, Action onClick)
  {
    var go = new GameObject("Hyperlink", typeof(RectTransform), typeof(Text), typeof(Button), typeof(LayoutElement));
    go.transform.SetParent(parent, false);

    var le = go.GetComponent<LayoutElement>();
    le.minHeight = 28f;
    le.preferredHeight = 28f;
    le.flexibleHeight = 0f;

    var txt = go.GetComponent<Text>();
    txt.text = label;
    txt.fontSize = 18;
    txt.resizeTextMinSize = 16;
    txt.color = new Color(0.42f, 0.72f, 1f, 1f);
    txt.font = GUIManager.Instance != null ? GUIManager.Instance.AveriaSerif : Resources.GetBuiltinResource<Font>("Arial.ttf");
    txt.alignment = TextAnchor.MiddleLeft;
    txt.horizontalOverflow = HorizontalWrapMode.Wrap;
    txt.verticalOverflow = VerticalWrapMode.Overflow;

    var btn = go.GetComponent<Button>();
    btn.targetGraphic = txt;
    var colors = btn.colors;
    colors.normalColor = new Color(0.42f, 0.72f, 1f, 1f);
    colors.highlightedColor = new Color(0.70f, 0.88f, 1f, 1f);
    colors.pressedColor = new Color(0.30f, 0.56f, 0.85f, 1f);
    btn.colors = colors;
    btn.onClick.AddListener(() =>
    {
      if (_instance != null) _instance.State.MarkInteracted();
      onClick();
    });

    return btn;
  }

  private static readonly Dictionary<string, Texture2D?> _remoteImageCache = new(StringComparer.OrdinalIgnoreCase);

  private void RenderMarkdownTableRow(Transform parent, List<MarkdownTableCell> cells)
  {
    if (cells.Count == 0) return;
    var rowGo = new GameObject("TableRow", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    rowGo.transform.SetParent(parent, false);
    rowGo.GetComponent<Image>().color = new Color(0.11f, 0.14f, 0.19f, 0.75f);
    var rowLe = rowGo.GetComponent<LayoutElement>();
    rowLe.minHeight = 56f;
    rowLe.flexibleHeight = 0f;

    var hl = rowGo.GetComponent<HorizontalLayoutGroup>();
    hl.padding = new RectOffset(10, 10, 8, 8);
    hl.spacing = 12f;
    hl.childAlignment = TextAnchor.MiddleLeft;
    hl.childControlWidth = true;
    hl.childControlHeight = true;
    hl.childForceExpandWidth = false;
    hl.childForceExpandHeight = false;

    for (var i = 0; i < cells.Count; i++)
    {
      var cell = cells[i];
      if (!string.IsNullOrWhiteSpace(cell.ImageUrl))
      {
        var constrainedW = Mathf.Clamp(cell.ImageWidth ?? 120, 48, 200);
        RenderMarkdownImage(rowGo.transform, cell.ImageUrl, cell.ImageAlt, constrainedW);
      }
      else
      {
        var txt = CreateWrappedText(rowGo.transform, cell.Text, cell.IsHeader ? 18 : 16,
          cell.IsHeader ? new Color(0.86f, 0.93f, 1f, 1f) : Color.white);
        var cellLe = txt.gameObject.AddComponent<LayoutElement>();
        if (i == 0 && cells.Count >= 3)
        {
          cellLe.minWidth = 200f;
          cellLe.preferredWidth = 240f;
          cellLe.flexibleWidth = 0f;
        }
        else if (i == 1 && cells.Count >= 3)
        {
          cellLe.minWidth = 110f;
          cellLe.preferredWidth = 120f;
          cellLe.flexibleWidth = 0f;
        }
        else
        {
          cellLe.flexibleWidth = 1f;
        }
      }
    }
  }

  private void RenderMarkdownImage(Transform parent, string url, string altText, int? requestedWidth)
  {
    var width = Mathf.Clamp(requestedWidth ?? 200, 48, 320);
    var holder = new GameObject("MarkdownImage", typeof(RectTransform), typeof(LayoutElement));
    holder.transform.SetParent(parent, false);
    var le = holder.GetComponent<LayoutElement>();
    le.minWidth = width;
    le.preferredWidth = width;
    le.minHeight = Mathf.Min(width, 160);
    le.preferredHeight = Mathf.Min(width, 160);
    le.flexibleWidth = 0f;

    if (_remoteImageCache.TryGetValue(url, out var cachedTex))
    {
      if (cachedTex != null)
      {
        var raw = holder.AddComponent<RawImage>();
        raw.texture = cachedTex;
        return;
      }

      CreateWrappedText(holder.transform, string.IsNullOrWhiteSpace(altText) ? "[Image unavailable]" : $"[{altText}]", 15, Color.gray);
      return;
    }

    CreateWrappedText(holder.transform, string.IsNullOrWhiteSpace(altText) ? "[Loading image...]" : $"[{altText}]", 15, Color.gray);
    _ = FetchMarkdownImageAsync(url);
  }

  private async Task FetchMarkdownImageAsync(string url)
  {
    try
    {
      var client = new SystemNetRemoteHttpClient();
      var len = await client.GetContentLengthAsync(url).ConfigureAwait(false);
      if (len.HasValue && !MarkdownDocumentParser.CanEmbedImage(len))
      {
        _remoteImageCache[url] = null;
        _needsRebuildFromAsync = true;
        return;
      }

      using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
      var bytes = await http.GetByteArrayAsync(url).ConfigureAwait(false);
      if (!MarkdownDocumentParser.CanEmbedImage(bytes.Length))
      {
        _remoteImageCache[url] = null;
        _needsRebuildFromAsync = true;
        return;
      }

      // Queue texture decode on main thread via pending bytes
      lock (_pendingImageBytes)
      {
        _pendingImageBytes[url] = bytes;
      }
      _needsRebuildFromAsync = true;
    }
    catch
    {
      _remoteImageCache[url] = null;
      _needsRebuildFromAsync = true;
    }
  }

  private readonly Dictionary<string, byte[]> _pendingImageBytes = new(StringComparer.OrdinalIgnoreCase);

  private void RenderAdditionalBinaryInfo(Transform parent)
  {
    var detected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
    {
      var name = asm.GetName();
      if (!string.IsNullOrWhiteSpace(name.Name) && name.Version != null)
      {
        detected[name.Name] = name.Version.ToString();
      }
    }

    if (Chainloader.PluginInfos != null)
    {
      foreach (var kvp in Chainloader.PluginInfos)
      {
        var meta = kvp.Value?.Metadata;
        if (meta != null && !string.IsNullOrWhiteSpace(meta.Name) && meta.Version != null)
        {
          detected[meta.Name] = meta.Version.ToString();
        }
      }
    }

    var required = ModBinaryInfoService.GetDefaultRequiredBinaries(ValheimRAFT_API.GetPluginVersion());
    var reports = ModBinaryInfoService.EvaluateBinaries(required, detected);

    CreateWrappedText(parent, "Detected vs Required Binaries", 19, Color.white);
    foreach (var report in reports)
    {
      var row = CreateRow(parent);
      var statusColor = report.Status == BinaryVersionStatus.Ok
        ? AdminGreenColor
        : report.Status == BinaryVersionStatus.Outdated
          ? new Color(0.95f, 0.78f, 0.25f, 1f)
          : AdminRedColor;

      var label = CreateText(row, $"{report.AssemblyName}   (Required: {report.RequiredVersion} | Detected: {report.DetectedVersion})", 16, Color.white);
      var labelLe = label.gameObject.AddComponent<LayoutElement>();
      labelLe.flexibleWidth = 1f;

      var statusTxt = CreateText(row, $"[{report.Status}]", 16, statusColor);
      var statusLe = statusTxt.gameObject.AddComponent<LayoutElement>();
      statusLe.minWidth = 110f;
      statusLe.preferredWidth = 120f;
      statusLe.flexibleWidth = 0f;
    }
  }

  private static string? TryReadPluginMarkdownFile(string relativePath)
  {
    try
    {
      var asmDir = Path.GetDirectoryName(typeof(ValheimVehiclesPlugin).Assembly.Location);
      if (string.IsNullOrWhiteSpace(asmDir)) return null;

      var candidates = new[]
      {
        Path.Combine(asmDir, relativePath),
        Path.Combine(asmDir, "..", relativePath)
      };

      foreach (var candidate in candidates)
      {
        var full = Path.GetFullPath(candidate);
        if (File.Exists(full))
        {
          return File.ReadAllText(full);
        }
      }
    }
    catch
    {
      // Fall back cleanly if disk access fails.
    }

    return null;
  }

  private void RenderDebugger()
  {
    if (_contentRoot == null) return;
    var adminBadge = VehicleAdminGate.Evaluate(_adminProvider);

    var (leftCol, rightCol) = CreateTwoColumns(_contentRoot);

    CreateText(leftCol, "Maintenance & Physics", 20, Color.white);
    CreateAdminActionRow(leftCol, "Toggle Creative Mode", adminBadge, () =>
    {
      VehicleCommands.ToggleCreativeMode();
      State.SetSavedStatus("toggled creative mode");
      RefreshStatusBar();
    });

    if (ModEnvironment.IsDebug)
    {
      CreateAdminActionRow(leftCol, "Rebuild Vehicle Bounds (Dev)", adminBadge, () =>
      {
        var resolution = ResolveTargetVehicle();
        if (!resolution.Success || resolution.Target == null || resolution.Target.PiecesController == null)
        {
          State.SetErrorStatus(resolution.Success ? "Target vehicle has no PiecesController." : resolution.ErrorMessage);
        }
        else
        {
          resolution.Target.PiecesController.ForceRebuildBounds();
          State.SetSavedStatus("rebuilt vehicle bounds");
        }
        RefreshStatusBar();
      });
    }

    CreateButton(leftCol, "Hull Debugger (Convex Hull)", 280f, () =>
    {
      VehicleGui.ToggleConvexHullDebugger();
      State.SetSavedStatus("toggled convex hull debugger");
      RefreshStatusBar();
    }, true);

    CreateButton(leftCol, "Physics / Collider Debugger", 280f, () =>
    {
      VehicleGui.ToggleColliderDebugger();
      State.SetSavedStatus("toggled collider/physics debugger");
      RefreshStatusBar();
    }, true);

    CreateButton(leftCol, "Scan Collider Conflicts", 280f, () =>
    {
      RunVehicleColliderAudit(false);
    }, true);

    CreateButton(leftCol, "Auto-Ignore Collider Conflicts", 280f, () =>
    {
      RunVehicleColliderAudit(true);
    }, true);

    if (!string.IsNullOrEmpty(_colliderAuditSummary))
    {
      CreateWrappedText(leftCol, _colliderAuditSummary!, 14, new Color(0.95f, 0.88f, 0.65f, 1f));
    }

    CreateAdminActionRow(leftCol, "Flip Ship", adminBadge, () =>
    {
      var helper = VehicleDebugHelpers.GetOnboardVehicleDebugHelper();
      if (helper == null)
      {
        State.SetErrorStatus("Must be onboard a vehicle to flip it.");
      }
      else
      {
        helper.FlipShip();
        State.SetSavedStatus("flipped ship");
      }
      RefreshStatusBar();
    });

    CreateText(rightCol, "Destructive Actions", 20, AdminRedColor);
    CreateWrappedText(rightCol, VehicleSailRemovalService.SailDeletionCubeWarning, 15, AdminRedColor);

    var confirmSails = State.PendingConfirmationAction == "delete_sails";
    CreateDestructiveConfirmRow(rightCol,
      confirmSails ? "Confirm: Delete All Sails?" : "Delete All Sails on Vehicle",
      confirmSails,
      adminBadge,
      () =>
      {
        if (!confirmSails)
        {
          State.RequestConfirmation("delete_sails");
          RebuildContent();
          return;
        }

        State.ClearConfirmation();
        var resolution = ResolveTargetVehicle();
        if (!resolution.Success || resolution.Target == null || resolution.Target.PiecesController == null)
        {
          State.SetErrorStatus(resolution.Success ? "Target vehicle has no PiecesController." : resolution.ErrorMessage);
          RebuildContent();
          return;
        }

        var result = VehicleSailRemovalService.DeleteAllSails(new UnityVehicleSailTarget(resolution.Target), adminBadge.IsAdmin);
        if (result.Success) State.SetSavedStatus(result.Message);
        else State.SetErrorStatus(result.Message);
        RebuildContent();
      });

    var confirmVehicle = State.PendingConfirmationAction == "delete_vehicle";
    CreateDestructiveConfirmRow(rightCol,
      confirmVehicle ? "Confirm: Delete Vehicle?" : "Delete Vehicle",
      confirmVehicle,
      adminBadge,
      () =>
      {
        if (!confirmVehicle)
        {
          State.RequestConfirmation("delete_vehicle");
          RebuildContent();
          return;
        }

        State.ClearConfirmation();
        VehicleCommands.DestroyCurrentVehicle();
        State.SetSavedStatus("deleted vehicle");
        RebuildContent();
      });
  }

  private void RunVehicleColliderAudit(bool autoIgnore)
  {
    var resolution = ResolveTargetVehicle();
    if (!resolution.Success || resolution.Target == null)
    {
      State.SetErrorStatus(resolution.Success ? "No target vehicle found." : resolution.ErrorMessage);
      RefreshStatusBar();
      return;
    }

    var target = resolution.Target;
    var piecesTransform = target.PiecesController != null ? target.PiecesController.transform : null;
    var colliders = target.GetComponentsInChildren<Collider>(false);
    var entries = new List<ColliderAuditEntry>(colliders.Length);
    var colliderById = new Dictionary<int, Collider>(colliders.Length);

    for (var i = 0; i < colliders.Length; i++)
    {
      var col = colliders[i];
      if (col == null) continue;
      var go = col.gameObject;
      if (go == null) continue;

      var category = piecesTransform != null && col.transform.IsChildOf(piecesTransform)
        ? "Piece"
        : "Vehicle";

      colliderById[i] = col;
      entries.Add(new ColliderAuditEntry(
        i,
        go.name,
        category,
        go.layer,
        col.enabled && go.activeInHierarchy,
        col.isTrigger,
        col.bounds));
    }

    var report = VehicleColliderAuditService.Audit(
      entries,
      (idA, idB) =>
        colliderById.TryGetValue(idA, out var colA) &&
        colliderById.TryGetValue(idB, out var colB) &&
        colA != null &&
        colB != null &&
        Physics.GetIgnoreCollision(colA, colB),
      Physics.GetIgnoreLayerCollision);

    if (autoIgnore && report.Conflicts.Count > 0)
    {
      var ignoredCount = 0;
      for (var i = 0; i < report.Conflicts.Count; i++)
      {
        var conflict = report.Conflicts[i];
        if (colliderById.TryGetValue(conflict.First.Id, out var colA) &&
            colliderById.TryGetValue(conflict.Second.Id, out var colB) &&
            colA != null &&
            colB != null)
        {
          Physics.IgnoreCollision(colA, colB, true);
          ignoredCount++;
        }
      }

      report = VehicleColliderAuditService.Audit(
        entries,
        (idA, idB) =>
          colliderById.TryGetValue(idA, out var colA) &&
          colliderById.TryGetValue(idB, out var colB) &&
          colA != null &&
          colB != null &&
          Physics.GetIgnoreCollision(colA, colB),
        Physics.GetIgnoreLayerCollision);

      State.SetSavedStatus($"auto-ignored {ignoredCount} collider pair(s); {report.Conflicts.Count} remaining");
    }
    else
    {
      State.SetSavedStatus($"collider scan: {report.Conflicts.Count} conflict(s), {report.OverlappingConflictCount} overlapping");
    }

    _colliderAuditSummary = VehicleColliderAuditService.FormatSummary(report, 10);
    if (report.Conflicts.Count > 0)
    {
      Zolantris.Shared.LoggerProvider.LogWarning($"[VehicleColliderAudit] {VehicleColliderAuditService.FormatSummary(report, 50)}");
    }
    else
    {
      Zolantris.Shared.LoggerProvider.LogInfo($"[VehicleColliderAudit] {_colliderAuditSummary}");
    }

    RebuildContent();
  }

  private void CreateDestructiveConfirmRow(
    Transform parent,
    string label,
    bool isConfirming,
    AdminGateBadge badge,
    Action onClick)
  {
    var row = CreateRow(parent);
    var btn = CreateButton(row, label, 300f, onClick, badge.IsInteractable);
    if (isConfirming && badge.IsInteractable)
    {
      var img = btn.GetComponent<Image>();
      if (img != null) img.color = new Color(0.55f, 0.16f, 0.16f, 1f);
    }

    var badgeTxt = CreateText(row, badge.BadgeText, 16, badge.IsAdmin ? AdminGreenColor : AdminRedColor);
    var badgeLe = badgeTxt.gameObject.AddComponent<LayoutElement>();
    badgeLe.minWidth = 110f;
    badgeLe.preferredWidth = 120f;
    badgeLe.flexibleWidth = 0f;
  }

  private sealed class UnityVehicleSailTarget : IVehicleSailTarget
  {
    private readonly VehicleManager _vehicle;
    public UnityVehicleSailTarget(VehicleManager vehicle) => _vehicle = vehicle;

    public int DeleteAllSails()
    {
      if (_vehicle == null || _vehicle.PiecesController == null) return 0;
      var sails = _vehicle.PiecesController.GetComponentsInChildren<SailComponent>(true);
      var count = 0;
      foreach (var sail in sails)
      {
        if (sail == null) continue;
        var nview = sail.GetComponent<ZNetView>();
        if (nview != null && ZNetScene.instance != null)
        {
          ZNetScene.instance.Destroy(nview.gameObject);
        }
        else
        {
          Destroy(sail.gameObject);
        }
        count++;
      }
      return count;
    }
  }

  private static Text CreateWrappedText(Transform parent, string value, int fontSize, Color color)
  {
    var txt = CreateText(parent, value, fontSize, color);
    txt.horizontalOverflow = HorizontalWrapMode.Wrap;
    txt.verticalOverflow = VerticalWrapMode.Overflow;
    return txt;
  }

  private void RenderCommands()
  {
    if (_contentRoot == null) return;
    CreateText(_contentRoot, "Grouped Vehicle Commands", 18, Color.white);
  }

  private void CreateAdminActionRow(Transform parent, string label, AdminGateBadge badge, Action onClick)
  {
    var row = CreateRow(parent);
    CreateButton(row, label, 280f, onClick, badge.IsInteractable);
    var badgeTxt = CreateText(row, badge.BadgeText, 16, badge.IsAdmin ? AdminGreenColor : AdminRedColor);
    var badgeLe = badgeTxt.gameObject.AddComponent<LayoutElement>();
    badgeLe.minWidth = 110f;
    badgeLe.preferredWidth = 120f;
    badgeLe.flexibleWidth = 0f;
  }

  private void RefreshStatusBar()
  {
    if (_statusText == null) return;
    _statusText.text = State.StatusMessage;
    _statusText.color = State.StatusIsError ? AdminRedColor : AdminGreenColor;
  }

  private static (Transform left, Transform right) CreateTwoColumns(Transform parent)
  {
    var container = new GameObject("Columns", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    container.transform.SetParent(parent, false);
    var hl = container.GetComponent<HorizontalLayoutGroup>();
    hl.spacing = 20f;
    hl.childControlWidth = true;
    hl.childControlHeight = true;
    hl.childForceExpandWidth = true;
    hl.childForceExpandHeight = false;

    return (CreateColumnCard(container.transform, "LeftColumn"), CreateColumnCard(container.transform, "RightColumn"));
  }

  private static Transform CreateColumnCard(Transform parent, string name)
  {
    var card = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    card.transform.SetParent(parent, false);
    card.GetComponent<Image>().color = new Color(0.11f, 0.14f, 0.18f, 0.85f);
    card.GetComponent<LayoutElement>().flexibleWidth = 1f;

    var vl = card.GetComponent<VerticalLayoutGroup>();
    vl.padding = new RectOffset(14, 14, 14, 14);
    vl.spacing = 10f;
    vl.childControlWidth = true;
    vl.childControlHeight = true;
    vl.childForceExpandWidth = true;
    vl.childForceExpandHeight = false;
    return card.transform;
  }

  private static Transform CreateRow(Transform parent)
  {
    var row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    row.transform.SetParent(parent, false);
    var le = row.GetComponent<LayoutElement>();
    le.minHeight = 40f;
    le.preferredHeight = 40f;
    le.flexibleHeight = 0f;
    var hl = row.GetComponent<HorizontalLayoutGroup>();
    hl.spacing = 10f;
    hl.childAlignment = TextAnchor.MiddleLeft;
    hl.childControlWidth = true;
    hl.childControlHeight = true;
    hl.childForceExpandWidth = false;
    hl.childForceExpandHeight = false;
    return row.transform;
  }

  private static Text CreateText(Transform parent, string value, int fontSize, Color color)
  {
    var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
    go.transform.SetParent(parent, false);
    var txt = go.GetComponent<Text>();
    txt.text = value;
    txt.fontSize = Mathf.Max(18, fontSize + 2);
    txt.resizeTextMinSize = 16;
    txt.color = color;
    txt.font = GUIManager.Instance != null ? GUIManager.Instance.AveriaSerif : Resources.GetBuiltinResource<Font>("Arial.ttf");
    txt.alignment = TextAnchor.MiddleLeft;
    return txt;
  }

  private static Button CreateButton(Transform parent, string label, float width, Action onClick, bool interactable, bool centerText = false)
  {
    var go = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var le = go.GetComponent<LayoutElement>();
    le.minHeight = 44f;
    le.preferredHeight = 44f;
    le.flexibleHeight = 0f;
    if (width > 0f)
    {
      le.minWidth = width;
      le.preferredWidth = width;
      le.flexibleWidth = 0f;
    }
    else
    {
      le.flexibleWidth = 1f;
    }

    var img = go.GetComponent<Image>();
    img.color = interactable ? TabInactiveColor : new Color(0.18f, 0.18f, 0.18f, 0.6f);

    var btn = go.GetComponent<Button>();
    btn.interactable = interactable;
    btn.onClick.AddListener(() =>
    {
      if (_instance != null) _instance.State.MarkInteracted();
      onClick();
    });

    var txt = CreateText(go.transform, label, 18, interactable ? Color.white : Color.gray);
    txt.alignment = centerText ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
    StretchRect((RectTransform)txt.transform, centerText ? 10f : 14f, 4f);
    return btn;
  }

  private static Button CreateIconButton(Transform parent, Sprite? icon, string fallbackLabel, float width, Action onClick, bool interactable)
  {
    if (icon == null)
    {
      return CreateButton(parent, fallbackLabel, Mathf.Max(width, 84f), onClick, interactable);
    }

    var go = new GameObject("IconButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var le = go.GetComponent<LayoutElement>();
    le.minHeight = 44f;
    le.preferredHeight = 44f;
    le.flexibleHeight = 0f;
    le.minWidth = width;
    le.preferredWidth = width;
    le.flexibleWidth = 0f;

    var img = go.GetComponent<Image>();
    img.color = interactable ? TabInactiveColor : new Color(0.18f, 0.18f, 0.18f, 0.6f);

    var btn = go.GetComponent<Button>();
    btn.interactable = interactable;
    btn.onClick.AddListener(() =>
    {
      if (_instance != null) _instance.State.MarkInteracted();
      onClick();
    });

    var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
    iconGo.transform.SetParent(go.transform, false);
    var iconRt = (RectTransform)iconGo.transform;
    iconRt.anchorMin = new Vector2(0.5f, 0.5f);
    iconRt.anchorMax = new Vector2(0.5f, 0.5f);
    iconRt.sizeDelta = new Vector2(26f, 26f);
    var iconImg = iconGo.GetComponent<Image>();
    iconImg.sprite = icon;
    iconImg.preserveAspect = true;
    iconImg.color = interactable ? Color.white : Color.gray;
    iconImg.raycastTarget = false;
    return btn;
  }

  private static void StretchRect(RectTransform rt, float padX, float padY)
  {
    rt.anchorMin = Vector2.zero;
    rt.anchorMax = Vector2.one;
    rt.offsetMin = new Vector2(padX, padY);
    rt.offsetMax = new Vector2(-padX, -padY);
  }

  private static void ClearChildren(Transform parent)
  {
    for (var i = parent.childCount - 1; i >= 0; i--)
    {
      Destroy(parent.GetChild(i).gameObject);
    }
  }
}
