using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using Jotunn.Managers;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Components;
using VehicleTools.Config;
using VehicleTools.Controllers;
using VehicleTools.RPC;
using VehicleTools.Services;
using VehicleTools.UI;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace VehicleTools.Tests.Recall;

[TestFixture]
[NonParallelizable]
public class VehicleRecallUIPanelTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo MinimapInstanceField = typeof(Minimap).GetField("s_instance", AnyMember)!;
  private static readonly FieldInfo MinimapHasGeneratedField = typeof(Minimap).GetField("m_hasGenerated", AnyMember)!;

  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private Player? _prevLocalPlayer;
  private Minimap? _prevMinimap;

  private static GUIManager? _fakeGuiManager;
  private static GameObject? _fakeGuiFront;
  private static readonly List<bool> BlockInputCalls = new();
  private static readonly List<Minimap.MapMode> MinimapModeCalls = new();
  private static bool _escapeDown;
  private static bool _joyBDown;

  private static bool SkipPrefix() => false;
  private static bool GetGuiManagerPrefix(ref GUIManager? __result) { __result = _fakeGuiManager; return false; }
  private static bool GetCustomGuiFrontPrefix(ref GameObject? __result) { __result = _fakeGuiFront; return false; }
  private static bool GetValheimOrangePrefix(ref Color __result) { __result = Color.yellow; return false; }
  private static bool GetPlayerIdPrefix(ref long __result) { __result = 77L; return false; }
  private static bool IsTeleportablePrefix(ref bool __result) { __result = false; return false; }

  private static bool BlockInputPrefix(bool __0)
  {
    BlockInputCalls.Add(__0);
    return false;
  }

  private static bool SetMapModePrefix(Minimap __instance, Minimap.MapMode mode)
  {
    MinimapModeCalls.Add(mode);
    __instance.m_mode = mode;
    return false;
  }

  private static bool CreateWoodpanelPrefix(Transform parent, ref GameObject __result)
  {
    var go = new GameObject("MockWoodpanel", typeof(RectTransform), typeof(Image));
    if (parent != null) go.transform.SetParent(parent, false);
    __result = go;
    return false;
  }

  private static bool CreateButtonPrefix(string text, Transform parent, ref GameObject __result)
  {
    var go = new GameObject($"Btn_{text}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
    if (parent != null) go.transform.SetParent(parent, false);
    var txtGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
    txtGo.transform.SetParent(go.transform, false);
    txtGo.GetComponent<Text>().text = text;
    __result = go;
    return false;
  }

  private static bool GetKeyDownPrefix(KeyCode __0, ref bool __result)
  {
    __result = __0 == KeyCode.Escape && _escapeDown;
    return false;
  }

  private static bool GetButtonDownPrefix(string __0, ref bool __result)
  {
    __result = __0 == "JoyButtonB" && _joyBDown;
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityUiHarnessModule());
    _harmony = new Harmony($"test.vehicletools.recalluipanel.{Guid.NewGuid():N}");
    _prevLocalPlayer = Player.m_localPlayer;
    _prevMinimap = MinimapInstanceField.GetValue(null) as Minimap;
    MinimapInstanceField.SetValue(null, null);
    BlockInputCalls.Clear();
    MinimapModeCalls.Clear();
    _escapeDown = false;
    _joyBDown = false;
    PowerServiceRegistry.Reset();

    var skip = new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(SkipPrefix));
    var sendChildProp = AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange");
    if (sendChildProp != null) _harmony.Patch(sendChildProp, prefix: skip);
    var crossFade = AccessTools.Method(typeof(Graphic), nameof(Graphic.CrossFadeColor), new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
    if (crossFade != null) _harmony.Patch(crossFade, prefix: skip);
    var crClear = AccessTools.Method(typeof(CanvasRenderer), nameof(CanvasRenderer.Clear));
    if (crClear != null) _harmony.Patch(crClear, prefix: skip);
    var crDisableClip = AccessTools.Method(typeof(CanvasRenderer), nameof(CanvasRenderer.DisableRectClipping));
    if (crDisableClip != null) _harmony.Patch(crDisableClip, prefix: skip);
    var crEnableClip = AccessTools.Method(typeof(CanvasRenderer), nameof(CanvasRenderer.EnableRectClipping));
    if (crEnableClip != null) _harmony.Patch(crEnableClip, prefix: skip);
    var lgDisable = AccessTools.Method(typeof(LayoutGroup), "OnDisable");
    if (lgDisable != null) _harmony.Patch(lgDisable, prefix: skip);
    var mgDisable = AccessTools.Method(typeof(MaskableGraphic), "OnDisable");
    if (mgDisable != null) _harmony.Patch(mgDisable, prefix: skip);
    var forceCanvas = AccessTools.Method(typeof(Canvas), nameof(Canvas.ForceUpdateCanvases));
    if (forceCanvas != null) _harmony.Patch(forceCanvas, prefix: skip);
    var isRootCanvas = AccessTools.PropertyGetter(typeof(Canvas), nameof(Canvas.isRootCanvas));
    if (isRootCanvas != null) _harmony.Patch(isRootCanvas, prefix: skip);
    var renderModeSet = AccessTools.PropertySetter(typeof(Canvas), nameof(Canvas.renderMode));
    if (renderModeSet != null) _harmony.Patch(renderModeSet, prefix: skip);
    var sortingOrderSet = AccessTools.PropertySetter(typeof(Canvas), nameof(Canvas.sortingOrder));
    if (sortingOrderSet != null) _harmony.Patch(sortingOrderSet, prefix: skip);
    var scalerOnEnable = AccessTools.Method(typeof(CanvasScaler), "OnEnable");
    if (scalerOnEnable != null) _harmony.Patch(scalerOnEnable, prefix: skip);
    var texFilterMode = AccessTools.PropertySetter(typeof(Texture), nameof(Texture.filterMode));
    if (texFilterMode != null) _harmony.Patch(texFilterMode, prefix: skip);
    var texWrapMode = AccessTools.PropertySetter(typeof(Texture), nameof(Texture.wrapMode));
    if (texWrapMode != null) _harmony.Patch(texWrapMode, prefix: skip);
    var texSetPixel = AccessTools.Method(typeof(Texture2D), nameof(Texture2D.SetPixel), new[] { typeof(int), typeof(int), typeof(Color) });
    if (texSetPixel != null) _harmony.Patch(texSetPixel, prefix: skip);
    var texApply = AccessTools.Method(typeof(Texture2D), nameof(Texture2D.Apply), Type.EmptyTypes);
    if (texApply != null) _harmony.Patch(texApply, prefix: skip);
    var spriteCreate = AccessTools.Method(typeof(Sprite), nameof(Sprite.Create), new[] { typeof(Texture2D), typeof(Rect), typeof(Vector2) });
    if (spriteCreate != null) _harmony.Patch(spriteCreate, prefix: skip);
    var texCtor = AccessTools.Constructor(typeof(Texture2D), new[] { typeof(int), typeof(int), typeof(TextureFormat), typeof(bool) });
    if (texCtor != null) _harmony.Patch(texCtor, prefix: skip);
    if (typeof(GUIManager).TypeInitializer != null)
    {
      _harmony.Patch(typeof(GUIManager).TypeInitializer, prefix: skip);
    }

    _fakeGuiFront = new GameObject("CustomGUIFront", typeof(RectTransform));
    _fakeGuiManager = (GUIManager)RuntimeHelpers.GetUninitializedObject(typeof(GUIManager));

    _harmony.Patch(AccessTools.PropertyGetter(typeof(GUIManager), nameof(GUIManager.Instance)),
      prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(GetGuiManagerPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(GUIManager), nameof(GUIManager.CustomGUIFront)),
      prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(GetCustomGuiFrontPrefix)));
    var orangeGetter = AccessTools.PropertyGetter(typeof(GUIManager), nameof(GUIManager.ValheimOrange));
    if (orangeGetter != null)
    {
      _harmony.Patch(orangeGetter, prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(GetValheimOrangePrefix)));
    }

    _harmony.Patch(AccessTools.Method(typeof(GUIManager), nameof(GUIManager.BlockInput), new[] { typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(BlockInputPrefix)));

    foreach (var m in typeof(GUIManager).GetMethods(AnyMember).Where(m => m.Name == nameof(GUIManager.CreateWoodpanel)))
    {
      _harmony.Patch(m, prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(CreateWoodpanelPrefix)));
    }

    foreach (var m in typeof(GUIManager).GetMethods(AnyMember).Where(m => m.Name == nameof(GUIManager.CreateButton)))
    {
      _harmony.Patch(m, prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(CreateButtonPrefix)));
    }

    var setMode = AccessTools.Method(typeof(Minimap), nameof(Minimap.SetMapMode), new[] { typeof(Minimap.MapMode) });
    if (setMode != null)
    {
      _harmony.Patch(setMode, prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(SetMapModePrefix)));
    }

    var centerMap = AccessTools.Method(typeof(Minimap), "CenterMap", new[] { typeof(Vector3) });
    if (centerMap != null) _harmony.Patch(centerMap, prefix: skip);

    _harmony.Patch(AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(GetKeyDownPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZInput), nameof(ZInput.GetButtonDown), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(GetButtonDownPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(VehicleRecallRPC), nameof(VehicleRecallRPC.RequestDiscoveredStatus)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)), prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(GetPlayerIdPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Humanoid), nameof(Humanoid.IsTeleportable)), prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(IsTeleportablePrefix)));
    var builtinRes = AccessTools.Method(typeof(Resources), nameof(Resources.GetBuiltinResource), new[] { typeof(Type), typeof(string) });
    if (builtinRes != null)
    {
      _harmony.Patch(builtinRes, prefix: skip);
    }
  }

  [TearDown]
  public void TearDown()
  {
    var instanceField = typeof(VehicleRecallUIPanel).GetField("_instance", AnyMember);
    var inst = instanceField?.GetValue(null) as VehicleRecallUIPanel;
    if (inst != null && inst.gameObject != null)
    {
      UnityEngine.Object.Destroy(inst.gameObject);
    }

    instanceField?.SetValue(null, null);
    Player.m_localPlayer = _prevLocalPlayer;
    MinimapInstanceField.SetValue(null, _prevMinimap);
    PowerServiceRegistry.Reset();
    _fakeGuiManager = null;
    _fakeGuiFront = null;
    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
  }

  private Player CreateLocalPlayer()
  {
    var go = new GameObject("LocalPlayer");
    go.transform.position = Vector3.zero;
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(go, player);
    typeof(Player).GetField("m_customData", AnyMember)?.SetValue(player, new Dictionary<string, string>());
    Player.m_localPlayer = player;
    return player;
  }

  private Minimap CreateMinimapSmall()
  {
    var go = new GameObject("Minimap");
    var minimap = (Minimap)FormatterServices.GetUninitializedObject(typeof(Minimap));
    _harness.Registry.RegisterComponent(go, minimap);
    minimap.m_mode = Minimap.MapMode.Small;
    MinimapHasGeneratedField.SetValue(minimap, true);
    minimap.m_textureSize = 2048;
    minimap.m_pixelSize = 12f;
    MinimapInstanceField.SetValue(null, minimap);
    return minimap;
  }

  private static ItemDrop.ItemData CreateRecallTool(float charge = 20f, int quality = 2)
  {
    var item = new ItemDrop.ItemData
    {
      m_quality = quality,
      m_stack = 1,
      m_durability = 100f,
      m_customData = new Dictionary<string, string>(),
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = "$valheim_vehicles_recall_tool",
        m_maxDurability = 100f,
        m_useDurability = true
      }
    };
    RecallItemDataCodec.WriteChargeOnly(item.m_customData, charge, 150f);
    return item;
  }

  private static int CountVehiclePins(VehicleRecallUIPanel panel)
  {
    var layer = panel.MapViewport != null ? panel.MapViewport.InteractiveMarkerLayer : null;
    if (layer == null) return 0;
    var count = 0;
    for (var i = 0; i < layer.childCount; i++)
    {
      var child = layer.GetChild(i);
      if (child != null && child.gameObject != null && child.gameObject.activeSelf &&
          child.gameObject.name.StartsWith("VehiclePin_"))
      {
        count++;
      }
    }

    return count;
  }

  [Test]
  public void Open_UsesDedicatedInteractiveMap_NeverLeavesVanillaLargeMapOpen_AndSupportsFilteringPinSelectionAndRecall()
  {
    var player = CreateLocalPlayer();
    var minimap = CreateMinimapSmall();
    var tool = CreateRecallTool(charge: 20f, quality: 2);
    VehicleDiscoveryService.RecordDiscovery(tool, 10, 1, "Alpha Ship", "Water");
    VehicleDiscoveryService.RecordDiscovery(tool, -205432, 1, "Beta Cart", "Land");

    var panel = VehicleRecallUIPanel.EnsureInstance();
    Assert.That(VehicleRecallUIPanel.EnsureInstance(), Is.SameAs(panel));

    panel.Open(tool);
    Assert.That(panel.IsOpen, Is.True);
    // Regression check: vanilla world map must NOT be left in Large mode
    Assert.That(minimap.m_mode, Is.EqualTo(Minimap.MapMode.Small));
    Assert.That(BlockInputCalls, Contains.Item(true));
    Assert.That(panel.MapViewport, Is.Not.Null);
    Assert.That(panel.MapViewport!.ShowSharedMapData, Is.False);
    Assert.That(panel.SortField, Is.EqualTo(RecallListSortField.Distance));
    Assert.That(panel.ListState.SortAscending, Is.True);

    // Deliver live statuses from server (including an out-of-range negative-ID vehicle!)
    panel.HandleDiscoveredStatusReply(new List<RecallVehicleStatus>
    {
      new() { VehiclePersistentId = 10, Exists = true, HasActiveBeacon = true, CurrentEpoch = 1, LiveName = "Alpha Ship", LiveVariant = "Water", WorldPosition = new Vector3(100f, 0f, 0f) },
      new() { VehiclePersistentId = -205432, Exists = true, HasActiveBeacon = false, CurrentEpoch = 1, LiveName = "Beta Cart", LiveVariant = "Land", WorldPosition = new Vector3(5000f, 0f, 0f) }
    });

    var visible = panel.GetVisibleEntries();
    Assert.That(visible.Count, Is.EqualTo(2));
    Assert.That(visible[0].VehiclePersistentId, Is.EqualTo(10)); // closer first (Distance ASC)
    Assert.That(visible[1].VehiclePersistentId, Is.EqualTo(-205432));
    Assert.That(visible[1].IsOutOfRange, Is.True);
    Assert.That(CountVehiclePins(panel), Is.EqualTo(2));

    // Search filters BOTH sidebar list AND map pins
    panel.SetSearchQuery("Alpha");
    Assert.That(panel.GetVisibleEntries().Count, Is.EqualTo(1));
    Assert.That(CountVehiclePins(panel), Is.EqualTo(1));
    panel.SetSearchQuery(string.Empty);
    Assert.That(CountVehiclePins(panel), Is.EqualTo(2));

    // Map toolbar controls
    var beforeZoom = panel.MapViewport.Zoom;
    panel.ZoomMapIn();
    Assert.That(panel.MapViewport.Zoom, Is.LessThan(beforeZoom));
    panel.ZoomMapOut();
    panel.CenterMapOnPlayer();
    panel.FitAllVehiclesOnMap();

    // Sort toggles
    panel.ToggleSortField();
    Assert.That(panel.SortField, Is.EqualTo(RecallListSortField.Name));
    panel.ToggleSortDirection();
    Assert.That(panel.ListState.SortAscending, Is.False);
    panel.ToggleSortField();
    Assert.That(panel.SortField, Is.EqualTo(RecallListSortField.Distance));

    // Clicking a pin once selects it; clicking again attempts Recall
    panel.HandleMapPinClicked(-205432);
    Assert.That(panel.SelectedVehicleId, Is.EqualTo(-205432));
    panel.HandleMapPinClicked(-205432); // no beacon -> error toast, stays open
    Assert.That(panel.StatusIsError, Is.True);
    Assert.That(panel.IsOpen, Is.True);

    // Selecting from sidebar row centers map on vehicle
    panel.SelectVehicle(10, centerOnMap: true);
    Assert.That(panel.SelectedVehicleId, Is.EqualTo(10));

    // Bind validation: missing beacon fails, missing vehicle fails, valid vehicle succeeds
    panel.BindSelectedVehicle(-205432);
    Assert.That(panel.StatusIsError, Is.True);
    panel.BindSelectedVehicle(999);
    Assert.That(panel.StatusIsError, Is.True);
    panel.BindSelectedVehicle(10);
    Assert.That(panel.StatusIsError, Is.False);
    Assert.That(RecallItemDataCodec.Read(tool.m_customData).VehiclePersistentId, Is.EqualTo(10));

    // Charge from nearby network
    var power = Substitute.For<IPowerService>();
    power.IsPowerSystemActive.Returns(true);
    power.TryFindNearestNetwork(Arg.Any<Vector3>(), Arg.Any<float>(), out Arg.Any<string?>())
      .Returns(call => { call[2] = "net-1"; return true; });
    power.ConsumeNetworkEnergy("net-1", Arg.Any<float>()).Returns(130f);
    PowerServiceRegistry.Register(power);

    panel.ChargeFromNearbyNetwork();
    Assert.That(panel.StatusIsError, Is.False);
    Assert.That(RecallItemDataCodec.Read(tool.m_customData).StoredCharge, Is.EqualTo(150f).Within(0.01f));

    // RecallToVehicle validation: missing beacon shows error without closing; unknown id shows error
    panel.RecallToVehicle(-205432);
    Assert.That(panel.StatusIsError, Is.True);
    Assert.That(panel.IsOpen, Is.True);

    panel.RecallToVehicle(999);
    Assert.That(panel.StatusIsError, Is.True);
    Assert.That(panel.IsOpen, Is.True);

    // RecallToVehicle on valid vehicle with discovered record (and without live status)
    VehicleDiscoveryService.RecordDiscovery(tool, 777, 1, "Fallback Ship", "Water");
    panel.RecallToVehicle(10);
    panel.RecallToVehicle(777);

    // Prune entry clears selection if selected
    panel.SelectVehicle(-205432, centerOnMap: false);
    panel.PruneVehicleEntry(-205432);
    Assert.That(panel.SelectedVehicleId, Is.EqualTo(0));
    Assert.That(panel.GetVisibleEntries().Count, Is.EqualTo(2));

    // Escape closes panel via Update, unblocks input, keeps Minimap Small
    _escapeDown = true;
    _harness.StepUpdate(0.02f);
    Assert.That(panel.IsOpen, Is.False);
    Assert.That(minimap.m_mode, Is.EqualTo(Minimap.MapMode.Small));
    Assert.That(BlockInputCalls[BlockInputCalls.Count - 1], Is.False);
  }

  [Test]
  public void Open_WithoutToolOrPlayer_HandlesGuardsSafely()
  {
    Player.m_localPlayer = null;
    _fakeGuiManager = null;
    _fakeGuiFront = null;

    var panel = VehicleRecallUIPanel.EnsureInstance();
    panel.Open(null);
    Assert.That(panel.IsOpen, Is.True);

    panel.BindSelectedVehicle(10);
    Assert.That(panel.StatusIsError, Is.True);

    panel.RecallToVehicle(10);
    Assert.That(panel.StatusIsError, Is.True);

    panel.ChargeFromNearbyNetwork();
    Assert.That(panel.StatusIsError, Is.True);

    panel.FitAllVehiclesOnMap();
    panel.CenterMapOnPlayer();
    panel.ZoomMapIn();
    panel.ZoomMapOut();
    panel.PruneVehicleEntry(10);
    panel.Close();
    Assert.That(panel.IsOpen, Is.False);

    // Exercise VehicleDiscoveryService.ResolveWorldKey with an active ZNet instance (prefers UID, falls back to name)
    VehicleTools.Integrations.ToolsTranslations.UpdateTranslations();
    var znetField = typeof(ZNet).GetField("m_instance", AnyMember);
    var prevZnet = znetField?.GetValue(null);
    var znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    var worldField = typeof(ZNet).GetField("m_world", AnyMember);
    worldField?.SetValue(znet, new World { m_name = "TestWorldName", m_uid = 0L });
    znetField?.SetValue(null, znet);
    try
    {
      Assert.That(VehicleDiscoveryService.ResolveWorldKey(), Is.EqualTo("TestWorldName"));
      worldField?.SetValue(znet, new World { m_name = "TestWorldName", m_uid = 9876543210123L });
      Assert.That(VehicleDiscoveryService.ResolveWorldKey(), Is.EqualTo("9876543210123"));
    }
    finally
    {
      znetField?.SetValue(null, prevZnet);
    }
  }

  [Test]
  public void Open_MigratesLegacyPlayerDiscoveryDataToItemAndDeletesFromPlayer()
  {
    var player = CreateLocalPlayer();
    CreateMinimapSmall();
    var legacyPayload = VehicleDiscoveryStoreCore.SaveForWorld(null, "default", new List<DiscoveredVehicleRecord>
    {
      new() { VehiclePersistentId = 321, DiscoveredEpoch = 2, LastKnownName = "Legacy Boat", VehicleVariant = "Water", LastDiscoveredUtcTicks = 100 }
    });
    player.m_customData[RecallConstants.PlayerDiscoveredVehiclesKey] = legacyPayload;

    var tool = CreateRecallTool(charge: 40f, quality: 2);
    var panel = VehicleRecallUIPanel.EnsureInstance();
    panel.Open(tool);

    Assert.That(player.m_customData.ContainsKey(RecallConstants.PlayerDiscoveredVehiclesKey), Is.False);
    var migrated = VehicleDiscoveryService.Load(tool);
    Assert.That(migrated.Count, Is.EqualTo(1));
    Assert.That(migrated[0].VehiclePersistentId, Is.EqualTo(321));
    Assert.That(migrated[0].LastKnownName, Is.EqualTo("Legacy Boat"));

    // Item-specific: a second handheld opened by the same player does NOT inherit the first item's list
    var otherTool = CreateRecallTool(charge: 40f, quality: 2);
    panel.Close();
    panel.Open(otherTool);
    Assert.That(VehicleDiscoveryService.Load(otherTool), Is.Empty);
    Assert.That(panel.GetVisibleEntries(), Is.Empty);

    // Transferring the first tool to another player keeps its full discovered list
    var otherGo = new GameObject("OtherPlayer");
    otherGo.transform.position = Vector3.zero;
    var otherPlayer = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(otherGo, otherPlayer);
    typeof(Player).GetField("m_customData", AnyMember)?.SetValue(otherPlayer, new Dictionary<string, string>());
    Player.m_localPlayer = otherPlayer;
    panel.Close();
    panel.Open(tool);
    Assert.That(panel.GetVisibleEntries().Any(e => e.VehiclePersistentId == 321 && e.DisplayName == "Legacy Boat"), Is.True);
    panel.Close();

    // Edge cases for VehicleDiscoveryService guards
    Assert.That(VehicleDiscoveryService.Load(null), Is.Empty);
    Assert.That(VehicleDiscoveryService.MigrateLegacyPlayerData(otherPlayer, null), Is.False);
    otherPlayer.m_customData[RecallConstants.PlayerDiscoveredVehiclesKey] = "   ";
    Assert.That(VehicleDiscoveryService.MigrateLegacyPlayerData(otherPlayer, tool), Is.False);
    Assert.That(otherPlayer.m_customData.ContainsKey(RecallConstants.PlayerDiscoveredVehiclesKey), Is.False);
  }

  [Test]
  public void OpenAndRefresh_NearbyStandaloneBeacon_AppearsOnMapAndList()
  {
    var player = CreateLocalPlayer();
    player.transform.position = Vector3.zero;
    CreateMinimapSmall();

    var standaloneBeaconId = 90501;
    var mountedBeaconId = 90502;

    var prevWatch = ZdoWatchController.Instance;
    var watchGo = new GameObject("ZdoWatch");
    var watch = (ZdoWatchController)FormatterServices.GetUninitializedObject(typeof(ZdoWatchController));
    _harness.Registry.RegisterComponent(watchGo, watch);
    var registry = new ZdoWatcher.ZdoWatcher.Services.PersistentIdRegistry();
    typeof(ZdoWatchController).GetField("_registry", AnyMember)!.SetValue(watch, registry);
    ZdoWatchController.Instance = watch;

    var zdoManField = typeof(ZDOMan).GetField("s_instance", AnyMember) ?? typeof(ZDOMan).GetField("m_instance", AnyMember);
    var prevZdoMan = zdoManField?.GetValue(null);
    var zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    var dict = new Dictionary<ZDOID, ZDO>();
    typeof(ZDOMan).GetField("m_objectsByID", AnyMember)?.SetValue(zdoMan, dict);
    zdoManField?.SetValue(null, zdoMan);

    var increaseDataRev = AccessTools.Method(typeof(ZDO), "IncreaseDataRevision");
    if (increaseDataRev != null) _harmony.Patch(increaseDataRev, prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(SkipPrefix)));
    var increaseOwnerRev = AccessTools.Method(typeof(ZDO), "IncreaseOwnerRevision");
    if (increaseOwnerRev != null) _harmony.Patch(increaseOwnerRev, prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(SkipPrefix)));
    var zdoIsOwner = AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner));
    if (zdoIsOwner != null) _harmony.Patch(zdoIsOwner, prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(ReturnTruePrefix)));
    var zdoIsValid = AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid));
    if (zdoIsValid != null) _harmony.Patch(zdoIsValid, prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(ReturnTruePrefix)));

    var standaloneZdo = new ZDO();
    standaloneZdo.m_uid = new ZDOID(100L, 1u);
    standaloneZdo.SetOwner(100L);
    standaloneZdo.Set(ZdoWatcher.ZdoVarController.PersistentUidHash, standaloneBeaconId);
    standaloneZdo.Set(ValheimVehicles.Shared.Constants.VehicleZdoVars.VehicleRecallEpoch, 3);
    standaloneZdo.Set("ValheimVehicles_VehicleName", "Meadows Outpost Beacon");
    typeof(ZDO).GetField("m_position", AnyMember)?.SetValue(standaloneZdo, new Vector3(12f, 0f, 16f));
    dict[standaloneZdo.m_uid] = standaloneZdo;

    var mountedZdo = new ZDO();
    mountedZdo.m_uid = new ZDOID(100L, 2u);
    mountedZdo.SetOwner(100L);
    mountedZdo.Set(ValheimVehicles.Shared.Constants.VehicleZdoVars.MBParentId, 444);
    dict[mountedZdo.m_uid] = mountedZdo;

    registry.Register(standaloneBeaconId, standaloneZdo.m_uid);

    var nviewZdoField = typeof(ZNetView).GetField("m_zdo", AnyMember);
    var nviewValidPrefix = AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid));
    var nviewOwnerPrefix = AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner));
    var nviewClaimPrefix = AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership));
    var truePrefix = new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(ReturnTruePrefix));
    if (nviewValidPrefix != null) _harmony.Patch(nviewValidPrefix, prefix: truePrefix);
    if (nviewOwnerPrefix != null) _harmony.Patch(nviewOwnerPrefix, prefix: truePrefix);
    if (nviewClaimPrefix != null) _harmony.Patch(nviewClaimPrefix, prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(SkipPrefix)));

    var getOrCreatePrefix = AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID), new[] { typeof(ZDO) });
    if (getOrCreatePrefix != null)
    {
      _harmony.Patch(getOrCreatePrefix, prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(GetPersistentIdPrefix)));
    }

    var standaloneGo = new GameObject("StandaloneBeacon");
    standaloneGo.transform.position = new Vector3(12f, 0f, 16f);
    var standaloneNview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    nviewZdoField?.SetValue(standaloneNview, standaloneZdo);
    _harness.Registry.RegisterComponent(standaloneGo, standaloneNview);
    var standaloneBeacon = standaloneGo.AddComponent<VehicleRecallBeaconComponent>();

    var mountedGo = new GameObject("MountedBeacon");
    var mountedNview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    nviewZdoField?.SetValue(mountedNview, mountedZdo);
    _harness.Registry.RegisterComponent(mountedGo, mountedNview);
    var mountedBeacon = mountedGo.AddComponent<VehicleRecallBeaconComponent>();

    var orphanGo = new GameObject("OrphanBeacon");
    var orphanBeacon = orphanGo.AddComponent<VehicleRecallBeaconComponent>();

    VehicleRecallBeaconComponent.ClearActiveBeacons();
    try
    {
      var onEnableMethod = typeof(VehicleRecallBeaconComponent).GetMethod("OnEnable", AnyMember)!;
      onEnableMethod.Invoke(standaloneBeacon, null);
      onEnableMethod.Invoke(mountedBeacon, null);
      var awakeMethod = typeof(VehicleRecallBeaconComponent).GetMethod("Awake", AnyMember)!;
      awakeMethod.Invoke(standaloneBeacon, null);
      awakeMethod.Invoke(mountedBeacon, null);

      var collected = new List<VehicleRecallBeaconComponent>();
      VehicleRecallBeaconComponent.CollectActiveStandaloneBeacons(collected);
      Assert.That(collected, Has.Count.EqualTo(1));
      Assert.That(collected[0], Is.SameAs(standaloneBeacon));
      Assert.That(standaloneBeacon.GetRecallEpoch(), Is.EqualTo(3));
      Assert.That(standaloneBeacon.GetBeaconCustomName(), Is.EqualTo("Meadows Outpost Beacon"));
      Assert.That(orphanBeacon.GetRecallEpoch(), Is.EqualTo(RecallConstants.DefaultRecallEpoch));
      Assert.That(orphanBeacon.GetBeaconCustomName(), Is.EqualTo(string.Empty));

      var tool = CreateRecallTool(charge: 50f, quality: 2);
      var panel = VehicleRecallUIPanel.EnsureInstance();
      panel.Open(tool);

      // Proximity alone must NOT auto-discover standalone beacons onto another player's tool.
      Assert.That(panel.GetVisibleEntries(), Is.Empty);
      Assert.That(VehicleDiscoveryService.Load(tool), Is.Empty);

      // After physically discovering/pairing the beacon, it appears with live position and distance.
      VehicleDiscoveryService.RecordDiscovery(tool, standaloneBeaconId, standaloneBeacon.GetRecallEpoch(), standaloneBeacon.GetBeaconCustomName(), "Beacon");
      panel.Open(tool);

      var visible = panel.GetVisibleEntries();
      Assert.That(visible, Has.Count.EqualTo(1));
      Assert.That(visible[0].VehiclePersistentId, Is.EqualTo(standaloneBeaconId));
      Assert.That(visible[0].DisplayName, Is.EqualTo("Meadows Outpost Beacon"));
      Assert.That(visible[0].Variant, Is.EqualTo("Beacon"));
      Assert.That(visible[0].HasWorldPosition, Is.True);
      Assert.That(visible[0].WorldPosition, Is.EqualTo(new Vector3(12f, 0f, 16f)));
      Assert.That(visible[0].DistanceMeters, Is.EqualTo(20f).Within(0.01f));

      var savedRecords = VehicleDiscoveryService.Load(tool);
      Assert.That(savedRecords.Any(r => r.VehiclePersistentId == standaloneBeaconId && r.VehicleVariant == "Beacon"), Is.True);
      Assert.That(savedRecords.Any(r => r.VehiclePersistentId == mountedBeaconId), Is.False);

      var pinTransform = panel.MapViewport!.InteractiveMarkerLayer!.Find($"VehiclePin_{standaloneBeaconId}");
      Assert.That(pinTransform, Is.Not.Null);

      // Rename beacon via UI panel (sanitizes whitespace, updates entry, discovery record, ZDO, and hover name)
      panel.SelectVehicle(standaloneBeaconId, centerOnMap: false);
      panel.RenameAnchor(standaloneBeaconId, "  Plains\tForward Base  ");
      Assert.That(panel.StatusIsError, Is.False);
      Assert.That(panel.GetVisibleEntries()[0].DisplayName, Is.EqualTo("Plains Forward Base"));
      Assert.That(standaloneBeacon.GetBeaconCustomName(), Is.EqualTo("Plains Forward Base"));
      Assert.That(standaloneBeacon.GetHoverName(), Is.EqualTo("Plains Forward Base"));
      Assert.That(VehicleDiscoveryService.Load(tool).Any(r => r.VehiclePersistentId == standaloneBeaconId && r.LastKnownName == "Plains Forward Base"), Is.True);

      // Clear name reverts display name to default beacon label
      panel.RenameAnchor(standaloneBeaconId, "   ");
      Assert.That(standaloneBeacon.GetBeaconCustomName(), Is.EqualTo(string.Empty));
      Assert.That(panel.GetVisibleEntries()[0].DisplayName, Is.EqualTo($"{VehicleTools.Integrations.ToolsTranslations.RecallBeacon_Name} #{standaloneBeaconId}"));

      // Invalid ID sets error
      panel.RenameAnchor(0, "Ignored");
      Assert.That(panel.StatusIsError, Is.True);

      // Direct component setter on orphan beacon returns false safely
      Assert.That(orphanBeacon.SetBeaconCustomName("Nope"), Is.False);

      panel.Close();
    }
    finally
    {
      VehicleRecallBeaconComponent.ClearActiveBeacons();
      ZdoWatchController.Instance = prevWatch!;
      zdoManField?.SetValue(null, prevZdoMan);
    }
  }

  [Test]
  public void ResolveVehicleSpriteName_BeaconUsesRecallBeaconMapIcon()
  {
    Assert.That(SpriteNames.RecallBeaconMapIcon, Is.EqualTo("recall-beacon-map-icon"));
    Assert.That(VehicleRecallUIPanel.ResolveVehicleSpriteName("Beacon"), Is.EqualTo(SpriteNames.RecallBeaconMapIcon));
    Assert.That(VehicleRecallUIPanel.ResolveVehicleSpriteName("Land"), Is.EqualTo(SpriteNames.LandVehicle));
    Assert.That(VehicleRecallUIPanel.ResolveVehicleSpriteName("Air"), Is.EqualTo(SpriteNames.AirVehicle));
    Assert.That(VehicleRecallUIPanel.ResolveVehicleSpriteName("Rail"), Is.EqualTo(SpriteNames.RailVehicle));
    Assert.That(VehicleRecallUIPanel.ResolveVehicleSpriteName("Water"), Is.EqualTo(SpriteNames.WaterVehicle));
    Assert.That(VehicleRecallUIPanel.ResolveVehicleSpriteName(null), Is.EqualTo(SpriteNames.WaterVehicle));
    Assert.That(VehicleRecallUIPanel.ResolveVehicleSprite("Beacon"), Is.Null);
  }

  [Test]
  public void GlobalVfxColor_SetApplyHexAndReset_UpdatesRecallConfigGlobally()
  {
    var tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"recall-vfx-color-{Guid.NewGuid():N}.cfg");
    var prevProp = typeof(RecallConfig).GetProperty(nameof(RecallConfig.TeleportVfxColor), BindingFlags.Public | BindingFlags.Static)!;
    var prevEntry = prevProp.GetValue(null);
    var prevWidthProp = typeof(RecallConfig).GetProperty(nameof(RecallConfig.TeleportVfxWidthScale), BindingFlags.Public | BindingFlags.Static)!;
    var prevOpacityProp = typeof(RecallConfig).GetProperty(nameof(RecallConfig.TeleportVfxOpacity), BindingFlags.Public | BindingFlags.Static)!;
    var prevWidth = prevWidthProp.GetValue(null);
    var prevOpacity = prevOpacityProp.GetValue(null);

    try
    {
      // Fallback when config entry is uninitialized
      prevProp.SetValue(null, null);
      Assert.That(VehicleRecallUIPanel.GetGlobalVfxColor(), Is.EqualTo(EitrTransferBeamConfig.DefaultRecallTeleportColor));

      var cfg = new BepInEx.Configuration.ConfigFile(tempPath, false);
      prevProp.SetValue(null, cfg.Bind("Vehicle Recall", "TeleportVfxColor", EitrTransferBeamConfig.DefaultRecallTeleportColor));

      var tool = CreateRecallTool(charge: 50f, quality: 2);
      var panel = VehicleRecallUIPanel.EnsureInstance();
      panel.Open(tool);

      // Valid hex with '#'
      Assert.That(panel.ApplyGlobalVfxColorHex("#3399FF"), Is.True);
      Assert.That(panel.StatusIsError, Is.False);
      Assert.That(RecallConfig.TeleportVfxColor.Value.r, Is.EqualTo(0x33 / 255f).Within(0.01f));
      Assert.That(RecallConfig.TeleportVfxColor.Value.g, Is.EqualTo(0x99 / 255f).Within(0.01f));
      Assert.That(RecallConfig.TeleportVfxColor.Value.b, Is.EqualTo(0xFF / 255f).Within(0.01f));
      Assert.That(VehicleRecallUIPanel.FormatColorHex(RecallConfig.TeleportVfxColor.Value), Is.EqualTo("#3399FF"));

      // Valid hex without '#' and with alpha
      Assert.That(panel.ApplyGlobalVfxColorHex(" 11AA2280 "), Is.True);
      Assert.That(panel.StatusIsError, Is.False);
      Assert.That(RecallConfig.TeleportVfxColor.Value.a, Is.EqualTo(0x80 / 255f).Within(0.01f));
      Assert.That(VehicleRecallUIPanel.FormatColorHex(RecallConfig.TeleportVfxColor.Value), Is.EqualTo("#11AA2280"));

      // Valid short hex (#RGB and #RGBA)
      Assert.That(panel.ApplyGlobalVfxColorHex("#F0A"), Is.True);
      Assert.That(VehicleRecallUIPanel.FormatColorHex(RecallConfig.TeleportVfxColor.Value), Is.EqualTo("#FF00AA"));
      Assert.That(panel.ApplyGlobalVfxColorHex("#0f88"), Is.True);
      Assert.That(VehicleRecallUIPanel.FormatColorHex(RecallConfig.TeleportVfxColor.Value), Is.EqualTo("#00FF8888"));

      // Invalid/empty hex returns false, sets error toast, and leaves config untouched
      var lastValid = RecallConfig.TeleportVfxColor.Value;
      Assert.That(panel.ApplyGlobalVfxColorHex(""), Is.False);
      Assert.That(panel.StatusIsError, Is.True);
      Assert.That(panel.ApplyGlobalVfxColorHex("#ZZZ"), Is.False);
      Assert.That(panel.ApplyGlobalVfxColorHex("#000G"), Is.False);
      Assert.That(panel.ApplyGlobalVfxColorHex("#1122GG"), Is.False);
      Assert.That(panel.ApplyGlobalVfxColorHex("#112233ZZ"), Is.False);
      Assert.That(panel.ApplyGlobalVfxColorHex("not-a-color"), Is.False);
      Assert.That(panel.StatusIsError, Is.True);
      Assert.That(RecallConfig.TeleportVfxColor.Value, Is.EqualTo(lastValid));

      // Reset restores default
      Assert.That(panel.ResetGlobalVfxColor(), Is.True);
      Assert.That(panel.StatusIsError, Is.False);
      Assert.That(RecallConfig.TeleportVfxColor.Value, Is.EqualTo(EitrTransferBeamConfig.DefaultRecallTeleportColor));

      // Patch GUIManager.CreateColorPicker so we can invoke both preview and confirm callbacks headlessly
      _capturedColorChanged = null;
      _capturedColorSelected = null;
      var pickerMethod = AccessTools.Method(typeof(GUIManager), nameof(GUIManager.CreateColorPicker));
      _harmony.Patch(pickerMethod, prefix: new HarmonyMethod(typeof(VehicleRecallUIPanelTests), nameof(CaptureColorPickerPrefix)));

      Assert.DoesNotThrow(() => panel.OpenVfxColorPicker());
      Assert.That(_capturedColorChanged, Is.Not.Null);
      Assert.That(_capturedColorSelected, Is.Not.Null);

      _capturedColorChanged!.DynamicInvoke(new Color(0.2f, 0.4f, 0.6f, 1f));
      _capturedColorSelected!.DynamicInvoke(new Color(0.2f, 0.4f, 0.6f, 1f));
      Assert.That(RecallConfig.TeleportVfxColor.Value.r, Is.EqualTo(0.2f).Within(0.01f));
      Assert.That(RecallConfig.TeleportVfxColor.Value.g, Is.EqualTo(0.4f).Within(0.01f));
      Assert.That(RecallConfig.TeleportVfxColor.Value.b, Is.EqualTo(0.6f).Within(0.01f));

      panel.Close();
    }
    finally
    {
      _capturedColorChanged = null;
      _capturedColorSelected = null;
      prevProp.SetValue(null, prevEntry);
      prevWidthProp.SetValue(null, prevWidth);
      prevOpacityProp.SetValue(null, prevOpacity);
      if (System.IO.File.Exists(tempPath)) System.IO.File.Delete(tempPath);
    }
  }

  private static Delegate? _capturedColorChanged;
  private static Delegate? _capturedColorSelected;

  private static bool CaptureColorPickerPrefix(
    Delegate onColorChanged,
    Delegate onColorSelected)
  {
    _capturedColorChanged = onColorChanged;
    _capturedColorSelected = onColorSelected;
    return false;
  }

  [Test]
  public void GlobalTeleportAnimation_SetAndSettingsView_UpdatesConfigAndHidesMap()
  {
    var tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"recall-vfx-anim-{Guid.NewGuid():N}.cfg");
    var prevAnimProp = typeof(RecallConfig).GetProperty(nameof(RecallConfig.TeleportAnimationSet), BindingFlags.Public | BindingFlags.Static)!;
    var prevColorProp = typeof(RecallConfig).GetProperty(nameof(RecallConfig.TeleportVfxColor), BindingFlags.Public | BindingFlags.Static)!;
    var prevAnim = prevAnimProp.GetValue(null);
    var prevColor = prevColorProp.GetValue(null);

    try
    {
      prevAnimProp.SetValue(null, null);
      Assert.That(VehicleRecallUIPanel.GetGlobalTeleportAnimationSet(), Is.EqualTo(RecallTeleportAnimationSet.RisingRings));

      var cfg = new BepInEx.Configuration.ConfigFile(tempPath, false);
      prevAnimProp.SetValue(null, cfg.Bind("Vehicle Recall", "TeleportAnimationSet", RecallTeleportAnimationSet.RisingRings));
      prevColorProp.SetValue(null, cfg.Bind("Vehicle Recall", "TeleportVfxColor", EitrTransferBeamConfig.DefaultRecallTeleportColor));

      var tool = CreateRecallTool(charge: 50f, quality: 2);
      var panel = VehicleRecallUIPanel.EnsureInstance();
      panel.Open(tool);

      var splitField = typeof(VehicleRecallUIPanel).GetField("_splitContent", AnyMember)!;
      var settingsField = typeof(VehicleRecallUIPanel).GetField("_settingsPopup", AnyMember)!;
      var splitGo = (GameObject)splitField.GetValue(panel)!;
      var settingsGo = (GameObject)settingsField.GetValue(panel)!;

      // Opens on the map view by default
      Assert.That(panel.IsSettingsOpen, Is.False);
      Assert.That(splitGo.activeSelf, Is.True);
      Assert.That(settingsGo.activeSelf, Is.False);

      // Toggling the gear hides the map and shows settings
      panel.ToggleSettings();
      Assert.That(panel.IsSettingsOpen, Is.True);
      Assert.That(splitGo.activeSelf, Is.False);
      Assert.That(settingsGo.activeSelf, Is.True);

      // Selecting an animation updates config globally and shows saved status
      Assert.That(panel.SetGlobalTeleportAnimationSet(RecallTeleportAnimationSet.HelixSpiral), Is.True);
      Assert.That(panel.StatusIsError, Is.False);
      Assert.That(RecallConfig.TeleportAnimationSet.Value, Is.EqualTo(RecallTeleportAnimationSet.HelixSpiral));

      Assert.That(panel.SetGlobalTeleportAnimationSet(RecallTeleportAnimationSet.None), Is.True);
      Assert.That(RecallConfig.TeleportAnimationSet.Value, Is.EqualTo(RecallTeleportAnimationSet.None));

      // Toggling again restores the map view
      panel.ToggleSettings();
      Assert.That(panel.IsSettingsOpen, Is.False);
      Assert.That(splitGo.activeSelf, Is.True);
      Assert.That(settingsGo.activeSelf, Is.False);

      // Closing while settings are open resets back to map view
      panel.SetSettingsOpen(true);
      Assert.That(panel.IsSettingsOpen, Is.True);
      panel.Close();
      Assert.That(panel.IsSettingsOpen, Is.False);
      Assert.That(splitGo.activeSelf, Is.True);
      Assert.That(settingsGo.activeSelf, Is.False);
    }
    finally
    {
      prevAnimProp.SetValue(null, prevAnim);
      prevColorProp.SetValue(null, prevColor);
      if (System.IO.File.Exists(tempPath)) System.IO.File.Delete(tempPath);
    }
  }

  private static bool ReturnTruePrefix(ref bool __result)
  {
    __result = true;
    return false;
  }

  private static bool GetPersistentIdPrefix(ZDO __0, ref int __result)
  {
    __result = __0 != null && __0.m_uid.ID == 1u ? 90501 : 0;
    return false;
  }
}
