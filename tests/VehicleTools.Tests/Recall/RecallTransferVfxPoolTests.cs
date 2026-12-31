using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Components;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace VehicleTools.Tests.Recall;

[TestFixture]
[NonParallelizable]
public class RecallTransferVfxPoolTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private Func<Material?>? _prevBeamMaterialProvider;

  private static readonly Dictionary<LineRenderer, Vector3[]> PositionsByLine = new();
  private static readonly Dictionary<LineRenderer, bool> EnabledByLine = new();
  private static readonly Dictionary<LineRenderer, Color> StartColorByLine = new();
  private static readonly Dictionary<LineRenderer, Color> EndColorByLine = new();

  private static bool SetPositionPrefix(LineRenderer __instance, int __0, Vector3 __1)
  {
    if (!PositionsByLine.TryGetValue(__instance, out var arr))
    {
      arr = new Vector3[2];
      PositionsByLine[__instance] = arr;
    }

    if (__0 >= 0 && __0 < arr.Length) arr[__0] = __1;
    return false;
  }

  private static bool SetPositionsPrefix(LineRenderer __instance, Vector3[] __0)
  {
    PositionsByLine[__instance] = __0;
    return false;
  }

  private static bool SetEnabledPrefix(Renderer __instance, bool __0)
  {
    if (__instance is LineRenderer lr) EnabledByLine[lr] = __0;
    return false;
  }

  private static bool SetStartColorPrefix(LineRenderer __instance, Color __0)
  {
    StartColorByLine[__instance] = __0;
    return false;
  }

  private static bool GetStartColorPrefix(LineRenderer __instance, ref Color __result)
  {
    __result = StartColorByLine.TryGetValue(__instance, out var c) ? c : Color.white;
    return false;
  }

  private static bool SetEndColorPrefix(LineRenderer __instance, Color __0)
  {
    EndColorByLine[__instance] = __0;
    return false;
  }

  private static bool NoOpPrefix() => false;

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harmony = new Harmony($"test.vehicletools.recallvfxpool.{Guid.NewGuid():N}");
    _prevBeamMaterialProvider = PowerRuntimeHost.BeamMaterialProvider;
    PowerRuntimeHost.BeamMaterialProvider = null;

    PositionsByLine.Clear();
    EnabledByLine.Clear();
    StartColorByLine.Clear();
    EndColorByLine.Clear();
    SortingOrderByLine.Clear();

    var noOp = new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix));
    _harmony.Patch(
      AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPosition), new[] { typeof(int), typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetPositionPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPositions), new[] { typeof(Vector3[]) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetPositionsPrefix)));
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.enabled)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetEnabledPrefix)));
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.startColor)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetStartColorPrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.startColor)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetStartColorPrefix)));
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.endColor)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetEndColorPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.loop)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.endColor)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sortingOrder)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.receiveShadows)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.loop)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sortingOrder)), prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetSortingOrderPrefix)));
  }

  private static readonly Dictionary<LineRenderer, int> SortingOrderByLine = new();

  private static bool SetSortingOrderPrefix(Renderer __instance, int __0)
  {
    if (__instance is LineRenderer lr) SortingOrderByLine[lr] = __0;
    return false;
  }

  [TearDown]
  public void TearDown()
  {
    RecallTransferVfxPool.ClearAll();
    PowerRuntimeHost.BeamMaterialProvider = _prevBeamMaterialProvider;
    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
    EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
  }

  [Test]
  public void PlayTransferVfx_BeaconToPlayer_SpawnsPortSwirlWithoutPlayerBeam_RefreshesSeamlessly_AndExpires()
  {
    var beaconGo = new GameObject("Beacon");
    beaconGo.transform.position = new Vector3(1f, 2f, 3f);
    var portGo = new GameObject(VehicleTools.Prefabs.VehicleRecallBeaconPrefab.HandheldPointChildName);
    portGo.transform.SetParent(beaconGo.transform, false);
    portGo.transform.localPosition = new Vector3(0f, 1.65f, -0.65f);
    var beaconComp = beaconGo.AddComponent<VehicleRecallBeaconComponent>();
    var playerGo = new GameObject("Player");
    playerGo.transform.position = new Vector3(14f, 2f, 13f);

    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.BeaconToPlayer,
      beaconGo.transform.position,
      playerGo.transform.position,
      playerGo.transform,
      durationSeconds: 1.0f,
      beaconTransform: beaconGo.transform);

    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(0));
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(1));
    Assert.That(beaconComp.HandheldPoint, Is.SameAs(portGo.transform));

    // Move beacon and move player far away, then step via NUnity Update -> swirl stays tightly around port
    beaconGo.transform.position = new Vector3(10f, 5f, 3f);
    playerGo.transform.position = new Vector3(40f, 5f, 30f);
    _harness.StepUpdate(0.3f);

    LineRenderer? swirlLine = null;
    foreach (var kvp in PositionsByLine)
    {
      if (kvp.Value.Length == RecallSwirlVfxComponent.DefaultVertexCount)
      {
        swirlLine = kvp.Key;
        break;
      }
    }

    Assert.That(swirlLine, Is.Not.Null);
    Assert.That(EnabledByLine[swirlLine!], Is.True);
    var swirlVerts = PositionsByLine[swirlLine!];
    for (var i = 0; i < swirlVerts.Length; i++)
    {
      var dx = swirlVerts[i].x - portGo.transform.position.x;
      var dz = swirlVerts[i].z - portGo.transform.position.z;
      var horizDist = Mathf.Sqrt(dx * dx + dz * dz);
      Assert.That(horizDist, Is.EqualTo(RecallSwirlVfxCore.DefaultPortRadius).Within(0.01f));
      Assert.That(Mathf.Abs(swirlVerts[i].y - portGo.transform.position.y), Is.LessThanOrEqualTo(0.25f));
    }

    // Calling again for the same port refreshes seamlessly (extends duration, keeps elapsed continuous, zero beams)
    var poolField = typeof(RecallTransferVfxPool).GetField("_swirlPool", BindingFlags.Static | BindingFlags.NonPublic)!;
    var swirlList = (List<RecallSwirlVfxComponent>)poolField.GetValue(null)!;
    Assert.That(swirlList.Count, Is.EqualTo(1));
    var swirlComp = swirlList[0];
    var elapsedBeforeRefresh = swirlComp.Elapsed;
    Assert.That(elapsedBeforeRefresh, Is.GreaterThan(0.2f));

    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.BeaconToPlayer,
      beaconGo.transform.position,
      playerGo.transform.position,
      playerGo.transform,
      durationSeconds: 1.0f,
      beaconTransform: beaconGo.transform,
      colorOverride: new Color(0.2f, 1f, 0.8f, 1f));

    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(0));
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(1));
    Assert.That(swirlComp.Elapsed, Is.EqualTo(elapsedBeforeRefresh).Within(0.001f));
    Assert.That(swirlComp.Duration, Is.GreaterThan(1.2f));

    // Step past extended duration -> swirl disables cleanly
    _harness.StepUpdate(1.5f);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(0));
    Assert.That(EnabledByLine[swirlLine!], Is.False);

    // Calling Refresh on an inactive swirl is a safe no-op
    swirlComp.Refresh(1.0f);
    Assert.That(swirlComp.IsActive, Is.False);

    // Reuse pooled swirl with invalid duration/radius fallbacks and default null color
    swirlComp.Begin(portGo.transform, durationSeconds: 0.01f, radius: 0.001f, lineWidth: 0.001f);
    Assert.That(swirlComp.IsActive, Is.True);
    Assert.That(swirlComp.Duration, Is.EqualTo(1.0f).Within(0.001f));
    Assert.That(swirlComp.Radius, Is.EqualTo(RecallSwirlVfxCore.DefaultRadius).Within(0.001f));
    swirlComp.StopEffect();
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(0));
  }

  [Test]
  public void PortSwirl_FallbackAnchors_DestroyedTargetAutoStop_DestroyedPoolEntry_AndStopSwirlsForTarget()
  {
    // 1. Direct child named handheld_point (without VehicleRecallBeaconComponent)
    var bareBeacon = new GameObject("BareBeacon");
    var barePort = new GameObject(VehicleTools.Prefabs.VehicleRecallBeaconPrefab.HandheldPointChildName);
    barePort.transform.SetParent(bareBeacon.transform, false);
    barePort.transform.localPosition = new Vector3(0f, 1.2f, -0.5f);
    RecallTransferVfxPool.ResolvePortSwirlAnchor(bareBeacon.transform, Vector3.zero, out var bareTarget, out var bareFallback, out var bareOffset);
    Assert.That(bareTarget, Is.SameAs(barePort.transform));
    Assert.That(bareFallback, Is.EqualTo(barePort.transform.position));
    Assert.That(bareOffset, Is.EqualTo(Vector3.zero));

    // 2. Beacon transform without handheld_point falls back to beacon + vertical offset
    var noPortBeacon = new GameObject("NoPortBeacon");
    noPortBeacon.transform.position = new Vector3(3f, 1f, 2f);
    RecallTransferVfxPool.ResolvePortSwirlAnchor(noPortBeacon.transform, Vector3.zero, out var noPortTarget, out var noPortFallback, out var noPortOffset);
    Assert.That(noPortTarget, Is.SameAs(noPortBeacon.transform));
    Assert.That(noPortFallback, Is.EqualTo(noPortBeacon.transform.position + Vector3.up * 1.35f));
    Assert.That(noPortOffset, Is.EqualTo(Vector3.up * 1.35f));

    // 3. Null beacon transform falls back to world beacon position + vertical offset
    RecallTransferVfxPool.ResolvePortSwirlAnchor(null, new Vector3(5f, 0f, 4f), out var nullTarget, out var nullFallback, out var nullOffset);
    Assert.That(nullTarget, Is.Null);
    Assert.That(nullFallback, Is.EqualTo(new Vector3(5f, 1.35f, 4f)));
    Assert.That(nullOffset, Is.EqualTo(Vector3.zero));

    // Spawn swirl on barePort and verify destroying the target auto-stops the swirl on next Step
    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.BeaconToPlayer,
      bareBeacon.transform.position,
      Vector3.right * 10f,
      durationSeconds: 2.0f,
      beaconTransform: bareBeacon.transform);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(1));
    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(0));
    UnityEngine.Object.Destroy(barePort);
    _harness.StepUpdate(0.05f);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(0));

    // Spawn swirl on noPortBeacon and verify StopSwirlsForTarget matches secondary target & ignores null/unmatched
    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.BeaconToPlayer,
      noPortBeacon.transform.position,
      Vector3.zero,
      durationSeconds: 2.0f,
      beaconTransform: noPortBeacon.transform);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(1));
    RecallTransferVfxPool.StopSwirlsForTarget(null, null);
    RecallTransferVfxPool.StopSwirlsForTarget(bareBeacon.transform);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(1));
    RecallTransferVfxPool.StopSwirlsForTarget(null, noPortBeacon.transform);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(0));

    // Destroy pooled swirl GameObject externally and ensure SpawnOrRefreshSwirl & StopSwirlsForTarget prune it cleanly
    var poolField = typeof(RecallTransferVfxPool).GetField("_swirlPool", BindingFlags.Static | BindingFlags.NonPublic)!;
    var swirlList = (List<RecallSwirlVfxComponent>)poolField.GetValue(null)!;
    Assert.That(swirlList.Count, Is.GreaterThan(0));
    UnityEngine.Object.Destroy(swirlList[0].gameObject);
    RecallTransferVfxPool.StopSwirlsForTarget(noPortBeacon.transform);
    Assert.That(swirlList.Count, Is.EqualTo(0));

    // Add another destroyed entry and verify SpawnOrRefreshSwirl prunes and allocates a fresh swirl
    var tempGo = new GameObject("TempSwirl");
    var tempSwirl = tempGo.AddComponent<RecallSwirlVfxComponent>();
    swirlList.Add(tempSwirl);
    UnityEngine.Object.Destroy(tempGo);
    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.BeaconToPlayer,
      noPortBeacon.transform.position,
      Vector3.zero,
      durationSeconds: 1.0f,
      beaconTransform: noPortBeacon.transform);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(1));
    Assert.That(swirlList.Count, Is.EqualTo(1));
  }

  [Test]
  public void PlayTransferVfx_PlayerToBeacon_TracksPlayerToBeaconAndReusesPooledBeam()
  {
    var beaconGo = new GameObject("Beacon");
    beaconGo.transform.position = new Vector3(0f, 0f, 0f);
    var playerGo = new GameObject("Player");
    playerGo.transform.position = new Vector3(2f, 0f, 0f);

    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.PlayerToBeacon,
      beaconGo.transform.position,
      playerGo.transform.position,
      playerGo.transform,
      durationSeconds: 0.5f,
      beaconTransform: beaconGo.transform);
    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(1));

    // Calling again for same kind + transforms refreshes instead of stacking duplicate beams
    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.PlayerToBeacon,
      beaconGo.transform.position,
      playerGo.transform.position,
      playerGo.transform,
      durationSeconds: 0.5f,
      beaconTransform: beaconGo.transform);
    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(1));

    playerGo.transform.position = new Vector3(5f, 1f, 0f);
    beaconGo.transform.position = new Vector3(1f, 1f, 0f);
    _harness.StepUpdate(0.1f);

    LineRenderer? beamLine = null;
    foreach (var kvp in PositionsByLine)
    {
      if (kvp.Value.Length == 2)
      {
        beamLine = kvp.Key;
        break;
      }
    }

    Assert.That(beamLine, Is.Not.Null);
    Assert.That(PositionsByLine[beamLine!][0], Is.EqualTo(playerGo.transform.position + Vector3.up * 1.1f));
    Assert.That(PositionsByLine[beamLine!][1], Is.EqualTo(beaconGo.transform.position + Vector3.up * 1.35f));

    // Expire via BeamRunner.Update to return to pool, then spawn again to exercise pool reuse
    _harness.StepUpdate(1.0f);
    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(0));
    Assert.That(EnabledByLine[beamLine!], Is.False);

    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.PlayerToBeacon,
      Vector3.zero,
      Vector3.right,
      playerTransform: null,
      durationSeconds: 0.05f,
      beaconTransform: null);
    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(1));

    RecallTransferVfxPool.ClearAll();
    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(0));
  }

  [Test]
  public void PlayTransferVfx_SkyTeleportBeam_ArcsUpwardTowardRemoteCoordinate_AndPulsesBeacon()
  {
    var beaconGo = new GameObject("SkyBeacon");
    beaconGo.transform.position = new Vector3(10f, 2f, 20f);
    var beacon = beaconGo.AddComponent<VehicleRecallBeaconComponent>();
    var farDeparture = new Vector3(810f, 4f, 20f);

    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.SkyTeleportBeam,
      beaconGo.transform.position,
      farDeparture,
      playerTransform: null,
      durationSeconds: 1.5f,
      beaconTransform: beaconGo.transform);

    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(1));
    Assert.That(beacon.IsTeleportPulseActive, Is.True);
    Assert.That(beacon.CurrentGlowIntensity, Is.GreaterThan(0.5f));

    LineRenderer? skyLine = null;
    foreach (var kvp in PositionsByLine)
    {
      if (kvp.Value.Length > 2)
      {
        skyLine = kvp.Key;
        break;
      }
    }

    Assert.That(skyLine, Is.Not.Null);
    Assert.That(SortingOrderByLine[skyLine!], Is.EqualTo(RecallTransferVfxPool.TeleportVfxSortingOrder));
    Assert.That(RecallTransferVfxPool.TeleportVfxRenderQueue, Is.EqualTo(3001));
    Assert.That(RecallTransferVfxPool.TeleportVfxRenderQueue, Is.EqualTo(EitrTransferBeamController.DefaultBeamRenderQueue));
    Assert.That(RecallTransferVfxPool.ActiveTeleportVfxRenderQueue, Is.EqualTo(EitrTransferBeamController.RuntimeBeamRenderQueue));
    var verts = PositionsByLine[skyLine!];
    Assert.That(verts[0], Is.EqualTo(beaconGo.transform.position + Vector3.up * 1.35f));
    Assert.That(verts[verts.Length - 1].y, Is.GreaterThan(beaconGo.transform.position.y + 40f));
    Assert.That(verts[verts.Length - 1].x, Is.GreaterThan(beaconGo.transform.position.x + 25f));

    // Expire sky beam and pulse cleanly
    RecallTransferVfxPool.StepActiveBeams(2.0f);
    beacon.StepHandheldAnimation(2.0f);
    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(0));
    Assert.That(beacon.IsTeleportPulseActive, Is.False);
    Assert.That(beacon.CurrentGlowIntensity, Is.EqualTo(0f));

    // Player moving far away from an active beam immediately resets and recycles it
    var prevLocal = Player.m_localPlayer;
    try
    {
      var playerGo = new GameObject("FarAwayPlayer");
      var player = (Player)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Player));
      _harness.Registry.RegisterComponent(playerGo, player);
      Player.m_localPlayer = player;
      playerGo.transform.position = beaconGo.transform.position;

      RecallTransferVfxPool.PlayTransferVfx(
        RecallVfxKind.SkyTeleportBeam,
        beaconGo.transform.position,
        farDeparture,
        playerTransform: null,
        durationSeconds: 3.0f,
        beaconTransform: beaconGo.transform);
      Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(1));

      playerGo.transform.position = beaconGo.transform.position + Vector3.right * (RecallConstants.DefaultVfxBroadcastRadius + 20f);
      RecallTransferVfxPool.StepActiveBeams(0.05f);
      Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(0));
    }
    finally
    {
      Player.m_localPlayer = prevLocal;
    }

    RecallTransferVfxPool.ClearAll();
  }

  [Test]
  public void PlayTransferVfx_WithBeamMaterial_OverridesPurpleDefaultColorViaPropertyBlock()
  {
    var queues = new Dictionary<Material, int>();
    var colorsSet = new List<Color>();
    _renderQueues = queues;
    _mpbColors = colorsSet;

    _harmony.Patch(
      AccessTools.PropertySetter(typeof(Material), nameof(Material.renderQueue)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetRenderQueuePrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(Material), nameof(Material.renderQueue)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetRenderQueuePrefix)));
    _harmony.Patch(
      AccessTools.Constructor(typeof(MaterialPropertyBlock)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(int), typeof(Color) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(MpbSetColorPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetVector), new[] { typeof(int), typeof(Vector4) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetFloat), new[] { typeof(int), typeof(float) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Renderer), nameof(Renderer.SetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix)));

    try
    {
      var beamMat = (Material)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Material));
      queues[beamMat] = 3001;
      PowerRuntimeHost.BeamMaterialProvider = () => beamMat;

      var beaconGo = new GameObject("MatBeacon");
      var playerGo = new GameObject("MatPlayer");
      RecallTransferVfxPool.PlayTransferVfx(
        RecallVfxKind.BeaconToPlayer,
        beaconGo.transform.position,
        playerGo.transform.position,
        playerGo.transform,
        durationSeconds: 1.0f,
        beaconTransform: beaconGo.transform);

      // Port swirl sets _Color via MaterialPropertyBlock with zero player beams and keeps vertex colors white
      Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(0));
      Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(1));
      Assert.That(colorsSet.Count, Is.GreaterThanOrEqualTo(1));

      RecallTransferVfxPool.PlayTransferVfx(
        RecallVfxKind.PlayerToBeacon,
        beaconGo.transform.position,
        playerGo.transform.position,
        playerGo.transform,
        durationSeconds: 1.0f,
        beaconTransform: beaconGo.transform);
      Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(1));
      Assert.That(colorsSet.Count, Is.GreaterThanOrEqualTo(2));
      foreach (var sc in StartColorByLine.Values)
      {
        Assert.That(sc, Is.EqualTo(Color.white));
      }

      colorsSet.Clear();
      RecallTransferVfxPool.PlayTransferVfx(
        RecallVfxKind.SkyTeleportBeam,
        beaconGo.transform.position,
        new Vector3(500f, 0f, 0f),
        playerTransform: null,
        durationSeconds: 1.5f,
        beaconTransform: beaconGo.transform);
      Assert.That(colorsSet.Count, Is.GreaterThanOrEqualTo(1));

      RecallTransferVfxPool.ClearAll();
    }
    finally
    {
      _renderQueues = null;
      _mpbColors = null;
    }
  }

  [Test]
  public void PlayTransferVfx_SkyTeleportBeam_AppliesColorOverrideToBeamAndBeacon()
  {
    var beaconGo = new GameObject("ColorOverrideBeacon");
    beaconGo.transform.position = new Vector3(10f, 2f, 20f);
    var beacon = beaconGo.AddComponent<VehicleRecallBeaconComponent>();
    var customColor = new Color(0.15f, 0.95f, 0.45f, 0.8f);

    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.SkyTeleportBeam,
      beaconGo.transform.position,
      new Vector3(500f, 2f, 20f),
      playerTransform: null,
      durationSeconds: 1.5f,
      beaconTransform: beaconGo.transform,
      colorOverride: customColor);

    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(1));
    Assert.That(beacon.IsTeleportPulseActive, Is.True);

    Color? capturedColor = null;
    foreach (var kvp in PositionsByLine)
    {
      if (kvp.Value.Length > 2 && StartColorByLine.TryGetValue(kvp.Key, out var c))
      {
        capturedColor = c;
        break;
      }
    }

    Assert.That(capturedColor.HasValue, Is.True);
    Assert.That(capturedColor!.Value.r, Is.EqualTo(customColor.r).Within(0.01f));
    Assert.That(capturedColor.Value.g, Is.EqualTo(customColor.g).Within(0.01f));
    Assert.That(capturedColor.Value.b, Is.EqualTo(customColor.b).Within(0.01f));

    RecallTransferVfxPool.ClearAll();
  }

  private static List<Color>? _mpbColors;

  private static bool MpbSetColorPrefix(int __0, Color __1)
  {
    _mpbColors?.Add(__1);
    return false;
  }

  [Test]
  public void GetOverlayMaterial_SetsRenderQueueAboveWater_AndCachesResult()
  {
    Assert.That(RecallTransferVfxPool.GetOverlayMaterial(null), Is.Null);

    var queues = new Dictionary<Material, int>();
    _harmony.Patch(
      AccessTools.Constructor(typeof(Material), new[] { typeof(Material) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix)));
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(Material), nameof(Material.renderQueue)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetRenderQueuePrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(Material), nameof(Material.renderQueue)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetRenderQueuePrefix)));
    _renderQueues = queues;

    try
    {
      var sourceMat = (Material)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Material));
      queues[sourceMat] = 3000;
      var first = RecallTransferVfxPool.GetOverlayMaterial(sourceMat);
      var second = RecallTransferVfxPool.GetOverlayMaterial(sourceMat);

      Assert.That(first, Is.Not.Null);
      Assert.That(second, Is.SameAs(first));
      Assert.That(first!.renderQueue, Is.EqualTo(RecallTransferVfxPool.TeleportVfxRenderQueue));

      // Live runtime queue update propagates immediately to cached overlay material
      EitrTransferBeamController.SetRuntimeBeamRenderQueue(3001);
      Assert.That(first.renderQueue, Is.EqualTo(3001));
      Assert.That(RecallTransferVfxPool.GetOverlayMaterial(sourceMat), Is.SameAs(first));
      Assert.That(first.renderQueue, Is.EqualTo(3001));
      EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
      Assert.That(first.renderQueue, Is.EqualTo(3001));

      // Materials from older AssetBundles (e.g. 3500) are cloned and clamped down to ActiveTeleportVfxRenderQueue (3001)
      var staleHighQueueMat = (Material)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Material));
      queues[staleHighQueueMat] = 3500;
      var clampedMat = RecallTransferVfxPool.GetOverlayMaterial(staleHighQueueMat);
      Assert.That(clampedMat, Is.Not.Null);
      Assert.That(clampedMat, Is.Not.SameAs(staleHighQueueMat));
      Assert.That(clampedMat!.renderQueue, Is.EqualTo(3001));

      // Materials already at ActiveTeleportVfxRenderQueue (3001, matching M_EitrTransferBeam.mat) are reused directly without cloning
      var exactQueueMat = (Material)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Material));
      queues[exactQueueMat] = 3001;
      Assert.That(RecallTransferVfxPool.GetOverlayMaterial(exactQueueMat), Is.SameAs(exactQueueMat));

      // When BeamMaterialProvider returns null, ResolveBeamMaterial logs fallback and sets usesEitrBeamShader = false
      PowerRuntimeHost.BeamMaterialProvider = () => null;
      var fallbackMat = RecallTransferVfxPool.ResolveBeamMaterial(out var usesEitrShader);
      Assert.That(usesEitrShader, Is.False);
      if (fallbackMat != null)
      {
        EitrTransferBeamController.SetRuntimeBeamRenderQueue(3005);
        Assert.That(fallbackMat.renderQueue, Is.EqualTo(3005));
        EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
      }

      RecallTransferVfxPool.ReleaseOverlayMaterial();
      Assert.That(RecallTransferVfxPool.GetOverlayMaterial(null), Is.Null);
    }
    finally
    {
      _renderQueues = null;
    }
  }

  private static Dictionary<Material, int>? _renderQueues;

  private static bool SetRenderQueuePrefix(Material __instance, int __0)
  {
    if (_renderQueues != null) _renderQueues[__instance] = __0;
    return false;
  }

  private static bool GetRenderQueuePrefix(Material __instance, ref int __result)
  {
    __result = _renderQueues != null && _renderQueues.TryGetValue(__instance, out var q) ? q : 0;
    return false;
  }

  private static Dictionary<Material, Texture?>? _mainTextures;
  private static Dictionary<Texture, TextureWrapMode>? _wrapU;
  private static Dictionary<Texture, TextureWrapMode>? _wrapV;
  private static List<Vector4>? _mpbVectors;

  private static bool GetMainTexturePrefix(Material __instance, ref Texture? __result)
  {
    __result = _mainTextures != null && _mainTextures.TryGetValue(__instance, out var tex) ? tex : null;
    return false;
  }

  private static bool GetWrapUPrefix(Texture __instance, ref TextureWrapMode __result)
  {
    __result = _wrapU != null && _wrapU.TryGetValue(__instance, out var mode) ? mode : TextureWrapMode.Clamp;
    return false;
  }

  private static bool SetWrapUPrefix(Texture __instance, TextureWrapMode __0)
  {
    if (_wrapU != null) _wrapU[__instance] = __0;
    return false;
  }

  private static bool GetWrapVPrefix(Texture __instance, ref TextureWrapMode __result)
  {
    __result = _wrapV != null && _wrapV.TryGetValue(__instance, out var mode) ? mode : TextureWrapMode.Repeat;
    return false;
  }

  private static bool SetWrapVPrefix(Texture __instance, TextureWrapMode __0)
  {
    if (_wrapV != null) _wrapV[__instance] = __0;
    return false;
  }

  private static bool MpbSetVectorPrefix(int __0, Vector4 __1)
  {
    _mpbVectors?.Add(__1);
    return false;
  }

  [Test]
  public void EnsureBeamTextureWrapMode_EnforcesRepeatUAndClampV_AndZeroScrollSpeedY_AndSkipsDestroyedPooledBeams()
  {
    var queues = new Dictionary<Material, int>();
    var mainTextures = new Dictionary<Material, Texture?>();
    var wrapU = new Dictionary<Texture, TextureWrapMode>();
    var wrapV = new Dictionary<Texture, TextureWrapMode>();
    var vectorsSet = new List<Vector4>();
    _renderQueues = queues;
    _mainTextures = mainTextures;
    _wrapU = wrapU;
    _wrapV = wrapV;
    _mpbVectors = vectorsSet;

    _harmony.Patch(
      AccessTools.PropertySetter(typeof(Material), nameof(Material.renderQueue)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetRenderQueuePrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(Material), nameof(Material.renderQueue)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetRenderQueuePrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(Material), nameof(Material.mainTexture)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetMainTexturePrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(Texture), nameof(Texture.wrapModeU)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetWrapUPrefix)));
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(Texture), nameof(Texture.wrapModeU)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetWrapUPrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(Texture), nameof(Texture.wrapModeV)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetWrapVPrefix)));
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(Texture), nameof(Texture.wrapModeV)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetWrapVPrefix)));
    _harmony.Patch(
      AccessTools.Constructor(typeof(MaterialPropertyBlock)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(int), typeof(Color) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetVector), new[] { typeof(int), typeof(Vector4) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(MpbSetVectorPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetFloat), new[] { typeof(int), typeof(float) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Renderer), nameof(Renderer.SetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix)));

    try
    {
      // Null material and null texture are safely ignored
      RecallTransferVfxPool.EnsureBeamTextureWrapMode(null);
      var emptyMat = (Material)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Material));
      queues[emptyMat] = 3001;
      mainTextures[emptyMat] = null;
      RecallTransferVfxPool.EnsureBeamTextureWrapMode(emptyMat);

      // Misconfigured beam texture (Clamp U / Repeat V) is fixed to Repeat U / Clamp V on ResolveBeamMaterial
      var beamMat = (Material)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Material));
      var beamTex = (Texture)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Texture2D));
      queues[beamMat] = 3001;
      mainTextures[beamMat] = beamTex;
      wrapU[beamTex] = TextureWrapMode.Clamp;
      wrapV[beamTex] = TextureWrapMode.Repeat;
      PowerRuntimeHost.BeamMaterialProvider = () => beamMat;

      var resolved = RecallTransferVfxPool.ResolveBeamMaterial(out var usesEitrShader);
      Assert.That(usesEitrShader, Is.True);
      Assert.That(resolved, Is.SameAs(beamMat));
      Assert.That(wrapU[beamTex], Is.EqualTo(TextureWrapMode.Repeat));
      Assert.That(wrapV[beamTex], Is.EqualTo(TextureWrapMode.Clamp));

      // Verify RecallTransferVfxPool (PlayerToBeacon, SkyTeleportBeam) and RecallSwirlVfxComponent (BeaconToPlayer) emit ScrollSpeed.y == 0
      var beaconGo = new GameObject("ScrollBeacon");
      var playerGo = new GameObject("ScrollPlayer");
      vectorsSet.Clear();
      RecallTransferVfxPool.PlayTransferVfx(
        RecallVfxKind.BeaconToPlayer,
        beaconGo.transform.position,
        playerGo.transform.position,
        playerGo.transform,
        durationSeconds: 0.5f,
        beaconTransform: beaconGo.transform);
      RecallTransferVfxPool.PlayTransferVfx(
        RecallVfxKind.PlayerToBeacon,
        beaconGo.transform.position,
        playerGo.transform.position,
        playerGo.transform,
        durationSeconds: 0.5f,
        beaconTransform: beaconGo.transform);
      RecallTransferVfxPool.PlayTransferVfx(
        RecallVfxKind.SkyTeleportBeam,
        beaconGo.transform.position,
        new Vector3(400f, 0f, 0f),
        playerTransform: null,
        durationSeconds: 1.0f,
        beaconTransform: beaconGo.transform);

      var scrollVectorsChecked = 0;
      foreach (var vec in vectorsSet)
      {
        if (vec.x < 0f && Mathf.Approximately(vec.z, 0f) && Mathf.Approximately(vec.w, 0f))
        {
          scrollVectorsChecked++;
          Assert.That(vec.y, Is.EqualTo(0f), "ScrollSpeed.y must be 0 for Recall transfer beams and swirls");
        }
      }

      Assert.That(scrollVectorsChecked, Is.GreaterThanOrEqualTo(3));

      // Destroy a pooled beam GameObject externally and ensure SpawnOrRefreshBeam skips it cleanly
      RecallTransferVfxPool.StepActiveBeams(2.0f);
      Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(0));
      var poolField = typeof(RecallTransferVfxPool).GetField("_beamPool", BindingFlags.Static | BindingFlags.NonPublic)!;
      var poolObj = poolField.GetValue(null)!;
      var enumerable = (System.Collections.IEnumerable)poolObj;
      foreach (var entry in enumerable)
      {
        var goField = entry.GetType().GetField("Go")!;
        var pooledGo = goField.GetValue(entry) as GameObject;
        if (pooledGo != null)
        {
          UnityEngine.Object.Destroy(pooledGo);
          break;
        }
      }

      Assert.DoesNotThrow(() =>
      {
        RecallTransferVfxPool.PlayTransferVfx(
          RecallVfxKind.PlayerToBeacon,
          Vector3.zero,
          Vector3.right,
          durationSeconds: 1.0f);
      });
      Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(1));

      RecallTransferVfxPool.ClearAll();
    }
    finally
    {
      _renderQueues = null;
      _mainTextures = null;
      _wrapU = null;
      _wrapV = null;
      _mpbVectors = null;
    }
  }

  private static Dictionary<Material, Shader?>? _matShaders;
  private static Dictionary<Shader, bool>? _shaderSupported;
  private static Dictionary<Shader, string>? _shaderNames;
  private static Dictionary<Renderer, Material?>? _sharedMaterials;
  private static Shader? _foundShader;

  private static bool GetMatShaderPrefix(Material __instance, ref Shader? __result)
  {
    __result = _matShaders != null && _matShaders.TryGetValue(__instance, out var s) ? s : null;
    return false;
  }

  private static bool GetShaderSupportedPrefix(Shader __instance, ref bool __result)
  {
    __result = _shaderSupported != null && _shaderSupported.TryGetValue(__instance, out var ok) && ok;
    return false;
  }

  private static bool GetObjectNamePrefix(UnityEngine.Object __instance, ref string __result)
  {
    if (__instance is Shader s && _shaderNames != null && _shaderNames.TryGetValue(s, out var name))
    {
      __result = name;
      return false;
    }
    return true;
  }

  private static bool ShaderFindPrefix(string __0, ref Shader? __result)
  {
    __result = _foundShader;
    return false;
  }

  private static bool SetSharedMaterialPrefix(Renderer __instance, Material? __0)
  {
    if (_sharedMaterials != null) _sharedMaterials[__instance] = __0;
    return false;
  }

  private static bool GetSharedMaterialPrefix(Renderer __instance, ref Material? __result)
  {
    __result = _sharedMaterials != null && _sharedMaterials.TryGetValue(__instance, out var m) ? m : null;
    return false;
  }

  [Test]
  public void ShaderValidation_FallbackCache_OverlayCache_And_ApplyRuntimeRenderQueue_WorkEndToEnd()
  {
    var queues = new Dictionary<Material, int>();
    var matShaders = new Dictionary<Material, Shader?>();
    var shaderSupported = new Dictionary<Shader, bool>();
    var shaderNames = new Dictionary<Shader, string>();
    var sharedMaterials = new Dictionary<Renderer, Material?>();
    _renderQueues = queues;
    _matShaders = matShaders;
    _shaderSupported = shaderSupported;
    _shaderNames = shaderNames;
    _sharedMaterials = sharedMaterials;

    var patchHarmony = new Harmony($"test.vehicletools.vfxshader.{Guid.NewGuid():N}");
    patchHarmony.Patch(
      AccessTools.PropertyGetter(typeof(Material), nameof(Material.shader)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetMatShaderPrefix)));
    patchHarmony.Patch(
      AccessTools.PropertyGetter(typeof(Shader), nameof(Shader.isSupported)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetShaderSupportedPrefix)));
    patchHarmony.Patch(
      AccessTools.PropertyGetter(typeof(UnityEngine.Object), nameof(UnityEngine.Object.name)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetObjectNamePrefix)));
    patchHarmony.Patch(
      AccessTools.Method(typeof(Shader), nameof(Shader.Find), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(ShaderFindPrefix)));
    patchHarmony.Patch(
      AccessTools.Constructor(typeof(Material), new[] { typeof(Shader) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix)));
    patchHarmony.Patch(
      AccessTools.Constructor(typeof(Material), new[] { typeof(Material) }),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(NoOpPrefix)));
    patchHarmony.Patch(
      AccessTools.PropertySetter(typeof(Material), nameof(Material.renderQueue)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetRenderQueuePrefix)));
    patchHarmony.Patch(
      AccessTools.PropertyGetter(typeof(Material), nameof(Material.renderQueue)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetRenderQueuePrefix)));
    patchHarmony.Patch(
      AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(SetSharedMaterialPrefix)));
    patchHarmony.Patch(
      AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)),
      prefix: new HarmonyMethod(typeof(RecallTransferVfxPoolTests), nameof(GetSharedMaterialPrefix)));

    try
    {
      RecallTransferVfxPool.ReleaseOverlayMaterial();

      var validFallbackShader = (Shader)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Shader));
      shaderSupported[validFallbackShader] = true;
      shaderNames[validFallbackShader] = "Sprites/Default";
      _foundShader = validFallbackShader;

      var unsupportedShader = (Shader)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Shader));
      shaderSupported[unsupportedShader] = false;
      shaderNames[unsupportedShader] = "Custom/Broken";

      var errorShader = (Shader)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Shader));
      shaderSupported[errorShader] = true;
      shaderNames[errorShader] = "Hidden/InternalErrorShader";

      var nullShaderMat = (Material)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Material));
      matShaders[nullShaderMat] = null;
      var unsupportedMat = (Material)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Material));
      matShaders[unsupportedMat] = unsupportedShader;
      var errorMat = (Material)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Material));
      matShaders[errorMat] = errorShader;

      Assert.That(RecallTransferVfxPool.IsMaterialShaderValid(null), Is.False);
      Assert.That(RecallTransferVfxPool.IsMaterialShaderValid(nullShaderMat), Is.False);
      Assert.That(RecallTransferVfxPool.IsMaterialShaderValid(unsupportedMat), Is.False);
      Assert.That(RecallTransferVfxPool.IsMaterialShaderValid(errorMat), Is.False);

      // ResolveBeamMaterial falls back to Sprites/Default and caches fallback material
      PowerRuntimeHost.BeamMaterialProvider = () => unsupportedMat;
      var fb1 = RecallTransferVfxPool.ResolveBeamMaterial(out var usesEitr1);
      var fb2 = RecallTransferVfxPool.ResolveBeamMaterial(out var usesEitr2);
      Assert.That(usesEitr1, Is.False);
      Assert.That(usesEitr2, Is.False);
      Assert.That(fb1, Is.Not.Null);
      Assert.That(fb2, Is.SameAs(fb1));

      // GetOverlayMaterial clones when renderQueue differs and reuses cache on repeat call
      var sourceMat = (Material)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Material));
      queues[sourceMat] = 3500;
      var ov1 = RecallTransferVfxPool.GetOverlayMaterial(sourceMat);
      var ov2 = RecallTransferVfxPool.GetOverlayMaterial(sourceMat);
      Assert.That(ov1, Is.Not.Null);
      Assert.That(ov2, Is.SameAs(ov1));

      // Re-acquire fallback material AFTER GetOverlayMaterial (which calls ReleaseOverlayMaterial on cache miss)
      PowerRuntimeHost.BeamMaterialProvider = () => null;
      var activeFb = RecallTransferVfxPool.ResolveBeamMaterial(out var activeUsesEitr);
      Assert.That(activeUsesEitr, Is.False);
      Assert.That(activeFb, Is.Not.Null);

      // Spawn active beam and apply runtime queue update across cached materials + active beam sharedMaterial
      RecallTransferVfxPool.PlayTransferVfx(
        RecallVfxKind.PlayerToBeacon,
        Vector3.zero,
        new Vector3(5f, 0f, 0f),
        durationSeconds: 1.0f);
      Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(1));

      RecallTransferVfxPool.ApplyRuntimeBeamRenderQueue(3123);
      Assert.That(queues[ov1!], Is.EqualTo(3123));
      Assert.That(queues[activeFb!], Is.EqualTo(3123));

      RecallTransferVfxPool.ClearAll();
      RecallTransferVfxPool.ReleaseOverlayMaterial();
    }
    finally
    {
      patchHarmony.UnpatchAll(patchHarmony.Id);
      _renderQueues = null;
      _matShaders = null;
      _shaderSupported = null;
      _shaderNames = null;
      _sharedMaterials = null;
      _foundShader = null;
    }
  }
}
