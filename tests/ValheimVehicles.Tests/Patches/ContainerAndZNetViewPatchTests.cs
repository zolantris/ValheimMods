using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.ModSupport;
using ValheimVehicles.Patches;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class ContainerAndZNetViewPatchTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private static readonly List<string> CallOrder = new();
  private static readonly List<ZNetView> InitPieceCalls = new();
  private static readonly List<ZNetView> CultivatableInitCalls = new();
  private static readonly Dictionary<ZNetView, bool> ValidByView = new();
  private static readonly Dictionary<ZNetView, ZDO?> ZdoByView = new();

  private static bool InitPiecePrefix(ZNetView netView)
  {
    CallOrder.Add("InitPiece");
    InitPieceCalls.Add(netView);
    return false;
  }

  private static bool CultivatableInitPrefix(ZNetView netview)
  {
    CallOrder.Add("CultivatableInit");
    CultivatableInitCalls.Add(netview);
    return false;
  }

  private static bool IsValidPrefix(ZNetView __instance, ref bool __result)
  {
    __result = ValidByView.TryGetValue(__instance, out var valid) && valid;
    return false;
  }

  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", AnyMember)!;

  private static bool GetZdoPrefix(ZNetView __instance, ref ZDO? __result)
  {
    __result = ZdoByView.TryGetValue(__instance, out var zdo) ? zdo : (ZDO?)ZNetViewZdoField.GetValue(__instance);
    return false;
  }

  private static bool GetInventoryPrefix(ref Inventory __result)
  {
    __result = (Inventory)RuntimeHelpers.GetUninitializedObject(typeof(Inventory));
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _harmony = new Harmony($"test.containerznv.{Guid.NewGuid():N}");

    CallOrder.Clear();
    InitPieceCalls.Clear();
    CultivatableInitCalls.Clear();
    ValidByView.Clear();
    ZdoByView.Clear();
    ValheimContainerTracker.ActiveContainers.Clear();
    ValheimContainerTracker.OnContainerAddSubscriptions = null;

    _harmony.Patch(
      AccessTools.Method(typeof(BasePieceActivatorComponent), nameof(BasePieceActivatorComponent.InitPiece)),
      prefix: new HarmonyMethod(typeof(ContainerAndZNetViewPatchTests), nameof(InitPiecePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(CultivatableComponent), nameof(CultivatableComponent.InitPiece)),
      prefix: new HarmonyMethod(typeof(ContainerAndZNetViewPatchTests), nameof(CultivatableInitPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(ContainerAndZNetViewPatchTests), nameof(IsValidPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(ContainerAndZNetViewPatchTests), nameof(GetZdoPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Container), nameof(Container.GetInventory)),
      prefix: new HarmonyMethod(typeof(ContainerAndZNetViewPatchTests), nameof(GetInventoryPrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    ValheimContainerTracker.ActiveContainers.Clear();
    ValheimContainerTracker.OnContainerAddSubscriptions = null;
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private ZNetView AttachNetView(GameObject go, ZDO? zdo, bool isValid = true)
  {
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nv);
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(nv, zdo);
    ValidByView[nv] = isValid;
    ZdoByView[nv] = zdo;
    return nv;
  }

  private Container AttachContainer(GameObject go, ZNetView? nview)
  {
    var container = (Container)RuntimeHelpers.GetUninitializedObject(typeof(Container));
    _unity.Registry.RegisterComponent(go, container);
    typeof(Container).GetField("m_nview", AnyMember)!.SetValue(container, nview);
    typeof(Container).GetField("m_inventory", AnyMember)!.SetValue(
      container,
      RuntimeHelpers.GetUninitializedObject(typeof(Inventory)));
    return container;
  }

  private static void InvokeZNetViewAwake(ZNetView nv)
  {
    var method = typeof(ZNetView_Patch).GetMethod("ZNetView_Awake", BindingFlags.Static | BindingFlags.NonPublic)!;
    method.Invoke(null, new object[] { nv });
  }

  [Test]
  public void Container_OnAwake_DeclaresPriorityLastAndValheimPlusOrdering()
  {
    var method = typeof(Container_Patches).GetMethod(nameof(Container_Patches.Container_OnAwake))!;
    var priority = method.GetCustomAttribute<HarmonyPriority>();
    var after = method.GetCustomAttribute<HarmonyAfter>();

    Assert.That(priority, Is.Not.Null);
    Assert.That(priority!.info.priority, Is.EqualTo(Priority.Last));
    Assert.That(after, Is.Not.Null);
    Assert.That(after!.info.after, Does.Contain("mod.valheim_plus"));
    Assert.That(after.info.after, Does.Contain("org.bepinex.plugins.valheim_plus"));
  }

  [Test]
  public void ZNetView_Awake_DefersContainerInitUntilContainerAwakeRuns()
  {
    // Null ZDO -> early return
    var nullZdoGo = new GameObject("NullZdo");
    var nullZdoNv = AttachNetView(nullZdoGo, zdo: null, isValid: false);
    InvokeZNetViewAwake(nullZdoNv);
    Assert.That(InitPieceCalls, Is.Empty);
    Assert.That(CultivatableInitCalls, Is.Empty);

    // Non-container -> InitPiece runs immediately
    var wallGo = new GameObject("wood_wall");
    var wallNv = AttachNetView(wallGo, new ZDO());
    InvokeZNetViewAwake(wallNv);
    Assert.That(InitPieceCalls, Is.EqualTo(new[] { wallNv }));
    Assert.That(CultivatableInitCalls, Is.EqualTo(new[] { wallNv }));

    // Uninitialized container (Container.Awake has not run yet, m_nview == null) -> InitPiece deferred
    InitPieceCalls.Clear();
    CultivatableInitCalls.Clear();
    var chestGo = new GameObject("piece_chest_wood");
    var chestNv = AttachNetView(chestGo, new ZDO());
    var chest = AttachContainer(chestGo, nview: null);
    InvokeZNetViewAwake(chestNv);
    Assert.That(InitPieceCalls, Is.Empty);
    Assert.That(CultivatableInitCalls, Is.EqualTo(new[] { chestNv }));

    // Already-initialized container (m_nview != null) -> InitPiece runs immediately
    typeof(Container).GetField("m_nview", AnyMember)!.SetValue(chest, chestNv);
    InvokeZNetViewAwake(chestNv);
    Assert.That(InitPieceCalls, Is.EqualTo(new[] { chestNv }));
  }

  [Test]
  public void Container_OnAwake_CallsInitPieceBeforeTrackingSubscribersAndSkipsGhostsOrChildContainers()
  {
    ValheimContainerTracker.OnContainerAddSubscriptions = _ => CallOrder.Add("TrackAdd");

    // Null container -> no-op
    Container_Patches.Container_OnAwake(null!);
    Assert.That(CallOrder, Is.Empty);

    // Real vehicle chest -> InitPiece runs BEFORE ValheimContainerTracker notifies subscribers
    var chestGo = new GameObject("piece_chest_wood");
    var chestNv = AttachNetView(chestGo, new ZDO(), isValid: true);
    var chest = AttachContainer(chestGo, chestNv);
    Container_Patches.Container_OnAwake(chest);

    Assert.That(InitPieceCalls, Is.EqualTo(new[] { chestNv }));
    Assert.That(CallOrder, Is.EqualTo(new[] { "InitPiece", "TrackAdd" }));
    Assert.That(ValheimContainerTracker.ActiveContainers, Does.Contain(chest));

    // Placement ghost (ZNetView with null ZDO) -> InitPiece skipped
    CallOrder.Clear();
    InitPieceCalls.Clear();
    var ghostGo = new GameObject("piece_chest_wood_ghost");
    var ghostNv = AttachNetView(ghostGo, zdo: null, isValid: false);
    var ghost = AttachContainer(ghostGo, ghostNv);
    Container_Patches.Container_OnAwake(ghost);
    Assert.That(InitPieceCalls, Is.Empty);

    // Child container (e.g. ship/cart cargo with no same-GameObject ZNetView) -> InitPiece skipped
    var cartRoot = new GameObject("Cart");
    AttachNetView(cartRoot, new ZDO(), isValid: true);
    var cargoGo = new GameObject("Cargo");
    cargoGo.transform.SetParent(cartRoot.transform, false);
    var cargo = AttachContainer(cargoGo, nview: null);
    Container_Patches.Container_OnAwake(cargo);
    Assert.That(InitPieceCalls, Is.Empty);

    // OnDestroyed prefix & postfix remove tracked containers and tolerate null
    Container_Patches.Container_OnDestroyed_Prefix(null!);
    Container_Patches.Container_OnDestroyed(null!);
    Assert.That(ValheimContainerTracker.ActiveContainers, Does.Contain(chest));
    Container_Patches.Container_OnDestroyed_Prefix(chest);
    Assert.That(ValheimContainerTracker.ActiveContainers, Does.Not.Contain(chest));
    ValheimContainerTracker.ActiveContainers.Add(chest);
    Container_Patches.Container_OnDestroyed(chest);
    Assert.That(ValheimContainerTracker.ActiveContainers, Does.Not.Contain(chest));
  }
}
